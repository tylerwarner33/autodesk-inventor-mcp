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

	private const string Usage = $"""
		Usage: TylerWarner.InventorMcp.Server {RegisterVerb}|{UnregisterVerb} [{ClaudeCode}|{ClaudeDesktop}|{AllClients}] [{ForceOption}]

		Adds or removes the entry "{ServerIdentity.Name}" of this server in Claude Code and Claude Desktop.
		An entry with the same name that starts another command stays, unless you give {ForceOption}.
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

		foreach (string argument in args[1..])
		{
			switch (argument)
			{
				case ForceOption:
					force = true;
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

		return succeeded ? 0 : 1;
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
