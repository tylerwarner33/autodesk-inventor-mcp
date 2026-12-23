using System.Text.RegularExpressions;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Decides which dialogs the server may close without a person, and with which button.
/// </summary>
/// <remarks>
/// 	A click is a user decision, so the server clicks only on a dialog type of the catalog, with the button that
/// 	<c>DialogSettings.json</c> sets for that type, and only when the dialog has exactly the buttons of the example that
/// 	was read. Any other button makes it a dialog the server has not read, so it stays open.
/// 	Add a dialog type to the catalog only after a real example was read, and add its entry to
/// 	<c>DialogSettings.json</c>.
/// 	See <c>.agents/rules/dialogs.md</c>.
/// </remarks>
internal static partial class DialogPolicy
{
	/// <summary>
	/// 	The iLogic error dialog, after a rule throws.
	/// </summary>
	public const string ILogicErrorType = "iLogicError";

	/// <summary>
	/// 	The iLogic dialog for a rule that does not compile.
	/// </summary>
	public const string ILogicCompileErrorType = "iLogicCompileError";

	/// <summary>
	/// 	A Win32 message box.
	/// </summary>
	public const string MessageBoxType = "messageBox";

	/// <summary>
	/// 	The .NET dialog for an unhandled exception in a Windows Forms component, for a disposed object.
	/// </summary>
	public const string DotNetErrorType = "dotNetDisposedObjectError";

	/// <summary>
	/// 	Inventor's migration dialog.
	/// </summary>
	public const string MigrationType = "migration";

	/// <summary>
	/// 	The iLogic Security Alert for a rule that iLogic detects to be potentially unsafe.
	/// 	Only a person allows the rule, so no setting answers it. See <see cref="CanClick"/>.
	/// </summary>
	public const string SecurityAlertType = "iLogicSecurityAlert";

	/// <summary>
	/// 	The iLogic Security Advisor, which comes after "Run the rule" in the Security Alert.
	/// 	Only a person trusts the rule, so no setting answers it. See <see cref="CanClick"/>.
	/// </summary>
	public const string SecurityAdvisorType = "iLogicSecurityAdvisor";

	/// <summary>
	/// 	The Vault "Log In" dialog, which can hold Inventor while it starts. It asks for a password, so only a person
	/// 	answers it.
	/// </summary>
	public const string VaultLogInType = "vaultLogIn";

	/// <summary>
	/// 	The Vault "Download progress" dialog, ex. after a project switch starts a workspace download.
	/// 	It closes by itself when the download ends, and its only button is Cancel.
	/// </summary>
	public const string VaultDownloadProgressType = "vaultDownloadProgress";

	/// <summary>
	/// 	The value of <c>DialogSettings.json</c> that keeps the call waiting until the dialog closes by itself.
	/// 	It is not a button, so the server clicks nothing.
	/// </summary>
	public const string WaitValue = "Wait";

	/// <summary>
	/// 	The OK button.
	/// </summary>
	public const string OkButton = "OK";

	/// <summary>
	/// 	The button of the .NET error dialog that ignores the exception.
	/// </summary>
	public const string ContinueButton = "Continue";

	/// <summary>
	/// 	The button of the Security Alert that runs the rule.
	/// </summary>
	public const string RunRuleButton = "Run the rule";

	/// <summary>
	/// 	The button of the Security Alert that disables the rule.
	/// </summary>
	public const string DontRunRuleButton = "Don't run the rule";

	private const string Win32DialogClass = "#32770";
	private const string WinFormsClassPrefix = "WindowsForms10.";
	private const string MigrationTitle = "Data Format Has Changed";
	private const string MigrationCancelButton = "Cancel";
	private const string MigrationHelpButton = "Help";
	private const string DotNetErrorTitle = "Microsoft .NET";
	private const string DotNetErrorDetailsButton = "Details";
	private const string DisposedObjectMessage = "Cannot access a disposed object.";
	private const string SecurityAlertTitle = "Security Alert";
	private const string SecurityAlertMessage = "iLogic has disabled a potentially harmful rule.";
	private const string SecurityAdvisorTitle = "iLogic Security Advisor";
	private const string VaultLogInTitle = "Log In";
	private const string VaultLogInField = "Vault:";
	private const string VaultDownloadProgressTitle = "Download progress";
	private const string CancelButton = "Cancel";

	/// <summary>
	/// 	The buttons of the iLogic security dialogs that neither run nor trust a rule.
	/// </summary>
	private static readonly Dictionary<string, string[]> _securityButtons = new(StringComparer.Ordinal)
	{
		[SecurityAlertType] = [DontRunRuleButton, "Show details", "Hide details"],
		[SecurityAdvisorType] = ["<< Back"]
	};

	/// <summary>
	/// 	The buttons that <c>DialogSettings.json</c> may name for each dialog type, apart from "Ask".
	/// </summary>
	public static IReadOnlyDictionary<string, IReadOnlyList<string>> Choices { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
	{
		[ILogicErrorType] = [OkButton],
		[ILogicCompileErrorType] = [OkButton],
		[MessageBoxType] = [OkButton],
		[DotNetErrorType] = [ContinueButton],
		[MigrationType] = [OkButton],
		// No button: iLogic asks a person if a flagged rule is safe, so the server never answers.
		[SecurityAlertType] = [],
		[SecurityAdvisorType] = [],
		// No button: the server never signs in for the user.
		[VaultLogInType] = [],
		// Not a button: the server waits, and never clicks Cancel, which stops the download.
		[VaultDownloadProgressType] = [WaitValue]
	};

	/// <summary>
	/// 	Names the dialog type from the catalog.
	/// </summary>
	/// <param name="dialog">
	/// 	The dialog.
	/// </param>
	/// <returns>
	/// 	A key of <see cref="Choices"/>, the same as the entry in <c>DialogSettings.json</c>, or null for a type that is
	/// 	not in the catalog.
	/// </returns>
	public static string? Classify(DialogSnapshot dialog)
	{
		bool isWinForms = dialog.ClassName.StartsWith(WinFormsClassPrefix, StringComparison.Ordinal);
		bool isWin32 = dialog.ClassName == Win32DialogClass;

		if (ILogicErrorTitle().IsMatch(dialog.Title))
			return ILogicErrorType;

		if (isWinForms && ILogicCompileErrorTitle().IsMatch(dialog.Title))
			return ILogicCompileErrorType;

		if (isWinForms && dialog.Title == SecurityAdvisorTitle)
			return SecurityAdvisorType;

		if (isWinForms && dialog.Title == DotNetErrorTitle)
			return DotNetErrorType;

		if (isWinForms && dialog.Title == VaultLogInTitle && dialog.Text.Contains(VaultLogInField, StringComparison.Ordinal))
			return VaultLogInType;

		// The text changes while the download runs (ex. "Preparing Files"), so only the title matches.
		if (isWinForms && dialog.Title == VaultDownloadProgressTitle)
			return VaultDownloadProgressType;

		if (isWin32 && dialog.Title == MigrationTitle)
			return MigrationType;

		// The Security Alert is a task dialog, which has the class of a message box.
		if (isWin32 && dialog.Title == SecurityAlertTitle && dialog.Text.Contains(SecurityAlertMessage, StringComparison.Ordinal))
			return SecurityAlertType;

		if (isWin32)
			return MessageBoxType;

		return null;
	}

	/// <summary>
	/// 	Names the button that the server clicks on the dialog.
	/// </summary>
	/// <param name="dialog">
	/// 	The dialog.
	/// </param>
	/// <param name="settings">
	/// 	The settings, normally <see cref="DialogSettings.Load"/>.
	/// </param>
	/// <returns>
	/// 	The button, or null to leave the dialog for a person.
	/// </returns>
	public static string? ButtonToClick(DialogSnapshot dialog, DialogSettings settings)
	{
		if (dialog.ReadError is not null || Classify(dialog) is not string type || settings.ButtonFor(type) is not string button)
			return null;

		if (button == WaitValue)
			return null;

		IReadOnlyList<string> buttons = dialog.GetClickableButtons();

		bool asRead = type switch
		{
			MigrationType => HasOnly(buttons, [OkButton, MigrationCancelButton], [MigrationHelpButton]),
			DotNetErrorType => dialog.Text.Contains(DisposedObjectMessage, StringComparison.Ordinal)
				&& HasOnly(buttons, [ContinueButton], [DotNetErrorDetailsButton]),
			_ => buttons is [OkButton]
		};

		return asRead ? button : null;
	}

	/// <summary>
	/// 	True when <c>inventor_dialog_click</c> may click the button after the user chose it.
	/// </summary>
	/// <remarks>
	/// 	False for each button of the iLogic security dialogs that can run or trust a rule, so only a person at the dialog
	/// 	can do that. The list has the permitted buttons, so a button that a later release adds is refused.
	/// 	"Run the rule" is refused on every dialog, because a dialog whose text could not be read has a different type.
	/// </remarks>
	/// <param name="dialog">
	/// 	The dialog.
	/// </param>
	/// <param name="button">
	/// 	The button text.
	/// </param>
	public static bool CanClick(DialogSnapshot dialog, string button) =>
		button != RunRuleButton
		&& (Classify(dialog) is not string type
			|| _securityButtons.TryGetValue(type, out string[]? permitted) is false
			|| permitted.Contains(button)
			|| (type == SecurityAlertType && button == OkButton && OnlySaysThatTheRuleIsDisabled(dialog)));

	/// <summary>
	/// 	True for the alert of a file that was never saved, which offers no way to run the rule, so OK only closes it.
	/// </summary>
	private static bool OnlySaysThatTheRuleIsDisabled(DialogSnapshot dialog) =>
		dialog.ReadError is null && dialog.Buttons.Any(button => button.Name == RunRuleButton) is false;

	/// <summary>
	/// 	The visible buttons of the dialog that <see cref="CanClick"/> leaves to a person.
	/// </summary>
	public static IReadOnlyList<string> UserOnlyButtons(DialogSnapshot dialog) =>
		[.. dialog.GetClickableButtons().Where(button => button.Length > 0 && CanClick(dialog, button) is false)];

	/// <summary>
	/// 	True when the server clicks a button of the dialog.
	/// </summary>
	public static bool ShouldClose(DialogSnapshot dialog, DialogSettings settings) => ButtonToClick(dialog, settings) is not null;

	/// <summary>
	/// 	True when the server keeps the call waiting until the dialog closes by itself.
	/// </summary>
	/// <remarks>
	/// 	Only a progress dialog of the catalog, set to <see cref="WaitValue"/>, with only the Cancel button of the
	/// 	example that was read.
	/// 	Any other button makes it a dialog the server has not read, so it needs a person.
	/// </remarks>
	/// <param name="dialog">
	/// 	The dialog.
	/// </param>
	/// <param name="settings">
	/// 	The settings, normally <see cref="DialogSettings.Load"/>.
	/// </param>
	public static bool ShouldWait(DialogSnapshot dialog, DialogSettings settings) =>
		dialog.ReadError is null
		&& Classify(dialog) is VaultDownloadProgressType
		&& settings.ButtonFor(VaultDownloadProgressType) == WaitValue
		&& dialog.GetClickableButtons() is [CancelButton];

	/// <summary>
	/// 	What a click changed, for the tool result, or an empty text when it only closed the dialog.
	/// </summary>
	/// <param name="type">
	/// 	The catalog type.
	/// </param>
	/// <param name="button">
	/// 	The button that the server clicked.
	/// </param>
	public static string ClickConsequence(string? type, string button) => (type, button) switch
	{
		(MigrationType, _) => ", so the files were saved in this release's format",
		_ => string.Empty
	};

	/// <summary>
	/// 	True when the buttons hold each required button, and nothing else apart from the allowed ones.
	/// </summary>
	private static bool HasOnly(IReadOnlyList<string> buttons, string[] required, string[] allowed) =>
		required.All(buttons.Contains)
		&& buttons.All(button => required.Contains(button) || allowed.Contains(button));

	[GeneratedRegex(@"^Error on line \d+ in rule: ", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex ILogicErrorTitle();

	[GeneratedRegex(@"^Rule Compile Errors in .+, in ", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex ILogicCompileErrorTitle();
}
