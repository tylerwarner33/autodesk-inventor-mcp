using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Services;
using TylerWarner.InventorMcp.Server.Telemetry;

using Microsoft.Extensions.Logging.Abstractions;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	The commands of the server program that are not the MCP server.
/// </summary>
/// <remarks>
/// 	<c>install</c> and <c>uninstall</c> are for the package from nuget.org. The MSI runs <c>register</c> and <c>unregister</c>.
/// 	A command never starts the MCP server, so it can write to standard output.
/// </remarks>
internal static class SetupCommand
{
	/// <summary>
	/// 	What a user types before <c>install</c> or <c>uninstall</c>.
	/// </summary>
	public const string PackageCommand = "dotnet tool exec TylerWarner.Inventor.Mcp";

	private const string InstallVerb = "install";
	private const string UninstallVerb = "uninstall";
	private const string RegisterVerb = "register";
	private const string UnregisterVerb = "unregister";
	private const string ClaudeCode = "claude-code";
	private const string ClaudeDesktop = "claude-desktop";
	private const string AllClients = "all";
	private const string ForceOption = "--force";
	private const string ShowResultOption = "--show-result";
	private const string ReleaseOption = "--release";

	/// <summary>
	/// 	The time limit for a server that Claude Code started for its connection check.
	/// </summary>
	private static readonly TimeSpan _otherServerLimit = TimeSpan.FromSeconds(10);

	private const string Usage = $"""
		Usage:
		  {PackageCommand} {InstallVerb} [{ReleaseOption} <year>|{AllClients}]... [{ForceOption}]
		  {PackageCommand} {UninstallVerb} [{ForceOption}]
		  TylerWarner.InventorMcp.Server {RegisterVerb}|{UnregisterVerb} [{ClaudeCode}|{ClaudeDesktop}|{AllClients}] [{ForceOption}] [{ShowResultOption}]

		{InstallVerb} installs or updates the server and the Inventor add-in, and adds the server to Claude Code and Claude Desktop.
		It installs the add-in for each Inventor release on this PC. {ReleaseOption} selects releases, and the next {InstallVerb} keeps them.
		{UninstallVerb} removes all of it. The settings and the logs stay.

		{RegisterVerb} and {UnregisterVerb} change only the entry "{ServerIdentity.Name}" in Claude Code and Claude Desktop.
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
	public static bool Matches(string[] args) => args is [InstallVerb or UninstallVerb or RegisterVerb or UnregisterVerb, ..];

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
	public static int Run(string[] args, TextWriter output) =>
		args[0] is InstallVerb or UninstallVerb ? RunPackage(args, output) : RunRegistration(args, output);

	/// <summary>
	/// 	The command that adds the add-in for more releases.
	/// </summary>
	/// <remarks>
	/// 	<c>--release</c> replaces the selection, so the command also names each release that has the add-in now.
	/// </remarks>
	/// <param name="missing">
	/// 	The releases that need the add-in.
	/// </param>
	/// <param name="installed">
	/// 	The installed releases.
	/// </param>
	/// <returns>
	/// 	The full command.
	/// </returns>
	internal static string InstallCommandFor(IReadOnlyList<InventorRelease> missing, IReadOnlyList<InventorRelease> installed)
	{
		int[] years = [.. installed.Where(release => release.AddInDeployed || missing.Contains(release)).Select(static release => release.Year)];

		return years.Length == installed.Count
			? $"{PackageCommand} {InstallVerb} {ReleaseOption} {AllClients}"
			: $"{PackageCommand} {InstallVerb} {string.Join(' ', years.Select(static year => $"{ReleaseOption} {year}"))}";
	}

	/// <summary>
	/// 	Reads the options of <c>install</c>.
	/// </summary>
	/// <param name="args">
	/// 	The arguments after the command.
	/// </param>
	/// <param name="releases">
	/// 	The selected years, an empty list for <c>all</c>, or null when the arguments name none.
	/// </param>
	/// <param name="force">
	/// 	True for <c>--force</c>.
	/// </param>
	/// <returns>
	/// 	The argument that is wrong, or null.
	/// </returns>
	internal static string? ReadSetupOptions(ReadOnlySpan<string> args, out IReadOnlyList<int>? releases, out bool force)
	{
		SortedSet<int> years = [];
		bool all = false;
		force = false;
		releases = null;

		while (args.IsEmpty is false)
		{
			switch (args)
			{
				case [ForceOption, ..]:
					force = true;
					args = args[1..];
					break;
				case [ReleaseOption, AllClients, ..]:
					all = true;
					args = args[2..];
					break;
				case [ReleaseOption, string value, ..] when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int year) && InventorReleases.Years.Contains(year):
					_ = years.Add(year);
					args = args[2..];
					break;
				default:
					return args is [ReleaseOption, string wrong, ..] ? wrong : args[0];
			}
		}

		if (all && years.Count > 0)
			return AllClients;

		releases = all ? [] : years.Count > 0 ? [.. years] : null;

		return null;
	}

	private static int RunPackage(string[] args, TextWriter output)
	{
		bool isInstall = args[0] == InstallVerb;
		string? wrong = ReadSetupOptions(args.AsSpan(1), out IReadOnlyList<int>? releases, out bool force);

		if (wrong is null && isInstall is false && releases is not null)
			wrong = ReleaseOption;

		if (wrong is not null)
			return WrongArgument(wrong, output);

		string processPath = ProcessPath();
		InventorInstallations installations = new(NullLogger<InventorInstallations>.Instance);

		PackageSetup setup = new(
			InstallLocations.OfUser(),
			ServerTelemetry.Version,
			() => [.. installations.FindInstalled().Select(static release => release.Year)],
			static () => InventorInstallations.FindRunning().Count > 0,
			(folder, text) => Change(register: true, AllClients, force, ServerCommand.For(folder, processPath), text),
			(folder, text) => Change(register: false, AllClients, force, ServerCommand.For(folder, processPath), text));

		try
		{
			return isInstall ? setup.Install(releases, output) : setup.Uninstall(output);
		}
		catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception)
		{
			output.WriteLine($"Failed. {exception.Message}");

			return 1;
		}
	}

	private static int WrongArgument(string argument, TextWriter output)
	{
		output.WriteLine($"Unknown argument '{argument}'.");
		output.WriteLine(Usage);

		return 2;
	}

	private static string ProcessPath() =>
		ServerCommand.Program(
			Environment.ProcessPath ?? throw new InvalidOperationException("Windows gives no path for this process."),
			RuntimeEnvironment.GetRuntimeDirectory());

	private static int RunRegistration(string[] args, TextWriter output)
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
					return WrongArgument(argument, output);
			}
		}

		InstallLocations locations = InstallLocations.OfUser();
		string executablePath = ProcessPath();
		ServerCommand server = ServerCommand.For(locations.CurrentLink, executablePath);

		// NuGet can delete the folder of the package, so an entry must not name it.
		if (server.Arguments.Count > 0 && File.Exists(server.ServerFile) is false)
		{
			output.WriteLine($"The server is not installed. Run: {PackageCommand} {InstallVerb}");

			return 1;
		}

		bool succeeded = RunWithResult(result => Change(register, client, force, server, result), show ? ResultWindow.Show : null, output);

		// The uninstall of the MSI deletes the server file next, and 'claude mcp get' can have started the server.
		if (register is false && server.Arguments.Count == 0)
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

	private static bool Change(bool register, string client, bool force, ServerCommand server, TextWriter output)
	{
		bool succeeded = true;

		if (client is ClaudeCode or AllClients)
		{
			ClaudeCodeClient? code = ClaudeCodeClient.Find();
			succeeded &= Apply("Claude Code", code is null ? null : () => register ? code.Register(server, force) : code.Unregister(server, force), output);
		}

		if (client is ClaudeDesktop or AllClients)
		{
			ClaudeDesktopClient? desktop = ClaudeDesktopClient.Find();
			succeeded &= Apply("Claude Desktop", desktop is null ? null : () => register ? desktop.Register(server, force) : desktop.Unregister(server, force), output);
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
