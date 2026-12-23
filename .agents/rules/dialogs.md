---
name: Blocking Dialogs
description: The real Inventor, iLogic and Vault dialogs that were read, with the class, text and buttons of each, and what they do
triggers:
  - Editing DialogPolicy.cs, BlockingDialogs.cs, DialogSettings.json or InventorTool.Dialogs.cs
  - Adding a dialog type to the catalog, or a dialog that the server does not answer or answers wrongly
  - Editing the desktop test fixture (TylerWarner.InventorMcp.TestDialogs) or DialogPolicyTests.cs
globs:
  - "Source/TylerWarner.InventorMcp.Server/Services/*Dialog*.cs"
  - "Tests/TylerWarner.InventorMcp.TestDialogs/**"
---

How the server finds, reads and clicks a dialog is in `Docs/Architecture.md`, "The server watches for dialogs from
outside Inventor". The settings and the match rules are in `Docs/Dialog-Settings.md`. This file has the examples that
the catalog comes from.

## Rules

- **Read a real example before you add a type.** Record its title, class, text and buttons here.
- **The server clicks only what decides nothing**, or what the user set in `DialogSettings.json`. A button that the
	example did not have keeps the dialog open.
- **Do not match a text that changes** while the dialog is open (ex. a progress text).
- **Never sign in, and never click Cancel on a download.**
- **Never run or trust a rule in an iLogic security dialog**, by a setting or by `inventor_dialog_click`. The dialog is a security
	measure of Inventor, and only a person answers it. `DialogPolicy.CanClick` lists the buttons that are permitted, so a new
	button is refused. The terms of the code signing service forbid a feature that gets around it. See
	`.agents/rules/release-signing.md`, "What a change must not break".

## The dialogs that were read

A WinForms class has a suffix that differs for each process, so match only the start, `WindowsForms10.`.

| Dialog | Title and class | Text and visible buttons |
| --- | --- | --- |
| iLogic error | `Error on line <n> in rule: <rule>, in document: <document>`, WinForms with DevExpress | The message, and the stack trace on the tab "More Info", which can be read while it is not selected. `OK`. Hidden: `Apply`, `Extra`, `Second`, `Cancel` |
| iLogic compile errors | `Rule Compile Errors in <rule>, in <document>`, WinForms | The compiler errors. `OK`, with the same hidden buttons |
| .NET error | `Microsoft .NET`, WinForms | "Cannot access a disposed object." `Details`, `Continue`. `Quit` was not visible |
| Migration | `Data Format Has Changed`, `#32770` | The files that a save migrates. `OK`, `Cancel`, `Help` |
| Security Alert | `Security Alert`, `#32770`, a task dialog | "iLogic has disabled a potentially harmful rule." `Don't run the rule`, `Run the rule`, `Show details`. For a file that was never saved: only `Show details` and `OK`. Inventor 2027 adds `Analyze with Autodesk Assistant`, and has no `OK` for a file that was never saved |
| Security Advisor | `iLogic Security Advisor`, WinForms | Two options: "Assume that this external rule is safe" (selected) and "Assume that all external rules in this folder are safe". `Security Options`, `OK`, `<< Back`, and one with no text |
| Vault sign-in | `Log In`, WinForms | Has `Vault:` and a password field. `Open`, `<<`, `Help`, `Cancel` |
| Vault download | `Download progress`, WinForms | "Preparing Files" or "Reading Local Files". `Cancel` |

## What each one does

- **iLogic error.** `SilentOperation` does not stop it when a rule runs through `iLogicAutomation.RunRule`. iLogic does not
	show the same error of the same rule again for 120 minutes, or until Inventor restarts, so a test needs a new rule
	name each time. The text is gone after the dialog closes, so the server log keeps it.
- **.NET error.** It can come after the server's own `OK` on an iLogic error, when a control of that window is used
	after it closed. `Continue` ignores the exception. `Quit` would end Inventor. No known steps open it on demand, so
	only unit tests cover it.
- **Migration.** `OK` saves the files in the format of the running release, and no earlier release can open them, not
	even an earlier point release. UI Automation finds no button in it, and `BM_CLICK` from another process did not close
	it. `WM_COMMAND` with the control id did.
- **Security Alert.** iLogic checks a rule when it compiles it, so a rule that does not compile shows the compile error
	and no alert. An edit that adds only a comment keeps the trust. `Run the rule` opens the Advisor.
	For a file that was never saved, `OK` only closes the alert and the rule does not run, so a click on it is permitted.
	Inventor 2027 has only the X of the window there, so a person closes it. The text is the same for a rule in a document.
- **Security Advisor.** `OK` makes iLogic trust the rule from then on, or each rule in the folder with the second option.
- **Vault sign-in.** The order at a start is fixed: the add-in loads, Inventor shows its main window, and then Vault shows
	the sign-in. So it can open just after `inventor_start` returns, and the watch then stops the next call. A wait in
	`inventor_start` would make each start slower for a rare case.
- **Vault download.** `DesignProject.Activate(true)` for a project with a Vault workspace starts it inside the API call. It
	closes by itself, and the call then completes.

The dialogs of the Vault commands (ex. `Check In`) are in `.agents/rules/vault.md`.

## Traps in the code

- **A call can run inside the modal loop of an open dialog.** Each failed test then opened a new dialog over the one
	before, and only the innermost one is enabled. So the server handles the dialogs before it sends a call.
- **A client pipe stays connected after its host process ended**, until a read or a write fails. The server once took
	the pipe of a closed Inventor as the new one, so `BridgeClient.HasLiveConnection` checks the process too.
- **A WinForms tab that was never shown has no window**, so no process can read it. The real iLogic dialog has the text of
	its second tab, but the test fixture does not.
- **A WPF `OK` button shows two times**, as the button and as its text. Match by the control type.
- **`Interop.UIAutomationClient` and not the WPF framework reference.** The reference needs the .NET Desktop Runtime on
	each PC, and `PackAsTool` does not support `UseWPF`. The package has only interface declarations, with no code.
