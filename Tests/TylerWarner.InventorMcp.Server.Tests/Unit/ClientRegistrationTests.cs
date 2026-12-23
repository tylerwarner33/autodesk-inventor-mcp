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
	private const string OtherEntry = $$"""{ "theme": "dark", "mcpServers": { "other": { "command": "C:\\O'Neil\\é.exe" }, "{{ServerIdentity.Name}}": { "command": "dotnet" } } }""";

	private readonly string _folder = Directory.CreateTempSubdirectory("inventor-mcp-setup-").FullName;

	private string ConfigPath => Path.Combine(_folder, "claude_desktop_config.json");

	public void Dispose() => Directory.Delete(_folder, recursive: true);

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("{}")]
	public void DesktopEntryIsAddedToAnEmptyFile(string? json)
	{
		(string? text, RegistrationOutcome outcome) = ClaudeDesktopConfig.Register(json, ServerPath, force: false);

		Assert.Equal(RegistrationOutcome.Added, outcome);
		Assert.Equal(ServerPath, CommandOf(text, ServerIdentity.Name));
	}

	[Fact]
	public void DesktopEntryOfThisServerDoesNotChange()
	{
		(string? text, _) = ClaudeDesktopConfig.Register(null, ServerPath, force: false);

		Assert.Equal((null, RegistrationOutcome.AlreadyRegistered), ClaudeDesktopConfig.Register(text, ServerPath, force: false));
	}

	[Fact]
	public void DesktopEntryOfAnotherCommandStaysWithoutForce()
	{
		Assert.Equal((null, RegistrationOutcome.KeptOther), ClaudeDesktopConfig.Register(OtherEntry, ServerPath, force: false));
		Assert.Equal((null, RegistrationOutcome.KeptOther), ClaudeDesktopConfig.Unregister(OtherEntry, ServerPath, force: false));
	}

	[Fact]
	public void ForceReplacesOnlyTheEntryOfThisServer()
	{
		(string? text, RegistrationOutcome outcome) = ClaudeDesktopConfig.Register(OtherEntry, ServerPath, force: true);

		Assert.Equal(RegistrationOutcome.Replaced, outcome);
		Assert.Equal(ServerPath, CommandOf(text, ServerIdentity.Name));
		Assert.Equal(@"C:\O'Neil\é.exe", CommandOf(text, "other"));
		Assert.Contains("O'Neil", text, StringComparison.Ordinal);
		Assert.Equal("dark", (string?)JsonNode.Parse(text!)!["theme"]);
	}

	[Fact]
	public void DesktopEntryIsRemovedAndTheOthersStay()
	{
		(string? registered, _) = ClaudeDesktopConfig.Register(OtherEntry, ServerPath, force: true);
		(string? text, RegistrationOutcome outcome) = ClaudeDesktopConfig.Unregister(registered, ServerPath, force: false);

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
		Assert.ThrowsAny<JsonException>(() => ClaudeDesktopConfig.Register(json, ServerPath, force: true));

	[Fact]
	public void DesktopFileIsReplacedAndTheOldOneIsKept()
	{
		File.WriteAllText(ConfigPath, OtherEntry);

		RegistrationOutcome outcome = new ClaudeDesktopClient(ConfigPath, static () => false).Register(ServerPath, force: true);

		Assert.Equal(RegistrationOutcome.Replaced, outcome);
		Assert.Equal(ServerPath, CommandOf(File.ReadAllText(ConfigPath), ServerIdentity.Name));
		Assert.Equal(OtherEntry, File.ReadAllText(ConfigPath + ".bak"));
		Assert.False(File.Exists(ConfigPath + ".tmp"));
	}

	[Fact]
	public void DesktopFileDoesNotChangeWhileClaudeDesktopRuns()
	{
		File.WriteAllText(ConfigPath, "{}");

		_ = Assert.Throws<InvalidOperationException>(() => new ClaudeDesktopClient(ConfigPath, static () => true).Register(ServerPath, force: false));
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

		Assert.Equal(RegistrationOutcome.Added, new ClaudeCodeClient(claude.Run).Register(ServerPath, force: false));
		Assert.Equal(["mcp", "add", "--scope", "user", ServerIdentity.Name, "--", ServerPath], claude.Changes.Single());
	}

	[Fact]
	public void CodeEntryOfAnotherCommandNeedsForce()
	{
		FakeClaude claude = new(existing: "Command: dotnet");
		ClaudeCodeClient client = new(claude.Run);

		Assert.Equal(RegistrationOutcome.KeptOther, client.Register(ServerPath, force: false));
		Assert.Equal(RegistrationOutcome.KeptOther, client.Unregister(ServerPath, force: false));
		Assert.Empty(claude.Changes);

		Assert.Equal(RegistrationOutcome.Replaced, client.Register(ServerPath, force: true));
		Assert.Equal(["remove", "add"], claude.Changes.Select(static change => change[1]));
	}

	[Fact]
	public void CodeEntryOfThisServerIsKnownAndRemoved()
	{
		FakeClaude claude = new(existing: $"Command: {ServerPath}");
		ClaudeCodeClient client = new(claude.Run);

		Assert.Equal(RegistrationOutcome.AlreadyRegistered, client.Register(ServerPath, force: false));
		Assert.Empty(claude.Changes);
		Assert.Equal(RegistrationOutcome.Removed, client.Unregister(ServerPath, force: false));
		_ = Assert.Single(claude.Changes);
	}

	[Fact]
	public void FailedClaudeCommandIsReported()
	{
		ClaudeCodeClient client = new(static _ => (1, "no access"));

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => client.Register(ServerPath, force: false));
		Assert.Contains("no access", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void RemovalWithNoAnswerIsNotReportedAsNoEntry()
	{
		ClaudeCodeClient client = new(static _ => (-1, "No answer in 60 s."));

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => client.Unregister(ServerPath, force: false));
		Assert.Contains("No answer in 60 s.", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void RemovalOfAnEntryThatDoesNotExistChangesNothing()
	{
		FakeClaude claude = new(existing: null);

		Assert.Equal(RegistrationOutcome.NotRegistered, new ClaudeCodeClient(claude.Run).Unregister(ServerPath, force: false));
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

	[Fact]
	public void OnlyTheSetupVerbsAreSetupCommands()
	{
		Assert.True(SetupCommand.Matches(["register"]));
		Assert.True(SetupCommand.Matches(["unregister", "all"]));
		Assert.False(SetupCommand.Matches([]));
		Assert.False(SetupCommand.Matches(["--register"]));
	}

	[DllImport("kernel32.dll")]
	private static extern uint GetConsoleOutputCP();

	[DllImport("kernel32.dll")]
	private static extern bool SetConsoleOutputCP(uint codePage);

	private static string? CommandOf(string? json, string name) =>
		(string?)JsonNode.Parse(json!)!["mcpServers"]![name]?["command"];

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
