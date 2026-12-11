# Plugin loop checks

The live checks of the plugin development loop (`Docs/Plugin-Development-Loop.md`), with the reference Design
Automation plugin.

## Checked

On Inventor 2025.4 and .NET 8, through the tools themselves:

- **`inventor_run_plugin`** ran each payload of the reference plugin, one call per case, in under 10 s each. Each call
	bound `inventorServer` to the session and the other arguments by name, guarded and closed the case's documents,
	and returned the line, WARN and ERROR counts of the plugin log.
- **`inventor_drawing_layout`** measured each generated drawing with 0 issues. Every front view group packs at
	0.30 in, and every side view carries its 2 balloons.
- The Design Automation project was built again many times with Inventor running, and the loop's copy ran beside an
	installed copy of the same plugin.
- `inventor_eval_csharp` runs with no document open.
- With `logFilePath` given as the rolling base path `log-.txt`, each call reported only the lines it wrote to the
	shared daily log, with its own warning and error counts. The log helpers also passed outside Inventor against a new
	file, an append, a rewrite shorter and longer than before, a midnight roll, an untouched matching file, and a file
	that a writer still held open.

Not yet run: Inventor 2027. The reference plugin's embedded interop types should make its 2025 build bind there too.

## Measurements

- Visible documents take about two times as long as hidden documents.
- An older published copy of the content held outdated parts, without work points that the drawing needs. A run from
	it succeeded and silently dropped each dimension that depended on them.
- The balloon diameter estimate of 3 times the text height matched the rendered PDF for the reference plugin's
	style, 0.24 in circles on 0.08 in text.
- The reference plugin's balloon spacing went from 0.4 to 0.3 in through `shadowFiles`, with no build.
- `Documents.CloseAll(UnreferencedOnly: true)` threw `E_FAIL` with an unsaved document open.
