# Starting Inventor and using more than one release

How the server finds Inventor, starts and closes it, and picks a release when several run.

## Inventor must be running

The add-in hosts the named pipe, so the bridge exists only while Inventor is open with the add-in loaded. With
Inventor closed, the server still starts and lists its tools, and each tool returns `inventor-not-running`:

```
No Inventor session is hosting the MCP bridge. Ask the user whether to start Inventor, then call inventor_start.
If Inventor is already open, make sure the TylerWarner Inventor MCP Bridge add-in is loaded.
```

<details>
<summary><b>Starting Inventor from Claude</b></summary>

`inventor_start` starts Inventor only when you ask. It offers only the releases that have the add-in.

- One release: it starts with no question.
- More than one: Claude Code shows a form to pick the release. Other clients get `version-required`, and Claude asks you. `claude -p`
	starts the release that ran last, or else the newest one (see "A run with no person" in `Docs/Tool-Settings.md`).
- The release already runs: nothing starts. A different release that runs does not stop the start.
- `newInstance` starts one more process of a release that runs. Claude sets it only when you ask for one more Inventor.
- After a start, the session uses the release, or the new process, that it started.

Inventor starts as a child process of the server. It stays open when Claude closes normally.

> [!WARNING]
> When Claude crashes or is ended by force, an Inventor that Claude started ends at once, also one with a window. You
> lose your unsaved changes. For important work, open Inventor yourself.

The call waits up to 45 s for the add-in, then returns `still-starting`, because a sign-in or recovery dialog can hold Inventor. `inventor_session`
with `waitSeconds` waits longer.

</details>

<details>
<summary><b>Closing an Inventor from Claude</b></summary>

`inventor_stop` closes an Inventor only when you ask, and only one that `inventor_start` started in the same server
and that this session uses. It never closes an Inventor that you or another session started.

- A document with unsaved changes stops the close, and the result lists the documents.
- The close is the same as the close button of the window. It is not forced, with one exception: a hidden Inventor that hangs.
	Claude can end it only after you confirm, and its unsaved changes are lost. Claude Desktop chat cannot do this: end that
	`Inventor.exe` in Task Manager.
- Other sessions that use the same Inventor lose it.
- A hidden Inventor that a session started also closes when the session moves to another one. See `Docs/Tools.md`, "Start Inventor hidden or visible".
- With `confirmWriteTools` (on by default), you confirm each call.
- When the client restarts the server, the server forgets which Inventors it started. Close those yourself.

| Result | Meaning |
| --- | --- |
| `closed` | The process ended. The session uses no Inventor until `inventor_use_release` or `inventor_start`. |
| `ended` | A hidden Inventor that hung was ended by force. Its unsaved changes are lost. |
| `inventor-not-responding` | Inventor did no work for 2 minutes and does not answer. Wait, or end it. For a hidden Inventor, Claude Code asks you. Claude Desktop chat asks in the panel of the call, or in a panel when you tell Claude to end it. |
| `inventor-works-again` | Inventor works or answers again, so it was not ended. |
| `inventor-has-window` | Inventor hangs, but it has a window. Look at it, and end it in Task Manager if necessary. |
| `waiting-for-user` | A dialog holds the close. Answer it in Inventor. |
| `still-closing` | The process did not end within 30 s. |
| `unsaved-changes` | Nothing was closed. The result lists the documents. |
| `not-started-here` | This server did not start that process. Nothing was closed. |
| `not-this-session` | This session does not use that process. Choose it with `inventor_use_release` first. |

</details>

<details>
<summary><b>More than one Inventor release</b></summary>

Inventor 2025, 2026 and 2027 can run at the same time. Each add-in listens on its own pipe, and each Claude session
uses one release. To use two releases, say "start Inventor 2025" in one session and "start Inventor 2027" in the other.

The release of a session comes from, in order:

1. `inventor_start` with `version`, or `inventor_use_release` (a version of 0 clears the choice).
2. `INVENTORMCP_RELEASE` in the `env` of the MCP entry, ex. at project scope with `-s local`. It names one release
	(ex. `2025`) or a list (ex. `2025,2027`). It is a strong preference, not a hard pin:
	- The listed release that runs is used. When more than one listed release runs, Claude asks you.
	- When no listed release runs and another release runs, a tool returns `release-required`, and Claude asks you to
		start a listed release or to use the one that runs. The session never uses a release that is not listed unasked.
	- A listed release with no add-in is dropped. When no listed release has the add-in, a tool returns
		`addin-not-deployed`.
	- `inventor_start` with no `version` starts only a listed release. A `version` that you name is a choice, so it can
		start a release that is not listed.
3. The one release that runs. When more than one runs, a tool returns `release-required`, and Claude asks you.

A chosen release never falls back to another one. If its Inventor is closed, the result names the release.

Two Inventor processes of one release each have their own bridge. A session that did not start either gets
`instance-required` with the id, start time and window title of each process. Claude asks you which to use, then
calls `inventor_use_release` with the `processId`. A retry after a dropped connection never goes to another process.
Two sessions on one process share its documents, and Inventor runs their calls one at a time.

| Error | Meaning |
| --- | --- |
| `release-required` | More than one release runs, and this session has not chosen one, or no release that `INVENTORMCP_RELEASE` lists runs. Call `inventor_use_release`, or `inventor_start`. |
| `addin-not-deployed` | No release that `INVENTORMCP_RELEASE` lists has the add-in. Deploy the add-in, or fix the variable. |
| `instance-required` | More than one Inventor of the release runs. Call `inventor_use_release` with the release and the `processId`. `inventor_session` lists the processes. |
| `bridge-outdated` | The add-in is of an older bridge version than the server. Close Inventor, deploy the add-in again for each release, and start it again. |
| `version-mismatch` | The add-in is newer than the server. Restart the MCP client. |
| `bridge-connections-in-use` | All 16 connections of the bridge are in use. Close an MCP client that you do not use. Waiting does not help. |
| `untrusted-bridge-host` | The pipe belongs to another Windows user, or its process is not this user's Inventor. The server did not use it. |

</details>
