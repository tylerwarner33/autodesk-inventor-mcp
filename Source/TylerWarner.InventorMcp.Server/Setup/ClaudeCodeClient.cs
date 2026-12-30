using System.ComponentModel;
using System.Diagnostics;
using System.Text;

using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	Adds and removes the server entry of Claude Code with its own <c>claude mcp</c> commands.
/// </summary>
/// <remarks>
/// 	Claude Code owns its configuration file, so this never edits that file.
/// 	The entry is in the user scope, so it works in each project of the user.
/// </remarks>
/// <param name="runClaude">
/// 	Runs <c>claude</c> with arguments, and gives its exit code and its output. Only a test passes it.
/// </param>
internal sealed class ClaudeCodeClient(Func<IReadOnlyList<string>, (int ExitCode, string Output)> runClaude)
{
	private const string UserScope = "user";

	/// <summary>
	/// 	The start of the answer of <c>claude mcp get</c> when the entry does not exist.
	/// </summary>
	private const string NoEntryText = "No MCP server";

	/// <summary>
	/// 	The line of <c>claude mcp get</c> before the variables of the entry. Each variable has a line with 4 spaces.
	/// </summary>
	private const string EnvironmentHeader = "  Environment:";

	private const string EnvironmentIndent = "    ";

	/// <summary>
	/// 	What <c>claude mcp get</c> shows in place of a secret value.
	/// </summary>
	private const string HiddenValue = "[REDACTED]";

	private static readonly TimeSpan _limit = TimeSpan.FromSeconds(60);

	/// <summary>
	/// 	Finds Claude Code on this PC.
	/// </summary>
	/// <returns>
	/// 	The client, or null when Claude Code is not installed for this user.
	/// </returns>
	public static ClaudeCodeClient? Find()
	{
		string? path = FindExecutable();

		return path is null ? null : new ClaudeCodeClient(arguments => Run(path, arguments));
	}

	/// <summary>
	/// 	Adds an entry that starts the server.
	/// </summary>
	/// <param name="server">
	/// 	The command that starts the installed server.
	/// </param>
	/// <param name="force">
	/// 	True to replace an entry with the same name that starts another command.
	/// </param>
	/// <returns>
	/// 	What the registration did.
	/// </returns>
	/// <exception cref="InvalidOperationException">
	/// 	A <c>claude</c> command failed, and the message holds its output. Or the entry has a variable that cannot be
	/// 	copied, and nothing changed.
	/// </exception>
	public RegistrationOutcome Register(ServerCommand server, bool force)
	{
		RegistrationOutcome outcome = RegistrationOutcome.Added;
		IReadOnlyList<string> variables = [];

		// An unknown failure of the read is not the end here: the add below then reports its own failure.
		if (Existing(out _) is string existing)
		{
			bool isThisServer = Names(existing, server.ServerFile);

			if (isThisServer && Names(existing, server.Command))
				return RegistrationOutcome.AlreadyRegistered;

			// An entry with the server file and another program is an old one of this setup (ex. .NET moved).
			if (isThisServer is false && force is false)
				return RegistrationOutcome.KeptOther;

			// Before the removal, because the variables are the user's and a failure must not lose them.
			if (isThisServer)
				variables = Variables(existing, server);

			Require("mcp", "remove", "--scope", UserScope, ServerIdentity.Name);
			outcome = RegistrationOutcome.Replaced;
		}

		Require(["mcp", "add", "--scope", UserScope, ServerIdentity.Name, .. variables.SelectMany(static variable => (string[])["-e", variable]), "--", server.Command, .. server.Arguments]);

		return outcome;
	}

	/// <summary>
	/// 	Removes the entry that starts the server.
	/// </summary>
	/// <param name="server">
	/// 	The command that starts the installed server.
	/// </param>
	/// <param name="force">
	/// 	True to remove an entry with the same name that starts another command.
	/// </param>
	/// <returns>
	/// 	What the removal did.
	/// </returns>
	/// <exception cref="InvalidOperationException">
	/// 	A <c>claude</c> command failed. The message holds its output.
	/// </exception>
	public RegistrationOutcome Unregister(ServerCommand server, bool force)
	{
		if (Existing(out string? failure) is not string existing)
		{
			return failure is null
				? RegistrationOutcome.NotRegistered
				: throw new InvalidOperationException($"The entry could not be read, so it can still exist. Remove it with 'claude mcp remove --scope {UserScope} {ServerIdentity.Name}'. {failure}");
		}

		if (Names(existing, server.ServerFile) is false && force is false)
			return RegistrationOutcome.KeptOther;

		Require("mcp", "remove", "--scope", UserScope, ServerIdentity.Name);

		return RegistrationOutcome.Removed;
	}

	/// <summary>
	/// 	The text that <c>claude mcp get</c> gives for the entry, or null when there is none or the command failed.
	/// </summary>
	/// <param name="failure">
	/// 	What went wrong, or null when the command answered.
	/// </param>
	private string? Existing(out string? failure)
	{
		(int exitCode, string output) = runClaude(["mcp", "get", ServerIdentity.Name]);

		failure = exitCode == 0 || output.Contains(NoEntryText, StringComparison.OrdinalIgnoreCase)
			? null
			: $"'claude mcp get' ended with code {exitCode}: {output.Trim()}";

		return exitCode == 0 ? output : null;
	}

	/// <summary>
	/// 	Reads the variables of an entry, ex. <c>INVENTORMCP_RELEASE=2026</c>.
	/// </summary>
	private static List<string> Variables(string existing, ServerCommand server)
	{
		List<string> variables = [];

		IEnumerable<string> lines = existing.Split('\n')
			.Select(static line => line.TrimEnd('\r'))
			.SkipWhile(static line => line != EnvironmentHeader)
			.Skip(1)
			.TakeWhile(static line => line.Length > 0);

		foreach (string line in lines)
		{
			string variable = line.StartsWith(EnvironmentIndent, StringComparison.Ordinal) ? line[EnvironmentIndent.Length..] : string.Empty;

			// A quote, a percent sign or a last backslash changes in the command line of claude.cmd.
			if (variable.IndexOf('=', StringComparison.Ordinal) < 1
				|| variable.EndsWith(HiddenValue, StringComparison.Ordinal)
				|| variable.EndsWith('\\')
				|| variable.AsSpan().ContainsAny('"', '%'))
			{
				throw new InvalidOperationException(
					$"The entry has a variable that this command cannot copy, so nothing changed. Change the program of the entry '{ServerIdentity.Name}' to '{server.Command}' by hand.");
			}

			variables.Add(variable);
		}

		return variables;
	}

	private void Require(params string[] arguments)
	{
		(int exitCode, string output) = runClaude(arguments);

		if (exitCode != 0)
			throw new InvalidOperationException($"'claude {string.Join(' ', arguments)}' ended with code {exitCode}: {output.Trim()}");
	}

	private static bool Names(string output, string path) =>
		output.Contains(path, StringComparison.OrdinalIgnoreCase);

	private static string? FindExecutable()
	{
		IEnumerable<string> folders = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
			.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));

		foreach (string folder in folders)
		{
			// The native install has claude.exe. The npm install has claude.cmd.
			foreach (string name in (string[])["claude.exe", "claude.cmd"])
			{
				string path = Path.Combine(folder, name);

				// Claude Desktop also has a claude.exe, which takes no mcp command.
				if (ClaudeDesktopClient.IsDesktopPath(path) is false && File.Exists(path))
					return path;
			}
		}

		return null;
	}

	/// <summary>
	/// 	Runs a <c>claude</c> program or script, and waits for its end.
	/// </summary>
	/// <param name="path">
	/// 	The full path of <c>claude.exe</c> or <c>claude.cmd</c>.
	/// </param>
	/// <param name="arguments">
	/// 	The arguments, with no quotes in them.
	/// </param>
	/// <returns>
	/// 	The exit code, or -1 when the program did not start or did not end in time, and its output.
	/// </returns>
	internal static (int ExitCode, string Output) Run(string path, IReadOnlyList<string> arguments)
	{
		bool isScript = path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);

		ProcessStartInfo startInfo = new(isScript ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : path)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			// Claude Code writes UTF-8. The default is the code page of the console, which breaks a user name with an accent.
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8,
			WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
		};

		if (isScript)
		{
			// With /s, cmd removes only the outer quotes. Without it, a second path with a space breaks the command.
			startInfo.Arguments = $"/d /s /c \"{string.Join(' ', arguments.Prepend(path).Select(static argument => $"\"{argument}\""))}\"";
		}
		else
		{
			foreach (string argument in arguments)
				startInfo.ArgumentList.Add(argument);
		}

		try
		{
			using Process process = Process.Start(startInfo) ?? throw new Win32Exception($"Windows returned no process for '{path}'.");
			process.StandardInput.Close();

			Task<string> output = process.StandardOutput.ReadToEndAsync();
			Task<string> error = process.StandardError.ReadToEndAsync();

			if (process.WaitForExit(_limit) is false)
			{
				process.Kill(entireProcessTree: true);

				return (-1, $"No answer in {_limit.TotalSeconds} s.");
			}

			return (process.ExitCode, output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult());
		}
		catch (Win32Exception exception)
		{
			return (-1, exception.Message);
		}
	}
}
