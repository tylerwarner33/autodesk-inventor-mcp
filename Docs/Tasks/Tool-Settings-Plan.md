# Tool Settings Plan

Created: 2026-12-17

Status: **implemented in version 3.0.0: the settings layers, the policy lock, the confirmation (elicitation and the MCP
App panel), Always Allow, the settings notice, the merged release variable, and the removal of the old variable names,
with unit tests and a check of two server processes over stdio.** Claude Desktop chat was checked by hand (Allow).
Open: a check by hand of Always Allow and Deny in Desktop chat and of the question in Claude Code, the policy check in
the add-in, `inventor_health`, and `ElicitAsync` on 2026-07-28.

The evidence for each decision is in `Docs/Research/Tool-Settings-Checks.md`: the release variable checks, the
elicitation support of each client, and the MCP Apps checks in Claude Desktop. The probe server that made the MCP Apps
checks is in the git history at commit 8e9c47d (`Tests/ConfirmationProbe`).

## Goal

- The shared default of the safety settings travels with the server, so each install gets it.
- A person can keep a different value on their own machine, and it stays through upgrades, uninstalls and new
	installs.
- An IT department can lock a stricter value, which a user cannot change.
- Each write asks the user first by default, in each client that can ask: Claude Code and Claude Desktop chat.
- A settings problem reaches the user, not only the log.

Today the two safety settings come only from the `env` block of the client entry, and the defaults are fixed in
`SafetySettings.cs`. The `env` block lives in the file of each client, which another program edits, and an uninstall
removes the entry with its `env` block. The dialog settings already have layers (`DialogSettings.json`,
`Docs/Dialog-Settings.md`). This task gives the safety settings the same layers and a policy lock.

## Design

The server reads four layers one time, at start. Layers 1 to 3 replace each other, setting by setting. Layer 4 is a lock:

| Layer | Where | Who changes it |
| --- | --- | --- |
| 1. Shared default | `ToolSettings.json`, embedded in the server | This repository. A change needs a build. |
| 2. Local value | `%LOCALAPPDATA%\TylerWarner\InventorMcp\ToolSettings.json` | One person, for their own machine. An installer never writes or removes it. |
| 3. Variable | `INVENTORMCP_TOOLS` and `INVENTORMCP_CONFIRM_WRITE_TOOLS` | A client entry or a test. It replaces layers 1 and 2, so each existing entry keeps its meaning. |
| 4. Policy | `HKLM\SOFTWARE\Policies\TylerWarner\InventorMcp` and `HKCU\SOFTWARE\Policies\TylerWarner\InventorMcp`, values `Tools` (string) and `ConfirmWriteTools` (DWORD) | An IT department, with Group Policy or Intune. A standard user cannot write these keys. |

The file has two keys, each with the values of its variable:

```json
{
	"tools": "all",
	"confirmWriteTools": true
}
```

The shared default is `tools` `all` and `confirmWriteTools` `true`. A person who does not want the questions sets
`false` in their local file, and it stays through upgrades.

**The policy is a lock.** For each setting, the server uses the stricter of the policy value and the value from
layers 1 to 3. `read-only` is stricter than `all`, and `true` is stricter than `false`. So a user can make a locked
install stricter, never less strict. A policy value that the server cannot read selects the strictest values
(`read-only`, `true`), because the server cannot know what the IT department wanted. A per-user installer runs without
elevation and cannot write the policy keys. The IT department sets them.

**The lock stops a change of the settings, not a change of the program.** In a per-user install the user owns the
server and the add-in files, and can replace them with another build. To enforce read-only against that, an IT
department needs a per-machine install (the server in `Program Files`, the add-in in
`%ProgramData%\Autodesk\ApplicationPlugins`) and its own application control (ex. AppLocker or App Control for
Business). The add-in also reads the policy and refuses write requests when it says `read-only`, so a server of another
build cannot write through an add-in of this build.

Rules, to match `DialogSettings.json` and `SafetySettings.cs`:

- Comments are allowed in the file, as in the dialog file.
- A settings problem in layers 2 or 3 (a file that the server cannot read, an unknown key or value, a wrong type) makes
	the server ignore the bad value, keep `tools` from the layer below, and set `confirmWriteTools` to `true`. The user
	keeps the write tools, and each write asks first. The server tells the user (see "Notice of a settings problem").
	The dialog file makes every dialog `Ask` in the same case.
- A settings problem in the policy (layer 4) selects the strictest values (`read-only` and `true`).
- The server reads the file at start, and reads only `alwaysAllowTools` and `alwaysAllowUnsavedChanges` again before
	each write. A snippet that the user allowed can write the file, so a process trusts only the entries from start and
	from an answer of the user. See "Always Allow".
- A key that is missing in the local file keeps the value of the layer below it.

## Names

One name style: each variable starts with `INVENTORMCP_`, and the settings file holds each setting that is more than a
test switch.

| Today | Planned | Reason |
| --- | --- | --- |
| `INVENTORMCP_TOOLS` | Same | `all` or `read-only` is clear. |
| `INVENTORMCP_CONFIRM_RISKY_CALLS` | `INVENTORMCP_CONFIRM_WRITE_TOOLS` | The name says what it covers: each tool that writes. |
| `INVENTORMCP_AUTOCLOSE_DIALOGS` | Removed | `DialogSettings.json` answers each dialog. `"Ask"` for every entry does the same work. |
| `INVENTORMCP_ACCEPT_MIGRATION_DIALOG` | Removed | It is the `migration` entry of `DialogSettings.json`. |
| `INVENTORMCP_RELEASE` and `INVENTOR_MCP_RELEASES` | `INVENTORMCP_RELEASE` | One variable: one year, or a list of years. The server prefers those releases and asks the user when none of them runs. |
| `OTEL_*` | Same | They are the standard OpenTelemetry names, which other tools use. |

All of these names shipped in server releases 2.2 to 2.6. Version 3.0.0 makes a clean cut: an old name has no effect,
and the `Breaking` entries of the changelog say what to use in its place.

`INVENTORMCP_CONFIRM_WRITE_TOOLS` covers each tool that writes: the four calls that `INVENTORMCP_CONFIRM_RISKY_CALLS`
covers today, and the tools that run C# or iLogic code and set values.

### The merged release variable

Today `INVENTORMCP_RELEASE` picks the release to talk to, and a choice in the session (`inventor_start`,
`inventor_use_release`) wins over it. `INVENTOR_MCP_RELEASES` hid the other installed releases, for tests.
After the merge, the variable holds one year or a list of years (a single year is a list of one). It is a strong
preference, not a hard pin: the server never uses a release that is not listed unless the user chooses it, but it asks
the user when no listed release is available. A choice in the session still wins over the variable.

"Listed" means a listed year that has the add-in. "Running" means a release with a bridge pipe. The server never
connects to a release without a choice or a match.

| Situation | Result |
| --- | --- |
| The session chose a release | Use it. If it is not running, fail. Never fall back. |
| One listed release runs | Use it (`selection` is `environment`). |
| More than one listed release runs | `release-required`. Claude asks the user which one. |
| No listed release runs, and another release runs | `release-required`. The message names the variable, says the listed release is not running, and offers two actions: `inventor_start` for the listed release, or `inventor_use_release` for a running one. |
| No listed release runs, and nothing else runs | `inventor-not-running`. The next step is `inventor_start`. |
| A listed year has no add-in | The server drops it and logs a warning. If every listed year is dropped, the error is `addin-not-deployed`, at the first call. |
| A value that is not a year | `release-required` with "not a supported release", as today. |

`release-required` connects to nothing. The user chooses with `inventor_use_release`, so a write never goes to a
release that the user did not choose.

The add-in is installed for each release separately. `inventor_start` already offers only releases with a deployed
add-in, and returns `addin-not-deployed` for another one. The merged variable must do the same.

The release variable stays a variable, not a file entry. It chooses among the releases that have the add-in, so it
matters only when more than one has it, and the choice is often per project (a Claude Code local-scope entry), which a
user-wide file cannot express.

## Confirmation of write tools

With `confirmWriteTools` `true`, the server asks before each write tool runs, through the channel that the client
supports:

| Client | Channel |
| --- | --- |
| Claude Code | MCP elicitation, with the arguments as JSON on one line after a fixed label, and the answers of the Claude Code permission prompt: "Yes", "Yes, and don't ask again for <tool>", "No". Claude Code adds its own Accept and Decline to each form, so when Always Allow is not possible the form has no field, and one click answers. |
| Claude Desktop chat | An MCP App confirmation panel under the tool call, with the buttons Allow, Always Allow and Deny. Desktop chat does not support elicitation for a local server. |
| A client with neither | The call is refused with `confirmation-not-supported`, as today. |

Design rules for the panel:

- The write tool declares the panel in `tools/list` (`_meta.ui.resourceUri`, visibility `["model", "app"]`). Desktop
	decides from `tools/list` whether a tool has a panel. A `_meta.ui` in the result alone shows no panel.
- The first call does not write. It stores the pending write and returns a token in the result `_meta`, which the
	panel reads and the model does not see.
- The panel calls an app-only confirm tool (visibility `["app"]`) with the token and the answer. Desktop hides an
	app-only tool from the model, so the model cannot confirm its own call.
- **Store the pending write outside the server process.** Desktop starts the server two times: one process gets the
	model's calls and the other gets the panel's calls. Keep the pending write in the add-in, which both processes reach
	over the pipe, or in a file in `%LOCALAPPDATA%\TylerWarner\InventorMcp\`.
- Check the token format before use. A token works one time only, and expires.
- Do not rely on `ui/update-model-context` to tell the model about the click. The result of the confirm tool goes to the
	panel, and the panel shows it.

### Always Allow

The words follow each client: Always Allow is the button of Claude Desktop, and "Yes, and don't ask again for <tool>" is
the answer of Claude Code. A button label has each word capitalized.

- The answer allows the call and adds the tool to `alwaysAllowTools` in the user's own `ToolSettings.json`
	(`AlwaysAllowList`). The change keeps the comments and the other keys of the file.
- The server reads the list again before each write call, because the process of the panel writes it and the process of
	the model reads it.
- For each write tool, also the tools that run code: most users only use the UI of the client, and never open the
	file. Only `inventor_close_documents` with `allowUnsavedChanges` always asks, because it throws away unsaved changes.
- A change of a document with unsaved changes of the user is a separate question, not part of the question of the tool.
	The server drops the flag of the model, asks when the add-in refuses, and runs the call again. Its Always Allow sets
	`alwaysAllowUnsavedChanges`, for each tool. Accept with no answer selected is "Yes".
	An IT department that wants a question before each write uses the policy.
- Off when `INVENTORMCP_CONFIRM_WRITE_TOOLS` is set, when a policy locks the confirmation, or while a settings problem
	exists. The panel then shows no Always Allow button, and Claude Code shows no "don't ask again" answer.

## Notice of a settings problem

A log line or a toast is not enough, and the server shows no Windows toast. With a settings problem each write asks
first, so the confirmation is where the user sees the problem. In order of value:

1. Show the problem in each confirmation: as a banner in the panel (Desktop chat), and in the elicitation message
	(Claude Code). While a problem exists, the read tools also declare a notice panel in `tools/list`, so Desktop shows
	the banner for reads too. The server reads the settings at start, before it answers `tools/list`. When the settings
	are good, the read tools have no panel.
2. In Claude Code, ask one time for each session at the first tool call, with the problem in the message, before the
	call runs.
3. Add a `settingsProblems` field to each tool result while the problem exists, read tools too, the same as
	`dialogSettingsProblems` in `inventor_dialogs`.
4. Show the problem in `inventor_health`.
5. Add the problem to the server instructions. This helps only in Claude Code: Desktop chat does not give a local
	server's instructions to the model.

The banner names the file, the line, the valid values, and "After you save the file, restart Claude". An "Open File"
button calls an app-only tool that opens the local `ToolSettings.json` in its default app. The tool takes no path: the
server opens only that file. A problem in the policy shows no button, because the user cannot change the policy. The
banner then says to contact the IT department.

## Panel design

The panel is the TypeScript project `Source/TylerWarner.InventorMcp.UI`, with the `App` class of `@modelcontextprotocol/ext-apps`.
Vite builds it into one HTML file, which the server embeds. The probe server was the first version. It is removed, and
stays in the git history at commit 8e9c47d.

- Header: the owner's TW icon at 18 px and "TylerWarner Inventor MCP · Confirm a change" (or "· Settings"). The icon
	is the trimmed SVG of the brand files, inline, with no change. Version 4.0.0 replaced the yellow "I" tile with it.
	No Autodesk logo.
- Colors and fonts: the host's `hostContext.styles.variables` first, then a light and a dark fallback palette. The
	theme follows `hostContext.theme` and `ui/notifications/host-context-changed`.
- Settings banner: the host's warning colors, the problem, the full file path, the valid values, "After you save the
	file, restart Claude", and an "Open File" button at the right.
- Buttons: the same as the prompts of the host. Deny is on the left, then Always Allow and Allow Once on the right.
	They are compact and have no border. Allow Once uses the host's inverse colors, and the others a grey fill mixed
	from the host's text color.
- The panel reports its height with a `ResizeObserver`, or it shows a scroll bar when its content changes.
- The resource has a CSP in its `_meta.ui.csp` with no connect domains.

## Work steps

Settings:

- [x] Add `ToolSettings.json` as an embedded file with the shared default. If `release` joins it later, rename it
	`ServerSettings.json`.
- [x] Change `SafetySettings.Read` to merge layers 1 to 3, then apply the policy as a lock (the stricter value wins).
	A problem in layers 2 or 3 keeps `tools` from the layer below and sets `confirmWriteTools` to `true`. A problem in
	the policy selects `read-only` and `true`.
- [ ] In the add-in, read the same policy keys and refuse write requests when the policy says `read-only`.
- [x] Rename the confirmation variable. Version 3.0.0 removes the old name, with no transition.
- [x] Remove the two dialog variables.
- [x] Add `alwaysAllowTools`, the Always Allow button of the panel and the "don't ask again" answer of Claude Code.
- [x] The guard for unsaved changes stops a call only for the changes of a person (`UnsavedChangeTracker`), so a model
	passes `allowUnsavedChanges` only when the user has unsaved work. See `Docs/Architecture.md`.
- [x] In Inventor 2025: a call after a call needs no flag (`inventor_eval_csharp`, `inventor_set_parameters`); a change
	from another process, then a call, gives `unsaved-changes` for `inventor_eval_csharp`, `inventor_set_parameters` and
	`inventor_run_ilogic`; the flag then lets the call run.
- [ ] In Inventor: a save clears the record (the unit tests cover the rule, not the event).
- [x] Extend the confirmation from the four calls of today to each write tool: each tool with `Destructive = true`.

Confirmation:

- [x] The confirmation checks the form mode, as `CanAskUser` in `InventorTool.Start.cs` does. It does not require multi
	round-trip requests: it sends the question with `ElicitAsync`, which works on 2025-11-25 (Claude Code).
- [ ] On 2026-07-28, check that `ElicitAsync` in a call filter still works, or ask through an input request as
	`inventor_start` does.
- [x] Add the confirmation panel, the app-only confirm tool, and the pending write store outside the server process
	(`ConfirmationPanel`, `inventor_confirm`, `PendingConfirmations`).
- [x] The app-only tools are hidden from a client that shows no panel, so `ToolList.txt` does not change.

Notice:

- [x] Add the settings problems to the server log (`SafetySettings.Problems`).
- [x] Add the banner to the panel and to the elicitation message, the notice panel on the read tools while a problem
	exists, the one-time notice in Claude Code, and `settingsProblems` in each result.
- [ ] Show the problem in `inventor_health`.
- [x] Add the app-only "Open File" tool, with the fixed path of the local file (`inventor_open_settings`).

Docs and release:

- [x] Update `Docs/Tools.md`, "Limit what a model can do", and `SECURITY.md` with the layers, the local file and the
	policy keys.
- [x] Add the next section to `CHANGELOG.md` and the same `<Version>` in `Directory.Build.props`: 3.0.0, with a
	`Breaking` entry for each removed name.

## Logic changes for the release variable

- [x] The release variable checks the add-in. `ReleaseSelection` drops a listed release that has no manifest, and
	returns `addin-not-deployed` when no listed release has one. The check is in `ReleaseSelection`, because it decides
	which releases the variable lists.
- [x] Merge `INVENTOR_MCP_RELEASES` into `INVENTORMCP_RELEASE`. The variable accepts a list.
- [x] A variable that names a release that is not running returns `release-required` when another release runs. The
	message names the variable and the release, lists the running releases, and offers `inventor_start` and
	`inventor_use_release`. With nothing else running, the answer stays `inventor-not-running`. It does not connect.
- [x] Keep the message "or call `inventor_use_release` to use a different release". A choice in the session still wins
	over the variable.
- [x] Remove `Skip = PlannedRule` from the 5 tests in `ReleaseSelectionEnvironmentTests.cs`, and remove the constant.

## Tests

- [x] Each layer alone, each pair, and all three. A missing key. An unknown value. An unreadable file. A comment in
	the file.
- [x] The variable still wins over a file value.
- [x] The policy: a policy `read-only` with a file and a variable `all` gives `read-only`. A policy `true` with a
	variable `false` gives `true`. A policy `all` with a file `read-only` gives `read-only`. A policy value that the
	server cannot read gives `read-only` and `true`.
- [x] A settings problem in the file keeps the write tools and sets `confirmWriteTools` to `true`.
- [ ] The add-in refuses a write request when the policy says `read-only`.
- [x] A token works one time only. A token from another call, a token with a bad format, and an expired token are
	refused.
- [x] The read tools declare the notice panel only while a settings problem exists.
- [x] Always Allow: the list in the file (a new file, comments kept, a file that is not correct), the tools that always
	ask, the call with `allowUnsavedChanges`, and the read again from another process.
- [ ] By hand, in Claude Desktop chat and Claude Code: Allow (done in Desktop chat), Always Allow, Deny, the banner,
	Open File, and the light and the dark theme.

## Decided

- `INVENTORMCP_CONFIRM_WRITE_TOOLS` covers each tool that writes. The variable or `confirmWriteTools` in
	`ToolSettings.json` turns it off.
- The shared default of `confirmWriteTools` is `true`. `tools` stays `all`.
- A settings problem in the local file or a variable keeps the write tools and sets `confirmWriteTools` to `true`. It
	does not select `read-only`.
- An IT department can lock the settings with a policy registry key, which a user cannot change.
- The server shows no Windows toast. A toast is easy to miss, so it is not a notice channel.
- Claude Code confirms through elicitation, and Claude Desktop chat through an MCP App panel.
- A choice in the session wins over the release variable. The variable is a strong preference, not a hard pin.
- The merged release variable accepts a list, and checks the add-in.
- Version 3.0.0 makes a clean cut of the old variable names, with no transition.
- Always Allow is for one tool, in the user's own file, and for each write tool. Only a close that throws away
	unsaved changes always asks.
- The consent for unsaved changes of the user is its own question, for each tool, and the model cannot give it.

## Open questions

- Whether `INVENTORMCP_RELEASE` moves into the settings file later. This task covers only the two safety settings.
- The policy key path is settled: version 4.0.0 uses `SOFTWARE\Policies\TylerWarner\InventorMcp`, the vendor, then the
	product.

## Work outside this repository

An installer that ships this server must:

- Keep `%LOCALAPPDATA%\TylerWarner\InventorMcp\` on upgrade and uninstall.
- Document the policy keys for IT departments, with a Group Policy and an Intune example. An ADMX template can come
	later.
- Offer a per-machine install for a deployment that must enforce read-only.
