using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	The <c>register</c> and <c>unregister</c> commands of the installed server, which the installer runs.
/// </summary>
/// <remarks>
/// 	A command never starts the MCP server, so it can write to standard output.
/// </remarks>
internal static class SetupCommand
{
	private const string RegisterVerb = "register";
	private const string UnregisterVerb = "unregister";
	private const string ClaudeCode = "claude-code";
	private const string ClaudeDesktop = "claude-desktop";
	private const string AllClients = "all";
	private const string ForceOption = "--force";
	private const string ShowResultOption = "--show-result";

	/// <summary>
	/// 	The time limit for a server that Claude Code started for its connection check.
	/// </summary>
	private static readonly TimeSpan _otherServerLimit = TimeSpan.FromSeconds(10);

	private const string Usage = $"""
		Usage: TylerWarner.InventorMcp.Server {RegisterVerb}|{UnregisterVerb} [{ClaudeCode}|{ClaudeDesktop}|{AllClients}] [{ForceOption}] [{ShowResultOption}]

		Adds or removes the entry "{ServerIdentity.Name}" of this server in Claude Code and Claude Desktop.
		An entry with the same name that starts another command stays, unless you give {ForceOption}.
		{ShowResultOption} shows the result in a window, and can try again after a failure. The installer uses it.
		""";

	/// <summary>
	/// 	Tells if the arguments name a setup command, and not the MCP server.
	/// </summary>
	/// <param name="args">
	/// 	The arguments of the process.
	/// </param>
	/// <returns>
	/// 	True for a setup command, with or without valid options.
	/// </returns>
	public static bool Matches(string[] args) => args is [RegisterVerb or UnregisterVerb, ..];

	/// <summary>
	/// 	Runs a setup command.
	/// </summary>
	/// <param name="args">
	/// 	The arguments of the process, which <see cref="Matches"/> accepted.
	/// </param>
	/// <param name="output">
	/// 	The text for the user, or for the log of the installer.
	/// </param>
	/// <returns>
	/// 	0 when each client is done or not installed, 1 when a client failed, and 2 for wrong arguments.
	/// </returns>
	public static int Run(string[] args, TextWriter output)
	{
		bool register = args[0] == RegisterVerb;
		string client = AllClients;
		bool force = false;
		bool show = false;

		foreach (string argument in args[1..])
		{
			switch (argument)
			{
				case ForceOption:
					force = true;
					break;
				case ShowResultOption:
					show = true;
					break;
				case ClaudeCode or ClaudeDesktop or AllClients:
					client = argument;
					break;
				default:
					output.WriteLine($"Unknown argument '{argument}'.");
					output.WriteLine(Usage);

					return 2;
			}
		}

		string executablePath = Environment.ProcessPath
			?? throw new InvalidOperationException("Windows gives no path for this process.");

		bool succeeded = RunWithResult(result => Change(register, client, force, executablePath, result), show ? ResultWindow.Show : null, output);

		// The uninstall deletes the server file next, and 'claude mcp get' can have started the server.
		if (register is false)
			WaitForOtherServers(executablePath);

		return succeeded ? 0 : 1;
	}

	/// <summary>
	/// 	Runs a change, shows its result, and runs it again while the user asks for it.
	/// </summary>
	/// <param name="change">
	/// 	Writes what it did, and returns false when a client failed.
	/// </param>
	/// <param name="showResult">
	/// 	Shows the text, with true for a success, and returns true to try again. Null shows nothing.
	/// </param>
	/// <param name="output">
	/// 	Gets the text of each run.
	/// </param>
	/// <returns>
	/// 	The result of the last run.
	/// </returns>
	internal static bool RunWithResult(Func<TextWriter, bool> change, Func<string, bool, bool>? showResult, TextWriter output)
	{
		while (true)
		{
			using StringWriter result = new();
			bool succeeded = change(result);
			output.Write(result.ToString());

			if (showResult?.Invoke(result.ToString(), succeeded) is not true)
				return succeeded;
		}
	}

	private static bool Change(bool register, string client, bool force, string executablePath, TextWriter output)
	{
		bool succeeded = true;

		if (client is ClaudeCode or AllClients)
		{
			ClaudeCodeClient? code = ClaudeCodeClient.Find();
			succeeded &= Apply("Claude Code", code is null ? null : () => register ? code.Register(executablePath, force) : code.Unregister(executablePath, force), output);
		}

		if (client is ClaudeDesktop or AllClients)
		{
			ClaudeDesktopClient? desktop = ClaudeDesktopClient.Find();
			succeeded &= Apply("Claude Desktop", desktop is null ? null : () => register ? desktop.Register(executablePath, force) : desktop.Unregister(executablePath, force), output);
		}

		return succeeded;
	}

	/// <summary>
	/// 	Waits until no other process runs from the server file, or until the time limit.
	/// </summary>
	private static void WaitForOtherServers(string executablePath)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();

		foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executablePath)))
		{
			using (process)
			{
				try
				{
					TimeSpan left = _otherServerLimit - stopwatch.Elapsed;

					if (process.Id != Environment.ProcessId
						&& left > TimeSpan.Zero
						&& string.Equals(process.MainModule?.FileName, executablePath, StringComparison.OrdinalIgnoreCase))
					{
						_ = process.WaitForExit(left);
					}
				}
				catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
				{
					// The process ended, or this account cannot read its path.
				}
			}
		}
	}

	private static bool Apply(string clientName, Func<RegistrationOutcome>? change, TextWriter output)
	{
		if (change is null)
		{
			output.WriteLine($"{clientName}: not installed for this user. Skipped.");

			return true;
		}

		try
		{
			output.WriteLine($"{clientName}: {Describe(change())}");

			return true;
		}
		catch (Exception exception) when (exception is InvalidOperationException or JsonException or IOException or UnauthorizedAccessException)
		{
			output.WriteLine($"{clientName}: failed. {exception.Message}");

			return false;
		}
	}

	private static string Describe(RegistrationOutcome outcome) => outcome switch
	{
		RegistrationOutcome.Added => "added. Start a new session to use it.",
		RegistrationOutcome.AlreadyRegistered => "already registered. Nothing changed.",
		RegistrationOutcome.Replaced => "replaced an entry that started another command.",
		RegistrationOutcome.KeptOther => $"an entry with the same name starts another command. It stays. Use {ForceOption} to change it.",
		RegistrationOutcome.Removed => "removed.",
		RegistrationOutcome.NotRegistered => "no entry. Nothing changed.",
		_ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
	};
}
