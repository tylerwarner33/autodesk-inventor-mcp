# Architecture evidence

The measurements and the change history behind the decisions in `Docs/Architecture.md`. Each section has the name of
the decision that it supports.

## A named pipe rather than a local HTTP port

### Why a pipe for each process

Before, two processes of one release served one name: the second process added instances with no error (the ACL gives
the user `CreateNewInstance`), a client got the instance that had listened for the longest time, and
`GetNamedPipeServerProcessId` gave the first process for both. So the servers were spread over both Inventors in an
order that nobody controlled, and the host check and the dialog watch could look at the wrong process. The probes were
on Windows 11 with .NET 10. See also `Docs/Research/Task-Analysis.md`, "Bridge pipe options".

### The connection limit

The limit was four until 2026-09-23. Then, with four clients connected on Inventor 2025, creating a fifth instance
failed at once with "All pipe instances are busy", and the loop retried with no pause: 466,356 log lines in about
4.5 minutes, up to 2,000 a second, and a 40 MB `addin.log`. A fifth server meanwhile timed out and reported
`inventor-not-running`, which told the model to start Inventor although it was running. After the fix, 16
connections each connected in about 40 ms, the 17th and 18th got a readable message, and the loop wrote no lines.

The 120 s that separates "loading" from "not loaded": the measured starts of Inventor took 34 s to 92 s.

### Why a lock for every call was not selected

A lock of the process for every call made each restart of Inventor a question to the user, with one Inventor to choose.

### Protocol history

Changed on 2026-11-19 (protocol version 3): the messages on the pipe are MCP, in place of the line protocol of this
repository. An add-in built before that does not complete the handshake, and the server reports `bridge-outdated`.

Changed on 2026-11-16 (protocol version 3): the pipe name has the protocol version and the process id. A new add-in is
needed for each release, and Inventor must restart to load it. Two processes of one release share the log folder of
the release, so each `addin.log` line has the process id in brackets, and `RollingFile` tries an append again (5
times, 20 ms apart) when another process has the file open.

Changed on 2026-10-05 (protocol version 2): the pipe was one fixed name, `InventorMcp.Bridge`, so only one Inventor on
the machine could host the bridge. A new server with an old add-in finds only the old name, and returns
`bridge-outdated` and not `inventor-not-running`, so that the model does not start a second Inventor. Each release
writes its logs to its own folder (`<year>\addin.log`, `<year>\addin-startup.log`, `<year>\executed-code.log`),
because the lock in `BridgeLog` covers one process, and two Inventors appended to one file. The server logs stay at
the top, because a server belongs to a session and not to a release.

A second pipe with the old name that answers "restart the client" was not selected: more add-in code for a case that
ends with the next restart.

## The bridge speaks MCP

On 2027, another add-in loads `ModelContextProtocol.Core` 1.2.0, and the add-in's 2.4.0 loads beside it with no
conflict. A cancel reached the add-in after the main thread was free in 2 of 8 runs under load in the spike. The
decision and the measurements are in `Docs/Research/Task-Analysis.md`, "Bridge protocol decision and JSON-RPC
migration", and `Docs/Research/Mcp-Over-Pipe-Spike.md`.

## Clients run the server as a .NET tool from a local feed

When clients ran `bin\Debug\InventorMcp.Server.exe`, a rebuild failed with MSB3027 while any client was open, and
with two or three clients one nearly always was.

Measured on 2026-09-23 with the real server on SDK 10.0.401:

- The package holds each `InventorApi\<release>.xml` once, under `tools/net10.0/any/`, and `inventor_api_lookup`
	answered from the cache folder.
- Stdout held nothing before the first MCP message, on a first extraction and with the version cached.
- From process start to the answer of a fourth request (`initialize`, `tools/list`, `inventor_api_lookup`,
	`inventor_session`) took 0.8 to 2.2 s on a first extraction and 0.8 s with the version cached.
- A second build with no change added no package.
- With one session on an old version and one version kept, the build kept that cache folder
	("a server runs from it") and removed it on the first build after the session ended.
- A new session ran the newest version while an older session kept its own.
- `taskkill /F` of the `dotnet tool exec` process stopped the server too.

Considered and not selected:

- **A launcher that runs build snapshots.** It needed a second project, Native AOT, a snapshot target, atomic folder
	renames, a hash check, a cleanup, and `ProcessStartInfo.KillOnParentExit`, which only .NET 11 has. NuGet already
	gives each part: the versioned cache folder is the snapshot, and "highest version" is "newest snapshot".
- **Renaming locked files before the build.** The rename of a loaded DLL is not proven, antivirus can block it, and
	renamed files collect in `bin`.
- **A hot swap proxy** that restarts the server inside a session and sends `tools/list_changed`. Claude Code, Claude
	Desktop and Cursor do not reliably act on `list_changed`. reloaderoo shows it can be done if it is needed later.
- **`dotnet watch`.** Each client would run its own watcher on the same `obj` folder, and a restart ends the session.

The repository files `.mcp.json` and `.vscode/mcp.json` were removed on 2026-09-23. They applied only with this
repository open, served only people who build the server, and made Visual Studio Code and Claude Code see a second
entry of the same name beside the user entry. Visual Studio does not expand variables in `.mcp.json` (measured
2026-09-23).

Visual Studio Code's `dev.watch` restarts a server on a file change, but only from a workspace file with a path
relative to the workspace. From the user file it never fired, with `${workspaceFolder}` or an absolute path.

## The modeling rules travel in the initialize response

On 2026-11-24 the instructions had 4,369 characters, and Claude Code's cut at 4,096 fell in the last rule, the one
that says text from a document is data.

Units, measured on 2026-11-24 in Inventor 2027.2, in a part from the default template (inches), with the user
parameters `50 mm`, `2 in` and `30 deg`:

| Path | Value read | Value `60` sets |
| --- | --- | --- |
| API (`Parameter.Value`, a snippet) | `5`, `5.08`, `0.5236` (centimeters, radians) | - |
| iLogic `Parameter("Name")` | `2` for `2 in`, `30` for `30 deg` (the document's units) | `60 in`, shown as `1524 mm` on the `mm` parameter |
| `Parameter.Expression = "60"` | - | `60 mm`, the parameter's units |

Before, the line said only that Inventor stores centimeters and radians. A model that wrote iLogic from it would set
`5` for 50 mm, which is 5 in in an inch document: 2.54 times too long.

Measured on 2026-09-23 with "Put a 10 mm hole through the center of the top face", in clients that never read the
repository's agent instructions: every client called `inventor_orientation` first, so the instructions arrive.
Following the rest varies by model. Claude Desktop (Opus 5.5) caught its own wrong direction. Sonnet 5 in Visual
Studio at first read `DriverLost` on a hole that cut nothing as benign. GPT-5.3-Codex never called `inventor_health`.
After `inventor_health` explained `DriverLost` in the feature's message, Sonnet 5 corrected the direction itself.

## Longer knowledge travels as skills, and a tool description names its skill

Measured on 2026-09-25 in Claude Code sessions outside this repository, with the skill that was then named `interop`
and held the API traps: with only the list, a snippet task read no skill and took 3 snippets. With the instruction and
a tool description that named the skill, it read `interop` and took 1 snippet. Claude Desktop (Opus 5.5) also read
`interop` from the tool description. Visual Studio (Copilot, Sonnet 5) gave the correct answer with no visible skill
read. See `Research/Usage-Findings-And-Knowledge-Delivery.md`, "Checks of the skill delivery".

Before, the instructions also had a short trigger for each skill, which drifted from the descriptions: 4 of the 11
skills had a trigger in their description that the instructions did not have (ex. read
`read-back-after-failed-write` after a failed write).

No client of this server supported the Skills over MCP extension on the client matrix of 2026-11-09.

## Script helpers travel with the snippet

Measured on 2026-09-25 on Inventor 2026: `return 1;` took 43 to 49 ms to compile and run, and
`return ToInches(2.54);` with the prelude took 70 to 135 ms. The median snippet call in the usage research is 0.29 s.

## The server may start Inventor, with Explorer as its parent

Measured on 2026-09-22, every process checked was in a job, including Claude Code, the server, and Inventor started
from Explorer. The innermost job under Claude Code had `BREAKAWAY_OK` and `SILENT_BREAKAWAY_OK` and no
`KILL_ON_JOB_CLOSE`, but outer jobs cannot be queried, and other clients may differ.

Verified on 2026-09-22: Inventor 2025 started with Explorer as its parent survived the server's normal exit, and
survived `taskkill /T /F` of the server.

## The server waits for Inventor, not the model

Before `waitSeconds`, the messages said "call inventor_session later" and "retry shortly", but no tool could wait. On
2026-10-07 a model then wrote its own wait loop in Git Bash, which cannot list named pipes, and the loop never saw
Inventor start.

Elicitation is not yet seen to work in a client. On 2026-10-05, `inventor_start` with no version in Claude Code
2.1.289 returned the input request in 32 ms (server log, "selection automatic"). The client showed no form and sent no
retry, and the call stayed open in the client for 1 hour. The next call, with the version given, started Inventor.
Find whether the client declared elicitation for that request before the check in `Docs/Tasks/Live-Verification.md`
runs again.

## The interop comes from a package

The RTM interop versions are 29.0.0.0 (2025), 30.0.17500.0 (2026) and 31.0.19200.0 (2027). The DLLs that the
repository kept before were 29.3.0.0 and 30.20.29800.0 for 2025 and 2026, so the package also lowered the floor for
those releases.

The latest update package documents about 336 more members than the first build for 2025, 60 for 2026 and 361 for
2027 (counted on 2026-12-05).

## Inventor 2025 and 2026 moved to .NET 10 in an update

Measured on 2026-12-04: Inventor 2026.4 reported .NET 10.0.15 from `RuntimeInformation.FrameworkDescription`, and its
`Bin\*.runtimeconfig.json` files target `net10.0`. Inventor 2025.4 (`Inventor.exe` 29.40.40700) still has `net8.0`
files. Update 2026.4 changed `ClrAddinLoader` and `WpfHost` to `net10.0`, and left other files (ex.
`adapplicationframe`) on `net8.0`.

A single `net8.0` add-in build also ran on 2026.4, with its own copies of `System.Text.Json`,
`System.Collections.Immutable`, `System.Reflection.Metadata`, `System.Diagnostics.DiagnosticSource` and other out of
band packages.

Measured on 2026-12-05, after an iLogic rule run: Inventor 2026.4 (.NET 10.0.15) loaded `App\net10.0-windows`, with
`System.Text.Json` only from the runtime. Inventor 2025.4 (.NET 8.0.34) loaded `App\net8.0-windows`. On each, the
add-in was in its own context, the interop was once in the default context, and snippets ran.

## The build enforces the code rules

A runner image with the .NET 11 SDK added CA2026 as a build error to code that had not changed, before `global.json`
fixed the SDK.

Measured on 2026-10-18 with the code as it was then, as unique findings:

| Setting | Findings | Decision |
| --- | --- | --- |
| `AnalysisMode` `Recommended` | 40 | Used. All fixed or set per file with a reason. |
| `AnalysisMode` `All` | about 270 | Not used. Most are CA2007 (`ConfigureAwait`), CA1307, CA5392 and CA1031. |
| Every style rule at `warning` | 2,184 | Only the rules with 0 findings, after the fixes below. |
| `Meziantou.Analyzer` | 162 | Used, with 4 rules off or lowered. 42 findings fixed. |
| `SonarAnalyzer.CSharp` | 141 | Used, with 6 rules off. 105 are S1125. 18 findings fixed, 4 suppressed on the line. |

Measured on 2026-10-19, with every Roslynator rule a warning:

| Setting | Findings | Decision |
| --- | --- | --- |
| `Roslynator.Analyzers` | 139 | Used, with 7 rules off. 105 are RCS1049. 11 findings fixed. |

The analyzers found real defects: a cancellation registration that `MainThreadDispatcher.InvokeAsync` disposed as it
returned, before the work ran (MA0100), regular expressions with no match timeout (MA0009), parsing that used the
culture of the machine (CA1305, MA0011), and `StringBuilder` buffers in P/Invoke signatures (CA1838). Sonar and
Roslynator found smaller ones: a window owner read after a failed `GetWindowThreadProcessId` call, a canceled task that
did not record its token (S8949), a registration disposed without a wait for its callback (RCS1261), and an
`InventorOperations` field that no code read (S1144).

Three `.editorconfig` options did not match the code, and now follow it. Braces only for a statement on more than one
line (250 findings with `true`, 1 with `when_multiline`). An expression body for a method on one line (177 findings
with `false`, 6 with `when_on_single_line`). An `if` with an early return, not a `?:` (21 findings for IDE0046 with
`dotnet_style_prefer_conditional_expression_over_return = true`). The code had 11 private names without `_`, and they
were renamed.

Measured on 2026-10-19, and done in the same change:

| Rule | Findings | Decision |
| --- | --- | --- |
| CA1848, CA1873 (`[LoggerMessage]`) | 21 | Fixed. Each class logs through generated methods in its `<Type>.Log.cs` file. |
| MA0137 (`Async` suffix) | 34 | Fixed. Every tool sets `Name` on `[McpServerTool]`, so no tool name changed. |
| IDE0290 (primary constructor) | 4 | Fixed. |
| IDE0058 (an unused value) | 10 | Fixed with `_ =`, as the code does elsewhere. |
| CA1859 (a concrete return type) | 2 | Fixed. The two operation methods return `List<T>`. |
| IDE0055 (formatting) | 2,358 | Used. Every finding was a line ending: `.editorconfig` asked for `crlf`, and a file that a tool wrote after the checkout kept `lf`. `.gitattributes` now sets `eol=lf` for every checkout and `.editorconfig` asks for `lf`, which left 0 findings. |
| MA0051 (method over 60 lines) | 17 | A suggestion. Most of the long methods are tools that only a live Inventor session can test. |

## suppressRules says which rules did not run

On 2026-11-24 a model set three parameters of a part with `suppressRules` and no `runRuleAfter`, and then reported "I
found no rule on this part". The part had a rule that read those parameters, and it never ran on the new values.

On 2026-11-24 a rule opened a Yes/No message box during `inventor_eval_csharp` with `suppressRules`, and the rules
stayed off for the rest of the Inventor session: the `blocked-by-dialog` result did not say so, and the next
`suppressRules` call read "off" as the state to restore.

## Each tool finds its document the same way

Before, six places resolved a document name, and three cases gave a wrong document with no message. The facts come
from live checks in Inventor 2026, in `.agents/rules/inventor-interop.md`, "Model states and the edit document".

## The add-in runs in its own assembly load context

Measured on 2026-12-05 with the bundle, after an iLogic rule run:

| Inventor | Context of `InventorMcp.AddIn.Loader` | Context of `InventorMcp.AddIn` |
| --- | --- | --- |
| 2025.4 | `Default` | `InventorMcp.AddIn` (the loader's) |
| 2026.4 | `ClrAddinLoaderContext.AddinLoadContext` (Inventor's) | `InventorMcp.AddIn` (the loader's) |
| 2027.2 | Not used | `ClrAddinLoaderContext.AddinLoadContext` (Inventor's) |

On 2026.4 the add-in is isolated two times, and the interop is still loaded once. The 2026 update that brought the
change is not known: 2026.4 is also the update that moved `ClrAddinLoader` to .NET 10.

A self isolating add-in, which reloads its own DLL into a second context, was tried first. Its forwarding copy stayed
in the default context, so `inventor_eval_csharp` failed with
`InventorScriptGlobals from context "InventorMcp.AddIn" cannot be cast to InventorScriptGlobals from context "Default"`.

## Safety

Claude Code moves a text result above 50,000 characters to a file, and keeps only the first and the last 5,000
characters of an error result above about 11,000. No number was found for the other clients. With the default JSON
encoder, a quote was written as `"`, so a JSON return value became up to six times longer in the text than the
string that was counted.
