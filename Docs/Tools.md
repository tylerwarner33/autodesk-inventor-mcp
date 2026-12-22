# Tools and code execution

What each tool does, how code execution is bounded, and how to limit what a model can do.

## Tools

<details>
<summary><b>All tools</b> (the list and what each does)</summary>

| Tool | Purpose |
| --- | --- |
| `inventor_session` | Is Inventor reachable, which version, which document is active, the active project, and which open documents are modifiable. `waitSeconds` waits for an Inventor that is still starting |
| `inventor_start` | Start an Inventor release when its bridge is not running, asking which release when several can, and use it. `newInstance` starts one more process of a release that runs. `hidden` starts a separate Inventor with no window, for this session only. With no `hidden`, the setting `startMode` decides, and can ask you (see "Start Inventor hidden or visible") |
| `inventor_window` | Show the Inventor of this session, or hide one that `inventor_start` started with `hidden` |
| `inventor_stop` | Close an Inventor that `inventor_start` started in this server, and that this session uses. It refuses when a document has unsaved changes, and never forces the close |
| `inventor_use_release` | Choose the Inventor release this session talks to, with no restart of the server |
| `inventor_documents` | Every open document with path, type, and unsaved state |
| `inventor_close_documents` | Close the open documents under a folder, drawings first, and never one outside it |
| `inventor_file_info` | Saved release, model states, iProperties, work points and iMates of many files, in pages |
| `inventor_vault_status` | The Vault status of files (checked in, checked out to whom, not in the vault). Reads only |
| `inventor_test_copy` | Copy a document tree to a test folder through Apprentice, and point the copies at each other |
| `inventor_assembly_tree` | Occurrence tree with suppression, visibility, and referenced files |
| `inventor_parameters` | Parameters with kind, expression, display value, and internal value |
| `inventor_set_parameter` | Set one parameter and rebuild |
| `inventor_set_parameters` | Set many parameters with one rebuild, optionally with iLogic rules off and one rule after |
| `inventor_evaluate_expression` | Ask Inventor what an expression evaluates to, without writing it |
| `inventor_properties` | iProperties, optionally limited to one set |
| `inventor_set_property` | Set one iProperty |
| `inventor_health` | Rebuild state, sick features, error manager contents |
| `inventor_features` | Every feature with type, suppression, health and parameters, and the definition of each pattern |
| `inventor_pattern_elements` | The transform of each element of a pattern or mirror |
| `inventor_hole_check` | The holes of a part from its geometry, by diameter, with their axes |
| `inventor_styles` | The styles of a drawing or a part, with a diff against a second document |
| `inventor_update` | Rebuild a document |
| `inventor_activity` | Ordered feed of Inventor events, including every committed transaction |
| `inventor_eval_csharp` | Run a C# snippet against the live Inventor API |
| `inventor_run_ilogic` | Run an iLogic rule body, in VB.NET, or a rule of the document by name |
| `inventor_ilogic_rules` | The iLogic rules of a document, with the active flag and the length |
| `inventor_ilogic_rule_get` | Read one rule, or write every rule of a document to files |
| `inventor_ilogic_rule_set` | Change a rule at a unique anchor, with a backup and a diff |
| `inventor_api_lookup` | Search Autodesk's Inventor API documentation. Works with Inventor closed. |
| `inventor_skill` | List or read the server's guides (skills). Works with Inventor closed. The same skills are at `skill://inventor/<name>/SKILL.md` for a client that supports Skills over MCP. |
| `inventor_orientation` | Resolve each ViewCube face to a world direction for the active document |
| `inventor_run_plugin` | Run a method from a plugin's build output, loaded fresh each call, so a code change needs no restart |
| `inventor_drawing_layout` | Measure a drawing's views, balloons, dimensions and tables, and report collisions |
| `inventor_export_sheet_image` | A drawing sheet, or a region of it, as PNG image content |
| `inventor_view` | Show a part or an assembly in a 3D viewer in a panel, after the user clicks Load. Only in a client that shows MCP App panels. See "See a model in the viewer". |
| `inventor_auto_balloon` | Replace the balloons of one assembly view: one per part, sides chosen per part or limited, in one Undo step |
| `inventor_dialogs` | The modal dialogs that block Inventor, with their text and buttons. Works while Inventor is blocked. |
| `inventor_dialog_click` | Click one visible button of a blocking dialog. Marked destructive, so a client can ask first. |

</details>

## See a model in the viewer

`inventor_view` shows a part or an assembly in the Autodesk Viewer v8, in a panel under the tool call. The user can
turn, zoom, section and measure the model there. It needs Inventor 2025 or later and a client that shows MCP App
panels (ex. Claude Desktop). A client that shows no panel does not list the tool.

1. The model calls `inventor_view`. The panel shows the document, and **Load** and **Cancel**. Nothing is exported yet,
	because a large model takes time. Cancel exports nothing, and tells Claude that you canceled.
2. When you click **Load**, the panel calls `inventor_view_export`. The SVF translator of Inventor exports the
	document to `%LOCALAPPDATA%\TylerWarner\InventorMcp\Viewer\<export ID>\`. The export changes no document. The export ID
	comes from the document name, so a new export of a model replaces the earlier one. An export of a document with
	unsaved changes is never used again, because those changes can be gone at the next Load.
3. The panel loads the viewer from the Autodesk CDN, and checks the script and the style sheet against pinned SHA-384
	hashes (Subresource Integrity) in `src/aps.ts`. A new viewer version needs new hashes. The check does not cover
	`lmvworker.min.js`, which the viewer script loads from the same CDN. The panel then reads each model file that the viewer asks for with
	`inventor_view_file`. The model files do not go to Autodesk or to the model, and the server opens no port.

`inventor_view_export` and `inventor_view_file` are tools that only the panel can call, like `inventor_confirm`. The file
tool sends only the files of an export that the viewer reads, from the folder of its SVF file.

The export folder keeps only the files that the viewer reads (ex. 13 KB of a 280 KB export). The server start and each
export delete the exports that are older than one day, so the folder does not grow when you do not use the viewer.

Load uses the earlier export of the model again, and does not export, when the export is less than one day old, no file
of the model changed after it, and Inventor has no unsaved changes in the model. Each export lists the files of the
model (the document and each file that it references), because an assembly file does not change when one of its parts
changes. The panel shows the time of the export that it uses. When Inventor is not running, Load can still use such an
export. With no such export, the panel tells you to start Inventor and click Load again.

The export changes no document and writes only to the server's own folder, so the viewer tools are read-only: they are
in the read-only tool set, and they do not ask for a confirmation.

The panel follows the theme of the client: the viewer controls use the dark or the light theme of the viewer, and the
background of the 3D view is the background color of the client.

The viewer is version `7.133.0` (the v8 preview, `viewer3D-v8.min.js`), pinned in
`Source/TylerWarner.InventorMcp.UI/src/aps.ts`. The panel gives the viewer its files through an internal function of the viewer, so
change the version only after a check in the viewer. See `Docs/Research/Model-Viewer-Checks.md`.

## Executing code

`inventor_eval_csharp` runs a C# script (Roslyn) against the whole Inventor API, for work that no other tool does,
ex. sketches, features and geometry. `Application` and `Document` are in scope, `System`, `System.Collections.Generic`,
`System.Linq` and `Inventor` are imported, and `Log(...)` records a line for the caller. With no document open,
`Document` is null and the snippet still runs.

`inventor_api_lookup` finds a member and its arguments before a snippet is written. `inventor_run_plugin` runs a
plugin under development with no Inventor restart (`Docs/Plugin-Development-Loop.md`).

<details>
<summary><b>Safeguards</b> (arbitrary execution inside a CAD process is bounded)</summary>

- Each snippet goes to `%LOCALAPPDATA%\TylerWarner\InventorMcp\<year>\executed-code.log` before it runs, with a timestamp, the
	document, the client and the SHA-256 of the code. The code is written in full only the first time.
- A snippet does not run on a document with unsaved changes that a person made (ex. your own edits in Inventor) until
	you allow it. The server asks you, and runs the call again when you allow it. See "Your unsaved changes". Changes from
	earlier tool calls need no answer.
- Roslyn loads on first use. A snippet compiles on the bridge thread, not on Inventor's main thread, and the add-in
	keeps the 64 most recent compiled snippets.
- A snippet runs inside a `SilentOperationScope`, so a dialog cannot stall the dispatcher.
- A result over 40,000 characters (10,000 for a failure) keeps the start and the end, and names a file with the full
	text (`fullTextFile`).

A snippet that throws, or does not compile, returns the exception or the diagnostics with `isError` set.

</details>

## Limit what a model can do

Each tool has `readOnlyHint` or `destructiveHint`, which a client uses to decide when to ask you. These settings add
limits that a model cannot change. The server reads them at start, and reads `alwaysAllowTools` again before each write:

| Setting | Values | Effect |
| --- | --- | --- |
| `tools` | `all` (default) or `read-only` | `read-only` offers only the tools that change no document, and `inventor_start`, `inventor_use_release` and `inventor_window`. There is no `inventor_eval_csharp`, `inventor_run_ilogic`, `inventor_run_plugin`, `inventor_dialog_click` and no tool that sets a value. |
| `confirmWriteTools` | `true` (default) or `false` | `true` asks you before each tool that writes (each tool with `destructiveHint`), and before a call changes a document with your own unsaved changes. If you deny, the call does not run. |
| `alwaysAllowTools` | A list of tool names (default `[]`) | The write tools that run with no question while `confirmWriteTools` is `true`. Always Allow adds a tool to it. See "Always Allow". |
| `alwaysAllowUnsavedChanges` | `true` or `false` (default) | `true` lets each tool change a document with your own unsaved changes with no question. Always Allow in that question sets it. See "Your unsaved changes". |
| `startMode` | `ask` (default), `visible` or `hidden` | How `inventor_start` starts Inventor when the request does not say. A preference, not a limit: no policy locks it. See "Start Inventor hidden or visible". |

### Where the settings come from

The server reads four layers. The first three replace each other, key by key. The policy is a lock: the stricter value
wins, so a user can make a locked install stricter, never less strict.

| Layer | Where | Who changes it |
| --- | --- | --- |
| 1. Shared default | `ToolSettings.json`, embedded in the server | This repository |
| 2. Your own file | `%LOCALAPPDATA%\TylerWarner\InventorMcp\ToolSettings.json` | You. An installer never writes or removes it. |
| 3. Variables | `INVENTORMCP_TOOLS`, `INVENTORMCP_CONFIRM_WRITE_TOOLS` and `INVENTORMCP_START_MODE` in the `env` of the MCP entry | You, for one client entry (ex. one project) |
| 4. Policy | Values `Tools` (string) and `ConfirmWriteTools` (DWORD 0 or 1) in `HKLM\SOFTWARE\Policies\TylerWarner\InventorMcp` or `HKCU\SOFTWARE\Policies\TylerWarner\InventorMcp` | An IT department. Only `HKLM` is a lock: a standard user cannot write it. A user can delete a value in `HKCU` until Group Policy writes it again. A value in either key can only make the settings stricter. |

Your own file has the same keys as the shared default, and comments are allowed:

```json
{
	// Do not ask before each write.
	"confirmWriteTools": false
}
```

A change of a file or a variable has an effect after you restart the server (in Claude Desktop, restart Claude).

### A settings problem

A wrong value in your file or in a variable (a value that is not known, a key that is not a setting, a file that is not
valid JSON) does not give a model more tools. The server ignores the wrong value and asks before each write until you
fix it. A wrong value of `tools` (ex. `readonly`) selects `read-only`, because the server cannot know which set you
meant. Each other wrong value keeps `tools` from the layer below. A variable that version 3.0.0 removed (ex.
`INVENTORMCP_AUTOCLOSE_DIALOGS`) and that is still set is a settings problem too, because it now has no effect. The
server tells you:

- In Claude Desktop chat, each panel shows a banner with the problem, the file and the line. An **Open File** button
  opens your `ToolSettings.json`. While a problem exists, the read tools show the banner too.
- In Claude Code, the first tool call asks you one time, with the problem in the question.
- Each tool result has `settingsProblems`, so the model can tell you.
- The server log has a warning.

A wrong policy value selects `read-only` and asks before each write. Only the IT department can fix it.

### How the client asks you

| Client | How |
| --- | --- |
| Claude Code | A question in the terminal, with the tool, and all the arguments from the model as JSON on one line after the label "Arguments from the model (not checked by the server)". When Always Allow is possible, the form has the field "Allow this call?" with the words of the Claude Code permission prompt: "Yes", "Yes, and don't ask again for <tool>", and "No". Select one, then Accept. When it is not possible, the form has no field: Accept allows the call, and Decline denies it. |
| Claude Desktop chat | A panel under the tool call, with the tool, each argument in its own box under its name (a text value shows as the text itself, ex. a snippet with its line breaks), and the buttons Allow Once, Always Allow and Deny. Esc also denies, and no key allows. A long argument or result shows 5 lines with a scroll bar, and Show all shows all of it. Esc works after you click in the panel, because a panel gets no keys from the chat. The panel runs the call when you click Allow Once or Always Allow, and shows the result. Then it sends a short message to the chat so Claude continues. The message is fixed text with your answer, never the result. Claude Desktop asks you first to allow a message from the panel: click Always allow there to stop that question. After Always Allow, it says whether Always Allow was saved, also when the call fails. |
| A client that can show neither | The call does not run, with `confirmation-not-supported`. Set `confirmWriteTools` to `false` for that client, or use the read-only tool set. |

You are not asked about a call that cannot run. A write call with no value for a required argument fails with
`invalid-arguments`. The server compiles an `inventor_eval_csharp` snippet before it asks, and a snippet that does not
compile returns its compile errors to the model. An add-in older than version 3.0.1 cannot compile with no run, so then
the server asks as before.

You see all of the arguments that run. A call with arguments longer than 32,000 characters does not run, with
`arguments-too-long-to-confirm`, because you could not read them all. The arguments show each invisible character, and
each character that changes the order of text on the screen (ex. a right-to-left override), as `\uXXXX`, so the text
that you read is the text that runs. The panel sends back a digest of the call that it showed, and the server runs the
call only when it is the same. A question for `inventor_close_documents` with `allowUnsavedChanges` says that the unsaved
changes are lost.

### Always Allow

Always Allow in the panel, or "Yes, and don't ask again for <tool>" in Claude Code, allows this call and adds the tool to
`alwaysAllowTools` in your own `ToolSettings.json`. The server makes the file when it does not exist, and keeps your
comments and other keys. After that, the tool runs with no question, in each client. To be asked again, remove the name
from the list. A removal has an effect at the next call, with no restart.

A snippet that you allowed runs as you, so it can also write your file. So the server trusts only the entries that the
file had when the server started, and the entries that your answer added while it runs. An entry that another program
adds (ex. a snippet, a script of the model, or an editor) has an effect only after you restart the client, which keeps a
person in the loop. Until then, the tool asks, and you can answer Always Allow. In Claude Desktop, the process of the
panel leaves a grant with the token of the call, which only the server and the panel know, so the process of the model
trusts your answer.

Always Allow is not offered, and the list has no effect:

- For `inventor_close_documents` with `allowUnsavedChanges`, because that call throws away your unsaved changes.
- When `INVENTORMCP_CONFIRM_WRITE_TOOLS` is set, when a policy sets `ConfirmWriteTools`, or while a settings problem
	exists. Then each write asks.

Always Allow is offered for each write tool, also for the tools that run code (ex. `inventor_eval_csharp`). It does not
cover a change of a document with your own unsaved changes. That is a separate question.

### Your unsaved changes

`inventor_eval_csharp`, `inventor_run_ilogic` and `inventor_set_parameters` do not change a document with unsaved
changes that you made in Inventor (not a tool call), because a call that damages them cannot give them back. The add-in
refuses the call. Then the server asks you, with the document name, and runs the call again when you allow it:

| Client | How |
| --- | --- |
| Claude Code | A second question: "Yes", "Yes, and don't ask again for documents with my unsaved changes", and "No". Accept with no answer selected is "Yes". |
| Claude Desktop chat | After you click Allow Once, the same panel asks the second question, with Allow Once, Always Allow and Deny. |

The question is about your unsaved changes, not about the tool. Always Allow sets `alwaysAllowUnsavedChanges` to `true`
in your own `ToolSettings.json`, and then no tool asks about your unsaved changes. To be asked again, set it to `false`.
The same settings that turn the "Always allow" list off turn it off.

The model cannot skip the question: while the client can ask, the server drops an `allowUnsavedChanges` that the model
sends to these three tools. A client that can neither ask nor show a panel gets the refusal of the add-in, and the
model may pass `allowUnsavedChanges` after you agree in the chat. With `confirmWriteTools` set to `false`, nothing asks,
and the flag of the model applies.

Only your answer adds a trusted entry while the server runs. `inventor_confirm` is a tool that only the panel can call,
and no tool of the server writes the file for a model. A snippet that you allowed can still write it (see "Always
Allow"), and its change waits for the next start. Check the list after a session that ran code you did not read.

The panel calls four tools that only a panel can use: `inventor_confirm`, `inventor_choose_start`,
`inventor_question_state` and `inventor_open_settings`. The viewer calls
two more: `inventor_view_export` and `inventor_view_file`. A client that shows no panel does not see them. Claude Desktop starts the server two times, one process for the model and one for
the panel, so a call that waits for you is a file in `%LOCALAPPDATA%\TylerWarner\InventorMcp\Confirmations\`. Its token works
one time and expires after 10 minutes.

When you come back to a chat, Claude Desktop builds each panel again from the first result of the call. The panel then
asks the server if you answered, shows your answer, and turns its buttons off. For this, the server keeps your answer
(ex. `hidden` or `deny`, with no tool name and no arguments) in the same folder for 30 days. After that, the panel says
that the question is closed.

### Limits

The read-only tool set is not a sandbox: a read-only tool still runs the server's own snippet in Inventor, and the
server still answers the dialogs that `Docs/Dialog-Settings.md` permits. The policy locks the settings, not the
program: in a per-user install the user can replace the server files. See `SECURITY.md`.

## Start Inventor hidden or visible

`inventor_start` starts Inventor in one of two ways:

| Mode | What you get | Use it when |
| --- | --- | --- |
| `visible` | Inventor with its window. When an Inventor with the bridge runs, the session uses it. | You and Claude work in the same model, or you want to watch. |
| `hidden` | A separate Inventor with no window and no Vault sign-in prompt, for this session only. `inventor_window` shows it, and it closes when the session ends, unless a document has unsaved changes. | Claude does the work alone, and you keep working in your own Inventor. |

When a session ends with unsaved changes in its hidden Inventor, the window opens and the Inventor is yours. Save or
close the documents, then click the close button: Inventor ends. With unsaved changes, the close button does not end
it, and the window comes back.

A program that starts Inventor through COM (ex. a script with `Inventor.Application`) can get the hidden Inventor while
it loads. The session then does not use it, and does not close it: `inventor_start` returns `inventor-taken`, and Claude
starts another one. After the start, such a program gets its own Inventor. This needs the add-in of 4.1.0 or later.

A hidden start is not faster than a visible one (see `Docs/Research/Hidden-Inventor.md`). It keeps the window off your
screen, but a dialog still opens there.

When you say how Inventor must start (ex. "start Inventor hidden"), Claude sets `hidden`, and that wins. Else the
setting `startMode` decides:

- `visible` or `hidden`: Inventor starts that way, with no question.
- `ask` (the default): the server asks you, only when a new Inventor must start. An Inventor that already hosts the
	bridge needs no answer, and neither does the hidden Inventor that this session started. The question comes last,
	after the checks that the release is installed and has the add-in.

| Client | How it asks |
| --- | --- |
| Claude Code | A question in the terminal, with the window choice and **Remember my choice**. Decline and Esc start nothing. |
| `claude -p` | No question: nobody can answer, so Inventor starts hidden. See "A run with no person" below. |
| Claude Desktop chat | A panel under the call, with **Show It**, **Hidden**, **Don't Start** (Esc) and **Remember my choice**. The panel sends your choice to the chat, and Claude calls `inventor_start` again with it. |
| A client that can do neither | `start-mode-required`: Claude asks you in the chat, then calls again. |

**Remember my choice** writes `startMode` to your own `ToolSettings.json` (see "Where the settings come from"). Set it
to `"ask"` to be asked again. The server reads the file again before each start, so the change applies at once.

To give one project its own mode, set `INVENTORMCP_START_MODE` in the `env` of its MCP entry, ex. `hidden` for a
project where Claude always works alone. The variable wins over the file, so the question then shows no **Remember my
choice**.

Why the panel does not start Inventor itself: Claude Desktop sends the calls of a panel to a second server process.
The cleanup at the end of a session, `inventor_window` and `inventor_stop` follow the process that started Inventor, so
the start must run in the process of the model.

### A run with no person

`claude -p` starts Inventor hidden on the first call when `startMode` is `ask`. `visible` still wins.

When several releases have the add-in, and neither the prompt nor the session names one, the server starts:

1. The release that ran last. Windows also opens that one when you double-click an Inventor file.
2. Else the newest release that has the add-in.

The result names the release. Each release that runs, also hidden, becomes the default of Windows: Inventor does that
itself. For the same release each time, name it in the prompt or set `INVENTORMCP_RELEASE`.

Another client that closes the question with no answer gets `start-mode-required`, and nothing starts. Set
`INVENTORMCP_START_MODE` to `hidden` for such a run.

## Units and parameter kinds

A number with no unit is in centimeters and radians in the API, in the document's units in iLogic `Parameter()`, and
in the parameter's units in an expression. A parameter result has `internalValue` (centimeters and radians),
`expression` and `displayValue`.

`valueKind` is `Numeric`, `Text`, `Boolean` or `Unknown`, because each kind is written differently. A text parameter
has no internal value, and its expression has no quotation marks.
