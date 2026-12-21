using System.ComponentModel;
using System.Diagnostics;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	Adds and removes the server entry in the configuration file of Claude Desktop.
/// </summary>
/// <remarks>
/// 	Claude Desktop has no command for this, so the file is edited.
/// 	Claude Desktop writes the file from memory when it ends, so an edit while it runs can be lost.
/// </remarks>
/// <param name="configPath">
/// 	The full path of <c>claude_desktop_config.json</c>.
/// </param>
/// <param name="isRunning">
/// 	Tells if Claude Desktop runs. Only a test passes it.
/// </param>
internal sealed class ClaudeDesktopClient(string configPath, Func<bool>? isRunning = null)
{
	private readonly Func<bool> _isRunning = isRunning ?? IsRunning;

	/// <summary>
	/// 	Finds Claude Desktop on this PC.
	/// </summary>
	/// <returns>
	/// 	The client, or null when this user has no Claude Desktop data folder.
	/// </returns>
	public static ClaudeDesktopClient? Find()
	{
		string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude");

		return Directory.Exists(folder) ? new ClaudeDesktopClient(Path.Combine(folder, "claude_desktop_config.json")) : null;
	}

	/// <summary>
	/// 	Tells if a program file belongs to Claude Desktop, and not to Claude Code, which is also <c>claude.exe</c>.
	/// </summary>
	/// <param name="path">
	/// 	The full path of the program file.
	/// </param>
	/// <returns>
	/// 	True for the Store install and the normal install of Claude Desktop.
	/// </returns>
	public static bool IsDesktopPath(string path) =>
		path.Contains(@"\WindowsApps\Claude_", StringComparison.OrdinalIgnoreCase)
		|| path.Contains(@"\AnthropicClaude\", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// 	Adds an entry that starts the server.
	/// </summary>
	/// <param name="executablePath">
	/// 	The full path of the installed server.
	/// </param>
	/// <param name="force">
	/// 	True to replace an entry with the same name that starts another command.
	/// </param>
	/// <returns>
	/// 	What the registration did.
	/// </returns>
	/// <exception cref="InvalidOperationException">
	/// 	Claude Desktop runs.
	/// </exception>
	/// <exception cref="System.Text.Json.JsonException">
	/// 	The file is not valid JSON. It is not changed.
	/// </exception>
	public RegistrationOutcome Register(string executablePath, bool force) =>
		Change(json => ClaudeDesktopConfig.Register(json, executablePath, force));

	/// <summary>
	/// 	Removes the entry that starts the server.
	/// </summary>
	/// <param name="executablePath">
	/// 	The full path of the installed server.
	/// </param>
	/// <param name="force">
	/// 	True to remove an entry with the same name that starts another command.
	/// </param>
	/// <returns>
	/// 	What the removal did.
	/// </returns>
	/// <exception cref="InvalidOperationException">
	/// 	Claude Desktop runs.
	/// </exception>
	/// <exception cref="System.Text.Json.JsonException">
	/// 	The file is not valid JSON. It is not changed.
	/// </exception>
	public RegistrationOutcome Unregister(string executablePath, bool force) =>
		Change(json => ClaudeDesktopConfig.Unregister(json, executablePath, force));

	private RegistrationOutcome Change(Func<string?, (string? Json, RegistrationOutcome Outcome)> edit)
	{
		string? before = File.Exists(configPath) ? File.ReadAllText(configPath) : null;
		(string? after, RegistrationOutcome outcome) = edit(before);

		if (after is null)
			return outcome;

		if (_isRunning())
			throw new InvalidOperationException("Claude Desktop runs. Quit it from the tray, then try again.");

		Write(after);

		return outcome;
	}

	/// <summary>
	/// 	Replaces the file in one step, and keeps the old one as <c>.bak</c>.
	/// </summary>
	private void Write(string json)
	{
		string temporary = configPath + ".tmp";
		File.WriteAllText(temporary, json);

		if (File.Exists(configPath))
			File.Replace(temporary, configPath, configPath + ".bak");
		else
			File.Move(temporary, configPath);
	}

	private static bool IsRunning()
	{
		foreach (Process process in Process.GetProcessesByName("claude"))
		{
			using (process)
			{
				try
				{
					if (process.MainModule?.FileName is string path && IsDesktopPath(path))
						return true;
				}
				catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
				{
					// The process ended, or this account cannot read its path.
				}
			}
		}

		return false;
	}
}
