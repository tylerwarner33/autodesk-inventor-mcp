using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The four layers of the safety settings: the shared default, the user's file, the variables, and the policy lock.
/// </summary>
[Trait("Level", "Unit")]
public sealed class SafetySettingsTests
{
	private const string Default = """
		// The shared default.
		{
			"tools": "all",
			"confirmWriteTools": true
		}
		""";

	private static SafetySettings Create(
		string? local = null,
		string? tools = null,
		string? confirm = null,
		SafetyPolicy? policy = null,
		string? readError = null) =>
		SafetySettings.Create(
			Default,
			local,
			readError,
			name => name switch
			{
				SafetySettings.ToolsVariable => tools,
				SafetySettings.ConfirmVariable => confirm,
				_ => null
			},
			policy ?? SafetyPolicy.None);

	[Fact]
	public void SharedDefaultOffersEveryToolAndAsksBeforeEachWrite()
	{
		SafetySettings settings = Create();

		Assert.False(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
		Assert.Empty(settings.Problems);
	}

	[Fact]
	public void EmbeddedDefaultIsCorrect()
	{
		// The real embedded file, with no user file, no variable and no policy.
		string defaultText = new StreamReader(typeof(SafetySettings).Assembly.GetManifestResourceStream("TylerWarner.InventorMcp.Server.ToolSettings.json")!).ReadToEnd();

		SafetySettings settings = SafetySettings.Create(defaultText, null, null, static _ => null, SafetyPolicy.None);

		Assert.False(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
		Assert.True(settings.CheckForUpdates);
		Assert.Empty(settings.Problems);
	}

	[Fact]
	public void LocalFileReplacesOnlyItsOwnKeys()
	{
		SafetySettings settings = Create(local: """{ "confirmWriteTools": false }""");

		Assert.False(settings.ReadOnlyTools);
		Assert.False(settings.ConfirmWriteTools);
		Assert.Empty(settings.Problems);
	}

	[Fact]
	public void LocalFileAllowsComments()
	{
		SafetySettings settings = Create(local: """
			// My own settings.
			{
				"tools": "read-only", // Only reads.
			}
			""");

		Assert.True(settings.ReadOnlyTools);
		Assert.Empty(settings.Problems);
	}

	[Fact]
	public void VariableReplacesTheLocalFile()
	{
		SafetySettings settings = Create(local: """{ "tools": "read-only", "confirmWriteTools": true }""", tools: "all", confirm: "false");

		Assert.False(settings.ReadOnlyTools);
		Assert.False(settings.ConfirmWriteTools);
	}

	[Theory]
	[InlineData("""{ "confirmWriteTools": "false" }""", "confirmWriteTools")]
	[InlineData("""{ "tool": "all" }""", "is not a setting")]
	[InlineData("""{ "tools": "all" """, "not valid JSON")]
	[InlineData("""[ "all" ]""", "one JSON object")]
	public void ProblemInTheLocalFileKeepsTheToolsAndAsksBeforeEachWrite(string local, string expected)
	{
		SafetySettings settings = Create(local: local);

		Assert.False(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
		Assert.True(settings.LocalFileProblem);
		Assert.Contains(settings.Problems, problem => problem.Contains(expected, StringComparison.Ordinal));
	}

	[Fact]
	public void UnknownToolsValueInTheLocalFileOffersOnlyTheReadOnlyTools()
	{
		SafetySettings settings = Create(local: """{ "tools": "readonly" }""");

		Assert.True(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
		Assert.True(settings.LocalFileProblem);
		Assert.Contains(settings.Problems, static problem => problem.Contains("line 1", StringComparison.Ordinal));
	}

	[Fact]
	public void ProblemInTheLocalFileNamesTheLineOfTheKey()
	{
		SafetySettings settings = Create(local: "{\n\t\"confirmWriteTools\": false,\n\t\"tools\": \"readonly\"\n}");

		Assert.Contains(settings.Problems, static problem => problem.Contains("line 3", StringComparison.Ordinal));
		// The wrong value selects the read-only tools, and the problem turns the confirmation on although the file says false.
		Assert.True(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
	}

	[Fact]
	public void ProblemNamesTheFileWithAVariableAndNotTheUserFolder()
	{
		SafetySettings settings = Create(local: """{ "tool": "all" }""");

		Assert.Contains(settings.Problems, static problem => problem.Contains(SafetySettings.LocalFileDisplayPath, StringComparison.Ordinal));
		Assert.DoesNotContain(settings.Problems, static problem => problem.Contains(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public void ReadErrorHasNoUserFolder()
	{
		string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TylerWarner", "InventorMcp", "ToolSettings.json");

		SafetySettings settings = Create(readError: $"Access to the path '{path}' is denied.");

		string problem = Assert.Single(settings.Problems);
		Assert.Contains("%LOCALAPPDATA%", problem, StringComparison.Ordinal);
		Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), problem, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void LocalFileThatCannotBeReadAsksBeforeEachWrite()
	{
		SafetySettings settings = Create(confirm: "false", readError: "The file is in use.");

		Assert.True(settings.ConfirmWriteTools);
		Assert.True(settings.LocalFileProblem);
	}

	[Fact]
	public void UnknownToolsVariableOffersOnlyTheReadOnlyTools()
	{
		SafetySettings settings = Create(local: """{ "confirmWriteTools": false }""", tools: "readonly");

		Assert.True(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
		Assert.False(settings.LocalFileProblem);
		_ = Assert.Single(settings.Problems);
	}

	[Fact]
	public void UnknownConfirmVariableKeepsTheToolsAndAsksBeforeEachWrite()
	{
		SafetySettings settings = Create(local: """{ "confirmWriteTools": false }""", confirm: "yes");

		Assert.False(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
		Assert.False(settings.LocalFileProblem);
		_ = Assert.Single(settings.Problems);
	}

	[Fact]
	public void OldVariableNameHasNoEffectOnTheValuesButIsAProblem()
	{
		SafetySettings settings = SafetySettings.Create(
			Default,
			null,
			null,
			static name => name == "INVENTORMCP_CONFIRM_RISKY_CALLS" ? "false" : null,
			SafetyPolicy.None);

		Assert.True(settings.ConfirmWriteTools);
		Assert.False(settings.ReadOnlyTools);
		string problem = Assert.Single(settings.Problems);
		Assert.Contains("INVENTORMCP_CONFIRM_RISKY_CALLS was removed in version 3.0.0 and has no effect now", problem, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("INVENTORMCP_CONFIRM_RISKY_CALLS")]
	[InlineData("INVENTORMCP_AUTOCLOSE_DIALOGS")]
	[InlineData("INVENTORMCP_ACCEPT_MIGRATION_DIALOG")]
	[InlineData("INVENTOR_MCP_RELEASES")]
	public void EachRemovedVariableThatIsStillSetIsAProblem(string removed)
	{
		SafetySettings settings = SafetySettings.Create(Default, null, null, name => name == removed ? "1" : null, SafetyPolicy.None);

		string problem = Assert.Single(settings.Problems);
		Assert.StartsWith(removed, problem, StringComparison.Ordinal);
	}

	[Fact]
	public void AlwaysAllowListAppliesWhenOnlyTheFilesDecide()
	{
		SafetySettings settings = Create(local: """{ "alwaysAllowTools": ["inventor_set_parameter", "inventor_set_parameter"] }""");

		Assert.True(settings.CanAlwaysAllow);
		Assert.Equal(["inventor_set_parameter"], settings.AlwaysAllowTools);
		Assert.Empty(settings.Problems);
	}

	[Theory]
	[InlineData("true")]
	[InlineData("false")]
	public void ConfirmVariableTurnsTheAlwaysAllowListOff(string confirm) =>
		Assert.False(Create(confirm: confirm).CanAlwaysAllow);

	[Fact]
	public void PolicyConfirmTurnsTheAlwaysAllowListOff() =>
		Assert.False(Create(policy: new SafetyPolicy(LocksReadOnly: false, LocksConfirm: true)).CanAlwaysAllow);

	[Theory]
	[InlineData("""{ "alwaysAllowTools": "inventor_stop" }""", "list of tool names")]
	[InlineData("""{ "alwaysAllowTools": ["Stop Inventor"] }""", "not a tool name")]
	public void ProblemInTheAlwaysAllowListAsksBeforeEachWrite(string local, string expected)
	{
		SafetySettings settings = Create(local: local);

		Assert.True(settings.ConfirmWriteTools);
		Assert.False(settings.CanAlwaysAllow);
		Assert.Empty(settings.AlwaysAllowTools);
		Assert.Contains(settings.Problems, problem => problem.Contains(expected, StringComparison.Ordinal));
	}

	[Fact]
	public void PolicyReadOnlyWinsOverAFileAndAVariable()
	{
		SafetySettings settings = Create(local: """{ "tools": "all" }""", tools: "all", policy: new SafetyPolicy(LocksReadOnly: true, LocksConfirm: false));

		Assert.True(settings.ReadOnlyTools);
	}

	[Fact]
	public void PolicyConfirmWinsOverAVariable()
	{
		SafetySettings settings = Create(confirm: "false", policy: new SafetyPolicy(LocksReadOnly: false, LocksConfirm: true));

		Assert.True(settings.ConfirmWriteTools);
	}

	[Fact]
	public void PolicyCannotMakeTheSettingsLessStrict()
	{
		SafetyPolicy policy = SafetyPolicy.Create([new PolicyValues("HKLM", Tools: "all", Confirm: 0)]);

		SafetySettings settings = Create(local: """{ "tools": "read-only" }""", policy: policy);

		Assert.True(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
	}

	[Fact]
	public void ProblemInThePolicySelectsTheStrictestSettings()
	{
		SafetyPolicy policy = SafetyPolicy.Create([new PolicyValues("HKLM", Tools: "readonly", Confirm: null)]);

		SafetySettings settings = Create(tools: "all", confirm: "false", policy: policy);

		Assert.True(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
		Assert.True(settings.PolicyProblem);
		Assert.Contains(settings.Problems, static problem => problem.Contains("IT department", StringComparison.Ordinal));
	}

	[Theory]
	[InlineData("read-only", null, true, false)]
	[InlineData(" Read-Only ", 1, true, true)]
	[InlineData("all", 1, false, true)]
	[InlineData(null, 0, false, false)]
	public void PolicyValuesLockOnlyTheStricterSetting(string? tools, int? confirm, bool locksReadOnly, bool locksConfirm)
	{
		SafetyPolicy policy = SafetyPolicy.Create([new PolicyValues("HKCU", tools, confirm)]);

		Assert.Null(policy.Problem);
		Assert.Equal(locksReadOnly, policy.LocksReadOnly);
		Assert.Equal(locksConfirm, policy.LocksConfirm);
	}

	[Fact]
	public void StricterPolicyOfTheMachineOrTheUserWins()
	{
		SafetyPolicy policy = SafetyPolicy.Create([new PolicyValues("HKLM", Tools: "all", Confirm: 1), new PolicyValues("HKCU", Tools: "read-only", Confirm: 0)]);

		Assert.True(policy.LocksReadOnly);
		Assert.True(policy.LocksConfirm);
	}

	[Theory]
	[InlineData(2)]
	[InlineData("1")]
	public void PolicyConfirmThatIsNotADwordOfZeroOrOneIsAProblem(object confirm)
	{
		SafetyPolicy policy = SafetyPolicy.Create([new PolicyValues("HKLM", Tools: null, confirm)]);

		Assert.NotNull(policy.Problem);
		Assert.True(policy.LocksReadOnly);
		Assert.True(policy.LocksConfirm);
	}

	[Theory]
	[InlineData(null, null, true)]
	[InlineData("""{ "checkForUpdates": false }""", null, false)]
	[InlineData("""{ "checkForUpdates": false }""", "true", true)]
	[InlineData(null, " False ", false)]
	public void VariableAndFileTurnTheUpdateCheckOff(string? local, string? variable, bool expected)
	{
		SafetySettings settings = CreateForUpdates(local, variable);

		Assert.Empty(settings.Problems);
		Assert.Equal(expected, settings.CheckForUpdates);
	}

	[Theory]
	[InlineData("""{ "checkForUpdates": "false" }""", null)]
	[InlineData("""{ "checkForUpdate": false }""", null)]
	[InlineData("""{ "checkForUpdates": false """, null)]
	[InlineData(null, "no")]
	public void WrongValueTurnsTheUpdateCheckOff(string? local, string? variable)
	{
		SafetySettings settings = CreateForUpdates(local, variable);

		_ = Assert.Single(settings.Problems);
		Assert.False(settings.CheckForUpdates);
	}

	private static SafetySettings CreateForUpdates(string? local, string? variable) => SafetySettings.Create(
		"""{ "tools": "all", "confirmWriteTools": true, "checkForUpdates": true }""",
		local,
		localReadError: null,
		name => name == SafetySettings.CheckForUpdatesVariable ? variable : null,
		SafetyPolicy.None);
}
