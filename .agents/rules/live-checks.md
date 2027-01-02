---
name: Live Checks
description: The checks that need a live Inventor, a real MCP client or a person, and what each one must show
triggers:
  - Before a release, or after a change of the installer
  - After an update of an MCP client (ex. Claude Code, Claude Desktop, Visual Studio Code), or a new Inventor release or update
  - Adding a test of the Live level, or changing the dialog watch, the connection diagnosis or a tool hint
globs:
  - "Tests/TylerWarner.InventorMcp.Server.Tests/Live/**"
---

## How to use this file

- Use test files only (ex. a new part), never a client file. Use a test Vault, never a production one.
- After each check, read the logs. `.agents/rules/build.md`, "Logs", has the paths.
- This file has procedures, not results. Put a fact that you find in the rule of its topic (ex.
	`.agents/rules/dialogs.md`), and a changed decision in `Docs/Architecture.md`. Then delete the check if it was
	needed one time only.
- When code can do a check, write a test of the `Live` level and delete the check here.

## An agent can do these

- **The live tests**, for each installed release. The command is in `.agents/rules/build.md`, "Tests". Start them only
	after Inventor is fully loaded.
- **The causes of a failed connection.** Call `inventor_session` while Inventor starts. **Expect:** the "loading" message,
	and then a wait with `waitSeconds` that succeeds. Close Inventor while a call waits. **Expect:** a line in the server
	log that says that Inventor closed.
- **No process stays.** Note the server process ids, close the client normally, and wait 10 s. **Expect:** no `dotnet`
	or server process of that client.
- **The plugin loop**, on each new Inventor release. See `.agents/rules/plugin-loop.md`. It has not run on 2027.

## A person must look at these

- **The add-in is off.** Turn it off in the Add-In Manager, and call `inventor_session` more than 120 s after the start.
	**Expect:** the "not loaded" message.
- **Tool hints**, in Claude Code and Visual Studio Code. Call a read tool and a write tool with the default permission
	mode. Record what the client asks in `.agents/rules/mcp-clients.md`.
- **`isError`**, in the same clients. Call `inventor_parameters` with a `documentName` that does not exist.
	**Expect:** the model reads `not-found` and calls `inventor_documents`. With Inventor closed, `inventor_session` does
	not show as a failed call. If a client hides the error text from the model, the flag must stay off for that client.
- **Progress**, in Claude Code, Visual Studio Code and Claude Desktop. Start two parallel calls, the first one a snippet
	of 15 s. **Expect:** the second one shows "Waiting behind run.csharp". Also record if the client sends a progress token.
- **The "top face" prompt**, in Visual Studio Code. Ask for a hole in the top face. **Expect:** a `HoleFeature` on +Y,
	not an extrude cut.

## The install command on a PC with Inventor

`Installer/Test-Package.ps1` covers the install, update and uninstall on a CI runner, which has no Inventor and no Claude Code. A person does
the rest, before a release that changes `Setup/`, the add-in or the package. Build the package, and use the command of the guide with
`--source <folder of the package>`. On a developer machine, remove the development manifests first.

- **The add-in**, for each installed release. **Expect:** Inventor loads it one time with no question, and `addin.log` says that the
	bridge started.
- **The clients.** **Expect:** `claude mcp get tylerwarner-inventor-mcp` shows Connected and the path with `Current`, and Claude Desktop
	shows the server as running.
- **An update while Claude Code runs.** **Expect:** `/mcp`, Reconnect starts the new version.
- **A crash of the client.** Start Inventor with `inventor_start`, and end the client by force. **Expect:** Inventor stays open.
- **The terminal of Claude Desktop** (Store install), on a PC with no folder `%LOCALAPPDATA%\Programs`. **Expect:** the install stops with
	the message about a private copy, and leaves no file.
- **Endpoint security**, with the approval of the IT department. Record what it shows.

## The installer on a clean PC
`Installer/Test-Installer.ps1` covers the install, change, upgrade and uninstall on a CI runner, which has no Inventor, no
Claude Code and no desktop. A person does the rest, before the first release and after a change of the installer. Use a Windows 11
VM with a snapshot for each row, with no .NET, no Visual Studio and no Node.js, and a standard user.

For a quick check on a PC that you use, `Installer/Test-InstallerOnPC.ps1` installs the MSI, starts Inventor from it, removes it, and
puts the server of the install command back. It does not show the pages of the installer, and it does not replace the rows below.

**With the next pre-release or release**, also do `Docs/Tasks/Verify-Upgrade-Replaces-Files.md`.

| VM | What it proves |
| --- | --- |
| Windows only, no Inventor | The server starts, lists its tools, and `inventor_start` gives a clear error |
| Inventor 2025.4 | .NET 8 only: the server and the `net8.0` add-in work together |
| Inventor 2026.4 or 2025.5 | The loader selects the `net10.0` add-in |
| Inventor 2027 | The add-in with no loader |

First, record the .NET runtimes that the Inventor setup brought, and check that
`Bin\Public Assemblies\Autodesk.Inventor.Interop.xml` exists. Only PCs with developer tools have shown that file. Then:

- **Install.** **Expect:** no administrator prompt. Record what SmartScreen and Microsoft Defender show. Look at the feature
	tree, and at the checkbox on the last page.
- **The add-in.** **Expect:** Inventor loads it one time, and `addin.log` says that the bridge started.
- **The clients.** **Expect:** `claude mcp list` shows the server as connected, and Claude Desktop shows it as running.
- **The tools.** Call `inventor_session`, `inventor_eval_csharp`, `inventor_api_lookup` and `inventor_test_copy`, and open a panel.
- **Registration while Claude Desktop runs.** **Expect:** the window names the problem, and Retry works after you quit it.
- **A user name with a space, and one with an accent** (ex. `José`). **Expect:** the registration and the uninstall both work.
- **A new Store install of Claude Desktop**, before and after its first start. Record the folder of its
	`claude_desktop_config.json`: the package can also use `%LOCALAPPDATA%\Claude-Data` or its own `LocalCache`.
- **Hidden start**, then close stdin, end only the server by force, end the client by force, and close stdin while Inventor
	still loads. **Expect:** no `Inventor.exe` stays.
- **Hidden start with an unsaved change**, then close stdin. **Expect:** Inventor shows its window and keeps the change.
- **Hidden start with a dialog open** (ex. the iLogic Security Alert), then close stdin. **Expect:** Inventor shows its
	window. After the user closes the dialog and the window, and saves or discards the changes, the process ends.

Before a public release, also test one PC with endpoint security software, with the approval of its IT department.

## A write call with Inventor closed

The unit tests and a script over stdio cover both kinds of client. After a change of the gate, ask Claude Desktop chat and
Claude Code, with Inventor closed, to set the Description of the active part. **Expect:** no question, and Claude says
that Inventor does not run. Open Inventor with a part, and ask again. **Expect:** the question.

## A hidden Inventor that hangs

Checked with Claude Code 2.1.358 and in Claude Desktop chat, on Inventor 2025. In Desktop, Keep It was checked only with a stand-in page.
Start Inventor hidden, and ask for a snippet
that sleeps for 10 minutes (`System.Threading.Thread.Sleep(600000);`).

- **Claude Code.** **Expect:** after 120 s, Claude says that the call runs in the background. Then one question with "Keep waiting" and "End Inventor". The second one ends
	the process, and Claude says so.
- **Claude Desktop chat, with the confirmation on** (`INVENTORMCP_CONFIRM_WRITE_TOOLS=true`). Click Allow Once, look at another chat,
	and come back. **Expect:** the panel counts the time. After about 2 minutes, the same panel shows End Inventor and Keep It.
	After End Inventor, the process ends in about 12 s, and Claude says that it ended. Claude asks nothing.
- **Claude Desktop chat, with the confirmation off.** **Expect:** after about 2 minutes, Claude asks in the chat. When you say to end
	it, the panel of `inventor_stop` shows End Inventor and Keep It.

## The viewer with a chosen Inventor

- **Claude Desktop chat, with a hidden Inventor.** Let Claude start Inventor hidden, ask for an assembly, and click Load. **Expect:** the
	model shows. Before 5.3.1, the panel said that Inventor does not run. A run on 2025 with 95 referenced files showed the model.
- **Claude Desktop chat, after a Load.** Look at another chat, and come back. **Expect:** the model shows again with no click. The panel
	page in a browser and Claude Desktop did this.
- **Claude Desktop chat, with no Inventor.** Close each Inventor, and ask Claude to show the full path of a saved assembly.
	**Expect:** the first call shows the panel with "Start Inventor and Load", and a click shows the model. Claude must not
	start Inventor or ask to. Claude Desktop did this on 2025: 30 s for an export of 4.2 MB. Ask again in a new chat. **Expect:**
	the button is "Load", and the model shows in about 2 s with no Inventor.
- **Claude Desktop chat, with the Inventor of the model closed.** Ask Claude to show a saved part, close that Inventor, and click Load.
	**Expect:** the button changes to "Start Inventor and Load". Click it. **Expect:** the model shows in the same panel, and no
	new `Inventor.exe` stays in Task Manager. The panel page in a browser, with two server processes, did this on 2025.

## Not covered by a test yet

These are built, and no live run has shown them. Each can be a test of the `Live` level that makes and closes its own
documents:

- **`inventor_health` errors.** Make a feature fail with a parameter change, then update. **Expect:** a non-empty
	`errors` list.
- **`droppedEntries`.** Make more than 2000 transactions, in calls under 10 s each, then read `inventor_activity` with
	`sinceSequence` 0. **Expect:** a count above 0.
- **`inventor_session` with `waitSeconds` 30 ends early.** Choose a release that does not run while another one runs.
	**Expect:** `inventor-not-running` in less than 5 s. Also a pipe that a process other than Inventor hosts.
	**Expect:** `untrusted-bridge-host` in less than 5 s. `BridgeClientTests` covers that refusal, but not the wait.
- **`inventor-busy`.** Open a modal dialog (ex. Parameters) or start a large rebuild, then call a tool.
	**Expect:** `inventor-busy` or `blocked-by-dialog`. A hang or an unhandled `COMException` is a defect. If Inventor
	rejects calls, add a retry in `BridgeClient`, which needs no add-in build.
- **iLogic Security Alert.** Run a new rule that reads the registry, in a saved file. It needs `AddReference "Microsoft.Win32.Registry"`. **Expect:** `blocked-by-dialog` with the text and the
	buttons, and no click. Then call `inventor_dialog_click` with "Run the rule". **Expect:** `Refused`, and the dialog stays open.
	With "Don't run the rule". **Expect:** the dialog closes.
- **`inventor_auto_balloon`.** A view of several hundred parts against the 6 s limit, a drawing that is not open, and
	`unclearArrowheads`, which must name only balloons that stay.

## Not known yet

Do one of these when its topic changes, and record the answer in the file on the right.

| Question | Record in |
| --- | --- |
| The text of the Security Advisor for a rule inside a document | `.agents/rules/dialogs.md` |
| If a trusted rule keeps its trust after an edit that adds system code (ex. a new `Imports`) | `.agents/rules/dialogs.md` |
| A dialog of another process (ex. Vault). **Expect:** `blocked-by-dialog` with "its main window is disabled, but it has no dialog", after two checks | `.agents/rules/dialogs.md` |
| With Inventor as administrator and the client not, if `inventor_dialogs` can read a dialog and `inventor_dialog_click` can click it. The connection works | `.agents/rules/dialogs.md` |
| If the add-in loads in the oldest update of each release. **Expect:** no `FileLoadException` for `Autodesk.Inventor.Interop` in `addin-startup.log` | `.agents/rules/addin-isolation.md` |
| `dev.watch` of Visual Studio Code: what the client shows when the server restarts during a tool call | `.agents/rules/mcp-clients.md` |
| If Copilot in Visual Studio Code reads `AGENTS.md` | `Docs/Development.md` |
