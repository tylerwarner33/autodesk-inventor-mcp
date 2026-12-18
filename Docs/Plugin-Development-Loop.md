# Plugin Development Loop

How to run a plugin you develop inside a live Inventor session, change its code, and run it again, with no Inventor
restart for each change.

| Tool | Job |
| --- | --- |
| `inventor_run_plugin` | Copy a build output, load the copy into a new context, and call one method on it |
| `inventor_drawing_layout` | Measure the views, balloons, dimensions and tables of a drawing, and report collisions |

The loop was built against a Design Automation plugin that makes assemblies, drawings and exports from a payload.
See [Example: a Design Automation plugin](#example-a-design-automation-plugin).

## Why

Inventor never releases an add-in file that it loaded, so the normal way costs a CAD restart for each code change.
In the loop, Inventor never loads the plugin. The bridge runs a snippet, and the snippet loads a copy of the plugin
into a context that it can throw away.

| | Inventor's own loading | The loop |
| --- | --- | --- |
| What loads | The plugin folder, from an `.addin` manifest | A copy of `bin\`. `bin\` stays unlocked. |
| What starts it | Inventor startup, or the Add-In Manager | An `inventor_run_plugin` call |
| Entry point | `ApplicationAddInServer.Activate` | Any public method |
| Load context | One, for the life of the process | A new collectible one for each call |
| Cost of a code change | Close Inventor, build, open Inventor | `dotnet build`, then call again |

An installed copy of the same plugin can stay loaded, but turn off its "Load Automatically" while you loop, or the
log lines of the two mix.

## How a call works

1. **Copy** the build output to `%TEMP%\TylerWarner.InventorMcp\plugin-loop\<assembly>\<timestamp>`. Copies older than a day are
	removed on later calls.
2. **Replace files** in the copy with `shadowFiles`, optionally, ex. an `appsettings.json` with trial values.
3. **Load** the copy into a new collectible `AssemblyLoadContext`. Each dependency comes from the copy, except
	`Autodesk.Inventor.Interop`, which comes from Inventor.
4. **Bind by name.** A parameter typed `InventorServer` or `Application` gets the session. Each other parameter gets
	its value from `arguments`, or its default. An unknown name, a missing value, or more than one matching overload
	is refused, with the signatures.
5. **Call.** For an instance method, the constructor takes only an `InventorServer`, an `Application` or defaults.
6. **Clean up.** Unload the context, and summarize the lines the plugin wrote to its log. With `closeDocumentsUnder`,
	close the documents that the run opened in that folder, unless `keepDocumentsOpen` is set.

`closeDocumentsUnder` also protects your work: the call does not run while a document in that folder has unsaved
changes. It closes drawings first, then assemblies, then parts.

A new context for each call means new code always wins, and static state starts clean. `Unload` is best effort: a
static that holds a COM object, or an Inventor event handler, keeps the context alive. A plugin must release its
event handlers, or they continue to fire.

## Setting up a new plugin

The loop needs no change in this repository. The plugin must keep six rules:

1. **A public entry point with plain parameters.** A public static method, or an instance method on a class with a
	simple constructor. Give it an `InventorServer` parameter, and otherwise strings, numbers, booleans or enums. To
	pass a payload, pass its file path.
2. **Take the working folder as a parameter.** Do not set `Environment.CurrentDirectory`, an environment variable or
	`Console.Out`, because Inventor is the process. If you must, restore it in a `finally`.
3. **Log to a file, and dispose the logger before you return.** Give the file to the tool as `logFilePath`.
4. **No dialogs on the path it runs.** A modal dialog stops each tool. Take each answer as a parameter.
5. **A target framework that the running Inventor can load.** `net8.0-windows` loads on 2025, 2026 and 2027.
	`net10.0-windows` loads on 2027 only.
6. **Keep the signature of the entry point stable.** A renamed parameter still builds, and fails only in the loop.
	Add a new method instead.

With `EmbedInteropTypes`, one build works on each release. Without it, keep the interop reference `Private=false`.

```csharp
public static class EntryPoint
{
	public static void Run(InventorServer inventorServer, string workingDirectoryPath, bool showDocuments)
	{
		using StreamWriter log = new(@"C:\Work\Logs\loop.log", append: true) { AutoFlush = true };
		// ... build, draw, export, writing progress to 'log' ...
	}
}
```

```json
{
	"buildOutputDirectory": "C:\\repos\\MyPlugin\\Source\\MyPlugin\\bin\\Debug",
	"assemblyFileName": "MyPlugin.dll",
	"typeName": "MyPlugin.EntryPoint",
	"methodName": "Run",
	"arguments": { "workingDirectoryPath": "C:\\Work\\Case1", "showDocuments": false },
	"closeDocumentsUnder": "C:\\Work\\Case1",
	"logFilePath": "C:\\Work\\Logs\\loop.log"
}
```

### The plugin's log

The tool reads back **only what the call wrote**, so one log can keep each run as history:

- **Any logger works**: a file that grows, a file written again on each run, or a rolling log.
- **Give a rolling log by its base path.** `...\Logs\log-.txt` matches `log-*.txt`, also across midnight.
- **Environment variables are expanded**, ex. `%LOCALAPPDATA%\...`.
- **Warnings and errors are counted by text**: `WARN`, `[WRN]`, `ERROR`, `FATAL`, `[ERR]` and `[FTL]` by default.
	Use `warningMarkers` and `errorMarkers` for other formats.
- **The result stays small**: the counts and the last `logTailLines` lines of this run.

Write a header line at the start of each run, with the case and the build time stamps, so a stale build is easy to see.

### Hidden or visible documents

Let the caller choose. Visible documents take about two times as long. Hide them unless you want to watch the run.

## The iteration

1. Look up the API with `inventor_api_lookup` before you use a member you are not sure of.
2. Change the plugin and run `dotnet build`. Inventor stays open.
3. Call `inventor_run_plugin` once for each case.
4. Check the model, not the return value: `inventor_drawing_layout` on each drawing, `inventor_eval_csharp` to read the
	model, and `inventor_health` after a write.
5. Do it again from step 2.

To try a setting from a file beside the assembly with no build, pass the file in `shadowFiles`, measure, and change the
default in the code when the value is right.

## Example: a Design Automation plugin

The reference plugin's own repository has its exact call. The pattern applies to any similar plugin.

**Entry point.** A loop project beside the Design Automation project:

```csharp
public static void Run(InventorServer inventorServer, string workingDirectoryPath, bool exportStep, bool exportRfa, bool exportPdf, bool showDocuments)
```

- **A separate project**, so it can use the plugin's logger. The Design Automation project must not reference the
	logger, because its whole output goes into the app bundle.
- **The working folder goes to an `internal` constructor** through `InternalsVisibleTo`. A public overload would change
	what Design Automation sees through COM late binding.
- **A daily rolling log** in a per user folder (ex. `%LOCALAPPDATA%\<company>\<loop project>\Logs\`), with a header
	for each run: the case, the exports, and the time stamp of each DLL.
- **Global state restored in a `finally`**: the plugin's `InventorServer`, its logger, and `DAS_WORKITEM_ID`.
- **`EmbedInteropTypes`**, so the 2025 build runs on 2026 and 2027.

**Staging.** One folder for each payload, with the layout of a Design Automation work item:

```
<case>\
	content\       a directory junction to the plugin's content folder
	payload.json   the case's payload
	rules.xml      the plugin's rules file
```

Stage from the content folder that the plugin is developed against. An older published copy once had outdated parts,
and the run silently dropped each dimension that needed them.

**The payload set.** Keep one payload for each configuration the plugin must handle, and measure all of them after
each layout change.

**A run:**

```json
{
	"buildOutputDirectory": "<plugin repository>\\Source\\<loop project>\\bin\\Debug",
	"assemblyFileName": "<loop project>.dll",
	"typeName": "<loop project namespace>.EntryPoint",
	"methodName": "Run",
	"arguments": {
		"workingDirectoryPath": "<case folder>",
		"exportStep": false,
		"exportRfa": false,
		"exportPdf": true,
		"showDocuments": false
	},
	"closeDocumentsUnder": "<case folder>",
	"logFilePath": "%LOCALAPPDATA%\\<company>\\<loop project>\\Logs\\log-.txt"
}
```

A case takes 4 to 10 s hidden, and writes `<case>\output.pdf` and `<case>\output\`. Build the loop project after a
change in the Design Automation project or the core, and check in the run header that the core DLL time stamp changed.

**Layout values with no build.** The plugin reads `DrawingLayout` from the `appsettings.json` beside its assembly:

```json
"shadowFiles": { "appsettings.json": "{ \"DrawingLayout\": { \"BalloonSpacingInches\": 0.3 } }" }
```

## Measuring drawings

`inventor_drawing_layout` reports in inches from the lower left corner of the sheet:

- the sheet, the border and each view
- the text box of each dimension, and each parts list, custom table and title block
- the balloons, grouped by the view their leader reaches, with the closest spacing and the extent of the group

It flags as `ISSUE`: overlapping balloons, crossing leaders, a balloon or dimension on another annotation or a table,
and anything outside the border.

A balloon has no range box in the API. Its center is `Balloon.Position`, and a style that scales to its text has a
diameter of about 3 times the text height. Pass `balloonDiameterInches` for a different style.

The tool only reads. It closes a drawing it opened without a save, and leaves an open drawing as it was.

## Rules learned the hard way

- **Do not borrow a document the user has open.** `Documents.Open` returns the open copy, so a snippet that closes
	"its" document closes the user's. Close only what the snippet opened.
- **Close drawings, then assemblies, then parts, and list the documents again before each close.** `Close` on a
	document that an earlier close took throws `E_FAIL`.
- **Match Inventor types by name when you bind.** With embedded interop types, a plugin has its own `InventorServer`
	type, which COM treats as the same and .NET does not.
- **Override `Load`, not the `Resolving` event.** `Resolving` runs only after the default context fails.
- **Check the content, not only the code.** Stale parts make a drawing with no error and a missing feature.
- **A long call can outlast the wait of the MCP client.** The run continues, and the plugin log is the record.

## What the loop cannot cover

- Ribbon, commands, and anything that needs the add-in to be registered.
- `Activate`, `Deactivate`, and a loader that Inventor creates by class id.
- The manifest and the bundle layout.
- Interactive dialogs.
- For a Design Automation plugin, the engine itself. Test with a real work item before a release.

These need one manual pass with the plugin installed. `Docs/Research/Plugin-Loop-Checks.md` has the live checks of
the loop.
