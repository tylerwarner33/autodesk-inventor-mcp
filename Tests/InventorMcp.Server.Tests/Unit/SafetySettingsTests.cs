using InventorMcp.Server.Services;

namespace InventorMcp.Server.Tests.Unit;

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
		string? oldConfirm = null,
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
				SafetySettings.OldConfirmVariable => oldConfirm,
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
		string defaultText = new StreamReader(typeof(SafetySettings).Assembly.GetManifestResourceStream("InventorMcp.Server.ToolSettings.json")!).ReadToEnd();

		SafetySettings settings = SafetySettings.Create(defaultText, null, null, static _ => null, SafetyPolicy.None);

		Assert.False(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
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
	[InlineData("""{ "tools": "readonly" }""", "line 1")]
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
	public void ProblemInTheLocalFileNamesTheLineOfTheKey()
	{
		SafetySettings settings = Create(local: "{\n\t\"confirmWriteTools\": false,\n\t\"tools\": \"readonly\"\n}");

		Assert.Contains(settings.Problems, static problem => problem.Contains("line 3", StringComparison.Ordinal));
		// The wrong value is ignored, and the problem turns the confirmation on although the file says false.
		Assert.False(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
	}

	[Fact]
	public void LocalFileThatCannotBeReadAsksBeforeEachWrite()
	{
		SafetySettings settings = Create(confirm: "false", readError: "The file is in use.");

		Assert.True(settings.ConfirmWriteTools);
		Assert.True(settings.LocalFileProblem);
	}

	[Theory]
	[InlineData("readonly", null)]
	[InlineData(null, "yes")]
	public void ProblemInAVariableKeepsTheToolsAndAsksBeforeEachWrite(string? tools, string? confirm)
	{
		SafetySettings settings = Create(local: """{ "confirmWriteTools": false }""", tools: tools, confirm: confirm);

		Assert.False(settings.ReadOnlyTools);
		Assert.True(settings.ConfirmWriteTools);
		Assert.False(settings.LocalFileProblem);
		_ = Assert.Single(settings.Problems);
	}

	[Fact]
	public void OldVariableNameStillWorksWithAWarning()
	{
		SafetySettings settings = Create(oldConfirm: "false");

		Assert.False(settings.ConfirmWriteTools);
		Assert.Empty(settings.Problems);
		Assert.Contains(settings.Warnings, static warning => warning.Contains(SafetySettings.ConfirmVariable, StringComparison.Ordinal));
	}

	[Fact]
	public void NewVariableNameWinsOverTheOldName()
	{
		SafetySettings settings = Create(confirm: "true", oldConfirm: "false");

		Assert.True(settings.ConfirmWriteTools);
		Assert.Empty(settings.Warnings);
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
}
