---
name: MCP Clients
description: What each MCP client really does with questions, panels, hints, progress, long results and instructions, with the version that was checked
triggers:
  - Changing a question to the user, a panel, an app-only tool or the text that a panel sends to the chat
  - Changing a tool hint, a result size limit, progress or the server instructions
  - A tool that works in one client and not in another
globs:
  - "Source/TylerWarner.InventorMcp.UI/src/panel.ts"
  - "Source/TylerWarner.InventorMcp.Server/McpTools/ConfirmationPanel.cs"
  - "Source/TylerWarner.InventorMcp.Server/McpTools/ToolPipeline.cs"
---

A client changes often. Each fact has the version that was checked. When you find a different behavior, change the line
and its version here. The checks to repeat are in `.agents/rules/live-checks.md`. How to connect a client is in
`Docs/Connecting-Clients.md`.

## Questions to the user

| Client | Elicitation |
| --- | --- |
| Claude Code 2.1.355, interactive | Shows the question, with Decline selected by default. It can answer two input requests in one call (the release form, then the window question) |
| Claude Code, `claude -p` | Declares elicitation, but answers `cancel` in 2 to 3 ms. See `.agents/rules/hidden-inventor.md`, "How a run with no person differs" |
| Claude Desktop 19.28495.1, chat | Does not declare it for a local server, so the server shows a panel. It sends only `initialize` at 2025-11-25, and disconnects from a server that answers 2026-07-28 |
| Visual Studio Code, Copilot | Not tested. Its documentation of 2026-12-15 says that it shows a form, cancels the question in Autopilot, and declines it with no active turn |

`Docs/Tool-Settings.md`, "A write call in each client", has a diagram for each client. Change it with this table.

**Claude Code 2.1.358 moves a call to a background task after 120 s**, and the model goes on. A question of that call still shows,
also after the turn of the model ended. After the answer, the result goes to the model, which then starts a new turn. So the
question about a hung Inventor comes just after the model said that the call still runs.

## Panels in Claude Desktop chat

Checked with 19.28495.1 and 19.39161.7:

- **Desktop decides from `tools/list` whether a tool has a panel.** `_meta.ui` only in a result shows none.
- **Desktop starts the server two times.** One process gets the model's calls, and the other gets the panel's calls. State
	in memory is lost between them, so it is in files. A tool that needs the state of the first process (ex. `inventor_stop`) must
	not run in the panel: see `ToolPipeline.RunsAgainAfterAnswer`. The chosen Inventor is such state: the panel's process has
	`selection automatic`, which skips a hidden Inventor. So a panel tool that needs Inventor gets the process id from the
	result of the model's call (see `ViewerBridge`).
- **`callServerTool` of the panel library stops after 60 s**, and the call still runs in the server. Give a `timeout` for a call that
	can take longer. Desktop let a panel call run for 124 s.
- **Desktop stops a call of the model after 180 s** with `Request timed out`, and cancels it in the server. So the time after
	which the server reports that Inventor hangs must stay well below 3 minutes.
- **Claude can refuse what a panel message asks.** The model reads it as a message of the app, not of the user. It continued a call
	that it proposed itself (`inventor_stop`), but it did not make a new call that ends a process. So a button must do its work in
	the server, and the message only says what happened.
- **Desktop builds the panel again while a confirmed call runs**, ex. when the user looks at another chat. The call goes on, but
	its result goes to the page that is gone. So the server keeps the run of the call in memory, and the new page asks for it.
- Desktop hides an app-only tool (`visibility: ["app"]`) from the model. The model does not see the `_meta` of a result.
- `ui/update-model-context` answers `ok`, but the model did not know about the click. So the panel sends a message to
	the chat, and that text does not say that the model has the result. Desktop asks the user before it sends it.
- Desktop builds a panel again from the first result when the user comes back to the chat, so a panel must ask the server
	if its question is closed (`inventor_question_state`). The viewer asks too (`inventor_view_export` with `reopen`), and loads
	the earlier export when the user loaded that panel. The page and its graphics memory are gone when the user leaves.
- One server process of Desktop gets the panel calls of all chats, and it stays when the user leaves a chat.
- One other server process of Desktop gets the calls of the model of all chats, so two chats share the Inventor in use.
- The model repeats a button name from the result. Name only the buttons that the panel shows.
- A panel must report its height again when its content changes, or it shows a scroll bar.
- On a theme change, Desktop sends only the `theme`. The page must set `color-scheme`, or `light-dark()` keeps the old
	color. `applyDocumentTheme` does it.

## How a settings problem reaches the user

- `settingsProblems` in the result works in each client, because the model tells the user.
- Desktop chat does not give the server `instructions` to the model, and does not show `notifications/message`.
- The update message (`serverUpdate`) uses the same way. See `Docs/Architecture.md`, "The update message".

## Tool hints

- **Claude Code** runs read-only calls in parallel, and can repeat an idempotent call after a closed connection. It
	documents no effect on permission prompts.
- **Visual Studio Code** uses `readOnlyHint` for the default confirmation before a call, and `openWorldHint` for that of the
	result.
- **ChatGPT** requires `readOnlyHint`, `destructiveHint` and `openWorldHint` on each tool.

## Long results and instructions

- **Claude Code** moves a text result above 50,000 characters to a file. It keeps only the first and the last 5,000
	characters of an error result above about 11,000. No number was found for the other clients.
- **Claude Code** cuts the server instructions, and the description of a tool that loads upfront, at 4,096 characters
	(2,048 before 2.1.296). `ServerInstructionsTests` keeps the instructions shorter.
- **Visual Studio** asks the user to trust the server again when the instructions or the tool list change. Put such
	changes in one release.
- **Visual Studio Code** has a limit of 128 tools for one chat request, over all servers.

## Progress

Claude Code 2.1.353 sends a progress token with each tool call. Progress does not extend its time limit: a call still
ended at `MCP_TOOL_TIMEOUT`. Whether a client shows the message was not checked.

## Skills

No client of this server supports the Skills over MCP extension yet (the
[client matrix](https://modelcontextprotocol.io/extensions/client-matrix)). The server serves it, and `inventor_skill`
gives the same files. Remove `inventor_skill` only when each client in `Docs/Connecting-Clients.md` supports the
extension. A model reads a skill reliably only when a tool description names it.

## MCP events

Claude Code has a beta (`CLAUDE_CODE_EXPERIMENTAL_MCP_EVENTS=1`) in which Claude subscribes to an event of a server. It
needs 2026-07-28 and an interactive session. It can fit later work (ex. a dialog that opens in Inventor), but it is not a
way to ask the user a question.
