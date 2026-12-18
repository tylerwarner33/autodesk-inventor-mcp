using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace InventorMcp.Server.Services;

/// <summary>
/// 	The write calls that wait for the user's answer in a confirmation panel.
/// </summary>
/// <remarks>
/// 	Claude Desktop starts the server two times: one process gets the model's calls and the other gets the panel's
/// 	calls. So a pending call is a file that both processes see, not an entry in memory.
/// 	The token is a GUID that only the panel gets. A token works one time only: the first process that moves the file
/// 	away owns it. A token expires after <see cref="Lifetime"/>.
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

	private const string Extension = ".json";

	/// <summary>
	/// 	The default folder, below the folder of the server log.
	/// </summary>
	public static string DefaultFolder => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"InventorMcp",
		"Confirmations");

	/// <summary>
	/// 	Stores a call and gives its token.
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
	/// 	<see cref="WriteKind"/> or <see cref="UnsavedChangesKind"/>.
	/// </param>
	/// <returns>
	/// 	The token.
	/// </returns>
	public string Add(string tool, IDictionary<string, JsonElement>? arguments, int? releaseYear, int? processId, string kind = WriteKind)
	{
		_ = Directory.CreateDirectory(folder);
		RemoveExpired();

		string token = Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture);

		JsonObject call = new()
		{
			["tool"] = tool,
			["arguments"] = arguments is null ? new JsonObject() : JsonSerializer.SerializeToNode(arguments),
			["releaseYear"] = releaseYear,
			["processId"] = processId,
			["kind"] = kind,
			["created"] = time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture)
		};

		File.WriteAllText(Path.Combine(folder, token + Extension), call.ToJsonString());

		return token;
	}

	/// <summary>
	/// 	Takes the call of a token, so the token cannot be used again.
	/// </summary>
	/// <param name="token">
	/// 	The token from the panel.
	/// </param>
	/// <returns>
	/// 	The call, or null when the token is not valid, was used, or expired.
	/// </returns>
	public PendingCall? Take(string? token)
	{
		// Only a GUID, so a token cannot name another file.
		if (Guid.TryParseExact(token, "D", out Guid parsed) is false)
			return null;

		string path = Path.Combine(folder, parsed.ToString("D", CultureInfo.InvariantCulture) + Extension);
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

			if (call?["tool"]?.GetValue<string>() is not { } tool
				|| DateTimeOffset.TryParse(call["created"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset created) is false
				|| time.GetUtcNow() - created > Lifetime)
			{
				return null;
			}

			Dictionary<string, JsonElement> arguments = call["arguments"] is JsonObject values
				? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(values.ToJsonString()) ?? []
				: [];

			return new PendingCall(tool, arguments, call["releaseYear"]?.GetValue<int?>(), call["processId"]?.GetValue<int?>(), call["kind"]?.GetValue<string>() ?? WriteKind);
		}
		catch (JsonException)
		{
			return null;
		}
		finally
		{
			File.Delete(taken);
		}
	}

	private void RemoveExpired()
	{
		DateTime limit = time.GetUtcNow().UtcDateTime - Lifetime - Lifetime;

		foreach (string file in Directory.EnumerateFiles(folder))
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
}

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
