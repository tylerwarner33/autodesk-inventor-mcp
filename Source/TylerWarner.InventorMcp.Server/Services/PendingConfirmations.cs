using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using TylerWarner.InventorMcp.Contracts;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	The write calls that wait for the user's answer in a confirmation panel, and the "Always allow" answers that the
/// 	user gave in a panel.
/// </summary>
/// <remarks>
/// 	Claude Desktop starts the server two times: one process gets the model's calls and the other gets the panel's
/// 	calls. So a pending call is a file that both processes see, not an entry in memory.
/// 	The token is a GUID that only this process and the panel know. The file name is a hash of the token, so a program
/// 	that lists the folder cannot learn a token. A token works one time only: the first process that moves the file away
/// 	owns it. A token expires after <see cref="Lifetime"/>.
/// 	The digest binds the answer to the call that the panel showed: a call that changed on disk does not run.
/// 	A grant records an "Always allow" answer, with its token, so the process of the model trusts the new entry in the
/// 	settings file (see <see cref="AlwaysAllowList"/>). Only the token holder can write a grant that this process accepts.
/// 	See <c>Docs/Tools.md</c>, "Limit what a model can do".
/// </remarks>
/// <param name="folder">
/// 	The folder of the pending calls.
/// </param>
/// <param name="time">
/// 	The clock, for the expiry.
/// </param>
internal sealed class PendingConfirmations(string folder, TimeProvider time)
{
	/// <summary>
	/// 	How long the user has to answer.
	/// </summary>
	public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

	/// <summary>
	/// 	The kind of a call that waits for the user to allow a write tool.
	/// </summary>
	public const string WriteKind = "write";

	/// <summary>
	/// 	The kind of a call that waits for the user to allow a change of a document with unsaved changes of the user.
	/// 	Its arguments already have <c>allowUnsavedChanges</c>.
	/// </summary>
	public const string UnsavedChangesKind = "unsaved-changes";

	/// <summary>
	/// 	The kind of a question about how <c>inventor_start</c> starts Inventor. It runs no call: <c>inventor_confirm</c>
	/// 	refuses it, and only <c>inventor_choose_start</c> takes it.
	/// </summary>
	public const string StartModeKind = "start-mode";

	private const string Extension = ".json";

	private const string GrantExtension = ".grant";

	/// <summary>
	/// 	The tokens that this process gave, by the hash of the token, for the grants.
	/// </summary>
	private readonly ConcurrentDictionary<string, IssuedToken> _issued = new(StringComparer.Ordinal);

	/// <summary>
	/// 	The folder of the pending calls.
	/// </summary>
	public string Folder { get; } = folder;

	/// <summary>
	/// 	The default folder, below the folder of the server log.
	/// </summary>
	public static string DefaultFolder => Path.Combine(DataFolder.FullPath, "Confirmations");

	/// <summary>
	/// 	Stores a call and gives its token and its digest.
	/// </summary>
	/// <param name="tool">
	/// 	The tool name.
	/// </param>
	/// <param name="arguments">
	/// 	The arguments of the call.
	/// </param>
	/// <param name="releaseYear">
	/// 	The release that the session of the model uses, or null.
	/// </param>
	/// <param name="processId">
	/// 	The Inventor process that the session of the model chose, or null.
	/// </param>
	/// <param name="kind">
	/// 	<see cref="WriteKind"/>, <see cref="UnsavedChangesKind"/> or <see cref="StartModeKind"/>.
	/// </param>
	/// <returns>
	/// 	The token, which goes only to the panel, and the digest of the call, which the panel sends back.
	/// </returns>
	public PendingToken Add(string tool, IDictionary<string, JsonElement>? arguments, int? releaseYear, int? processId, string kind = WriteKind)
	{
		_ = Directory.CreateDirectory(Folder);
		RemoveExpired();

		string token = Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture);
		string argumentsJson = JsonSerializer.Serialize(arguments ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal));
		string digest = DigestOf(tool, argumentsJson);

		JsonObject call = new()
		{
			["tool"] = tool,
			["arguments"] = argumentsJson,
			["releaseYear"] = releaseYear,
			["processId"] = processId,
			["kind"] = kind,
			["created"] = time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture)
		};

		string hash = HashOf(token);
		File.WriteAllText(Path.Combine(Folder, hash + Extension), call.ToJsonString());
		_issued[hash] = new IssuedToken(token, tool, kind, time.GetUtcNow());

		return new PendingToken(token, digest);
	}

	/// <summary>
	/// 	Takes the call of a token, so the token cannot be used again.
	/// </summary>
	/// <param name="token">
	/// 	The token from the panel.
	/// </param>
	/// <param name="digest">
	/// 	The digest from the panel, of the call that the panel showed.
	/// </param>
	/// <returns>
	/// 	The call, or null when the token is not valid, was used, or expired, or when the call is not the one that the
	/// 	panel showed.
	/// </returns>
	public PendingCall? Take(string? token, string? digest)
	{
		// Only a GUID, so a token cannot name another file.
		if (Guid.TryParseExact(token, "D", out Guid parsed) is false)
			return null;

		string path = Path.Combine(Folder, HashOf(parsed.ToString("D", CultureInfo.InvariantCulture)) + Extension);
		string taken = $"{path}.{Environment.ProcessId}.taken";

		try
		{
			// A move is atomic on one volume, so only one process gets the file.
			File.Move(path, taken);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}

		try
		{
			JsonNode? call = JsonNode.Parse(File.ReadAllText(taken));

			if (call?["tool"] is not JsonValue toolValue || toolValue.TryGetValue(out string? tool) is false
				|| call["arguments"] is not JsonValue argumentsValue || argumentsValue.TryGetValue(out string? argumentsJson) is false
				|| call["created"] is not JsonValue createdValue || createdValue.TryGetValue(out string? createdText) is false
				|| DateTimeOffset.TryParse(createdText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset created) is false
				|| time.GetUtcNow() - created > Lifetime)
			{
				return null;
			}

			// The digest is of the text that the server stored. A call that changed on disk after the panel showed it
			// gives another digest.
			if (digest is null || CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(DigestOf(tool, argumentsJson)), Encoding.ASCII.GetBytes(digest)) is false)
				return null;

			Dictionary<string, JsonElement> arguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argumentsJson) ?? [];

			return new PendingCall(
				tool,
				arguments,
				IntegerOf(call["releaseYear"]),
				IntegerOf(call["processId"]),
				call["kind"] is JsonValue kindValue && kindValue.TryGetValue(out string? kind) ? kind : WriteKind);
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
		{
			// A file that another program changed is not a call. Nothing runs.
			return null;
		}
		finally
		{
			File.Delete(taken);
		}
	}

	/// <summary>
	/// 	Records that the user answered "Always allow" for the call of a token, so the process that gave the token trusts
	/// 	the new entry in the settings file.
	/// </summary>
	/// <param name="token">
	/// 	The token that the panel sent.
	/// </param>
	public void Grant(string token)
	{
		try
		{
			_ = Directory.CreateDirectory(Folder);
			File.WriteAllText(Path.Combine(Folder, HashOf(token) + GrantExtension), token);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// The process of the model then asks again, which is safe. The answer of the user still applies here.
		}
	}

	/// <summary>
	/// 	Says if the user answered "Always allow" in a panel for a call that this process stored.
	/// </summary>
	/// <remarks>
	/// 	A grant counts only when it holds the token that this process gave for the same tool and kind. A program that
	/// 	writes files as the user does not know the token, so it cannot make a grant.
	/// </remarks>
	/// <param name="tool">
	/// 	The tool, or null for any tool.
	/// </param>
	/// <param name="kind">
	/// 	<see cref="WriteKind"/> or <see cref="UnsavedChangesKind"/>.
	/// </param>
	/// <returns>
	/// 	True when a valid grant exists. The grant is used up.
	/// </returns>
	public bool HasGrant(string? tool, string kind)
	{
		foreach ((string hash, IssuedToken issued) in _issued)
		{
			if (string.Equals(issued.Kind, kind, StringComparison.Ordinal) is false
				|| (tool is not null && string.Equals(issued.Tool, tool, StringComparison.Ordinal) is false))
			{
				continue;
			}

			string path = Path.Combine(Folder, hash + GrantExtension);

			try
			{
				if (File.Exists(path) is false
					|| CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(File.ReadAllText(path).Trim()), Encoding.ASCII.GetBytes(issued.Token)) is false)
				{
					continue;
				}

				File.Delete(path);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				continue;
			}

			_ = _issued.TryRemove(hash, out _);

			return true;
		}

		return false;
	}

	/// <summary>
	/// 	Removes the files of calls that nobody answered, and the grants that nobody used.
	/// </summary>
	public void RemoveExpired()
	{
		DateTimeOffset now = time.GetUtcNow();
		DateTime limit = now.UtcDateTime - Lifetime - Lifetime;

		foreach ((string hash, IssuedToken issued) in _issued)
		{
			if (now - issued.Created > Lifetime + Lifetime)
				_ = _issued.TryRemove(hash, out _);
		}

		if (Directory.Exists(Folder) is false)
			return;

		foreach (string file in Directory.EnumerateFiles(Folder))
		{
			try
			{
				if (File.GetLastWriteTimeUtc(file) < limit)
					File.Delete(file);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				// Another process removes it, or holds it for a moment. The next call tries again.
			}
		}
	}

	/// <summary>
	/// 	The digest of a call, which binds the answer of the user to the tool and the arguments that the panel showed.
	/// </summary>
	/// <param name="tool">
	/// 	The tool name.
	/// </param>
	/// <param name="argumentsJson">
	/// 	The arguments as the server stored them.
	/// </param>
	/// <returns>
	/// 	The SHA-256 of the tool and the arguments, as lowercase hexadecimal.
	/// </returns>
	internal static string DigestOf(string tool, string argumentsJson) =>
		Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{tool}\n{argumentsJson}")));

	private static string HashOf(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

	private static int? IntegerOf(JsonNode? node) =>
		node is JsonValue value && value.TryGetValue(out int number) ? number : null;

	private sealed record IssuedToken(string Token, string Tool, string Kind, DateTimeOffset Created);
}

/// <summary>
/// 	The token and the digest of a pending call.
/// </summary>
/// <param name="Token">
/// 	The token, which goes only to the panel.
/// </param>
/// <param name="Digest">
/// 	The digest of the call, which the panel sends back with the answer.
/// </param>
internal sealed record PendingToken(string Token, string Digest);

/// <summary>
/// 	A write call that the user confirmed in a panel.
/// </summary>
/// <param name="Tool">
/// 	The tool name.
/// </param>
/// <param name="Arguments">
/// 	The arguments of the call.
/// </param>
/// <param name="ReleaseYear">
/// 	The release that the session of the model used, or null.
/// </param>
/// <param name="ProcessId">
/// 	The Inventor process that the session of the model chose, or null.
/// </param>
/// <param name="Kind">
/// 	<see cref="PendingConfirmations.WriteKind"/> or <see cref="PendingConfirmations.UnsavedChangesKind"/>.
/// </param>
internal sealed record PendingCall(string Tool, Dictionary<string, JsonElement> Arguments, int? ReleaseYear, int? ProcessId, string Kind = PendingConfirmations.WriteKind);
