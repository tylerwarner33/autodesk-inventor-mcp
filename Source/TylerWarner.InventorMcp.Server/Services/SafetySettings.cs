using System.Text.Json;
using System.Text.RegularExpressions;

using TylerWarner.InventorMcp.Contracts;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	The limits that a user or an IT department puts on what a model can do.
/// </summary>
/// <remarks>
/// 	Four layers, read one time at start: the embedded <c>ToolSettings.json</c>, the user's own file of the same name in
/// 	<c>%LOCALAPPDATA%\TylerWarner\InventorMcp\</c>, the variables, and the policy registry key. The first three replace each other
/// 	key by key. The policy is a lock: the stricter value wins.
/// 	The server reads them at start. Only <c>alwaysAllowTools</c> is read again before each write call, because the
/// 	"Always allow" answer of the user writes it (see <see cref="AlwaysAllowList"/>). No tool that the model can call
/// 	writes the file. <c>startMode</c> is also read again before each start, because "Remember my choice" writes it (see
/// 	<see cref="Services.StartMode"/>).
/// 	See <c>Docs/Tool-Settings.md</c>.
/// </remarks>
/// <param name="ReadOnlyTools">
/// 	True to offer only the tools that change no document.
/// </param>
/// <param name="ConfirmWriteTools">
/// 	True to ask the user before each tool that writes, and before each call that removes the guard for unsaved changes.
/// </param>
internal sealed partial record SafetySettings(bool ReadOnlyTools, bool ConfirmWriteTools)
{
	/// <summary>
	/// 	The name of the settings file, the same for the shared default and for the user's own file.
	/// </summary>
	public const string FileName = "ToolSettings.json";

	/// <summary>
	/// 	The variable that selects the tools: <c>all</c> or <c>read-only</c>.
	/// </summary>
	public const string ToolsVariable = "INVENTORMCP_TOOLS";

	/// <summary>
	/// 	The variable that turns the confirmation of write tools on or off.
	/// </summary>
	public const string ConfirmVariable = "INVENTORMCP_CONFIRM_WRITE_TOOLS";

	/// <summary>
	/// 	The value of <c>tools</c> that offers every tool.
	/// </summary>
	public const string AllTools = "all";

	/// <summary>
	/// 	The value of <c>tools</c> that offers only the tools that change no document.
	/// </summary>
	public const string ReadOnly = "read-only";

	private const string ToolsKey = "tools";

	private const string ConfirmKey = "confirmWriteTools";

	/// <summary>
	/// 	The key that lists the write tools that run with no question.
	/// </summary>
	public const string AlwaysAllowKey = "alwaysAllowTools";

	/// <summary>
	/// 	The key that lets a call change a document with unsaved changes that the user made, with no question, for each
	/// 	tool.
	/// </summary>
	public const string AlwaysAllowUnsavedChangesKey = "alwaysAllowUnsavedChanges";

	/// <summary>
	/// 	The key that tells <c>inventor_start</c> how to start Inventor when the call does not say (see <see cref="StartMode"/>).
	/// </summary>
	public const string StartModeKey = "startMode";

	/// <summary>
	/// 	The variable that replaces <see cref="StartModeKey"/> for one client entry (ex. a project).
	/// </summary>
	public const string StartModeVariable = "INVENTORMCP_START_MODE";

	/// <summary>
	/// 	The key that lets the server ask nuget.org for a newer version (see <see cref="UpdateCheck"/>).
	/// </summary>
	public const string CheckForUpdatesKey = "checkForUpdates";

	/// <summary>
	/// 	The variable that replaces <see cref="CheckForUpdatesKey"/> for one client entry.
	/// </summary>
	public const string CheckForUpdatesVariable = "INVENTORMCP_CHECK_FOR_UPDATES";

	private const string ResourceName = "TylerWarner.InventorMcp.Server.ToolSettings.json";

	private static readonly JsonDocumentOptions _jsonOptions = new()
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true
	};

	/// <summary>
	/// 	The path of the user's own settings file, which need not exist.
	/// </summary>
	public static string LocalFilePath => Path.Combine(DataFolder.FullPath, FileName);

	/// <summary>
	/// 	The path of the user's own settings file with a variable for the user's folder, for a text that the model or a log
	/// 	can see. The full path holds the user name.
	/// </summary>
	public static string LocalFileDisplayPath => Path.Combine(DataFolder.DisplayPath, FileName);

	/// <summary>
	/// 	The variables that version 3.0.0 removed, and what replaces each one.
	/// </summary>
	private static readonly (string Name, string Replacement)[] _removedVariables =
	[
		("INVENTORMCP_CONFIRM_RISKY_CALLS", $"{ConfirmVariable} or \"confirmWriteTools\" in {FileName}"),
		("INVENTORMCP_AUTOCLOSE_DIALOGS", "the dialog rules in DialogSettings.json (see Docs/Dialog-Settings.md)"),
		("INVENTORMCP_ACCEPT_MIGRATION_DIALOG", "the dialog rules in DialogSettings.json (see Docs/Dialog-Settings.md)"),
		("INVENTOR_MCP_RELEASES", "INVENTORMCP_RELEASE")
	];

	/// <summary>
	/// 	Puts variables in place of the user's folders in a text, so the text holds no user name.
	/// </summary>
	/// <param name="text">
	/// 	The text, ex. the message of an exception.
	/// </param>
	/// <returns>
	/// 	The text with <c>%LOCALAPPDATA%</c> and <c>%USERPROFILE%</c>.
	/// </returns>
	public static string WithoutUserPath(string text)
	{
		foreach ((Environment.SpecialFolder folder, string variable) in new[]
		{
			(Environment.SpecialFolder.LocalApplicationData, "%LOCALAPPDATA%"),
			(Environment.SpecialFolder.UserProfile, "%USERPROFILE%")
		})
		{
			string path = Environment.GetFolderPath(folder);

			if (path.Length > 0)
				text = text.Replace(path, variable, StringComparison.OrdinalIgnoreCase);
		}

		return text;
	}

	/// <summary>
	/// 	The settings problems that the user must fix, one sentence each. Empty when all is correct.
	/// </summary>
	/// <remarks>
	/// 	A problem in the user's file or in a variable keeps the tools of the layer below and turns the confirmation on.
	/// 	A problem in the policy selects the strictest settings.
	/// </remarks>
	public IReadOnlyList<string> Problems { get; init; } = [];

	/// <summary>
	/// 	The write tools that run with no question, from <see cref="AlwaysAllowKey"/>, as the server read them at start.
	/// </summary>
	public IReadOnlyList<string> AlwaysAllowTools { get; init; } = [];

	/// <summary>
	/// 	The list of <see cref="AlwaysAllowKey"/> in the embedded file, which applies when the user's file has no such key.
	/// </summary>
	public IReadOnlyList<string> DefaultAlwaysAllowTools { get; init; } = [];

	/// <summary>
	/// 	The value of <see cref="AlwaysAllowUnsavedChangesKey"/>, as the server read it at start.
	/// </summary>
	public bool AlwaysAllowUnsavedChanges { get; init; }

	/// <summary>
	/// 	The value of <see cref="AlwaysAllowUnsavedChangesKey"/> in the embedded file, which applies when the user's file
	/// 	has no such key.
	/// </summary>
	public bool DefaultAlwaysAllowUnsavedChanges { get; init; }

	/// <summary>
	/// 	The value of <see cref="StartModeKey"/> from the files and the variable, as the server read it at start.
	/// </summary>
	public string StartMode { get; init; } = Services.StartMode.Ask;

	/// <summary>
	/// 	The value of <see cref="StartModeKey"/> in the embedded file, which applies when the user's file has no such key.
	/// </summary>
	public string DefaultStartMode { get; init; } = Services.StartMode.Ask;

	/// <summary>
	/// 	The value of <see cref="StartModeVariable"/>, or null when it is not set or not correct. It wins over the files.
	/// </summary>
	public string? VariableStartMode { get; init; }

	/// <summary>
	/// 	True when the server can ask nuget.org for a newer version.
	/// </summary>
	/// <remarks>
	/// 	False while a settings problem exists: the user can have tried to turn it off.
	/// </remarks>
	public bool CheckForUpdates { get; init; }

	/// <summary>
	/// 	True when <see cref="AlwaysAllowKey"/> applies, and the user can answer "Always allow".
	/// </summary>
	/// <remarks>
	/// 	False when the files ask nothing, when a settings problem exists, when <see cref="ConfirmVariable"/> is set, or
	/// 	when a policy locks the confirmation: then each write asks.
	/// </remarks>
	public bool CanAlwaysAllow { get; init; }

	/// <summary>
	/// 	True when a problem is in the user's own file, so the user can open it and fix it.
	/// </summary>
	public bool LocalFileProblem { get; init; }

	/// <summary>
	/// 	True when a problem is in the policy, which only the IT department can fix.
	/// </summary>
	public bool PolicyProblem { get; init; }

	/// <summary>
	/// 	Reads the four layers.
	/// </summary>
	/// <returns>
	/// 	The settings.
	/// </returns>
	public static SafetySettings Load()
	{
		string? localText = null;
		string? localReadError = null;

		try
		{
			if (File.Exists(LocalFilePath))
				localText = File.ReadAllText(LocalFilePath);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			localReadError = exception.Message;
		}

		return Create(ReadDefaultText(), localText, localReadError, Environment.GetEnvironmentVariable, SafetyPolicy.Read());
	}

	/// <summary>
	/// 	Builds the settings from each layer.
	/// </summary>
	/// <param name="defaultText">
	/// 	The embedded shared default.
	/// </param>
	/// <param name="localText">
	/// 	The user's own file, or null when there is none.
	/// </param>
	/// <param name="localReadError">
	/// 	Why the user's file could not be read, or null.
	/// </param>
	/// <param name="variable">
	/// 	Gives the value of an environment variable, or null.
	/// </param>
	/// <param name="policy">
	/// 	The policy lock.
	/// </param>
	/// <returns>
	/// 	The settings.
	/// </returns>
	internal static SafetySettings Create(string defaultText, string? localText, string? localReadError, Func<string, string?> variable, SafetyPolicy policy)
	{
		Layers values = new();
		List<string> problems = [];

		if (ApplyFile(defaultText, $"the embedded {FileName}", values, problems) is false || problems.Count > 0)
			throw new InvalidOperationException($"The embedded {FileName} is not correct: {string.Join(" ", problems)}");

		IReadOnlyList<string> defaultAlwaysAllow = values.AlwaysAllow;
		bool defaultAlwaysAllowUnsavedChanges = values.AlwaysAllowUnsavedChanges;
		string defaultStartMode = values.StartMode;

		if (localReadError is not null)
			problems.Add($"{LocalFileDisplayPath} could not be read: {WithoutUserPath(localReadError)}");
		else if (localText is not null)
			_ = ApplyFile(localText, LocalFileDisplayPath, values, problems);

		bool localFileProblem = problems.Count > 0;

		bool confirmVariableSet = ApplyVariables(variable, values, problems);

		// A settings problem keeps the tools of the layer below, and each write asks first until the user fixes it.
		if (problems.Count > 0)
			values.Asks = true;

		bool policyProblem = policy.Problem is not null;

		if (policyProblem)
			problems.Add($"{policy.Problem} The server offers only the read-only tools and asks before each write. Contact your IT department.");

		bool confirm = values.Asks || policy.LocksConfirm;

		return new SafetySettings(
			ReadOnlyTools: values.ToolsAreReadOnly || policy.LocksReadOnly,
			ConfirmWriteTools: confirm)
		{
			Problems = problems,
			AlwaysAllowTools = values.AlwaysAllow,
			DefaultAlwaysAllowTools = defaultAlwaysAllow,
			AlwaysAllowUnsavedChanges = values.AlwaysAllowUnsavedChanges,
			DefaultAlwaysAllowUnsavedChanges = defaultAlwaysAllowUnsavedChanges,
			StartMode = values.StartMode,
			DefaultStartMode = defaultStartMode,
			VariableStartMode = values.VariableStartMode,
			CheckForUpdates = values.CheckForUpdates && problems.Count == 0,
			CanAlwaysAllow = confirm && problems.Count == 0 && confirmVariableSet is false && policy.LocksConfirm is false,
			LocalFileProblem = localFileProblem,
			PolicyProblem = policyProblem
		};
	}

	/// <summary>
	/// 	Says if a value selects every tool.
	/// </summary>
	internal static bool IsAllTools(string? value) => string.Equals(value?.Trim(), AllTools, StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// 	Says if a value selects only the read-only tools.
	/// </summary>
	internal static bool IsReadOnly(string? value) => string.Equals(value?.Trim(), ReadOnly, StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// 	Reads the list of <see cref="AlwaysAllowKey"/> from the text of a settings file.
	/// </summary>
	/// <param name="text">
	/// 	The text of the file.
	/// </param>
	/// <param name="tools">
	/// 	The list, or null when the file has no such key.
	/// </param>
	/// <returns>
	/// 	False when the file or the list is not correct. The caller then asks before each write.
	/// </returns>
	internal static bool TryReadAlwaysAllow(string text, out IReadOnlyList<string>? tools)
	{
		tools = null;

		try
		{
			using JsonDocument document = JsonDocument.Parse(text, _jsonOptions);

			if (document.RootElement.ValueKind is not JsonValueKind.Object)
				return false;

			if (document.RootElement.TryGetProperty(AlwaysAllowKey, out JsonElement value) is false)
				return true;

			tools = ToolList(value, out string? problem);

			return problem is null;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>
	/// 	Reads the value of <see cref="AlwaysAllowUnsavedChangesKey"/> from the text of a settings file.
	/// </summary>
	/// <param name="text">
	/// 	The text of the file.
	/// </param>
	/// <param name="allow">
	/// 	The value, or null when the file has no such key.
	/// </param>
	/// <returns>
	/// 	False when the file or the value is not correct. The caller then asks.
	/// </returns>
	internal static bool TryReadAlwaysAllowUnsavedChanges(string text, out bool? allow)
	{
		allow = null;

		try
		{
			using JsonDocument document = JsonDocument.Parse(text, _jsonOptions);

			if (document.RootElement.ValueKind is not JsonValueKind.Object)
				return false;

			if (document.RootElement.TryGetProperty(AlwaysAllowUnsavedChangesKey, out JsonElement value) is false)
				return true;

			if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
				return false;

			allow = value.GetBoolean();

			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>
	/// 	Reads the value of <see cref="StartModeKey"/> from the text of a settings file.
	/// </summary>
	/// <param name="text">
	/// 	The text of the file.
	/// </param>
	/// <param name="mode">
	/// 	The value (see <see cref="StartMode"/>), or null when the file has no such key.
	/// </param>
	/// <returns>
	/// 	False when the file or the value is not correct.
	/// </returns>
	internal static bool TryReadStartMode(string text, out string? mode)
	{
		mode = null;

		try
		{
			using JsonDocument document = JsonDocument.Parse(text, _jsonOptions);

			if (document.RootElement.ValueKind is not JsonValueKind.Object)
				return false;

			if (document.RootElement.TryGetProperty(StartModeKey, out JsonElement value) is false)
				return true;

			mode = value.ValueKind is JsonValueKind.String ? Services.StartMode.Parse(value.GetString()) : null;

			return mode is not null;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>
	/// 	Reads a list of tool names, and finds what is wrong with it.
	/// </summary>
	private static List<string> ToolList(JsonElement value, out string? problem)
	{
		problem = null;

		if (value.ValueKind is not JsonValueKind.Array)
		{
			problem = $"{value.GetRawText()} is not a value of \"{AlwaysAllowKey}\". The value is a list of tool names, ex. [\"inventor_set_parameter\"].";
			return [];
		}

		List<string> tools = [];

		foreach (JsonElement item in value.EnumerateArray())
		{
			string? name = item.ValueKind is JsonValueKind.String ? item.GetString()?.Trim() : null;

			if (name is null || ToolNamePattern().IsMatch(name) is false)
			{
				problem = $"{item.GetRawText()} in \"{AlwaysAllowKey}\" is not a tool name, ex. \"inventor_set_parameter\".";
				return [];
			}

			if (tools.Contains(name, StringComparer.Ordinal) is false)
				tools.Add(name);
		}

		return tools;
	}

	/// <returns>
	/// 	True when <see cref="ConfirmVariable"/> is set, so the files do not decide the confirmation.
	/// </returns>
	private static bool ApplyVariables(Func<string, string?> variable, Layers values, List<string> problems)
	{
		string? tools = variable(ToolsVariable)?.Trim();

		if (string.IsNullOrEmpty(tools) is false)
		{
			if (IsAllTools(tools) || IsReadOnly(tools))
			{
				values.ToolsAreReadOnly = IsReadOnly(tools);
			}
			else
			{
				// The user meant to set the tools and the server cannot know which, so it offers the smaller set.
				values.ToolsAreReadOnly = true;
				problems.Add($"{ToolsVariable} is '{tools}'. The values are \"{AllTools}\" and \"{ReadOnly}\". The server offers only the read-only tools until you fix it.");
			}
		}

		// A removed variable that is still set did something before, and now does nothing. The user must know.
		foreach ((string name, string replacement) in _removedVariables)
		{
			if (string.IsNullOrWhiteSpace(variable(name)) is false)
				problems.Add($"{name} was removed in version 3.0.0 and has no effect now. Use {replacement}, and remove {name} from the client entry.");
		}

		string? startMode = variable(StartModeVariable)?.Trim();

		if (string.IsNullOrEmpty(startMode) is false)
		{
			if (Services.StartMode.Parse(startMode) is { } mode)
			{
				values.StartMode = mode;
				values.VariableStartMode = mode;
			}
			else
			{
				problems.Add($"{StartModeVariable} is '{startMode}'. The values are {Services.StartMode.Values}.");
			}
		}

		string? updates = variable(CheckForUpdatesVariable)?.Trim();

		if (bool.TryParse(updates, out bool check))
			values.CheckForUpdates = check;
		else if (string.IsNullOrEmpty(updates) is false)
			problems.Add($"{CheckForUpdatesVariable} is '{updates}'. The values are \"true\" and \"false\".");

		string? confirm = variable(ConfirmVariable)?.Trim();

		if (string.IsNullOrEmpty(confirm))
			return false;

		if (bool.TryParse(confirm, out bool value))
			values.Asks = value;
		else
			problems.Add($"{ConfirmVariable} is '{confirm}'. The values are \"true\" and \"false\".");

		return true;
	}

	/// <summary>
	/// 	Copies each key of a settings text into the values.
	/// </summary>
	/// <returns>
	/// 	False when the text is not a JSON object, so none of its keys can be trusted.
	/// </returns>
	private static bool ApplyFile(string text, string source, Layers values, List<string> problems)
	{
		JsonDocument document;

		try
		{
			document = JsonDocument.Parse(text, _jsonOptions);
		}
		catch (JsonException exception)
		{
			string line = exception.LineNumber is { } number ? $" line {number + 1}" : "";
			problems.Add($"{source}{line} is not valid JSON: {exception.Message}");
			return false;
		}

		using (document)
		{
			if (document.RootElement.ValueKind is not JsonValueKind.Object)
			{
				problems.Add($"{source} must hold one JSON object.");
				return false;
			}

			foreach (JsonProperty entry in document.RootElement.EnumerateObject())
				ApplyKey(entry, text, source, values, problems);
		}

		return true;
	}

	private static void ApplyKey(JsonProperty entry, string text, string source, Layers values, List<string> problems)
	{
		string where = LineOf(text, entry.Name) is { } line ? $"{source} line {line}" : source;

		switch (entry.Name)
		{
			case ToolsKey when entry.Value.ValueKind is JsonValueKind.String && (IsAllTools(entry.Value.GetString()) || IsReadOnly(entry.Value.GetString())):
				values.ToolsAreReadOnly = IsReadOnly(entry.Value.GetString());
				break;
			case ToolsKey:
				// The user meant to set the tools and the server cannot know which, so it offers the smaller set.
				values.ToolsAreReadOnly = true;
				problems.Add($"{where}: {entry.Value.GetRawText()} is not a value of \"{ToolsKey}\". The values are \"{AllTools}\" and \"{ReadOnly}\". The server offers only the read-only tools until you fix it.");
				break;
			case ConfirmKey when entry.Value.ValueKind is JsonValueKind.True or JsonValueKind.False:
				values.Asks = entry.Value.GetBoolean();
				break;
			case ConfirmKey:
				problems.Add($"{where}: {entry.Value.GetRawText()} is not a value of \"{ConfirmKey}\". The values are true and false, with no quotation marks.");
				break;
			case AlwaysAllowKey:
				List<string> tools = ToolList(entry.Value, out string? problem);

				if (problem is null)
					values.AlwaysAllow = tools;
				else
					problems.Add($"{where}: {problem}");

				break;
			case AlwaysAllowUnsavedChangesKey when entry.Value.ValueKind is JsonValueKind.True or JsonValueKind.False:
				values.AlwaysAllowUnsavedChanges = entry.Value.GetBoolean();
				break;
			case AlwaysAllowUnsavedChangesKey:
				problems.Add($"{where}: {entry.Value.GetRawText()} is not a value of \"{AlwaysAllowUnsavedChangesKey}\". The values are true and false, with no quotation marks.");
				break;
			case StartModeKey when entry.Value.ValueKind is JsonValueKind.String && Services.StartMode.Parse(entry.Value.GetString()) is { } mode:
				values.StartMode = mode;
				break;
			case StartModeKey:
				problems.Add($"{where}: {entry.Value.GetRawText()} is not a value of \"{StartModeKey}\". The values are {Services.StartMode.Values}.");
				break;
			case CheckForUpdatesKey when entry.Value.ValueKind is JsonValueKind.True or JsonValueKind.False:
				values.CheckForUpdates = entry.Value.GetBoolean();
				break;
			case CheckForUpdatesKey:
				problems.Add($"{where}: {entry.Value.GetRawText()} is not a value of \"{CheckForUpdatesKey}\". The values are true and false, with no quotation marks.");
				break;
			default:
				problems.Add($"{where}: \"{entry.Name}\" is not a setting. The settings are \"{ToolsKey}\", \"{ConfirmKey}\", \"{AlwaysAllowKey}\", \"{AlwaysAllowUnsavedChangesKey}\", \"{StartModeKey}\" and \"{CheckForUpdatesKey}\".");
				break;
		}
	}

	/// <summary>
	/// 	The line of the first key with the name, counted from 1, or null.
	/// </summary>
	private static int? LineOf(string text, string key)
	{
		Match match = KeyPattern().Matches(text).FirstOrDefault(candidate => string.Equals(candidate.Groups["key"].Value, key, StringComparison.Ordinal))
			?? Match.Empty;

		return match.Success ? text.AsSpan(0, match.Index).Count('\n') + 1 : null;
	}

	[GeneratedRegex("\"(?<key>[^\"\\\\]*)\"\\s*:", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex KeyPattern();

	[GeneratedRegex("^inventor_[a-z0-9_]+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex ToolNamePattern();

	private static string ReadDefaultText()
	{
		using Stream stream = typeof(SafetySettings).Assembly.GetManifestResourceStream(ResourceName)
			?? throw new InvalidOperationException($"The embedded resource {FileName} is missing.");

		using StreamReader reader = new(stream);

		return reader.ReadToEnd();
	}

	/// <summary>
	/// 	The values while the layers are applied.
	/// </summary>
	private sealed class Layers
	{
		public bool ToolsAreReadOnly { get; set; }

		public bool Asks { get; set; }

		public IReadOnlyList<string> AlwaysAllow { get; set; } = [];

		public bool AlwaysAllowUnsavedChanges { get; set; }

		public string StartMode { get; set; } = Services.StartMode.Ask;

		public string? VariableStartMode { get; set; }

		public bool CheckForUpdates { get; set; }
	}
}
