using System.Net;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Setup;
using TylerWarner.InventorMcp.Server.Telemetry;

using Microsoft.Extensions.Logging;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Finds a newer version of the package on nuget.org, and says when to tell the user.
/// </summary>
/// <remarks>
/// 	A failure is never an error of a tool call: with no internet, the user sees nothing.
/// 	The state is in a file, because each client starts its own server, and Claude Desktop starts two.
/// 	See <c>Docs/Architecture.md</c>, "The update message".
/// </remarks>
internal sealed partial class UpdateCheck : IDisposable
{
	/// <summary>
	/// 	The time between two requests to nuget.org, for all servers of the user together.
	/// </summary>
	internal static TimeSpan CheckInterval => TimeSpan.FromDays(1);

	/// <summary>
	/// 	The time before the user hears about the same version again.
	/// </summary>
	internal static TimeSpan RepeatInterval => TimeSpan.FromDays(7);

	/// <summary>
	/// 	The time between two reads of the state file, so a tool call seldom reads it.
	/// </summary>
	internal static TimeSpan LookInterval => TimeSpan.FromHours(1);

	private const string PackageId = "TylerWarner.Inventor.Mcp";

	private const string Host = "https://api.nuget.org/";

	// The registration, and not the shorter list of versions: only the registration says which versions are unlisted.
	private const string RegistrationUrl = $"{Host}v3/registration5-gz-semver2/tylerwarner.inventor.mcp/index.json";

	// For the servers of all clients. The lock of the class is for the calls of one server.
	private const string StateLockName = @"Local\TylerWarner.InventorMcp.UpdateCheck";

	/// <summary>
	/// 	The longest wait for another server. A tool call waits for it, and a server holds the lock only for one read and one write.
	/// </summary>
	private static readonly TimeSpan _stateLockLimit = TimeSpan.FromSeconds(2);

	private readonly Lock _lock = new();

	private readonly PackageVersion? _current;

	private readonly Func<string?> _installedVersion;

	private readonly string _stateFile;

	private readonly TimeProvider _time;

	private readonly HttpClient _http;

	private readonly ILogger _logger;

	private DateTimeOffset _nextLook;

	/// <summary>
	/// 	Makes the check.
	/// </summary>
	/// <param name="currentVersion">
	/// 	The version of this server, or null to do nothing.
	/// </param>
	/// <param name="installedVersion">
	/// 	Reads the version that the clients start next. It is newer than this server after an update while the client runs.
	/// </param>
	/// <param name="stateFile">
	/// 	The file with the last answer and the last message.
	/// </param>
	/// <param name="time">
	/// 	The clock.
	/// </param>
	/// <param name="handler">
	/// 	Sends the request.
	/// </param>
	/// <param name="logger">
	/// 	The log.
	/// </param>
	internal UpdateCheck(string? currentVersion, Func<string?> installedVersion, string stateFile, TimeProvider time, HttpMessageHandler handler, ILogger logger)
	{
		_current = PackageVersion.Parse(currentVersion);
		_installedVersion = installedVersion;
		_stateFile = stateFile;
		_time = time;
		_logger = logger;
		_http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 8 * 1024 * 1024 };
	}

	/// <summary>
	/// 	The last check, for a test. It never fails.
	/// </summary>
	internal Task LastCheck { get; private set; } = Task.CompletedTask;

	/// <summary>
	/// 	Makes the check of this server.
	/// </summary>
	/// <remarks>
	/// 	Only the copy that <c>install</c> made looks for updates.
	/// 	The command of the message does not update a development build, an MSI or a package that a client starts itself.
	/// </remarks>
	/// <param name="settings">
	/// 	The settings, which can turn it off.
	/// </param>
	/// <param name="session">
	/// 	The client. A run with no person gets no message.
	/// </param>
	/// <param name="time">
	/// 	The clock.
	/// </param>
	/// <param name="logger">
	/// 	The log.
	/// </param>
	/// <returns>
	/// 	The check.
	/// </returns>
	public static UpdateCheck Create(SafetySettings settings, ClientSession session, TimeProvider time, ILogger<UpdateCheck> logger)
	{
		InstallLocations locations = InstallLocations.OfUser();
		bool active = settings.CheckForUpdates && session.IsPrintMode is false && locations.IsInstalledCopy(locations.PackageFolder);

		return new UpdateCheck(
			active ? ServerTelemetry.Version : null,
			locations.InstalledVersion,
			Path.Combine(DataFolder.FullPath, "UpdateCheck.json"),
			time,
			new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = false },
			logger);
	}

	/// <summary>
	/// 	Gives the newer version when it is time to tell the user, and starts a check in the background when one is due.
	/// </summary>
	/// <returns>
	/// 	The message, or null.
	/// 	The next call gives null, because the user must hear it one time.
	/// </returns>
	public UpdateNotice? TakeNotice()
	{
		if (_current is null)
			return null;

		lock (_lock)
		{
			DateTimeOffset now = _time.GetUtcNow();

			if (now < _nextLook)
				return null;

			_nextLook = now + LookInterval;

			UpdateNotice? notice = null;
			bool startsCheck = false;

			bool written = ChangeState(state =>
			{
				if (IsDue(state.CheckedAt, CheckInterval, now))
				{
					if (LastCheck.IsCompleted is false)
						return null;

					startsCheck = true;

					// Written before the request, so a second server, and a PC with no internet, wait until the next day.
					// The old answer goes away, because its version can be unlisted now, also when the check fails.
					return state with { CheckedAt = now, LatestStable = null, Latest = null };
				}

				if (NewerVersion(state) is not { } newer)
					return null;

				string available = newer.ToString();

				if (string.Equals(state.NotifiedVersion, available, StringComparison.OrdinalIgnoreCase) && IsDue(state.NotifiedAt, RepeatInterval, now) is false)
					return null;

				notice = new UpdateNotice(
					_current.ToString(),
					available,
					$"dotnet tool exec {PackageId}@{available} install",
					$"{ServerIdentity.WebsiteUrl}/releases/tag/v{available}");

				return state with { NotifiedVersion = available, NotifiedAt = now };
			});

			// With no saved state, each call would ask again or give the message again.
			if (written is false)
				return null;

			if (startsCheck)
				LastCheck = Task.Run(CheckAsync);

			return notice;
		}
	}

	/// <inheritdoc/>
	public void Dispose() => _http.Dispose();

	/// <summary>
	/// 	Reads the newest listed versions from the answer of nuget.org.
	/// </summary>
	/// <param name="page">
	/// 	One page of the registration.
	/// </param>
	/// <param name="stable">
	/// 	The newest version with no label so far. It changes when the page has a newer one.
	/// </param>
	/// <param name="any">
	/// 	The newest version so far, with the previews.
	/// </param>
	internal static void ReadPage(JsonElement page, ref PackageVersion? stable, ref PackageVersion? any)
	{
		foreach (JsonElement entry in page.GetProperty("items").EnumerateArray().Select(static item => item.GetProperty("catalogEntry")))
		{
			if (entry.TryGetProperty("listed", out JsonElement listed) && listed.ValueKind is JsonValueKind.False)
				continue;

			if (PackageVersion.Parse(entry.GetProperty("version").GetString()) is not { } version)
				continue;

			if (version.IsNewerThan(any))
				any = version;

			if (version.IsPrerelease is false && version.IsNewerThan(stable))
				stable = version;
		}
	}

	private async Task CheckAsync()
	{
		try
		{
			PackageVersion? stable = null;
			PackageVersion? any = null;

			using JsonDocument index = JsonDocument.Parse(await _http.GetStringAsync(new Uri(RegistrationUrl)).ConfigureAwait(false));

			foreach (JsonElement page in index.RootElement.GetProperty("items").EnumerateArray())
			{
				if (page.TryGetProperty("items", out _))
				{
					ReadPage(page, ref stable, ref any);
					continue;
				}

				// A package with many versions has only the address of each page here.
				string address = page.GetProperty("@id").GetString() ?? string.Empty;

				if (address.StartsWith(Host, StringComparison.Ordinal) is false)
					continue;

				using JsonDocument document = JsonDocument.Parse(await _http.GetStringAsync(new Uri(address)).ConfigureAwait(false));
				ReadPage(document.RootElement, ref stable, ref any);
			}

			lock (_lock)
			{
				_ = ChangeState(state => state with { LatestStable = stable?.ToString(), Latest = any?.ToString() });

				// The next tool call can give the message.
				_nextLook = DateTimeOffset.MinValue;
			}

			LogChecked(any, stable);
		}
		catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
		{
			LogFailed(exception);
		}
	}

	/// <summary>
	/// 	The version to offer: a preview only to a user of a preview.
	/// </summary>
	private PackageVersion? NewerVersion(UpdateState state) =>
		PackageVersion.Parse(_current!.IsPrerelease ? state.Latest : state.LatestStable) is { } latest
		&& latest.IsNewerThan(_current)
		&& latest.IsNewerThan(PackageVersion.Parse(_installedVersion()))
			? latest
			: null;

	/// <remarks>
	/// 	A time in the future comes from a clock that was wrong, and must not stop the check.
	/// </remarks>
	private static bool IsDue(DateTimeOffset? last, TimeSpan interval, DateTimeOffset now) =>
		(now - last) is not { } age || age < TimeSpan.Zero || age >= interval;

	/// <summary>
	/// 	Reads the state, changes it and writes it, with no other server between these steps.
	/// </summary>
	/// <param name="change">
	/// 	Gives the new state, or null to write nothing.
	/// </param>
	/// <returns>
	/// 	True when the new state is in the file.
	/// </returns>
	private bool ChangeState(Func<UpdateState, UpdateState?> change)
	{
		try
		{
			using Mutex stateLock = new(initiallyOwned: false, StateLockName);

			try
			{
				if (stateLock.WaitOne(_stateLockLimit) is false)
					return false;
			}
			catch (AbandonedMutexException)
			{
				// A process stopped while it held the lock. This process holds it now.
			}

			try
			{
				if (change(ReadState()) is not { } changed)
					return false;

				WriteState(changed);

				return true;
			}
			finally
			{
				stateLock.ReleaseMutex();
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
		{
			LogStateFailed(exception);

			return false;
		}
	}

	/// <remarks>
	/// 	A file that cannot be read throws.
	/// 	As an empty state, it would replace the record of the last check and of the last message.
	/// </remarks>
	private UpdateState ReadState()
	{
		if (File.Exists(_stateFile) is false)
			return new UpdateState();

		string text = File.ReadAllText(_stateFile);

		try
		{
			return JsonSerializer.Deserialize<UpdateState>(text, JsonSerializerOptions.Web) ?? new UpdateState();
		}
		catch (JsonException)
		{
			// Each write replaces the whole file, so this text is not from a write that is not complete.
			return new UpdateState();
		}
	}

	private void WriteState(UpdateState state)
	{
		string temporary = $"{_stateFile}.{Guid.NewGuid():N}.tmp";

		try
		{
			File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonSerializerOptions.Web));
			File.Move(temporary, _stateFile, overwrite: true);
		}
		finally
		{
			File.Delete(temporary);
		}
	}

	/// <summary>
	/// 	The content of the state file.
	/// </summary>
	private sealed record UpdateState(
		DateTimeOffset? CheckedAt = null,
		string? LatestStable = null,
		string? Latest = null,
		string? NotifiedVersion = null,
		DateTimeOffset? NotifiedAt = null);
}

/// <summary>
/// 	What the user must know about a newer version.
/// </summary>
/// <param name="Running">
/// 	The version of this server.
/// </param>
/// <param name="Available">
/// 	The newer version.
/// </param>
/// <param name="Command">
/// 	The command that installs it.
/// </param>
/// <param name="ReleaseNotes">
/// 	The page that says what changed.
/// </param>
internal sealed record UpdateNotice(string Running, string Available, string Command, string ReleaseNotes);
