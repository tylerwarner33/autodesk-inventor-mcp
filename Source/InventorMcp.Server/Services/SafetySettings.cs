using System.Text.Json;
using System.Text.RegularExpressions;

namespace InventorMcp.Server.Services;

/// <summary>
/// 	The limits that a user or an IT department puts on what a model can do.
/// </summary>
/// <remarks>
/// 	Four layers, read one time at start: the embedded <c>ToolSettings.json</c>, the user's own file of the same name in
/// 	<c>%LOCALAPPDATA%\InventorMcp\</c>, the variables, and the policy registry key. The first three replace each other
/// 	key by key. The policy is a lock: the stricter value wins.
/// 	A model cannot change the settings, because the server reads them only at start.
/// 	See <c>Docs/Tools.md</c>, "Limit what a model can do".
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
	/// 	The old name of <see cref="ConfirmVariable"/>, read when the new name is not set.
	/// </summary>
	public const string OldConfirmVariable = "INVENTORMCP_CONFIRM_RISKY_CALLS";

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

	private const string ResourceName = "InventorMcp.Server.ToolSettings.json";

	private static readonly JsonDocumentOptions _jsonOptions = new()
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true
	};

	/// <summary>
	/// 	The path of the user's own settings file, which need not exist.
	/// </summary>
	public static string LocalFilePath => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"InventorMcp",
		FileName);

	/// <summary>
	/// 	The settings problems that the user must fix, one sentence each. Empty when all is correct.
	/// </summary>
	/// <remarks>
	/// 	A problem in the user's file or in a variable keeps the tools of the layer below and turns the confirmation on.
	/// 	A problem in the policy selects the strictest settings.
	/// </remarks>
	public IReadOnlyList<string> Problems { get; init; } = [];

	/// <summary>
	/// 	Notes for the server log that change no setting, ex. an old variable name.
	/// </summary>
	public IReadOnlyList<string> Warnings { get; init; } = [];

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
		List<string> warnings = [];

		if (ApplyFile(defaultText, $"the embedded {FileName}", values, problems) is false || problems.Count > 0)
			throw new InvalidOperationException($"The embedded {FileName} is not correct: {string.Join(" ", problems)}");

		if (localReadError is not null)
			problems.Add($"{LocalFilePath} could not be read: {localReadError}");
		else if (localText is not null)
			_ = ApplyFile(localText, LocalFilePath, values, problems);

		bool localFileProblem = problems.Count > 0;

		ApplyVariables(variable, values, problems, warnings);

		// A settings problem keeps the tools of the layer below, and each write asks first until the user fixes it.
		if (problems.Count > 0)
			values.Asks = true;

		bool policyProblem = policy.Problem is not null;

		if (policyProblem)
			problems.Add($"{policy.Problem} The server offers only the read-only tools and asks before each write. Contact your IT department.");

		return new SafetySettings(
			ReadOnlyTools: values.ToolsAreReadOnly || policy.LocksReadOnly,
			ConfirmWriteTools: values.Asks || policy.LocksConfirm)
		{
			Problems = problems,
			Warnings = warnings,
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

	private static void ApplyVariables(Func<string, string?> variable, Layers values, List<string> problems, List<string> warnings)
	{
		string? tools = variable(ToolsVariable)?.Trim();

		if (string.IsNullOrEmpty(tools) is false)
		{
			if (IsAllTools(tools) || IsReadOnly(tools))
				values.ToolsAreReadOnly = IsReadOnly(tools);
			else
				problems.Add($"{ToolsVariable} is '{tools}'. The values are \"{AllTools}\" and \"{ReadOnly}\".");
		}

		string? confirm = variable(ConfirmVariable)?.Trim();
		string confirmName = ConfirmVariable;

		if (string.IsNullOrEmpty(confirm) && variable(OldConfirmVariable)?.Trim() is { Length: > 0 } old)
		{
			confirm = old;
			confirmName = OldConfirmVariable;
			warnings.Add($"{OldConfirmVariable} is the old name of {ConfirmVariable}. Use the new name. A later release removes the old name.");
		}

		if (string.IsNullOrEmpty(confirm))
			return;

		if (bool.TryParse(confirm, out bool value))
			values.Asks = value;
		else
			problems.Add($"{confirmName} is '{confirm}'. The values are \"true\" and \"false\".");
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
				problems.Add($"{where}: {entry.Value.GetRawText()} is not a value of \"{ToolsKey}\". The values are \"{AllTools}\" and \"{ReadOnly}\".");
				break;
			case ConfirmKey when entry.Value.ValueKind is JsonValueKind.True or JsonValueKind.False:
				values.Asks = entry.Value.GetBoolean();
				break;
			case ConfirmKey:
				problems.Add($"{where}: {entry.Value.GetRawText()} is not a value of \"{ConfirmKey}\". The values are true and false, with no quotation marks.");
				break;
			default:
				problems.Add($"{where}: \"{entry.Name}\" is not a setting. The settings are \"{ToolsKey}\" and \"{ConfirmKey}\".");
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
	}
}
