---
name: Hidden Inventor
description: What an Inventor with no window does - the start switch, COM activation, power throttling, dialogs and close - and how claude -p differs from a person
triggers:
  - Editing InventorLauncher.cs, AutomationProcess.cs, ComActivation.cs, HiddenInventorCleanup.cs or InventorTool.Window.cs
  - Changing how inventor_start or inventor_stop starts, shows, hides or closes Inventor
  - Editing ClientSession.cs or the start question (startMode)
globs:
  - "Source/TylerWarner.InventorMcp.AddIn/ComActivation.cs"
  - "Source/TylerWarner.InventorMcp.Server/Services/*Inventor*.cs"
---

The decision is in `Docs/Architecture.md`, "A hidden Inventor is a separate process of one session". These are the
facts behind it, measured on 2025.4, 2026.4 and 2027.2.

## Start

- **Only `/Automation` hides Inventor.** It ignores `SW_HIDE` in the startup info. With `/Automation`, no window and no
	Vault sign-in opens, the add-ins load, and the process stays with no COM client. `-Embedding` adds nothing.
- **A hidden start is not faster.** The bridge answers after 8 to 9 s on 2025 and 2026, and 23 to 24 s on 2027.
- **Windows can slow a process with no window.** With Explorer as the parent, the start took up to 117 s until power
	throttling was off. The server now starts Inventor as its child, and still turns it off.
- **The first new document is slow:** 5 to 7 s on 2025 and 2026, and 17 to 20 s on 2027. The next one takes about 1 s. So
	a slow first call is not always a hang.
- **An elevated Inventor gets no `INVENTORMCP_HIDDEN_START`**, because Windows starts it and not the server. The add-in
	then does not watch for another program.
- **A start changes the COM default.** Each start writes its release to `LocalServer32` of the user, and to
	`Software\Autodesk\Inventor\Current Version`. So those name the release that ran last, hidden or not.

## A new 2027 can deadlock in its first document

A new hidden Inventor 2027 sometimes hangs in its first `Documents.Add`: 1 of 5 starts on one day. There is no CPU use, no
dialog and no answer to `dotnet-stack`. The next start works. Two threads of Inventor wait for each other:

| Thread | Holds | Waits for |
| --- | --- | --- |
| Main thread. It loads a feature DLL (`Fc.dll`, `PMxFeatureDocTemplateUI::EnterEnvironment`), and the start of `Uc.dll` runs .NET code | The Windows loader lock | A lock of `coreclr`, in the JIT |
| A background thread that runs the JIT | That lock of `coreclr` | The loader lock, in `LoadLibraryExW` for `System.Net.Quic.dll` |

- No code of this repository is on the two stacks. Only Autodesk can remove the cause.
- The background load comes with a web request in the Inventor process while it starts. Which part of Inventor or which add-in sends
	it is not known. `System.Net.NetworkInformation.dll` loads when the answer offers HTTP/3 (`HttpConnectionPool.HandleAltSvc`).
	`System.Net.Quic.dll` loads about 0.3-1.1 s later, in the JIT. That is 8-11 s after the bridge answers, and `Fc.dll` and
	`Uc.dll` load at the same time when the first document comes at once.
- `ShieldSnippet` loads both DLLs on the main thread before the first work, so the two loads cannot meet. In 10 starts of 2027, no
	`System.*` DLL loaded after `Fc.dll`, and none hung. The hang is rare, so this shows the order of the loads, not a rate.
- The order was also correct in 4 starts each of 2025 and 2026. Without the snippet, 2025 loads `System.Net.Quic.dll` 2.7-2.9 s after
	`Fc.dll`, and 2026 loaded neither DLL in 2 short runs. No hang was seen on these releases.
- `Assembly.Load` alone is not sufficient: .NET lists the assembly, but calls `LoadLibraryExW` later. The module constructor
	forces it.
- Not selected: `DOTNET_SYSTEM_NET_HTTP_SOCKETSHTTPHANDLER_HTTP3SUPPORT=false`, because `System.Net.Quic.dll` still loads. Also not
	an empty part at each start, because that is the call that can hang.
- An Inventor that the user started, or that the server started with a window, does not get the snippet. No hang was seen there.
- After an update of Inventor or .NET, a different DLL can load at that time. Compare the load times of the modules again.
- The native stack, the wait chain (`GetThreadWaitChain`) and the owner of `PEB.LoaderLock` show it. No debugger is necessary.
- The call returns `inventor-not-responding` after 2 minutes, and `inventor_stop` with `endNotResponding` ends the process. After the
	client is gone, the server ends it. See `Docs/Architecture.md`, "A call that hangs does not wait for all time".

## COM can give the process to another program

A program that asks COM for `Inventor.Application` while the hidden Inventor loads gets it, also before an add-in loads.
What was tried:

| Method | Result |
| --- | --- |
| Suspend COM with a snippet after the start | Too late: the other program got it, and its `Quit()` closed it |
| Suspend when the add-in loads | Too late for a request that already waits. On 2027 it made that request fail with `0x80080005` |
| Refuse the calls with the message filter | The other program got a broken object |
| **Watch while Inventor loads, then suspend** (used) | The other program works until its own `Quit()`, and the server returns `inventor-taken` |

- A program that gets the process, but makes its first call after the watch ends, is not seen.
- COM also starts an Inventor for a request that got the hidden one. No program uses it, and it stays. That is COM, not
	this server.
- With a hidden 2026 and 2025 as the COM default, a COM request of another program got no answer. The cause is not known.

## Dialogs, show, hide and close

- A dialog opens on the user's screen. A message box disables the hidden main window. A WinForms dialog (ex. an iLogic
	error) leaves it enabled.
- After `Application.Visible` true and then false, two or three small helper windows of Inventor stay.
- **The close button and `WM_CLOSE` only hide the window.** The process stays, so only `Application.Quit()` closes it. A
	timer in the snippet of `HiddenInventorCleanup` quits when the window hides. Without it, a process with no window
	stayed that no server could close.
- **A dialog that is open when the server ends blocks the check for unsaved changes.** The cleanup then shows the window
	(`ShowAndLeaveSnippet`). Without it, the process stayed with no window after the user closed the dialog.
- A server that ends just after a start waits for the quit, because Inventor still finishes its start (8 s on 2027).

## How a run with no person differs

`claude -p` and Esc both answer a question with `cancel`. The client name, version, protocol and capabilities are the same.
Measured with Claude Code 2.1.355:

| Session | `CLAUDE_CODE_ENTRYPOINT` | Time to the answer |
| --- | --- | --- |
| `claude -p`, also with stream JSON input or nested | `sdk-cli` | 2 to 3 ms |
| `claude -p` started in a Code session of Claude Desktop (2.1.358) | `claude-desktop`, inherited, so the server takes it for a person | Not measured |
| Interactive, Esc | `cli` | 1.7 s |
| Interactive, opened by a `claude -p` run, Esc | `sdk-cli` | 1.3 to 1.7 s |

- So the server needs both signals: the variable and a time under 500 ms (`ClientSession`).
- `CLAUDE_CODE_SESSION_ATTENDED` describes the session that opened this one, so it is wrong in a nested run. No other
	variable helps, and no page of the documentation describes these two.
- Check this again when a new Claude Code changes how `claude -p` answers.
