# Architecture evidence

The checks and the change history behind the decisions in `Docs/Architecture.md`. Each section has the name of the
decision that it supports.

## A named pipe rather than a local HTTP port

### Why a pipe for each process

Before, two processes of one release served one name: the second process added instances with no error (the ACL gives
the user `CreateNewInstance`), a client got the instance that had listened for the longest time, and
`GetNamedPipeServerProcessId` gave the first process for both. So the servers were spread over both Inventors in an
order that nobody controlled, and the host check and the dialog watch could look at the wrong process. See also
`Docs/Research/Task-Analysis.md`, "Bridge pipe options".

### The connection limit

The limit was four. With four clients connected, the fifth instance failed at once with "All pipe instances are
busy", and the accept loop tried again with no pause, so `addin.log` grew very fast. A fifth server meanwhile timed
out and reported `inventor-not-running`, which told the model to start Inventor although it was running. With 16
connections and a pause after a failed accept, each connection connected at once, the 17th got a readable message,
and the loop wrote nothing.

The 120 s that separates "loading" from "not loaded" is above the longest measured start of Inventor.

### Why a lock for every call was not selected

A lock of the process for every call made each restart of Inventor a question to the user, with one Inventor to choose.

### Protocol history

Protocol version 3, second change: the messages on the pipe are MCP, in place of the line protocol of this
repository. An add-in built before that does not complete the handshake, and the server reports `bridge-outdated`.

Protocol version 3, first change: the pipe name has the protocol version and the process id. A new add-in is needed
for each release, and Inventor must restart to load it. Two processes of one release share the log folder of the
release, so each `addin.log` line has the process id in brackets, and `RollingFile` tries an append again when another
process has the file open.

Protocol version 2: the pipe was one fixed name, `InventorMcp.Bridge`, so only one Inventor on the machine could host
the bridge. A new server with an old add-in finds only the old name, and returns `bridge-outdated` and not
`inventor-not-running`, so that the model does not start a second Inventor. Each release writes its logs to its own
folder (`<year>\addin.log`, `<year>\addin-startup.log`, `<year>\executed-code.log`), because the lock in `BridgeLog`
covers one process, and two Inventors appended to one file. The server logs stay at the top, because a server belongs
to a session and not to a release.

A second pipe with the old name that answers "restart the client" was not selected: more add-in code for a case that
ends with the next restart.

## The bridge speaks MCP

On 2027, another add-in loads `ModelContextProtocol.Core` 1.2.0, and the add-in's 2.4.0 loads beside it with no
conflict. Under load, a cancel sometimes reached the add-in after the main thread was free. The decision and the checks
are in `Docs/Research/Task-Analysis.md`, "Bridge protocol decision and JSON-RPC migration", and
`Docs/Research/Mcp-Over-Pipe-Spike.md`.

## Clients run the server as a .NET tool from a local feed

When clients ran `bin\Debug\InventorMcp.Server.exe`, a build failed with MSB3027 while any client was open, and with
two or three clients one nearly always was.

Checked with the real server:

- The package holds each `InventorApi\<release>.xml` once, under `tools/net10.0/any/`, and `inventor_api_lookup`
	answered from the cache folder.
- Stdout held nothing before the first MCP message, on a first extraction and with the version cached.
- A server answered its first requests in about 1 to 2 s on a first extraction, and faster with the version cached.
- A second build with no change added no package.
- The build kept the cache folder of a version that a session still ran, and removed it on the first build after the
	session ended.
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

The repository files `.mcp.json` and `.vscode/mcp.json` were removed. They applied only with this repository open,
served only people who build the server, and made Visual Studio Code and Claude Code see a second entry of the same
name beside the user entry. Visual Studio does not expand variables in `.mcp.json`.

Visual Studio Code's `dev.watch` restarts a server on a file change, but only from a workspace file with a path
relative to the workspace. From the user file it never fired, with `${workspaceFolder}` or an absolute path.

## The modeling rules travel in the initialize response

The instructions grew past 4,096 characters, and Claude Code's cut fell in the last rule, the one that says text from
a document is data.

Units, checked on Inventor 2027.2, in a part from the default template (inches), with the user parameters `50 mm`,
`2 in` and `30 deg`:

| Path | Value read | Value `60` sets |
| --- | --- | --- |
| API (`Parameter.Value`, a snippet) | `5`, `5.08`, `0.5236` (centimeters, radians) | - |
| iLogic `Parameter("Name")` | `2` for `2 in`, `30` for `30 deg` (the document's units) | `60 in`, shown as `1524 mm` on the `mm` parameter |
| `Parameter.Expression = "60"` | - | `60 mm`, the parameter's units |

Before, the line said only that Inventor stores centimeters and radians. A model that wrote iLogic from it would set
`5` for 50 mm, which is 5 in in an inch document: 2.54 times too long.

Checked with "Put a 10 mm hole through the center of the top face", in clients that never read the repository's agent
instructions: each client called `inventor_orientation` first, so the instructions arrive. Following the rest varies
by model. Claude Desktop (Opus 5.5) caught its own wrong direction. Sonnet 5 in Visual Studio at first read
`DriverLost` on a hole that cut nothing as benign. GPT-5.3-Codex never called `inventor_health`. After
`inventor_health` explained `DriverLost` in the feature's message, Sonnet 5 corrected the direction itself.

## Longer knowledge travels as skills, and a tool description names its skill

Checked in Claude Code sessions outside this repository, with the skill that was then named `interop` and held the API
traps: with only the list, a snippet task read no skill and took more snippets. With the instruction and a tool
description that named the skill, it read `interop` and got it right in one snippet. Claude Desktop (Opus 5.5) also
read `interop` from the tool description. Visual Studio (Copilot, Sonnet 5) gave the correct answer with no visible
skill read. See `Research/Usage-Findings-And-Knowledge-Delivery.md`, "Checks of the skill delivery".

Before, the instructions also had a short trigger for each skill, which drifted from the descriptions: some skills had
a trigger in their description that the instructions did not have (ex. read `read-back-after-failed-write` after a
failed write).

No client of this server supported the Skills over MCP extension when it was added.

## Script helpers travel with the snippet

On Inventor 2026, the prelude added a few tens of milliseconds to a snippet, which is small against a typical snippet
call.

## The server starts Inventor as its child process

Until 4.1.0, the server assigned Explorer as the parent of Inventor. These checks are of that method.

Each process checked was in a job, including Claude Code, the server, and Inventor started from Explorer. The innermost
job under Claude Code had `BREAKAWAY_OK` and `SILENT_BREAKAWAY_OK` and no `KILL_ON_JOB_CLOSE`, but outer jobs cannot
be queried, and other clients may differ.

Inventor 2025 started with Explorer as its parent survived the server's normal exit, and survived `taskkill /T /F` of
the server.

The job of `dotnet tool exec` comes from `ProcessReaper` in the .NET SDK. It sets only `KILL_ON_JOB_CLOSE`, and removes it
when the child ends.

Measured on 2026-12-20 with Inventor 2025.4, 2026.4 and 2027.2, with the child process start and a test client that ran
`dotnet tool exec`. Each row is one start on each release, and the result was the same on all three:

| Start | The client | Inventor |
| --- | --- | --- |
| Normal | Closed stdin | Stayed open |
| Hidden | Closed stdin | Ended |
| Hidden | Ended `dotnet tool exec` by force | Ended |

Measured on 2026-12-22 with Claude Code 2.1.355 and Inventor 2027.2. For the last two rows, the server ran through
`dotnet tool exec`, and only the process of Claude Code was ended, as in a crash:

| Start | Claude Code | Inventor |
| --- | --- | --- |
| Normal | `/exit` | Stayed open |
| Hidden (2026.4) | `/exit` | Ended |
| Normal | Ended by force | Ended 0.2 s later |
| Hidden | Ended by force | Ended at the same moment |

Inventor got `DOTNET_ROLL_FORWARD=Major` from the start chain. Inventor 2025 still loaded .NET 8.0.34, and 2026
and 2027 loaded .NET 10.0.16, because `Major` applies only when the required major version is missing.

## The server waits for Inventor, not the model

Before `waitSeconds`, the messages said "call inventor_session later" and "retry shortly", but no tool could wait. A
model then wrote its own wait loop in Git Bash, which cannot list named pipes, and the loop never saw Inventor start.

In Claude Code 2.1.289, `inventor_start` with no version returned the input request, but the client showed no form, sent
no retry, and kept the call open. Claude Code 2.1.355 shows it (2026-12-22). It uses the new protocol (`server/discover`),
and answered two input requests in one call: the release form, then the window question. Inventor 2026 then started
hidden, as chosen.

## The interop comes from a package

The RTM interop versions are 29.0.0.0 (2025), 30.0.17500.0 (2026) and 31.0.19200.0 (2027). The DLLs that the
repository kept before were 29.3.0.0 and 30.20.29800.0 for 2025 and 2026, so the package also lowered the floor for
those releases.

The latest update package of each release documents members that its first build does not have.

## Inventor 2025 and 2026 moved to .NET 10 in an update

Inventor 2026.4 reports .NET 10 from `RuntimeInformation.FrameworkDescription`, and its `Bin\*.runtimeconfig.json`
files target `net10.0`. Inventor 2025.4 still has `net8.0` files. Update 2026.4 changed `ClrAddinLoader` and `WpfHost`
to `net10.0`, and left other files (ex. `adapplicationframe`) on `net8.0`.

A single `net8.0` add-in build also ran on 2026.4, with its own copies of `System.Text.Json`,
`System.Collections.Immutable`, `System.Reflection.Metadata`, `System.Diagnostics.DiagnosticSource` and other out of
band packages.

After an iLogic rule run, Inventor 2026.4 loaded `App\net10.0-windows`, with `System.Text.Json` only from the runtime,
and Inventor 2025.4 loaded `App\net8.0-windows`. On each, the add-in was in its own context, the interop was once in
the default context, and snippets ran.

## The build enforces the code rules

A runner image with the .NET 11 SDK added CA2026 as a build error to code that had not changed, before `global.json`
fixed the SDK.

Findings on the code when each analyzer was added:

| Setting | Findings | Decision |
| --- | --- | --- |
| `AnalysisMode` `Recommended` | 40 | Used. All fixed or set per file with a reason. |
| `AnalysisMode` `All` | about 270 | Not used. Most are CA2007 (`ConfigureAwait`), CA1307, CA5392 and CA1031. |
| Every style rule at `warning` | over 2,000 | Only the rules with 0 findings, after the fixes below. |
| `Meziantou.Analyzer` | 162 | Used, with 4 rules off or lowered. |
| `SonarAnalyzer.CSharp` | 141 | Used, with 6 rules off. Most are S1125. |
| `Roslynator.Analyzers` | 139 | Used, with 7 rules off. Most are RCS1049. |

The analyzers found real defects: a cancellation registration that `MainThreadDispatcher.InvokeAsync` disposed as it
returned, before the work ran (MA0100), regular expressions with no match timeout (MA0009), parsing that used the
culture of the machine (CA1305, MA0011), and `StringBuilder` buffers in P/Invoke signatures (CA1838). Sonar and
Roslynator found smaller ones: a window owner read after a failed `GetWindowThreadProcessId` call, a canceled task that
did not record its token (S8949), a registration disposed without a wait for its callback (RCS1261), and an
`InventorOperations` field that no code read (S1144).

Three `.editorconfig` options did not match the code, and now follow it: braces only for a statement on more than one
line, an expression body for a method on one line, and an `if` with an early return, not a `?:` (IDE0046). Private
names without `_` were renamed.

Done in the same change:

| Rule | Decision |
| --- | --- |
| CA1848, CA1873 (`[LoggerMessage]`) | Fixed. Each class logs through generated methods in its `<Type>.Log.cs` file. |
| MA0137 (`Async` suffix) | Fixed. Every tool sets `Name` on `[McpServerTool]`, so no tool name changed. |
| IDE0290 (primary constructor) | Fixed. |
| IDE0058 (an unused value) | Fixed with `_ =`, as the code does elsewhere. |
| CA1859 (a concrete return type) | Fixed. The two operation methods return `List<T>`. |
| IDE0055 (formatting) | Used. Each finding was a line ending: `.editorconfig` asked for `crlf`, and a file that a tool wrote after the checkout kept `lf`. `.gitattributes` now sets `eol=lf` for every checkout and `.editorconfig` asks for `lf`, which left 0 findings. |
| MA0051 (method over 60 lines) | A suggestion. Most of the long methods are tools that only a live Inventor session can test. |

## suppressRules says which rules did not run

A model set three parameters of a part with `suppressRules` and no `runRuleAfter`, and then reported "I found no rule
on this part". The part had a rule that read those parameters, and it never ran on the new values.

A rule opened a Yes/No message box during `inventor_eval_csharp` with `suppressRules`, and the rules stayed off for the
rest of the Inventor session: the `blocked-by-dialog` result did not say so, and the next `suppressRules` call read
"off" as the state to restore.

## Each tool finds its document the same way

Before, six places resolved a document name, and three cases gave a wrong document with no message. The facts come
from live checks in Inventor 2026, in `.agents/rules/inventor-interop.md`, "Model states and the edit document".

## The add-in runs in its own assembly load context

Checked with the bundle, after an iLogic rule run:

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
