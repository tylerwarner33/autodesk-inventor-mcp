# Dialog settings

A modal dialog stops every tool except `inventor_activity`. The server answers a dialog as the **dialog settings**
say, or leaves it open for you.

The defaults are in `Source/TylerWarner.InventorMcp.Server/DialogSettings.json`, which the server embeds, so a change there needs
a build. The value of each entry is the button to click, `"Wait"` to wait until a progress dialog closes by itself, or
`"Ask"` to leave the dialog for you.

| Entry | Dialog | Default | Other values |
| --- | --- | --- | --- |
| `iLogicError` | "Error on line N in rule: ...", after a rule throws | `"OK"` | `"Ask"` |
| `iLogicCompileError` | "Rule Compile Errors in ...", when a rule does not compile | `"OK"` | `"Ask"` |
| `messageBox` | A Win32 message box with only `OK` | `"OK"` | `"Ask"` |
| `dotNetDisposedObjectError` | "Microsoft .NET", "Cannot access a disposed object.", which can come after an iLogic error | `"Continue"` | `"Ask"` |
| `migration` | "Data Format Has Changed", when a save migrates files to the running release | `"Ask"` | `"OK"` |
| `iLogicSecurityAlert` | "Security Alert", "iLogic has disabled a potentially harmful rule." | `"Ask"` | None: only you decide if a flagged rule is safe |
| `iLogicSecurityAdvisor` | "iLogic Security Advisor", which comes after "Run the rule" | `"Ask"` | None: only you trust a rule |
| `vaultLogIn` | The Vault "Log In", which can hold Inventor while it starts | `"Ask"` | None: the server never signs in for you |
| `vaultDownloadProgress` | The Vault "Download progress", ex. after a project switch | `"Wait"` (up to 10 min) | `"Ask"`. The server never clicks Cancel. |

<details>
<summary><b>Before you change a default</b> (what each click does)</summary>

- `migration` `"OK"` saves the files in the format of the running release, which earlier releases cannot open. Keep
	`"Ask"` when files go to an older Inventor (ex. a Design Automation engine).

</details>

<details>
<summary><b>The iLogic security dialogs are always for you</b></summary>

iLogic shows the Security Alert for a rule that can be unsafe, ex. one that reads the registry or writes files. The server never
answers it, and no setting changes that. The call stops with `blocked-by-dialog`, and Inventor waits until you answer.

- `inventor_dialog_click` refuses each button that runs or trusts a rule, also after you tell Claude to click it. Click it
	yourself in Inventor. A hidden Inventor shows the dialog on the screen too.
- For a file that was never saved, the dialog offers no way to run the rule. Close it with "OK", or with the X of the window in
	Inventor 2027. Then save the file and run the rule again to get the question.
- "Don't run the rule" disables the rule until you enable it in Tools > Options > iLogic Configuration.
- "OK" in the Security Advisor trusts the rule on this PC from now on. You can remove a trusted rule in Tools > Options >
	iLogic Configuration > Security.
- An entry of an earlier version (ex. `"iLogicSecurityAlert": "Run the rule"`) has no effect, and is in
	`dialogSettingsProblems`. Remove it.

</details>

<details>
<summary><b>Your own settings, with no build</b></summary>

Put a `DialogSettings.json` in `%LOCALAPPDATA%\TylerWarner\InventorMcp\`, ex.
`{ "migration": "OK", "messageBox": "Ask" }`. Each entry in it replaces the default of
the same name, and the other entries keep their defaults. The server reads the file only at start, so restart the
server in the client after a change. A file that the server cannot read makes every dialog `"Ask"`, and
`inventor_dialogs` lists the problems in `dialogSettingsProblems`.

No variable changes the dialog settings. To leave every dialog for a person, set each entry to `"Ask"` in your own
file. To let the server click OK on the migration dialog, set `"migration": "OK"`.

</details>

<details>
<summary><b>How the server watches for a dialog, and answers it</b></summary>

A write runs with `SilentOperation` set, so Inventor answers most dialogs with their default. A read never sets it,
because that default changes behavior.

Some dialogs still open (ex. the iLogic error). While a call waits, after 3 s and then every 2 s, the server checks
whether the Inventor main window is disabled, or a dialog with no owner window is open. If so, the server reads each dialog with UI Automation, writes it to
the server log, and:

- **A button in the settings:** clicks it. The call continues, and the result lists the click in `blockingDialogs`.
- **`"Wait"`:** waits until the dialog closes, for up to 10 minutes. The result lists it in `blockingDialogs`.
- **`"Ask"`, an unknown dialog, or an unknown button:** leaves it open. The call stops with `blocked-by-dialog`, the
	text and the buttons. `inventor_dialog_click` clicks the button that you choose, but it never runs or trusts an iLogic rule.

The server answers only a dialog that blocks one of its own calls, never one from your own action.

</details>

<details>
<summary><b>How a dialog matches an entry</b></summary>

A dialog gets the button of an entry only when all of these match. Otherwise it stays open:

- The title (ex. `Security Alert`, or the pattern `Error on line N in rule: ...`), and the window class: `#32770` for
	Win32, or a class that starts with `WindowsForms10.` for WinForms.
- The text, when the title is not unique: "iLogic has disabled a potentially harmful rule." for the Security Alert,
	and "Cannot access a disposed object." for the .NET error.
- The buttons. The iLogic error, the compile error and the message box have only `OK`. For the other types, each
	required button is there, and each other visible button is on the allowed list (ex. `Help`, `Details`,
	`Show details`). A button that a later release adds (ex. `Quit`) keeps the dialog open.

To add a dialog type, read a real example first, then add it to `Services/DialogPolicy.cs` and the settings file.
See `Docs/Architecture.md`, "How the server finds, reads and clicks a dialog", and
`.agents/rules/dialogs.md`, which has each dialog that was read.

</details>
