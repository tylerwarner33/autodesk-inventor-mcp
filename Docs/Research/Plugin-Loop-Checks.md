# Plugin loop checks

The live checks of the plugin development loop (`Docs/Plugin-Development-Loop.md`), with the reference Design
Automation plugin.

## Checked

On Inventor 2025.4, .NET 8.0.30, on 2026-09-22, through the tools themselves:

- **`inventor_run_plugin`** ran the reference plugin's nine payloads, one call per case, 6.3 to 9.9 s each. Each call
	bound `inventorServer` to the session and the other five arguments by name, guarded and closed the case's
	documents, and returned the plugin log's line, WARN and ERROR counts.
- **`inventor_drawing_layout`** measured all nine generated drawings: **0 issues** each. Every front view group
	packs at 0.30 in (7 to 9 balloons, 1.80 to 2.40 in), and every side view carries its 2 balloons.
- The Design Automation project was rebuilt repeatedly with Inventor running, and the loop's copy ran beside an
	installed copy of the same plugin.
- `inventor_eval_csharp` runs with no document open.

Not yet run: Inventor 2027. The reference plugin's embedded interop types should make its 2025 build bind there too.

Later on 2026-09-22, eleven live calls through the reference plugin's loop project, 5.6 to 14.3 s each, with
`logFilePath` given as the rolling base path `log-.txt`. Each call reported only the lines it wrote to the shared
`log-20260922.txt` (323 to 541 lines), with its own warning and error counts. The log helpers were also run outside
Inventor against a new file, an append, a rewrite shorter and longer than before, a midnight roll, an untouched
matching file, and a file a writer still held open. All ten cases passed.

## Measurements

- Visible documents cost about twice the run time: the nine payloads took 162 s visible and 79 s hidden in the same
	kind of session.
- An older published copy of the content held outdated versions of 21 of its 110 parts, without work points the
	drawing needs. A run from it succeeded and silently dropped every dimension that depended on them.
- The balloon diameter estimate of 3 times the text height matched the rendered PDF for the reference plugin's
	style, 0.24 in circles on 0.08 in text.
- The reference plugin's balloon spacing went from 0.4 to 0.3 in through `shadowFiles`, with no build.
- `Documents.CloseAll(UnreferencedOnly: true)` threw `E_FAIL` with an unsaved document open.
