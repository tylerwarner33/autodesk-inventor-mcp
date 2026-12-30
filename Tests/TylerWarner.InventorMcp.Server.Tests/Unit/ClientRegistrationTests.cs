using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

using TylerWarner.InventorMcp.Server.Services;
using TylerWarner.InventorMcp.Server.Setup;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The <c>register</c> and <c>unregister</c> commands, with a temporary file and a <c>claude</c> command that runs nothing.
/// </summary>
[Trait("Level", "Unit")]
public sealed class ClientRegistrationTests : IDisposable
{
	private const string ServerPath = @"C:\Programs\InventorMcp\Server\TylerWarner.InventorMcp.Server.exe";
	private const string DotnetPath = @"C:\Program Files\dotnet\dotnet.exe";
	private const string ServerDll = @"C:\Programs\InventorMcp\Current\TylerWarner.InventorMcp.Server.dll";
	private const string OtherEntry = $$"""{ "theme": "dark", "mcpServers": { "other": { "command": "C:\\O'Neil\\é.exe" }, "{{ServerIdentity.Name}}": { "command": "dotnet" } } }""";

	private static readonly ServerCommand _server = new(ServerPath);
	private static readonly ServerCommand _packageServer = new(DotnetPath, ServerDll);

	private readonly string _folder = Directory.CreateTempSubdirectory("inventor-mcp-setup-").FullName;

	private string ConfigPath => Path.Combine(_folder, "claude_desktop_config.json");

	public void Dispose() => Directory.Delete(_folder, recursive: true);

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("{}")]
	public void DesktopEntryIsAddedToAnEmptyFile(string? json)
	{
		(string? text, RegistrationOutcome outcome) = ClaudeDesktopConfig.Register(json, _server, force: false);

		Assert.Equal(RegistrationOutcome.Added, outcome);
		Assert.Equal(ServerPath, CommandOf(text, ServerIdentity.Name));
	}

	[Fact]
	public void DesktopEntryOfThisServerDoesNotChange()
	{
		(string? text, _) = ClaudeDesktopConfig.Register(null, _server, force: false);

		Assert.Equal((null, RegistrationOutcome.AlreadyRegistered), ClaudeDesktopConfig.Register(text, _server, force: false));
	}

	[Fact]
	public void DesktopEntryOfAnotherCommandStaysWithoutForce()
	{
		Assert.Equal((null, RegistrationOutcome.KeptOther), ClaudeDesktopConfig.Register(OtherEntry, _server, force: false));
		Assert.Equal((null, RegistrationOutcome.KeptOther), ClaudeDesktopConfig.Unregister(OtherEntry, _server, force: false));
	}

	[Fact]
	public void ForceReplacesOnlyTheEntryOfThisServer()
	{
		(string? text, RegistrationOutcome outcome) = ClaudeDesktopConfig.Register(OtherEntry, _server, force: true);

		Assert.Equal(RegistrationOutcome.Replaced, outcome);
		Assert.Equal(ServerPath, CommandOf(text, ServerIdentity.Name));
		Assert.Equal(@"C:\O'Neil\é.exe", CommandOf(text, "other"));
		Assert.Contains("O'Neil", text, StringComparison.Ordinal);
		Assert.Equal("dark", (string?)JsonNode.Parse(text!)!["theme"]);
	}

	[Fact]
	public void DesktopEntryIsRemovedAndTheOthersStay()
	{
		(string? registered, _) = ClaudeDesktopConfig.Register(OtherEntry, _server, force: true);
		(string? text, RegistrationOutcome outcome) = ClaudeDesktopConfig.Unregister(registered, _server, force: false);

		Assert.Equal(RegistrationOutcome.Removed, outcome);
		Assert.Null(CommandOf(text, ServerIdentity.Name));
		Assert.NotNull(CommandOf(text, "other"));
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("[]")]
	[InlineData("""{ "mcpServers": [] }""")]
	[InlineData("""{ /* a comment */ "mcpServers": {} }""")]
	[InlineData("""{ "mcpServers": {}, "mcpServers": {} }""")]
	public void InvalidDesktopFileIsRefused(string json) =>
		Assert.ThrowsAny<JsonException>(() => ClaudeDesktopConfig.Register(json, _server, force: true));

	[Fact]
	public void DesktopFileIsReplacedAndTheOldOneIsKept()
	{
		File.WriteAllText(ConfigPath, OtherEntry);

		RegistrationOutcome outcome = new ClaudeDesktopClient(ConfigPath, static () => false).Register(_server, force: true);

		Assert.Equal(RegistrationOutcome.Replaced, outcome);
		Assert.Equal(ServerPath, CommandOf(File.ReadAllText(ConfigPath), ServerIdentity.Name));
		Assert.Equal(OtherEntry, File.ReadAllText(ConfigPath + ".bak"));
		Assert.False(File.Exists(ConfigPath + ".tmp"));
	}

	[Fact]
	public void DesktopFileDoesNotChangeWhileClaudeDesktopRuns()
	{
		File.WriteAllText(ConfigPath, "{}");

		_ = Assert.Throws<InvalidOperationException>(() => new ClaudeDesktopClient(ConfigPath, static () => true).Register(_server, force: false));
		Assert.Equal("{}", File.ReadAllText(ConfigPath));
	}

	[Theory]
	[InlineData(@"C:\Program Files\WindowsApps\Claude_1.0.0.0_x64__abc\app\claude.exe", true)]
	[InlineData(@"C:\Users\user\AppData\Local\AnthropicClaude\app-1.0\claude.exe", true)]
	[InlineData(@"C:\Users\user\.local\bin\claude.exe", false)]
	[InlineData(@"C:\Users\user\AppData\Roaming\Claude\claude-code\2.0\claude.exe", false)]
	public void ClaudeDesktopIsKnownByItsFolder(string path, bool isDesktop) =>
		Assert.Equal(isDesktop, ClaudeDesktopClient.IsDesktopPath(path));

	[Fact]
	public void CodeEntryIsAddedInTheUserScope()
	{
		FakeClaude claude = new(existing: null);

		Assert.Equal(RegistrationOutcome.Added, new ClaudeCodeClient(claude.Run).Register(_server, force: false));
		Assert.Equal(["mcp", "add", "--scope", "user", ServerIdentity.Name, "--", ServerPath], claude.Changes.Single());
	}

	[Fact]
	public void CodeEntryOfAnotherCommandNeedsForce()
	{
		FakeClaude claude = new(existing: "Command: dotnet");
		ClaudeCodeClient client = new(claude.Run);

		Assert.Equal(RegistrationOutcome.KeptOther, client.Register(_server, force: false));
		Assert.Equal(RegistrationOutcome.KeptOther, client.Unregister(_server, force: false));
		Assert.Empty(claude.Changes);

		Assert.Equal(RegistrationOutcome.Replaced, client.Register(_server, force: true));
		Assert.Equal(["remove", "add"], claude.Changes.Select(static change => change[1]));
	}

	[Fact]
	public void CodeEntryOfThisServerIsKnownAndRemoved()
	{
		FakeClaude claude = new(existing: $"Command: {ServerPath}");
		ClaudeCodeClient client = new(claude.Run);

		Assert.Equal(RegistrationOutcome.AlreadyRegistered, client.Register(_server, force: false));
		Assert.Empty(claude.Changes);
		Assert.Equal(RegistrationOutcome.Removed, client.Unregister(_server, force: false));
		_ = Assert.Single(claude.Changes);
	}

	[Fact]
	public void DesktopEntryOfThePackageStartsTheServerFileWithDotnet()
	{
		(string? text, RegistrationOutcome outcome) = ClaudeDesktopConfig.Register(null, _packageServer, force: false);

		Assert.Equal(RegistrationOutcome.Added, outcome);
		Assert.Equal(DotnetPath, CommandOf(text, ServerIdentity.Name));
		Assert.Equal(ServerDll, (string?)JsonNode.Parse(text!)!["mcpServers"]![ServerIdentity.Name]!["args"]!.AsArray().Single());
		Assert.Equal((null, RegistrationOutcome.AlreadyRegistered), ClaudeDesktopConfig.Register(text, _packageServer, force: false));
		Assert.Equal(RegistrationOutcome.Removed, ClaudeDesktopConfig.Unregister(text, _packageServer, force: false).Outcome);
	}

	[Fact]
	public void DesktopEntryWithAnotherDotnetIsCorrectedWithNoForce()
	{
		(string? text, _) = ClaudeDesktopConfig.Register(null, _packageServer with { Command = @"C:\old\dotnet.exe" }, force: false);
		(text, RegistrationOutcome outcome) = ClaudeDesktopConfig.Register(text, _packageServer, force: false);

		Assert.Equal(RegistrationOutcome.Replaced, outcome);
		Assert.Equal(DotnetPath, CommandOf(text, ServerIdentity.Name));
	}

	[Fact]
	public void DesktopEntryOfDevelopmentStays()
	{
		const string Development = $$"""{ "mcpServers": { "{{ServerIdentity.Name}}": { "command": "dotnet", "args": ["tool", "exec", "TylerWarner.Inventor.Mcp"] } } }""";

		Assert.Equal((null, RegistrationOutcome.KeptOther), ClaudeDesktopConfig.Register(Development, _packageServer, force: false));
		Assert.Equal((null, RegistrationOutcome.KeptOther), ClaudeDesktopConfig.Unregister(Development, _packageServer, force: false));
	}

	[Fact]
	public void CodeEntryOfThePackageStartsTheServerFileWithDotnet()
	{
		FakeClaude claude = new(existing: null);

		Assert.Equal(RegistrationOutcome.Added, new ClaudeCodeClient(claude.Run).Register(_packageServer, force: false));
		Assert.Equal(["mcp", "add", "--scope", "user", ServerIdentity.Name, "--", DotnetPath, ServerDll], claude.Changes.Single());
	}

	[Fact]
	public void CodeEntryOfThePackageIsKnownAndCorrected()
	{
		FakeClaude same = new(existing: $"  Command: {DotnetPath}\n  Args: {ServerDll}");
		FakeClaude moved = new(existing: $"  Command: C:\\old\\dotnet.exe\n  Args: {ServerDll}");

		Assert.Equal(RegistrationOutcome.AlreadyRegistered, new ClaudeCodeClient(same.Run).Register(_packageServer, force: false));
		Assert.Equal(RegistrationOutcome.Replaced, new ClaudeCodeClient(moved.Run).Register(_packageServer, force: false));
		Assert.Equal(["remove", "add"], moved.Changes.Select(static change => change[1]));
	}

	[Fact]
	public void DesktopEntryKeepsItsVariablesWhenItIsCorrected()
	{
		(string? text, _) = ClaudeDesktopConfig.Register(null, _packageServer with { Command = @"C:\old\dotnet.exe" }, force: false);
		JsonNode root = JsonNode.Parse(text!)!;
		root["mcpServers"]![ServerIdentity.Name]!["env"] = new JsonObject { ["INVENTORMCP_RELEASE"] = "2026" };

		(text, RegistrationOutcome outcome) = ClaudeDesktopConfig.Register(root.ToJsonString(), _packageServer, force: false);

		Assert.Equal(RegistrationOutcome.Replaced, outcome);
		Assert.Equal(DotnetPath, CommandOf(text, ServerIdentity.Name));
		Assert.Equal("2026", (string?)JsonNode.Parse(text!)!["mcpServers"]![ServerIdentity.Name]!["env"]!["INVENTORMCP_RELEASE"]);
	}

	[Fact]
	public void CodeEntryKeepsItsVariablesWhenItIsCorrected()
	{
		FakeClaude claude = new(OldCodeEntry("INVENTORMCP_RELEASE=2026", "OTHER=a b=c"));

		Assert.Equal(RegistrationOutcome.Replaced, new ClaudeCodeClient(claude.Run).Register(_packageServer, force: false));
		Assert.Equal(
			["mcp", "add", "--scope", "user", ServerIdentity.Name, "-e", "INVENTORMCP_RELEASE=2026", "-e", "OTHER=a b=c", "--", DotnetPath, ServerDll],
			claude.Changes[^1]);
	}

	[Theory]
	[InlineData("API_TOKEN=[REDACTED]")]
	[InlineData("FOLDER=C:\\data\\")]
	[InlineData("TEXT=a \"b\"")]
	[InlineData("TEXT=%PATH%")]
	[InlineData("TEXT=line 1\nline 2")]
	public void CodeEntryWithAVariableThatCannotBeCopiedStays(string variable)
	{
		FakeClaude claude = new(OldCodeEntry(variable));

		_ = Assert.Throws<InvalidOperationException>(() => new ClaudeCodeClient(claude.Run).Register(_packageServer, force: false));
		Assert.Empty(claude.Changes);
	}

	[Theory]
	[InlineData(@"C:\Programs\InventorMcp\Server\TylerWarner.InventorMcp.Server.exe", ServerPath)]
	[InlineData(DotnetPath, @"C:\folder\TylerWarner.InventorMcp.Server.dll")]
	public void TheCommandFollowsTheProgramThatRuns(string processPath, string serverFile)
	{
		ServerCommand command = ServerCommand.For(@"C:\folder", processPath);

		Assert.Equal(processPath, command.Command);
		Assert.Equal(serverFile, command.ServerFile);
	}

	[Fact]
	public void FailedClaudeCommandIsReported()
	{
		ClaudeCodeClient client = new(static _ => (1, "no access"));

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => client.Register(_server, force: false));
		Assert.Contains("no access", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void RemovalWithNoAnswerIsNotReportedAsNoEntry()
	{
		ClaudeCodeClient client = new(static _ => (-1, "No answer in 60 s."));

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => client.Unregister(_server, force: false));
		Assert.Contains("No answer in 60 s.", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void RemovalOfAnEntryThatDoesNotExistChangesNothing()
	{
		FakeClaude claude = new(existing: null);

		Assert.Equal(RegistrationOutcome.NotRegistered, new ClaudeCodeClient(claude.Run).Unregister(_server, force: false));
		Assert.Empty(claude.Changes);
	}

	/// <summary>
	/// 	The test sets the code page, because <c>dotnet test</c> gives its console UTF-8, which hides the defect.
	/// </summary>
	[Fact]
	public void OutputOfClaudeIsReadAsUtf8()
	{
		const string AccentPath = @"C:\Users\José\server.exe";
		File.WriteAllText(Path.Combine(_folder, "output.txt"), AccentPath);
		string script = Path.Combine(_folder, "claude.cmd");
		File.WriteAllText(script, "@type \"%~dp0output.txt\"\r\n");
		uint codePage = GetConsoleOutputCP();
		_ = SetConsoleOutputCP(437);

		try
		{
			Assert.Equal(AccentPath, ClaudeCodeClient.Run(script, ["mcp"]).Output);
		}
		finally
		{
			_ = SetConsoleOutputCP(codePage);
		}
	}

	[Fact]
	public void ScriptGetsEachArgumentWhenThePathsHaveSpaces()
	{
		string folder = Directory.CreateDirectory(Path.Combine(_folder, "npm folder")).FullName;
		string script = Path.Combine(folder, "claude.cmd");
		File.WriteAllText(script, "@echo [%~1] [%~2]\r\n@exit /b 3\r\n");

		(int exitCode, string output) = ClaudeCodeClient.Run(script, ["add", @"C:\Users\a user\server.exe"]);

		Assert.Equal(3, exitCode);
		Assert.Equal(@"[add] [C:\Users\a user\server.exe]", output.Trim());
	}

	[Fact]
	public void WrongArgumentGivesTheUsageAndChangesNothing()
	{
		using StringWriter output = new();

		Assert.Equal(2, SetupCommand.Run(["register", "other-client"], output));
		Assert.Contains("Usage:", output.ToString(), StringComparison.Ordinal);
	}

	[Fact]
	public void AFailureIsShownAndTheUserCanTryAgain()
	{
		List<(string Text, bool Succeeded)> shown = [];
		int runs = 0;
		using StringWriter output = new();

		bool succeeded = SetupCommand.RunWithResult(
			result =>
			{
				runs++;
				result.Write(runs == 1 ? "Claude Desktop runs." : "added.");

				return runs > 1;
			},
			(text, isSuccess) =>
			{
				shown.Add((text, isSuccess));

				return isSuccess is false;
			},
			output);

		Assert.True(succeeded);
		Assert.Equal([("Claude Desktop runs.", false), ("added.", true)], shown);
	}

	[Theory]
	[InlineData(@"C:\Tools\TylerWarner.InventorMcp.Server.exe", @"C:\Tools\TylerWarner.InventorMcp.Server.exe")]
	[InlineData(@"D:\dotnet\dotnet.exe", @"D:\dotnet\dotnet.exe")]
	[InlineData(@"C:\Tools\tylerwarner-inventor-mcp.exe", @"C:\Program Files\dotnet\dotnet.exe")]
	public void TheProgramOfAnInstalledToolIsDotnet(string processPath, string expected) =>
		Assert.Equal(expected, ServerCommand.Program(processPath, @"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.0\"));

	[Fact]
	public void OnlyTheSetupVerbsAreSetupCommands()
	{
		Assert.True(SetupCommand.Matches(["register"]));
		Assert.True(SetupCommand.Matches(["unregister", "all"]));
		Assert.True(SetupCommand.Matches(["install"]));
		Assert.True(SetupCommand.Matches(["uninstall"]));
		Assert.False(SetupCommand.Matches([]));
		Assert.False(SetupCommand.Matches(["--register"]));
	}

	[DllImport("kernel32.dll")]
	private static extern uint GetConsoleOutputCP();

	[DllImport("kernel32.dll")]
	private static extern bool SetConsoleOutputCP(uint codePage);

	private static string? CommandOf(string? json, string name) =>
		(string?)JsonNode.Parse(json!)!["mcpServers"]![name]?["command"];

	/// <summary>
	/// 	The answer of <c>claude mcp get</c> for an entry of this setup with an old path of .NET.
	/// </summary>
	private static string OldCodeEntry(params string[] variables) =>
		$"{ServerIdentity.Name}:\n  Type: stdio\n  Command: C:\\old\\dotnet.exe\n  Args: {ServerDll}\n  Environment:\n"
		+ string.Concat(variables.Select(static variable => $"    {variable}\n"))
		+ $"\nTo remove this server, run: claude mcp remove {ServerIdentity.Name} -s user\n";

	private sealed class FakeClaude(string? existing)
	{
		public List<IReadOnlyList<string>> Changes { get; } = [];

		public (int ExitCode, string Output) Run(IReadOnlyList<string> arguments)
		{
			if (arguments[1] == "get")
				return existing is null ? (1, "No MCP server found.") : (0, existing);

			Changes.Add(arguments);

			return (0, string.Empty);
		}
	}
}
