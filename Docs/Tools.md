# Tools and code execution

What each tool does, how code execution is bounded, and how to limit what a model can do.

## Tools

<details>
<summary><b>All tools</b> (the list and what each does)</summary>

| Tool | Purpose |
| --- | --- |
| `inventor_session` | Is Inventor reachable, which version, which document is active, the active project, and which open documents are modifiable. `waitSeconds` waits for an Inventor that is still starting |
| `inventor_start` | Start an Inventor release when its bridge is not running, asking which release when several can, and use it. `newInstance` starts one more process of a release that runs |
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
| `inventor_auto_balloon` | Replace the balloons of one assembly view: one per part, sides chosen per part or limited, in one Undo step |
| `inventor_dialogs` | The modal dialogs that block Inventor, with their text and buttons. Works while Inventor is blocked. |
| `inventor_dialog_click` | Click one visible button of a blocking dialog. Marked destructive, so a client can ask first. |

</details>

## Executing code

`inventor_eval_csharp` runs a C# script (Roslyn) against the whole Inventor API, for work that no other tool does,
ex. sketches, features and geometry. `Application` and `Document` are in scope, `System`, `System.Collections.Generic`,
`System.Linq` and `Inventor` are imported, and `Log(...)` records a line for the caller. With no document open,
`Document` is null and the snippet still runs.

`inventor_api_lookup` finds a member and its arguments before a snippet is written. `inventor_run_plugin` runs a
plugin under development with no Inventor restart (`Docs/Plugin-Development-Loop.md`).

<details>
<summary><b>Safeguards</b> (arbitrary execution inside a CAD process is bounded)</summary>

- Each snippet goes to `%LOCALAPPDATA%\InventorMcp\<year>\executed-code.log` before it runs, with a timestamp, the
	document, the client and the SHA-256 of the code. The code is written in full only the first time.
- A snippet does not run on a document with unsaved changes, unless `allowUnsavedChanges` is passed.
- Roslyn loads on first use. A snippet compiles on the bridge thread, not on Inventor's main thread, and the add-in
	keeps the 64 most recent compiled snippets.
- A snippet runs inside a `SilentOperationScope`, so a dialog cannot stall the dispatcher.
- A result over 40,000 characters (10,000 for a failure) keeps the start and the end, and names a file with the full
	text (`fullTextFile`).

A snippet that throws, or does not compile, returns the exception or the diagnostics with `isError` set.

</details>

## Limit what a model can do

Each tool has `readOnlyHint` or `destructiveHint`, which a client uses to decide when to ask you. Two variables in the
`env` of the MCP entry add limits that a model cannot change, because the server reads them only at start:

| Variable | Value | Effect |
| --- | --- | --- |
| `INVENTORMCP_TOOLS` | `read-only` | The server offers only the tools that change no document, and `inventor_start` and `inventor_use_release`. There is no `inventor_eval_csharp`, `inventor_run_ilogic`, `inventor_run_plugin`, `inventor_dialog_click` and no tool that sets a value. The default is `all`. |
| `INVENTORMCP_CONFIRM_RISKY_CALLS` | `true` | The client asks you before `inventor_dialog_click`, before `inventor_close_documents`, before `inventor_stop`, and before each call with `allowUnsavedChanges`. If you decline, or if the client cannot show a question, the call does not run. The default is `false`. |

An unknown value selects the stricter setting, and the server log has a warning.

The read-only tool set is not a sandbox: a read-only tool still runs the server's own snippet in Inventor, and the
server still answers the dialogs that `Docs/Dialog-Settings.md` permits. See `SECURITY.md`.

## Units and parameter kinds

A number with no unit is in centimeters and radians in the API, in the document's units in iLogic `Parameter()`, and
in the parameter's units in an expression. A parameter result has `internalValue` (centimeters and radians),
`expression` and `displayValue`.

`valueKind` is `Numeric`, `Text`, `Boolean` or `Unknown`, because each kind is written differently. A text parameter
has no internal value, and its expression has no quotation marks.
