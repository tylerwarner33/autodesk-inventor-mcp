# Tool Settings Checks

The checks behind the tool settings of version 3.0.0 (`Docs/Tools.md`, "Limit what a model can do"), run on 2026-12-17:

- How `INVENTORMCP_RELEASE` behaves today, on server 2.4.3.
- Which clients can ask the user through MCP elicitation.
- How a confirmation panel (MCP App) and a settings notice reach the user in Claude Desktop chat.

The MCP Apps checks used a probe server, `elicit-probe.js`: a small stdio MCP server in Node.js. The server now does all
that the probe did, so the probe is removed. It stays in the git history of PR #65, at commit
[8e9c47d](https://github.com/tylerwarner33/autodesk-inventor-mcp/tree/8e9c47d/Tests/ConfirmationProbe), with its `README.md`.

## The release variable today

Server 2.4.3, driven by hand over stdio. The machine had the add-in manifests for 2025, 2026 and 2027. Inventor 2025
and 2027 were started through `inventor_start`, and closed after the checks.

| Case | Result today | Needs a change |
| --- | --- | --- |
| Nothing runs, no variable | `inventor-not-running` | No |
| The variable names a release that is not running, nothing else runs | `inventor-not-running` | No |
| The variable names a release that is not running, another release runs | `inventor-not-running`. The message says the session uses that release only and does not fall back. | Yes: `release-required` that offers the running releases |
| The variable names a release that closed while another runs | The same error. It does not move to the other release. | Yes: the same as the row above |
| 2025 and 2027 run, no variable | `release-required` | No |
| 2025 and 2027 run, variable 2025 | Connects to 2025 (`selection` is `environment`) | No |
| Variable 2025, then `inventor_use_release` 2027 | Connects to 2027 (`selection` is `chosen`) | No: a choice in the session still wins |
| Then `inventor_use_release` 0 | Back to 2025 through the variable | No |
| Only 2027 runs, no variable | Connects to 2027 (`selection` is `automatic`) | No |
| The variable is `2099`, `abc` or `2025,2027` | `release-required`: "not a supported release". A list does not work today. | Yes: accept a list |
| The variable names a release with no add-in (the 2026 manifests were renamed) | `inventor-not-running`, with advice to call `inventor_start` for 2026. That call then returns `addin-not-deployed`. | Yes: say so at the first call |
| `inventor_start` for a release with no add-in | `addin-not-deployed`, and nothing starts | No |
| `inventor_start` with no version, 2026 has no add-in | `version-required`. It lists 2025 and 2027 as offered, and 2026 as `notDeployed`. | No |

`ReleaseSelectionEnvironmentTests.cs` has 16 unit tests of the planned rule. On server 2.6.0, 11 pass and 5 fail: the
two tests of a release that is not running while another runs, and three tests of a list. The 5 are skipped until
the logic changes. Two list tests pass today only because a list is "not a supported release".

## Elicitation support of each client

The server asks through MCP elicitation, and checks the `elicitation` capability that the client declares
(`ToolPipeline.RefusalAsync`). The probe logged what each client declares.

| Client | Declares | Result |
| --- | --- | --- |
| Claude Code 2.1.352, `claude -p` | `elicitation: {form: {}, url: {}}` | The question was sent. The answer was `cancel`, because a headless run shows no dialog. The server makes that `declined-by-user`. |
| Claude Code 2.1.352, interactive | `elicitation: {form: {}, url: {}}` | The question showed in the terminal with Accept and Decline, and Decline selected by default. The answer was `accept`. The `Elicitation` hook can answer without a dialog. |
| Claude Desktop 19.28495.1, chat | Two clients connect: `claude-ai` 0.1.0, and `local-agent-mode-<server>` 1.0.0, which makes the tool call. Neither declares `elicitation`. Both declare only `roots` and the MCP Apps extension. | The question is never sent. Each confirmed call gets `confirmation-not-supported`. Desktop sent only `initialize` at 2025-11-25, and no `server/discover`. The Claude docs ("Ask the user for input with MCP elicitation") list Desktop chat support only for remote MCP servers on revision 2026-07-28. |
| Claude Desktop, chat, with this server (Desktop logs, 2026-09 to 2026-12) | Desktop sent only `initialize`, never `server/discover`. | The server targets 2026-07-28, but the client chooses the revision. Desktop chat offers only the older handshake to a local server. |
| Claude Desktop 19.28495.1, a local server that answers `initialize` with 2026-07-28 | Each client offered 2025-11-25 and sent no `server/discover`. | Each client disconnected at once. Desktop shows "Server's protocol version is not supported: 2026-07-28". Desktop does not support 2026-07-28 for local servers, so it cannot ask through elicitation. |
| Claude Desktop, Code tab | Not tested. It runs Claude Code. | The Claude docs list support for servers added to Claude Code directly. |

## MCP Apps in Claude Desktop chat

Claude Desktop 19.28495.1 declares the MCP Apps extension (`io.modelcontextprotocol/ui`, `text/html;profile=mcp-app`)
for local servers. The probe tested a confirmation panel and each channel for a settings notice.

| Item | Result in Desktop chat |
| --- | --- |
| Confirmation panel | Works. Desktop reads the `ui://` resource and shows the panel under the tool call. The panel connects with MCP Apps protocol `2026-01-26` (host `Claude` 1.0.0) and can call server tools. The user clicked Allow, and the simulated write ran. |
| App-only tools (`_meta.ui.visibility: ["app"]`) | Desktop hides them from the model: "Connected (3 tools)", then "announcing 1 tool(s)". The model did not call the confirm tool. |
| Token in the result `_meta` | The panel gets it. The model does not see it. |
| Two server processes | Desktop starts the server two times: `local-agent-mode-<server>` gets the model's calls, and `claude-ai` gets the panel's calls. A pending confirmation in memory is lost ("the token is not valid"). The probe passed only after it kept tokens in files that both processes see. |
| Theme and style | The host sends `theme` and about 60 CSS variables (colors, fonts, font sizes) in `hostContext`, and `ui/notifications/host-context-changed` when the user changes Appearance. The panel followed light and dark without a reload. |
| Panel height | A panel must report its height again when its content changes (a `ResizeObserver`), or it shows a scroll bar. |
| `ui/update-model-context` after the click | The host answered `ok`, but the model did not know about the click in its next turn. Do not rely on it. |
| A. Server `instructions` | Not given to the model. Desktop chat reaches local servers through a bridge (`mcp__remote-devices__<server>__<tool>`), which passes tools but not instructions. |
| B. `settingsProblems` in the tool result | Works. The model told the user about the problem. |
| D. `notifications/message` warning | Not shown. Desktop logs only the method name. |
| E. Warning banner in the panel | Works, but only when a tool with a panel is called. |
| F. Windows toast from the server process | Works. Shown at server start, without the model or the client. Not used: a toast is easy to miss. |
| "Open File" in the banner | An app-only tool opened the settings file in its default app. |

### The notice panel on a read tool

| Case | Result |
| --- | --- |
| A read tool whose result carries `_meta.ui`, but whose entry in `tools/list` does not | No panel. Desktop did not read the resource. Only `settingsProblems` reached the user, through the model. |
| A read tool that declares the notice panel in `tools/list` | The panel showed with the banner. |
| The write tool with a settings problem | The confirmation panel showed the banner. The user clicked Allow, and the write ran. |

Desktop decides from `tools/list` whether a tool has a panel.

### The write confirmation in Claude Desktop

2026-12-22, Claude Desktop 19.39161.7 chat with Sonnet 5.6, Inventor 2025.4, the server 4.1.0 from the local feed, and
`INVENTORMCP_CONFIRM_WRITE_TOOLS` `true` in the client entry. A person did these steps.

| Step | Result |
| --- | --- |
| Ask to set the Description of a part | The panel showed the arguments, Deny and Allow Once. Always Allow did not show, because the variable is set. |
| Allow Once | Desktop asked before it sent the message of the panel: "Allowed once: inventor_set_property (Set an iProperty). The call ran. Check the result with a read tool. Continue." The model read the property and reported the new value. |
| Open another chat, and come back | The panel showed "You answered Allow Once to this call. Ask Claude for the result.", with its buttons off |
| Ask for a second value, then Deny | The message said "Nothing changed. Continue without this change, and do not make it another way." The model said that the user denied the change. Inventor still had the first value. |

In each case the model first told the user to click "Allow Once or Always Allow", because the result named both buttons.
The result now names only the buttons that the panel shows. A second check passed, with Deny: the model named only
Allow Once.

With Inventor closed, the panel asked the same question, although the call could not run. The plan for this is in
`Docs/Tasks/Confirm-Only-When-Inventor-Runs.md`.

### The notice in Claude Code

Claude Code 2.1.352, interactive: the first tool call showed the notice as "MCP server ... requests your input", with
the problem text and Accept and Decline (Decline selected by default). The user accepted, and the read ran. The model
also reported `settingsProblems` from the result.

### Panel design

The design in the plan was approved after checks in Desktop light and dark:

- The letter tile at 17 px and weight 900 centers the letter within 0.1 px (measured in Edge at 8x). A horizontal
	stretch of 1.1 made the letter too wide, and was removed.
- Without a hover rule on the secondary buttons, only Allow showed a hover. A 10% mix of the text color into the button
	background shows in both themes.

## MCP events

MCP events (Claude Code public beta, `CLAUDE_CODE_EXPERIMENTAL_MCP_EVENTS=1`) let Claude subscribe to an event of a
server and act when it comes. It needs protocol revision 2026-07-28, an interactive session, and a subscription that
the user asks for. It is not a way to ask the user a question, and it does not reach a user who did not subscribe.
It can fit later work (ex. a dialog that opens in Inventor, or a long operation that ends). It does not replace
elicitation for confirmation.
