using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The server clicks only on a dialog type of the catalog, with the button that the settings give, and only when the
/// 	dialog has the buttons of the example that was read.
/// </summary>
[Trait("Level", "Unit")]
public sealed class DialogPolicyTests
{
	private const string ILogicTitle = "Error on line 16 in rule: Drawing_Test, in document: Test Drawing.idw";
	private const string WinFormsClass = "WindowsForms10.Window.8.app.0.22c9f37_r3_ad1";
	private const string CompileErrorTitle = "Rule Compile Errors in McpSecurityTest, in Part1";
	private const string TrustThisRule = "Assume that this external rule is safe";
	private const string TrustTheFolder = "Assume that all external rules in this folder are safe";

	private const string SecurityAlertText =
		"Security Alert\r\n---\r\niLogic has disabled a potentially harmful rule. (external rule \"McpSecurityTest\" running from " +
		"file \"Part1\")\r\n\r\nIf you trust the contents of this rule and would like to enable it on your machine, click Run the rule.";

	private static readonly string _defaultText = DefaultText();
	private static readonly DialogSettings _defaults = DialogSettings.Defaults;

	private const string UnhandledExceptionText =
		"Unhandled exception has occurred in a component in your application. If you click Continue, the application will " +
		"ignore this error and attempt to continue.\r\n\r\n";

	private const string DisposedObjectText =
		UnhandledExceptionText + "Cannot access a disposed object.\r\nObject name: 'DevExpress.XtraTab.XtraTabPage'.";

	[Fact]
	public void ILogicErrorWithOnlyOkCloses() =>
		Assert.True(ShouldClose(Dialog(ILogicTitle, WinFormsClass, Button("OK")), answersOn: true));

	[Fact]
	public void MessageBoxWithOnlyOkCloses() =>
		Assert.True(ShouldClose(Dialog("Autodesk Inventor", "#32770", Button("OK")), answersOn: true));

	[Fact]
	public void HiddenButtonsDoNotCount() =>
		Assert.True(ShouldClose(
			Dialog(ILogicTitle, WinFormsClass, Button("OK"), Button("Cancel", visible: false), Button("Apply", visible: false)),
			answersOn: true));

	[Fact]
	public void TitleBarButtonsDoNotCount() =>
		Assert.True(ShouldClose(
			Dialog("Autodesk Inventor", "#32770", Button("OK"), new DialogButton("Close", true, true, IsWindowFrame: true)),
			answersOn: true));

	[Fact]
	public void ScrollBarButtonsDoNotCount() =>
		Assert.True(ShouldClose(
			Dialog(ILogicTitle, WinFormsClass, Button("OK"), new DialogButton("Line up", true, true, IsWindowFrame: true), new DialogButton("Column right", true, true, IsWindowFrame: true)),
			answersOn: true));

	[Fact]
	public void DisabledButtonsDoNotCount() =>
		Assert.True(ShouldClose(
			Dialog("Autodesk Inventor", "#32770", Button("OK"), Button("Retry", enabled: false)),
			answersOn: true));

	[Fact]
	public void QuestionStaysOpen() =>
		Assert.False(ShouldClose(Dialog("Autodesk Inventor", "#32770", Button("Yes"), Button("No")), answersOn: true));

	[Fact]
	public void OkAndCancelStaysOpen() =>
		Assert.False(ShouldClose(Dialog("Autodesk Inventor", "#32770", Button("OK"), Button("Cancel")), answersOn: true));

	[Fact]
	public void UnknownTypeWithOnlyOkStaysOpen() =>
		Assert.False(ShouldClose(Dialog("Custom Tool Message", WinFormsClass, Button("OK")), answersOn: true));

	[Fact]
	public void SettingOffLeavesEveryDialogOpen() =>
		Assert.False(ShouldClose(Dialog(ILogicTitle, WinFormsClass, Button("OK")), answersOn: false));

	[Fact]
	public void UnreadDialogStaysOpen() =>
		Assert.False(ShouldClose(
			Dialog("Autodesk Inventor", "#32770", Button("OK")) with { ReadError = "The dialog did not answer within 2 s." },
			answersOn: true));

	[Fact]
	public void OkMustMatchExactly() =>
		Assert.False(ShouldClose(Dialog("Autodesk Inventor", "#32770", Button("OK to all")), answersOn: true));

	[Fact]
	public void MigrationDialogClosesWhenAccepted() =>
		Assert.True(ShouldClose(MigrationDialog(Button("OK"), Button("Cancel"), Button("Help")), answersOn: true, migrationOk: true));

	[Fact]
	public void MigrationDialogWithoutHelpClosesWhenAccepted() =>
		Assert.True(ShouldClose(MigrationDialog(Button("OK"), Button("Cancel")), answersOn: true, migrationOk: true));

	[Fact]
	public void MigrationDialogStaysOpenByDefault() =>
		Assert.False(ShouldClose(MigrationDialog(Button("OK"), Button("Cancel"), Button("Help")), answersOn: true));

	[Fact]
	public void MigrationDialogStaysOpenWhenAutoCloseIsOff() =>
		Assert.False(ShouldClose(MigrationDialog(Button("OK"), Button("Cancel"), Button("Help")), answersOn: false, migrationOk: true));

	[Fact]
	public void MigrationDialogWithoutCancelStaysOpen() =>
		Assert.False(ShouldClose(MigrationDialog(Button("OK"), Button("Help")), answersOn: true, migrationOk: true));

	[Fact]
	public void MigrationDialogWithAnUnknownButtonStaysOpen() =>
		Assert.False(ShouldClose(MigrationDialog(Button("OK"), Button("Cancel"), Button("Help"), Button("Do not ask again")), answersOn: true, migrationOk: true));

	[Fact]
	public void MigrationDialogWithNoButtonsReadStaysOpen() =>
		Assert.False(ShouldClose(MigrationDialog(), answersOn: true, migrationOk: true));

	[Fact]
	public void UnreadMigrationDialogStaysOpen() =>
		Assert.False(ShouldClose(
			MigrationDialog(Button("OK"), Button("Cancel")) with { ReadError = "The dialog did not answer within 2 s." },
			answersOn: true,
			migrationOk: true));

	[Fact]
	public void MigrationTitleOfADifferentClassIsNotTheMigrationDialog() =>
		Assert.False(ShouldClose(
			Dialog("Data Format Has Changed", WinFormsClass, Button("OK"), Button("Cancel")),
			answersOn: true,
			migrationOk: true));

	[Fact]
	public void AcceptingMigrationDoesNotCloseOtherQuestions() =>
		Assert.False(ShouldClose(Dialog("Autodesk Inventor", "#32770", Button("OK"), Button("Cancel")), answersOn: true, migrationOk: true));

	[Fact]
	public void DisposedObjectErrorClosesWithContinue()
	{
		DialogSnapshot dialog = DotNetErrorDialog(DisposedObjectText, Button("Details"), Button("Continue"));

		Assert.True(ShouldClose(dialog, answersOn: true));
		Assert.Equal("Continue", DialogPolicy.ButtonToClick(dialog, _defaults));
	}

	[Fact]
	public void DisposedObjectErrorWithoutDetailsCloses() =>
		Assert.True(ShouldClose(DotNetErrorDialog(DisposedObjectText, Button("Continue")), answersOn: true));

	[Fact]
	public void DisposedObjectErrorStaysOpenWhenAutoCloseIsOff() =>
		Assert.False(ShouldClose(DotNetErrorDialog(DisposedObjectText, Button("Details"), Button("Continue")), answersOn: false));

	[Fact]
	public void DotNetErrorOfADifferentExceptionStaysOpen() =>
		Assert.False(ShouldClose(
			DotNetErrorDialog(UnhandledExceptionText + "Object reference not set to an instance of an object.", Button("Details"), Button("Continue")),
			answersOn: true));

	[Fact]
	public void DotNetErrorWithQuitStaysOpen() =>
		Assert.False(ShouldClose(DotNetErrorDialog(DisposedObjectText, Button("Details"), Button("Continue"), Button("Quit")), answersOn: true));

	[Fact]
	public void DotNetErrorWithoutContinueStaysOpen() =>
		Assert.False(ShouldClose(DotNetErrorDialog(DisposedObjectText, Button("Details")), answersOn: true));

	[Fact]
	public void UnreadDotNetErrorStaysOpen() =>
		Assert.False(ShouldClose(
			DotNetErrorDialog(DisposedObjectText, Button("Details"), Button("Continue")) with { ReadError = "The dialog did not answer within 2 s." },
			answersOn: true));

	[Fact]
	public void OtherTypesCloseWithOk() =>
		Assert.Equal("OK", DialogPolicy.ButtonToClick(Dialog(ILogicTitle, WinFormsClass, Button("OK")), _defaults));

	[Fact]
	public void CompileErrorWithOnlyOkCloses() =>
		Assert.True(ShouldClose(
			Dialog(CompileErrorTitle, WinFormsClass, Button("OK"), Button("", visible: false), Button("Apply", visible: false), Button("Cancel", visible: false)),
			answersOn: true));

	[Fact]
	public void SecurityAlertStaysOpenByDefault()
	{
		DialogSnapshot dialog = SecurityAlert(Button("Don't run the rule"), Button("Run the rule"), Button("Show details"));

		Assert.Equal("iLogicSecurityAlert", DialogPolicy.Classify(dialog));
		Assert.Null(DialogPolicy.ButtonToClick(dialog, _defaults));
	}

	[Theory]
	[InlineData("iLogicSecurityAlert", "Run the rule")]
	[InlineData("iLogicSecurityAlert", "Don't run the rule")]
	[InlineData("iLogicSecurityAdvisor", "OK")]
	public void SecurityDialogCannotBeSetToAButton(string type, string button)
	{
		DialogSettings settings = WithUserFile($$"""{ "{{type}}": "{{button}}" }""");

		Assert.Null(DialogPolicy.ButtonToClick(SecurityAlert(Button("Don't run the rule"), Button("Run the rule"), Button("Show details")), settings));
		Assert.Null(DialogPolicy.ButtonToClick(Advisor(Option(TrustThisRule, true), Option(TrustTheFolder, false)), settings));
		_ = Assert.Single(settings.Problems);
	}

	[Theory]
	[InlineData("Run the rule", false)]
	[InlineData("Always run", false)]
	[InlineData("Don't run the rule", true)]
	[InlineData("Show details", true)]
	public void OnlyAPersonRunsAFlaggedRule(string button, bool canClick) =>
		Assert.Equal(canClick, DialogPolicy.CanClick(SecurityAlert(Button("Don't run the rule"), Button("Run the rule"), Button("Show details")), button));

	[Theory]
	[InlineData("OK", false)]
	[InlineData("Security Options", false)]
	[InlineData("<< Back", true)]
	public void OnlyAPersonTrustsARule(string button, bool canClick) =>
		Assert.Equal(canClick, DialogPolicy.CanClick(Advisor(Option(TrustThisRule, true), Option(TrustTheFolder, false)), button));

	[Fact]
	public void OkIsPermittedOnlyWhenTheAlertOffersNoWayToRunTheRule()
	{
		Assert.True(DialogPolicy.CanClick(SecurityAlert(Button("Show details"), Button("OK")), "OK"));
		Assert.Empty(DialogPolicy.UserOnlyButtons(SecurityAlert(Button("Show details"), Button("OK"))));
		Assert.False(DialogPolicy.CanClick(SecurityAlert(Button("Run the rule"), Button("OK")), "OK"));
	}

	[Fact]
	public void OnlyAPersonSendsARuleToTheAssistantOfInventor2027() =>
		Assert.Equal(
			["Analyze with Autodesk Assistant", "Run the rule"],
			DialogPolicy.UserOnlyButtons(SecurityAlert(Button("Don't run the rule"), Button("Analyze with Autodesk Assistant"), Button("Run the rule"), Button("Show details"))));

	[Fact]
	public void RunTheRuleIsRefusedWhenTheAlertCouldNotBeRead() =>
		Assert.False(DialogPolicy.CanClick(new DialogSnapshot(0x1234, "Security Alert", "#32770", null, string.Empty, [], "The dialog did not answer within 2 s."), "Run the rule"));

	[Fact]
	public void OtherDialogsCanBeClickedAfterTheUserChose()
	{
		Assert.True(DialogPolicy.CanClick(MigrationDialog(Button("OK"), Button("Cancel")), "OK"));
		Assert.True(DialogPolicy.CanClick(Dialog("Not in the catalog", WinFormsClass, Button("Yes"), Button("No")), "Yes"));
		Assert.Empty(DialogPolicy.UserOnlyButtons(MigrationDialog(Button("OK"), Button("Cancel"))));
	}

	[Fact]
	public void BlockedMessageSaysWhichButtonsAreForTheUser()
	{
		Assert.Contains(
			"Only the user can click 'Run the rule'",
			BridgeClient.BlockedByDialog(SecurityAlert(Button("Don't run the rule"), Button("Run the rule"), Button("Show details"))).Message);
		Assert.DoesNotContain("Only the user can click", BridgeClient.BlockedByDialog(MigrationDialog(Button("OK"), Button("Cancel"))).Message);
	}

	[Fact]
	public void SecurityAlertWithoutItsMessageIsAMessageBox() =>
		Assert.Equal("messageBox", DialogPolicy.Classify(new DialogSnapshot(0x1234, "Security Alert", "#32770", "Win32", "A certificate expired.", [Button("OK")])));

	[Fact]
	public void VaultLogInIsClassified() =>
		Assert.Equal(DialogPolicy.VaultLogInType, DialogPolicy.Classify(VaultLogIn()));

	[Fact]
	public void VaultLogInStaysOpen() =>
		Assert.Null(DialogPolicy.ButtonToClick(VaultLogIn(), _defaults));

	[Fact]
	public void VaultLogInCannotBeSetToAButton()
	{
		DialogSettings settings = WithUserFile("""{ "vaultLogIn": "Open" }""");

		Assert.Null(DialogPolicy.ButtonToClick(VaultLogIn(), settings));
		_ = Assert.Single(settings.Problems);
	}

	[Fact]
	public void DownloadProgressIsClassified() =>
		Assert.Equal(DialogPolicy.VaultDownloadProgressType, DialogPolicy.Classify(DownloadProgress()));

	[Fact]
	public void DownloadProgressWaitsByDefaultWithNoClick()
	{
		Assert.True(DialogPolicy.ShouldWait(DownloadProgress(), _defaults));
		Assert.Null(DialogPolicy.ButtonToClick(DownloadProgress(), _defaults));
	}

	[Fact]
	public void DownloadProgressSetToAskNeedsAPerson()
	{
		DialogSettings settings = WithUserFile("""{ "vaultDownloadProgress": "Ask" }""");

		Assert.False(DialogPolicy.ShouldWait(DownloadProgress(), settings));
		Assert.Null(DialogPolicy.ButtonToClick(DownloadProgress(), settings));
	}

	[Fact]
	public void DownloadProgressCannotBeSetToCancel()
	{
		DialogSettings settings = WithUserFile("""{ "vaultDownloadProgress": "Cancel" }""");

		Assert.False(DialogPolicy.ShouldWait(DownloadProgress(), settings));
		Assert.Null(DialogPolicy.ButtonToClick(DownloadProgress(), settings));
		_ = Assert.Single(settings.Problems);
	}

	[Fact]
	public void DownloadProgressWithAnotherButtonNeedsAPerson() =>
		Assert.False(DialogPolicy.ShouldWait(DownloadProgress(Button("Cancel"), Button("Retry")), _defaults));

	[Fact]
	public void DownloadProgressStaysOpenWhenItsEntryIsAsk() =>
		Assert.False(DialogPolicy.ShouldWait(DownloadProgress(), WithUserFile($$"""{ "{{DialogPolicy.VaultDownloadProgressType}}": "Ask" }""")));

	[Fact]
	public void LogInWithoutAVaultFieldIsNotVault() =>
		Assert.Null(DialogPolicy.Classify(new DialogSnapshot(0x1234, "Log In", "WindowsForms10.Window.8.app.0.ffc8c_r3_ad1", "WinForm", "User Name:", [Button("OK")])));

	[Fact]
	public void AdvisorStaysOpenByDefault() =>
		Assert.Null(DialogPolicy.ButtonToClick(Advisor(Option(TrustThisRule, true), Option(TrustTheFolder, false)), _defaults));

	[Fact]
	public void ConsequenceOfEachClickIsReported()
	{
		Assert.Contains("this release's format", DialogPolicy.ClickConsequence("migration", "OK"));
		Assert.Equal(string.Empty, DialogPolicy.ClickConsequence("iLogicError", "OK"));
	}

	[Theory]
	[InlineData(ILogicTitle, WinFormsClass, "iLogicError")]
	[InlineData("Data Format Has Changed", "#32770", "migration")]
	[InlineData("Data Format Has Changed", WinFormsClass, null)]
	[InlineData("Microsoft .NET", WinFormsClass, "dotNetDisposedObjectError")]
	[InlineData("Microsoft .NET", "#32770", "messageBox")]
	[InlineData("Autodesk Inventor", "#32770", "messageBox")]
	[InlineData("iLogic Security Alert", WinFormsClass, null)]
	[InlineData(CompileErrorTitle, WinFormsClass, "iLogicCompileError")]
	[InlineData(CompileErrorTitle, "#32770", "messageBox")]
	[InlineData("iLogic Security Advisor", WinFormsClass, "iLogicSecurityAdvisor")]
	[InlineData("Security Alert", "#32770", "messageBox")]
	[InlineData("Error in rule", WinFormsClass, null)]
	public void ClassifiesFromTheCatalog(string title, string className, string? expected) =>
		Assert.Equal(expected, DialogPolicy.Classify(Dialog(title, className)));

	/// <summary>
	/// 	The embedded defaults with a user file: <paramref name="answersOn"/> false sets every type to "Ask", and
	/// 	<paramref name="migrationOk"/> sets the migration dialog to OK.
	/// </summary>
	private static bool ShouldClose(DialogSnapshot dialog, bool answersOn, bool migrationOk = false)
	{
		IEnumerable<string> entries = answersOn
			? migrationOk ? [$"\"{DialogPolicy.MigrationType}\": \"OK\""] : []
			: DialogPolicy.Choices.Keys.Select(static type => $"\"{type}\": \"Ask\"");

		return DialogPolicy.ShouldClose(dialog, WithUserFile($"{{ {string.Join(", ", entries)} }}"));
	}

	private static DialogSettings WithUserFile(string userText) => DialogSettings.Create(_defaultText, userText);

	private static string DefaultText()
	{
		using Stream stream = typeof(DialogSettings).Assembly.GetManifestResourceStream("TylerWarner.InventorMcp.Server.DialogSettings.json")!;
		using StreamReader reader = new(stream);

		return reader.ReadToEnd();
	}

	private static DialogSnapshot Dialog(string title, string className, params DialogButton[] buttons) =>
		new(0x1234, title, className, "WinForm", "Text", buttons);

	/// <summary>
	/// 	Inventor's migration dialog as the Win32 read returns it. See .agents/rules/dialogs.md.
	/// </summary>
	private static DialogSnapshot MigrationDialog(params DialogButton[] buttons) =>
		new(0x1234, "Data Format Has Changed", "#32770", "Win32", "The data format of the following files was migrated to the current release.", buttons);

	/// <summary>
	/// 	The .NET error dialog as the server log recorded it. See .agents/rules/dialogs.md.
	/// </summary>
	private static DialogSnapshot DotNetErrorDialog(string text, params DialogButton[] buttons) =>
		new(0x1234, "Microsoft .NET", "WindowsForms10.Window.8.app.0.ffc8c_r3_ad1", "WinForm", text, buttons);

	/// <summary>
	/// 	The iLogic Security Alert as the server read it on Inventor 2027. See .agents/rules/dialogs.md.
	/// </summary>
	private static DialogSnapshot SecurityAlert(params DialogButton[] buttons) =>
		new(0x1234, "Security Alert", "#32770", "Win32", SecurityAlertText, buttons);

	/// <summary>
	/// 	The iLogic Security Advisor as the server read it on Inventor 2027, with the options the read missed then.
	/// </summary>
	private static DialogSnapshot Advisor(params DialogOption[] options) => new(
		0x1234,
		"iLogic Security Advisor",
		WinFormsClass,
		"WinForm",
		"In the future:\r\n---\r\nTo change  these options later:",
		[Button("Security Options"), Button("OK"), Button("<< Back"), Button("")],
		Choices: options);

	private static DialogOption Option(string name, bool selected) => new(name, "radio button", selected);

	private static DialogButton Button(string name, bool visible = true, bool enabled = true) => new(name, visible, enabled);

	/// <summary>
	/// 	The text and the buttons as read on Inventor 2026, with no user or server name.
	/// </summary>
	private static DialogSnapshot VaultLogIn() => new(
		0x1234,
		"Log In",
		"WindowsForms10.Window.8.app.0.ffc8c_r3_ad1",
		"WinForm",
		"User Name:\r\n---\r\nPassword:\r\n---\r\nServer:\r\n---\r\nVault:\r\n---\r\n[password field]\r\n---\r\nAuthentication:",
		[Button("Open"), Button("<<"), Button("Help"), Button("Cancel")]);

	/// <summary>
	/// 	The dialog as the server log recorded it on Inventor 2025.4, after a project switch.
	/// 	See .agents/rules/dialogs.md.
	/// </summary>
	private static DialogSnapshot DownloadProgress(params DialogButton[] buttons) => new(
		0x1234,
		"Download progress",
		"WindowsForms10.Window.8.app.0.6fbc03_r3_ad1",
		"WinForm",
		"Preparing Files",
		buttons is [] ? [Button("Cancel")] : buttons);
}
