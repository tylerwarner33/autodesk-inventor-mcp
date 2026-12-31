# Tools and code execution

What each tool does, and how code execution is bounded. For the settings, see `Docs/Tool-Settings.md`.

## Tools

<details>
<summary><b>All tools</b> (the list and what each does)</summary>

| Tool | Purpose |
| --- | --- |
| `inventor_session` | Is Inventor reachable, which version, which document is active, the active project, and which open documents are modifiable. `waitSeconds` waits for an Inventor that is still starting |
| `inventor_start` | Start an Inventor release when its bridge is not running, asking which release when several can, and use it. `newInstance` starts one more process of a release that runs. `hidden` starts a separate Inventor with no window, for this session only. With no `hidden`, the setting `startMode` decides, and can ask you (see "Start Inventor hidden or visible") |
| `inventor_window` | Show the Inventor of this session, or hide one that `inventor_start` started with `hidden` |
| `inventor_stop` | Close an Inventor that `inventor_start` started in this server, and that this session uses. It refuses when a document has unsaved changes. It ends by force only a hidden Inventor that hangs, after you confirm. When a call hangs, Claude Code asks you at once |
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
| `inventor_dialog_click` | Click one visible button of a blocking dialog. Marked destructive, so a client can ask first. It refuses to run or trust a rule in an iLogic security dialog. |

</details>

## See a model in the viewer

`inventor_view` shows a part or an assembly in the Autodesk Viewer v8, in a panel under the tool call. The user can
turn, zoom, section and measure the model there. It needs Inventor 2025 or later and a client that shows MCP App
panels (ex. Claude Desktop). A client that shows no panel does not list the tool.

1. The model calls `inventor_view`. The panel shows the document, and **Load** and **Cancel**. Nothing is exported yet,
	because a large model takes time. Cancel exports nothing, and tells Claude that you canceled.
2. When you click **Load**, the panel calls `inventor_view_export`. The call goes to the Inventor process
	that `inventor_view` used, also when it is hidden or when more than one Inventor runs. If that process is closed, the
	call goes to the Inventor that the server uses, if that release can open the file. The SVF translator of Inventor exports the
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
export. With no such export, the panel shows **Start Inventor and Load**. It
shows that button at once when no Inventor runs at the call of `inventor_view`. The call then needs the full path of a
saved file, because the server reads the facts from the file and not from Inventor. The button
starts a hidden Inventor, exports the saved file, and closes that Inventor. Changes that you did not
save do not show. The release is the one that had the model, or that the chat uses. If there is none, it is your
default release (the one that ran last), or else the oldest installed release that can open the file. A start makes its
release the default one. When you opened the model in Inventor before the click, the export uses that Inventor.

When you leave the chat and come back, the client builds the panel again, and the model loads by itself from the same
export. It shows **Load** instead when a file of the model changed, the export had unsaved changes, or the client
started again.

The export changes no document and writes only to the server's own folder, so the viewer tools are read-only: they are
in the read-only tool set, and they do not ask for a confirmation.

The panel follows the theme of the client: the viewer controls use the dark or the light theme of the viewer, and the
background of the 3D view is the background color of the client.

The viewer is version `7.133.0` (the v8 preview, `viewer3D-v8.min.js`), pinned in
`Source/TylerWarner.InventorMcp.UI/src/aps.ts`. The panel gives the viewer its files through an internal function of the viewer, so
change the version only after a check in the viewer. See `.agents/rules/model-viewer.md`.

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
	you allow it. The server asks you, and runs the call again when you allow it. Changes from earlier tool calls need no
	answer. See `Docs/Tool-Settings.md`, "Your unsaved changes".
- The snippet helper `SaveDocument` refuses a save that would change a file to a newer Inventor release or update, until
	you agree. A snippet that calls `Save()` itself has no such guard.
- Roslyn loads on first use. A snippet compiles on the bridge thread, not on Inventor's main thread, and the add-in
	keeps the 64 most recent compiled snippets.
- A snippet runs inside a `SilentOperationScope`, so a dialog cannot stall the dispatcher.
- A result over 40,000 characters (10,000 for a failure) keeps the start and the end, and names a file with the full
	text (`fullTextFile`).

A snippet that throws, or does not compile, returns the exception or the diagnostics with `isError` set.

</details>

## Limit what a model can do

The tool settings can offer only the read-only tools, or change when the server asks you before a write. By default,
each tool that writes asks you first. See `Docs/Tool-Settings.md`.

## Start Inventor hidden or visible

`inventor_start` starts Inventor in one of two ways:

| Mode | What you get | Use it when |
| --- | --- | --- |
| `visible` | Inventor with its window. When an Inventor with the bridge runs, the session uses it. | You and Claude work in the same model, or you want to watch. |
| `hidden` | A separate Inventor with no window and no Vault sign-in prompt, for this session only. `inventor_window` shows it, and it closes when the session ends, unless a document has unsaved changes. | Claude does the work alone, and you keep working in your own Inventor. |

When a session ends with unsaved changes in its hidden Inventor, the window opens and the Inventor is yours. Save or
close the documents, then click the close button: Inventor ends. With unsaved changes, the close button does not end
it, and the window comes back.

A session uses one Inventor. When Claude moves to another one (ex. from 2027 to 2025), the hidden Inventor that it used
before closes. It stays open when a document in it has unsaved changes, and Claude asks you what to do. It also stays
open when you see its window, or when it still loads. To work with both, tell Claude to keep both open. An Inventor that you
or another session opened never closes. If you told another session to use the hidden Inventor of this one, that session loses it.

In Claude Desktop, all chats are one session. So a chat that starts or selects another Inventor also closes the hidden one that
another chat used, also when you told that chat to keep both open. An Inventor with unsaved changes stays open.

To learn which Inventor a session uses, ask Claude. `inventor_session` gives the process in use, and `startedHere` lists
the ones that this session started.

A program that starts Inventor through COM (ex. a script with `Inventor.Application`) can get the hidden Inventor while
it loads. The session then does not use it, and does not close it: `inventor_start` returns `inventor-taken`, and Claude
starts another one. After the start, such a program gets its own Inventor. This needs the add-in of 4.1.0 or later.

A start can take some time. When the session moves to another Inventor during that time (ex. with
`inventor_use_release`), it stays there: `inventor_start` returns `session-moved` with the process id of the new
Inventor, which you can use later.

A hidden start is not faster than a visible one. It keeps the window off your
screen, but a dialog still opens there.

When you say how Inventor must start (ex. "start Inventor hidden"), Claude does that. Else the setting `startMode`
decides, and by default it asks you. See `Docs/Tool-Settings.md`, "Start mode".

## Units and parameter kinds

A number with no unit is in centimeters and radians in the API, in the document's units in iLogic `Parameter()`, and
in the parameter's units in an expression. A parameter result has `internalValue` (centimeters and radians),
`expression` and `displayValue`.

`valueKind` is `Numeric`, `Text`, `Boolean` or `Unknown`, because each kind is written differently. A text parameter
has no internal value, and its expression has no quotation marks.
