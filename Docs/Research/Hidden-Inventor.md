# Hidden Inventor

What an Inventor with no window does, measured live on 2026-12-19 with Inventor 2025.4, 2026.4 and 2027.2. The
decision is in `Docs/Architecture.md`, "A hidden Inventor is a separate process of one session".

## The start switch

| Start | Result |
| --- | --- |
| A hidden window request in the startup info (`SW_HIDE`) | Inventor ignores it. The main window and the Vault sign-in open. |
| `/Automation` | No window and no Vault sign-in. The add-ins load, the bridge answers, and the process stays with no COM client. |
| `/Automation -Embedding` | The same. |

## Windows slows a hidden Inventor

The server no longer assigns Explorer as the parent. The rows with Explorer, and the times of `inventor_start`, are from
before that change. As a child process, with power throttling off, `inventor_start` with `hidden` returned after 8 s
on 2025, 9 s on 2026 and 23 to 24 s on 2027 (2 starts on each release).

With Explorer as its parent and no window, Windows runs the process at a low power level. The time from the start to
the bridge pipe, for Inventor 2025:

| Start | Result |
| --- | --- |
| Hidden, Explorer as parent | No pipe in 20 to 25 s, in 3 of 3 starts. Through `inventor_start`, one opened its pipe after 117 s, and one had none when the wait of 45 s ended. |
| Hidden, Explorer as parent, power throttling off | 7.8 to 8.2 s, in 4 of 4 starts |
| Hidden, a console program as parent | 5.8 s |
| Normal window, Explorer as parent | 8.4 s |

So a hidden start is not faster than a normal one. `inventor_start` with `hidden` returned after 10 to 16 s on 2025,
after 15 to 21 s on 2026 (15 s for one normal start), and after 26 to 36 s on 2027.

## COM gives the hidden process away

With only an `/Automation` process of 2025 running, a program that created `Inventor.Application` got that process. It
could then quit it. After `CoSuspendClassObjects` in the hidden process, COM started its own Inventor instead.

That was a snippet of the server, which waits until Inventor finished its start. Checked again on 2026-12-22 with
Inventor 2025.4, 2026.4 and 2027.2, and a script that asked COM for `Inventor.Application`:

| Method | The other program asks | Result |
| --- | --- | --- |
| Snippet after the start | 3 s after the start of the process, or 2 s after the pipe opens (2025) | It got the hidden Inventor. Its `Quit()` closed it after `inventor_start` returned `started`. |
| Suspend when the add-in loads | 3 s after the start (2025) | The same. COM gives a request that waits to the first Inventor that registers, before an add-in loads. |
| Suspend when the add-in loads | When the pipe opens (2025) | It got its own Inventor, in 3 of 3 tries |
| Suspend and watch when the add-in loads | 2 s after the start | 2025 and 2026: it got the hidden one, and the server saw it. 2027: its request failed with `0x80080005`. |
| Refuse its calls with the filter | 2 s after the start (2025) | It got a broken object |
| Watch while Inventor loads, then suspend (selected) | 2 s after the start (2025, 2026, 2027), and 10 s (2027) | It got the hidden one and worked in it until its own `Quit()`. The server returned `inventor-taken`, and the second start worked. |
| The same | 15 s after the pipe opens (2025) | It got its own Inventor |

- The watch saw no other program in 9 normal hidden starts (4 on 2025, 3 on 2026, 2 on 2027).
- The filter sees the first call 0.02 to 0.3 s after the add-in loads, when the request waited.
- A limit: a program that gets the process, but makes its first call after the watch ends, is not seen.
- COM also starts an Inventor for the request that got the hidden one. No program uses it, and it stays. That is how COM
	works, and it needs no MCP server.
- The shield does not slow the other program: it waited 33 to 41 s, and 37 s with no hidden Inventor.
- With a hidden 2026, the COM default was still 2025, so COM started a 2025. It did not answer in 70 s (3 of 3), and one
	request failed after 120 s. The cause is not known. The hidden Inventor was not affected.
- Each start of Inventor writes its release to `LocalServer32` of the user, which is the release that COM starts next.

## The first document is slow

The first new part in a hidden Inventor took 5 to 7 s on 2025 and 2026, and 17 to 20 s on 2027. The next one took about
1 s or less. It is the same with and without the watch. On a busy computer it takes longer, so a slow first call is not
always a hang. One hidden 2025 gave no answer for 140 s, while two other releases started. The cause is not known.

## Dialogs, show, hide and close

| Action | Result |
| --- | --- |
| A message box with the hidden main window as owner | It opens on the screen, and the main window is disabled. |
| A WinForms dialog (ex. an iLogic rule error) | It opens on the screen, and the main window stays enabled. |
| `Application.Visible = true` | The window is painted the same as that of a normal start. |
| `Application.Visible = false` after that | The main window hides. Two or three small helper windows of Inventor (ex. 150 x 5 pixels) stay. |
| The close button, or `WM_CLOSE` | The window hides, and the process stays. |
| `Application.Quit()` from a snippet | The process exits. |
| A tree kill of the server process, with Explorer as the assigned parent | The hidden Inventor stays. |
| The end of the server, right after a start of 2027 | The quit took 8 s, because Inventor still finished its start. |

## Two starts at once, and an Inventor whose server ended

2026-12-21, the server 4.1.0 run directly by a stdio client, with a hidden Inventor.

| Check | Release | Result |
| --- | --- | --- |
| Two `inventor_start` calls at the same moment, and two more after 2 s | 2026.4 | One process. The three later calls returned `still-starting` with its id. |
| `inventor_start` with no `hidden` while it ran, with `ask` | 2025.4 | `already-running`, with no question |
| The server ends with an unsaved part. The documents then close, and the close button is clicked | 2025.4, 2026.4, 2027.2 | The window opened. After the click, the process ended in less than 8 s. |
| The same, with the click while the part is unsaved | 2027.2 | The process and its window were still there 6 s later. |

Before the timer of `LeaveOrQuitSnippet`, the third check left a process with no window on 2025, which no server could
close.

## The start question with the handshake of Claude Desktop

2026-12-21, Inventor 2027.2, the server 4.1.0 from the local feed through `dotnet tool exec`. A stdio client sent what
Claude Desktop chat sends: protocol 2025-11-25, `roots`, the MCP Apps extension, and no elicitation. The client made the
calls of the panel itself, so the panel in Desktop and the message to the chat are not part of this check.

| Step | Result |
| --- | --- |
| `tools/list` | `inventor_start` names the panel with the visibility `model`. `hidden` has the type `boolean` or `null`. `inventor_choose_start` is in the list. |
| `inventor_start` with `version` 2027 and no `hidden`, with `startMode` not set (`ask`) | `waiting-for-user` with the token in `_meta`. No Inventor started. |
| `inventor_choose_start` with `hidden` and `remember` | The user's file got `"startMode": "hidden"` after the last key. Its comments and other keys stayed. |
| The same token again | `token-not-valid` |
| `inventor_start` with `hidden` true | The process had `/Automation` on its command line and no main window. |
| `inventor_start` with no `hidden` while it ran | `already-running`, with no question |
| `inventor_window` true, then false | The main window showed, then hid again |
| `inventor_stop` | The process closed, and no Inventor process stayed |

## The start question in Claude Desktop

2026-12-21, Claude Desktop chat, Inventor 2027.2, the server 4.1.0 from the local feed. A person did these steps.

| Step | Result |
| --- | --- |
| "Start Inventor 2027", then Don't Start | The panel sent "Canceled: ..." after the user allowed the message. No Inventor started, and the model did not try again. |
| The same, then Remember my choice and Hidden | The panel sent "Chose Hidden: ...". The model called `inventor_start` again, and Inventor started hidden. |
| "Show the Inventor window", then "Stop Inventor" | The window showed, then Inventor closed |
| A new chat while Inventor ran | `already-running`, with no question |
| A new chat with Inventor closed | Inventor started hidden with no question, from the saved `startMode` |
| Leave the chat after the answer, and come back | The panel looked open again, with its buttons on. Desktop builds the panel again from the first result. `inventor_question_state` corrects this. |
| The same after that fix, with Don't Start | The panel showed "You chose Don't Start. This question started nothing.", with its buttons off |
| Come back to a chat that was answered before that fix | The panel said that the question is closed, with its buttons off |

## The start question in Claude Code

2026-12-22, Claude Code 2.1.355 in a console, the server 4.1.0. A script pressed the keys.

| Step | Result |
| --- | --- |
| Decline | `canceled`. No Inventor started, and the model stopped. |
| No version, then 2026 in the release form, then Hidden | One hidden 2026 |
| 2027, then Show It with Remember my choice | 2027 opened with its window. Only the `startMode` line of the user's file changed. |
| The same start from a second session, with the Vault sign-in open | `blocked-by-dialog`. Nothing more started. |
| `INVENTORMCP_START_MODE` is `ask` | The question shows no Remember my choice |

Six more hidden starts, 3 on 2026 and 3 on 2027, each opened its bridge, made a part and stopped.

## The start errors in Claude Code

2026-12-22, Claude Code 2.1.355 with Haiku 5.5, in the folder of this repository, Inventor 2025.4, and the prompt
"Start Inventor 2025 hidden".

| Setup | Result |
| --- | --- |
| The add-in manifest moved away, first message | `addin-not-deployed`. The message said to build and deploy the add-in first, and the model started that build with no question. |
| The same, after the message said that the user decides | The model showed the two commands, ran none, and asked |
| Inventor set to run as administrator, and No in the Windows prompt | `start-failed` with Win32 error 1223. The model did not try again, and asked. |
| The same, and Yes | Inventor started elevated and hidden, the bridge answered, and it closed with the session |
| Another program got the hidden Inventor | `inventor-taken`. The model started another one with no question, used it, and did not touch the first one. |

A limit: an elevated Inventor does not get `INVENTORMCP_HIDDEN_START`, because Windows starts it and not the server. So
the add-in does not watch for another program. The suspend of the server after the start still runs.

## A run with no person

Checked on 2026-12-22 with Claude Code 2.1.355. A small stdio server recorded two variables, the client data and the
answer to a form question.

| Session | `CLAUDE_CODE_ENTRYPOINT` | `CLAUDE_CODE_SESSION_ATTENDED` | Answer | Time |
| --- | --- | --- | --- | --- |
| `claude -p` | `sdk-cli` | not set | `cancel` | 3 ms |
| `claude -p` from inside an interactive session | `sdk-cli` | `1` | `cancel` | 3 ms |
| `claude -p` with stream JSON input | `sdk-cli` | not set | `cancel` | 3 ms |
| `claude -p` from inside `claude -p` | `sdk-cli` | `0` | `cancel` | 2 ms |
| Interactive, a script pressed Esc | `cli` | not set | `cancel` | 1733 ms |
| Interactive, started with `sdk-cli` in its environment, Esc | `sdk-cli` | not set | `cancel` | 1319 ms |
| Interactive, opened by a `claude -p` run, Esc | `sdk-cli` | `0` | `cancel` | 1721 ms |

- The client name, version, protocol and capabilities are the same in `claude -p` and in an interactive session.
- `CLAUDE_CODE_SESSION_ATTENDED` describes the session that opened this one, so it is wrong in a nested run. An interactive session keeps an inherited `sdk-cli`. So the
	server uses `CLAUDE_CODE_ENTRYPOINT` together with the time.
- No other variable helps. In a comparison of all of them, `claude -p` and an interactive session, both inside
	`claude -p`, differed only in identifiers, a token and paths.
- No page of the Claude Code documentation was found that describes these two variables, or the answer to a question in
	`claude -p`.

With the server, on a computer with three releases:

- `claude -p "Start Inventor."` started one hidden Inventor 2025, the release that ran last, on the first call. No
	process was left after the run.
- `claude -p` with Inventor 2027 in the prompt started it hidden, made a part and closed it. No process was left.
- `claude -p` with the server through `dotnet tool exec` did the same as the first run: one start call, a hidden 2025, and
	that process ended with the run.
- Esc started nothing in both interactive sessions.
- `Software\Autodesk\Inventor\Current Version` in the registry of the user, and the program that opens a `.ipt` file,
	changed from 2025 to 2027 after the hidden 2027 run. So they name the release that ran last, and a hidden start
	counts.
