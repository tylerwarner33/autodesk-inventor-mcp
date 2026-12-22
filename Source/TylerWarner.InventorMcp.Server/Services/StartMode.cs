namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	How <c>inventor_start</c> starts Inventor when the call does not set <c>hidden</c>: the setting
/// 	<see cref="SafetySettings.StartModeKey"/>.
/// </summary>
/// <remarks>
/// 	The mode is a preference, not a safety setting, so no policy locks it. The variable wins over the files, so a project
/// 	can have its own mode. The user's file is read again before each start, because "Remember my choice" writes it while
/// 	the server runs. See <c>Docs/Tools.md</c>, "Start Inventor hidden or visible".
/// </remarks>
internal static class StartMode
{
	/// <summary>
	/// 	Start Inventor with its window, so the user and the model work in the same Inventor.
	/// </summary>
	public const string Visible = "visible";

	/// <summary>
	/// 	Start a separate Inventor with no window, for this session only.
	/// </summary>
	public const string Hidden = "hidden";

	/// <summary>
	/// 	Ask the user when Inventor must start. A question that a person closes starts nothing, and a run with no
	/// 	person starts it hidden.
	/// </summary>
	public const string Ask = "ask";

	/// <summary>
	/// 	The values, for a message to the user.
	/// </summary>
	public const string Values = "\"visible\", \"hidden\" and \"ask\"";

	/// <summary>
	/// 	The source of a mode that came from the call of the model.
	/// </summary>
	public const string FromArgument = "the hidden argument";

	/// <summary>
	/// 	The source of a mode that came from the user's answer.
	/// </summary>
	public const string FromAnswer = "your answer";

	/// <summary>
	/// 	The source of a hidden start in a run where no person can answer (see <see cref="ClientSession"/>).
	/// </summary>
	public const string FromNoPerson = "no person can answer in this run";

	/// <summary>
	/// 	Reads a value of the setting.
	/// </summary>
	/// <param name="value">
	/// 	The text, ex. from the file or the variable.
	/// </param>
	/// <returns>
	/// 	<see cref="Visible"/>, <see cref="Hidden"/> or <see cref="Ask"/>, or null when the text is none of them.
	/// </returns>
	public static string? Parse(string? value) =>
		new[] { Visible, Hidden, Ask }.FirstOrDefault(mode => string.Equals(value?.Trim(), mode, StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// 	The mode that applies now, and where it comes from.
	/// </summary>
	/// <param name="settings">
	/// 	The settings that the server read at start, for the variable and the embedded default.
	/// </param>
	/// <param name="filePath">
	/// 	The user's own settings file, <see cref="SafetySettings.LocalFilePath"/>. Only a test passes another path.
	/// </param>
	/// <returns>
	/// 	The mode and its source. A file that cannot be read now, or is not correct now, keeps the mode from start.
	/// </returns>
	public static StartModeSetting Current(SafetySettings settings, string filePath)
	{
		if (settings.VariableStartMode is { } fromVariable)
			return new StartModeSetting(fromVariable, $"{SafetySettings.StartModeVariable} in the client entry");

		try
		{
			if (File.Exists(filePath) is false)
				return new StartModeSetting(settings.DefaultStartMode, "the default");

			if (SafetySettings.TryReadStartMode(File.ReadAllText(filePath), out string? fromFile))
			{
				return fromFile is null
					? new StartModeSetting(settings.DefaultStartMode, "the default")
					: new StartModeSetting(fromFile, $"\"{SafetySettings.StartModeKey}\" in {SafetySettings.LocalFileDisplayPath}");
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// The file is in use or cannot be read now, so the mode from start applies.
		}

		return new StartModeSetting(settings.StartMode, "the settings at start");
	}
}

/// <summary>
/// 	A start mode and where it comes from.
/// </summary>
/// <param name="Mode">
/// 	<see cref="StartMode.Visible"/>, <see cref="StartMode.Hidden"/> or <see cref="StartMode.Ask"/>.
/// </param>
/// <param name="Source">
/// 	Where the mode comes from, for the result (ex. "the default").
/// </param>
internal sealed record StartModeSetting(string Mode, string Source);
