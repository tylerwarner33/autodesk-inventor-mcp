using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	What a registration did to a client configuration.
/// </summary>
internal enum RegistrationOutcome
{
	/// <summary>
	/// 	The entry is new.
	/// </summary>
	Added,

	/// <summary>
	/// 	The entry already started this server. Nothing changed.
	/// </summary>
	AlreadyRegistered,

	/// <summary>
	/// 	An entry with the name started another command, and <c>--force</c> replaced it.
	/// </summary>
	Replaced,

	/// <summary>
	/// 	An entry with the name starts another command. It stays, because <c>--force</c> was not given.
	/// </summary>
	KeptOther,

	/// <summary>
	/// 	The entry is removed.
	/// </summary>
	Removed,

	/// <summary>
	/// 	The configuration has no entry with the name. Nothing changed.
	/// </summary>
	NotRegistered
}

/// <summary>
/// 	Adds and removes the server entry in the text of <c>claude_desktop_config.json</c>.
/// </summary>
/// <remarks>
/// 	Only text in and text out, so a test needs no file and no Claude Desktop.
/// 	<see cref="SetupCommand"/> reads and writes the file.
/// </remarks>
internal static class ClaudeDesktopConfig
{
	private const string ServersKey = "mcpServers";
	private const string CommandKey = "command";
	private const string ArgumentsKey = "args";

	private static readonly JsonDocumentOptions _readOptions = new() { AllowDuplicateProperties = false };

	// Keeps the characters of the other entries (ex. an apostrophe in a path) as they were.
	private static readonly JsonSerializerOptions _writeOptions = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	/// <summary>
	/// 	Adds an entry that starts the server.
	/// </summary>
	/// <param name="json">
	/// 	The text of the file, or null when the file does not exist.
	/// </param>
	/// <param name="server">
	/// 	The command that starts the installed server.
	/// </param>
	/// <param name="force">
	/// 	True to replace an entry with the same name that starts another command.
	/// </param>
	/// <returns>
	/// 	The new text, or null when nothing changed, and what the registration did.
	/// </returns>
	/// <exception cref="JsonException">
	/// 	The text is not a JSON object, or its <c>mcpServers</c> is not an object.
	/// </exception>
	public static (string? Json, RegistrationOutcome Outcome) Register(string? json, ServerCommand server, bool force)
	{
		JsonObject root = Parse(json);
		JsonObject servers = Servers(root, create: true)!;

		RegistrationOutcome outcome = RegistrationOutcome.Added;
		JsonObject entry = Entry(server);

		if (servers[ServerIdentity.Name] is JsonObject existing)
		{
			if (JsonNode.DeepEquals(existing[CommandKey], entry[CommandKey]) && JsonNode.DeepEquals(existing[ArgumentsKey], entry[ArgumentsKey]))
				return (null, RegistrationOutcome.AlreadyRegistered);

			// An entry with the server file and another program is an old one of this setup (ex. .NET moved).
			// The rest of it is the user's (ex. the variables in "env").
			if (StartsThisServer(existing, server))
			{
				foreach ((string key, JsonNode? value) in existing)
					_ = entry.TryAdd(key, value?.DeepClone());
			}
			else if (force is false)
			{
				return (null, RegistrationOutcome.KeptOther);
			}

			outcome = RegistrationOutcome.Replaced;
		}

		servers[ServerIdentity.Name] = entry;

		return (root.ToJsonString(_writeOptions), outcome);
	}

	/// <summary>
	/// 	Removes the entry that starts the server.
	/// </summary>
	/// <param name="json">
	/// 	The text of the file, or null when the file does not exist.
	/// </param>
	/// <param name="server">
	/// 	The command that starts the installed server.
	/// </param>
	/// <param name="force">
	/// 	True to remove an entry with the same name that starts another command.
	/// </param>
	/// <returns>
	/// 	The new text, or null when nothing changed, and what the removal did.
	/// </returns>
	/// <exception cref="JsonException">
	/// 	The text is not a JSON object, or its <c>mcpServers</c> is not an object.
	/// </exception>
	public static (string? Json, RegistrationOutcome Outcome) Unregister(string? json, ServerCommand server, bool force)
	{
		if (json is null)
			return (null, RegistrationOutcome.NotRegistered);

		JsonObject root = Parse(json);

		if (Servers(root, create: false) is not JsonObject servers || servers[ServerIdentity.Name] is not JsonNode existing)
			return (null, RegistrationOutcome.NotRegistered);

		if (StartsThisServer(existing, server) is false && force is false)
			return (null, RegistrationOutcome.KeptOther);

		_ = servers.Remove(ServerIdentity.Name);

		return (root.ToJsonString(_writeOptions), RegistrationOutcome.Removed);
	}

	private static JsonObject Parse(string? json)
	{
		if (string.IsNullOrWhiteSpace(json))
			return [];

		// Strict: a comment, a trailing comma or a second property with the same name throws, because the new text would lose it.
		return JsonNode.Parse(json, documentOptions: _readOptions) as JsonObject ?? throw new JsonException("The file is not a JSON object.");
	}

	private static JsonObject? Servers(JsonObject root, bool create)
	{
		switch (root[ServersKey])
		{
			case JsonObject servers:
				return servers;
			case null when create:
				JsonObject created = [];
				root[ServersKey] = created;
				return created;
			case null:
				return null;
			default:
				throw new JsonException($"'{ServersKey}' is not a JSON object.");
		}
	}

	private static JsonObject Entry(ServerCommand server)
	{
		JsonObject entry = new() { [CommandKey] = server.Command };

		if (server.Arguments.Count > 0)
			entry[ArgumentsKey] = new JsonArray([.. server.Arguments.Select(static argument => JsonValue.Create(argument))]);

		return entry;
	}

	private static bool StartsThisServer(JsonNode entry, ServerCommand server)
	{
		if (entry is not JsonObject entryObject)
			return false;

		IEnumerable<JsonNode?> texts = entryObject[ArgumentsKey] is JsonArray arguments ? arguments.Prepend(entryObject[CommandKey]) : [entryObject[CommandKey]];

		return texts.Any(text => text is JsonValue value
			&& value.TryGetValue(out string? path)
			&& string.Equals(path, server.ServerFile, StringComparison.OrdinalIgnoreCase));
	}
}
