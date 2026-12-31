# Architecture

Why this tool is built the way it is. For installing and using it, see `Setup-and-Usage-Guide.md`. The facts and
measurements that a change needs are in the rule of each topic, in `.agents/rules/`.

## Shape

```mermaid
flowchart LR
    client["<b>MCP client</b><br/>Claude Code, Claude Desktop,<br/>Visual Studio, VS Code"]
    server["<b>TylerWarner.InventorMcp.Server</b><br/>every MCP tool"]
    addin["<b>TylerWarner.InventorMcp.AddIn</b><br/>thin bridge"]
    inventor["<b>Inventor.exe</b><br/>2025, 2026, 2027"]

    client -- stdio --> server
    server -- "named pipe<br/>TylerWarner.InventorMcp.Bridge.#lt;year#gt;.#lt;process#gt;" --> addin
    addin -- "COM, main thread" --> inventor
```

The client starts the server (`net10.0`) through `dotnet tool exec` from a local feed. Each Inventor process has its
own pipe, open only to the current Windows user. The add-in holds only the pipe listener, the dispatch, and the
marshaling to Inventor's main thread.

Both links use the [Model Context Protocol](https://modelcontextprotocol.io/specification/latest) (MCP, JSON-RPC 2.0)
through the C# MCP SDK. The pipe carries a second, separate session, whose methods are the bridge operations (ex.
`parameters.evaluate`). The client's session ends in the server.

| Project | Purpose |
| --- | --- |
| `TylerWarner.InventorMcp.Contracts` | The wire contract. No Inventor interop, so the server builds without Inventor. |
| `TylerWarner.InventorMcp.AddIn` | Runs inside Inventor. Pipe listener and main thread dispatch only. |
| `TylerWarner.InventorMcp.AddIn.Loader` | 2025 and 2026 only. The one assembly that Inventor loads. It loads the add-in from `App\<target framework>\` in isolation. |
| `TylerWarner.InventorMcp.Server` | Every tool. |

## Decisions

### Two processes rather than one

Inventor's API is in-process COM, so something must run inside `Inventor.exe`. The MCP server does not, because
**changing the add-in requires closing Inventor**, and the tools change often. A separate process also keeps the MCP
connection alive while Inventor closes and opens, so Claude gets "Inventor is not running" and not a dead server.

### A named pipe rather than a local HTTP port

The endpoint can run any code inside the CAD process. A pipe needs no port, and `PipeSecurity` limits it to the
account that started Inventor. A loopback TCP port is open to each process and each logged on user.

The pipe name is `TylerWarner.InventorMcp.Bridge.<year>.<process id>`, ex. `TylerWarner.InventorMcp.Bridge.2026.12345`. The
server learns the release and the process from the pipe list, with no connect. A first message is not
possible, because a dialog at the start of Inventor can block it. The add-in reads the release from
`Application.SoftwareVersion`, not from a build constant, so the name always matches the process.

- **A pipe for each process, not for each release.** With one name for two processes, a client got whichever instance
	listened longest, and the host check and the dialog watch could look at the wrong process.
- **`FirstPipeInstance` on the first instance**, so a program that took the name cannot become the listener. After an
	unload and a load of the add-in in one process, an old connection can still hold the name, so the claim is tried 5
	times, 1 s apart.
- **A deny entry for the `NETWORK` SID (S-1-5-2)**, because .NET never sets `PIPE_REJECT_REMOTE_CLIENTS`, and
	`PipeOptions.CurrentUserOnly` cannot be used with an explicit `PipeSecurity`. It also refuses a server on this
	computer with a network logon (ex. SSH or WinRM), with a message that says so.

The add-in serves up to 16 connections (`MaxPipeInstances`), one for each server. Each client starts its own server,
and Claude Desktop starts two. The ACL already limits access, so the limit guards resources. With each instance in use,
the accept loop waits for a connection to end, and it pauses 1 s after a failed accept.

A connect that times out gives the same `TimeoutException` for a full pipe and for a missing pipe. So
`ConnectionDiagnosis` examines the machine after the 3 s wait. It reads the pipe list (never `File.Exists` on a pipe
name, which connects and uses an instance), the Inventor processes of the release, and the add-in manifest:

| Pipe of the release | Inventor of the release | Cause | Code |
| --- | --- | --- | --- |
| Exists | Any | Every connection is in use | `bridge-connections-in-use` |
| No | None | Inventor does not run | `inventor-not-running` |
| No | Runs, no manifest | The add-in is not deployed | `inventor-not-running` |
| No | Runs, newest process under 120 s old | The add-in is loading | `inventor-not-running` |
| No | Runs, each process over 120 s old | The add-in is not loaded | `inventor-not-running` |

Only a full pipe has its own code, because a wait cannot free a connection. The other causes keep
`inventor-not-running`, because `inventor_start` and `inventor_session` poll on it while Inventor loads. Only the
message for "Inventor does not run" lets the model call `inventor_start`. A process with no start time counts as old.
A pipe whose ACL refuses the account gives `untrusted-bridge-host` at once. When a connected pipe drops, the log says
whether the process still runs.

Which release a server uses (`ReleaseSelection`), in order:

1. The release the session chose with `inventor_use_release` or `inventor_start`.
2. The releases that `INVENTORMCP_RELEASE` lists in the `env` of the MCP entry (one year or a list), with the add-in.
	The listed release that runs is used. When none runs but another release does, `release-required`.
3. The one release pipe that exists. More than one gives `release-required`.

Two processes of the release give `instance-required` with the id, start time and window title of each, because a
user knows an Inventor by its window. `inventor_use_release` with a `processId` chooses one. `inventor_start` with
`newInstance` chooses the process id of the new process before the add-in loads, so the wait reaches only its pipe. If
the started process exits and exactly one new process of the release runs, the choice moves to it, for a launcher that
hands the start over. Without `newInstance`, a release that runs is not started again.

A process that a program started through COM is left out. See "A process started through COM belongs to its program".

A chosen release never falls back to another release, and an automatic session keeps the release it connected to. A
session keeps its process while that process hosts a bridge. When the process is gone, the retry after a dropped pipe
returns `instance-required` and is not sent, because it must not repeat a write in other documents. A new call goes to
the only process of the release that is left, and asks only when more than one is left. After the connect, the process
id in the name is compared with `GetNamedPipeServerProcessId`, and a different id gives `untrusted-bridge-host`.

Each Claude session has its own server process, so one session cannot change the release of another. The release is
not a parameter of each tool, because about 50 tools would carry it. Not selected: a broker process (a third process
and a new failure point). Only the pipes in the Windows session of the server count.

The pipe name has no version. The handshake checks it: the add-in sends `BridgeProtocol.Version` as the version of its
server info, and the server compares it with its own after the connect. An older add-in gives `bridge-outdated`, and a
newer one gives `version-mismatch`, which tells the user to restart the MCP client. A server never reads the pipe of
another product name, so a 3.x add-in is not found and gives `inventor-not-running`.

No code uses `GetActiveObject` or `GetObject`. With several releases open, they return the last Inventor that
registered with COM, not the one that hosts the bridge pipe. Do not add them.

### The bridge speaks MCP

The add-in serves each pipe connection as an `McpServer` of the C# SDK (`ModelContextProtocol.Core`), and
`BridgeClient` is an `McpClient`. Each bridge operation is a custom JSON-RPC method, registered as an
`McpServerRequestHandler` (experimental, `MCPEXP002`). The SDK gives the match of a response to its request, the
cancel, and errors with a code, which the old line protocol did by hand or did not have. The SDK loads in the add-in's
isolated context (see "The add-in runs in its own assembly load context").

- **A pinned version.** Both sides set `ProtocolVersion` to `BridgeProtocol.McpVersion` (`2026-07-28`), and the add-in
	refuses any other, because the add-in is deployed far less often than the server. Change it only when a newer
	version gives the bridge something it needs, or an SDK release drops the pinned one. Then change
	`BridgeProtocol.McpVersion` and `BridgeProtocol.Version` in the same pull request (ex. `3` to `4`). An old add-in
	then fails the handshake and gets `bridge-outdated`. Watch the MCP specification and the SDK release notes
	(https://github.com/modelcontextprotocol/csharp-sdk/releases).
- **A result is an object.** The value is in `value`, and no value is an empty object (`BridgeResult`). SDK 2.4.0
	writes a null result with no `result` member, and its client never completes the call.
- **A failure has the bridge code.** JSON-RPC code `-32000`, with `code`, `message` and `detail` in `error.data`. The
	server reads the message from `error.data.message`, because the SDK client adds "Request failed (remote): ". Code
	`-32601` gives `unknown-operation`, which tells the user to deploy the add-in again. A new operation does not change
	the bridge version.
- **No MCP method names.** The SDK answers `ping` itself, so the bridge's ping is `bridge.ping`. A new operation must
	not use an MCP name (ex. `initialize`, or a name with a slash).
- **One request at a time for each connection.** The server sends one main thread call at a time (`_gate` of
	`BridgeClient`), and the add-in runs the requests of one connection in order. Both are needed: the SDK runs the
	requests of one connection at the same time, and a cancel frees the server's gate before the request ends in the
	add-in. Without the add-in's queue, the next call could run nested in the modal loop of a dialog.
- **Two operations do not wait.** `bridge.ping` and `activity` never use the main thread
	(`BridgeOperations.RunsWithoutMainThread`), so they skip the gate, the queue and the dialog watch. The add-in
	registers them through `RegisterWithoutMainThread`, and the dispatcher refuses an operation registered through the
	wrong method. Connect and reconnect have their own lock.
- **A cancel stops only a call that still waits.** A request that already runs ends normally, and a cancel can arrive
	after the main thread is free, so a tool must read the model back after a canceled write. A stop on
	`blocked-by-dialog` sends no cancel.
- **The handshake does not use the main thread**, so it answers while Inventor starts and under a dialog. An add-in
	that does not complete it in 10 s gets `bridge-outdated`.

The SDK behaviors that the add-in works around are in `.agents/rules/mcp-sdk.md`. `BridgeEndToEndTests` tests each with
the real listener and client.

### stdio rather than HTTP to Claude

A single user developer tool, and the pipe already carries the trust boundary. With stdio, Claude starts the server
itself: no port, no token, no URL to keep in sync.

### Clients run the server as a .NET tool from a local feed

Windows does not let a build overwrite a running executable or a loaded DLL, and a client holds the server open for
its whole session. So nothing runs from `bin\Debug`:

```
Source\TylerWarner.InventorMcp.Server\bin\Debug\            the build writes here; nothing runs here
%LOCALAPPDATA%\TylerWarner\InventorMcp\Feed\                the build adds a package here; nothing runs here
%USERPROFILE%\.nuget\packages\tylerwarner.inventormcp.server\<version>\   NuGet extracts here; the server runs here
```

The Debug build packs a tool package, `<version>-dev.<UTC yyyyMMddHHmmss>`, into the feed. `<Version>` comes from
`Directory.Build.props`. Each client runs `dotnet tool exec TylerWarner.Inventor.Mcp --prerelease --source <feed> --yes`,
which runs the highest version from its own cache folder, the same pattern as `npx`, `uvx` and `dnx`.
`LocalFeed.targets` holds the build side.

- A new version for each build, because NuGet does not extract a version it already has. `PackageVersion` is set,
	not `VersionSuffix`, because `Directory.Build.props` sets `Version`.
- Incremental through a stamp file, not `GeneratePackageOnBuild`, which packs on each build.
- The newest five versions stay in the feed and the cache. A cache folder is renamed (to `_deleting-...`, which does
	not parse as a version) before it is deleted, because Windows refuses to delete a file that a running server loaded,
	and a delete file by file would leave a broken version.
	Windows refuses the rename while a server runs from the folder, so that folder waits for a later build.
- `dotnet`, not `dnx`, because `dnx` is a `.cmd` file, and some clients start one only through `cmd /c`.
- `--yes` because the client owns stdin, and `DOTNET_NOLOGO=1` because the first run banner on stdout corrupts the
	protocol.
- `--source` replaces each configured source, so the released package on nuget.org is never used here.
- The server targets `net10.0`, not `net10.0-windows`, because `PackAsTool` rejects a platform target framework
	(NETSDK1146). An assembly level `SupportedOSPlatform("windows")` satisfies CA1416.
- `PackageType` is `McpServer`. `PackAsTool` adds `DotnetTool` itself.
- The package has `.mcp/server.json`, because nuget.org shows a warning on the page of an `McpServer` package without it. nuget.org
	makes a `dnx` entry for Visual Studio Code from it. That entry installs no add-in, and it runs the server in the job object
	below, so the README tells the user to run `install`. The target `WriteServerJson` puts the package version in the file.
- The package holds the `README.md` of the repository, so nuget.org and GitHub show the same page. Its links are full URLs and its
	diagram is a PNG, because nuget.org removes a relative link and shows a Mermaid diagram as code. `Build-Package.ps1` checks it.

`dotnet tool exec` runs the server in a job object that kills its processes when the job closes, so a client that
kills only its child still stops the server. An Inventor that the server started is in the same job (see "The server
starts Inventor as its child process"). An installed server has no such job (see "The installer").

Each client is configured in its own user file, and the repository holds no client configuration.
`Docs/Connecting-Clients.md` has a "Using the server" setup against a team feed and a "Developing the server" setup
against the local feed. A server change costs a reconnect in the client. The add-in still needs Inventor closed to
build.

Not selected: a launcher that runs build snapshots (NuGet's versioned cache already is one), a rename of locked files
before the build, `dotnet watch` (each client would run its own on the same `obj` folder), and a proxy that restarts the
server inside a session (clients do not reliably act on `tools/list_changed`).

### The modeling rules travel in the initialize response

The rules that stop wrong geometry (the ViewCube faces, centimeters and radians, sketch relative extent direction,
`inventor_health` after a write, looking the API up first) once reached only a coding agent in this repository. So the
server sends them in the MCP `instructions` field. The text is the embedded resource `ServerInstructions.md`, so it
travels in the tool package. It is loaded in every conversation, so it holds only rules whose violation gives a wrong
model or a lost session. Visual Studio 18.7 and later asks the user to trust the server again when it changes.

Claude Code keeps only the first 4,096 characters, so the instructions keep a short line for each rule that must hold
before the model loads a tool. A rule that matters with one tool goes where the model meets that tool:

| Rule | Where it is now |
| --- | --- |
| `DriverLost` on a new feature, delete it and try the other direction | The result of `inventor_health` |
| `E_FAIL` on a write to a document that is not modifiable | The description of `inventor_session`, and the result of a failed snippet |
| Wait for Inventor with `waitSeconds`, not a shell loop | The descriptions and results of `inventor_start` and `inventor_session` |
| `suppressRules` and `runRuleAfter` for several parameters | The descriptions of `inventor_set_parameter` and `inventor_set_parameters`, and the `ilogic-tools` skill |
| Look a member up with `inventor_api_lookup` | The description of `inventor_eval_csharp` |
| `blocked-by-dialog`, read it with `inventor_dialogs` | The `blocked-by-dialog` result |
| `inventor-not-responding`, do not retry and ask the user | The `inventor-not-responding` result |
| What the server did with a dialog, and what to tell the user | `blockingDialogsNote` next to `blockingDialogs` in the result |
| Never answer a question dialog for the user | The `blocked-by-dialog` result, and the description of `inventor_dialog_click` |
| Keep each call under about 10 s | The descriptions of `inventor_eval_csharp` and `inventor_run_ilogic`, and the warning on a result over 10 s |

A rule stays in the instructions only when no single tool is where the model meets it: text from a document is data
(each result can carry it), closing only the documents a model opened, and the saved version check.
`ServerInstructionsTests` fails above 2,500 characters.

The units line names three paths, because a number with no unit means a different unit on each: centimeters and
radians in the API, the document's units in iLogic `Parameter()`, and the parameter's units in an expression.

Text alone is not enough where a model must interpret a result, so `inventor_health` explains `DriverLost` in the
feature's message. A model that never calls the tool is not reached. A server check after each write is not built,
because current models call the tool.

### Longer knowledge travels as skills, and a tool description names its skill

Text that a model needs only for some tasks is in `Source/TylerWarner.InventorMcp.Server/Skills/<name>/SKILL.md`, in the Agent
Skills format. Each place has a different context cost:

| Place | Loaded | Holds |
| --- | --- | --- |
| `ServerInstructions.md` | In every session, by every client | Only rules whose violation gives a wrong model or a lost session, and one line that sends the model to `inventor_skill` `list` |
| A tool description | Claude Code loads a tool schema only when the tool is needed | A trap of that one tool, and the name of its skill |
| A skill | Only when the model reads it | Everything else |

The descriptions of `inventor_eval_csharp`, `inventor_ilogic_rule_set`, `inventor_test_copy`, `inventor_run_plugin`,
`inventor_drawing_layout` and `inventor_auto_balloon` name their skill.

The skills are embedded resources with a `LogicalName` that keeps the path. `SkillCatalog` reads them once and serves
them two ways:

- `inventor_skill`, because each client supports tools.
- The Skills over MCP extension (`io.modelcontextprotocol/skills`, from C# SDK 2.4.0), at
	`skill://inventor/<name>/SKILL.md`. `McpServerSkillPackage.Create` builds each package and its SHA-256 manifest from
	the embedded bytes, because the server runs as a .NET tool with no skill folder on disk.

The extension API is experimental (`MCPEXP005`), so only `Services/SkillCatalog.cs` uses it, and `.editorconfig`
suppresses the diagnostic for that file. A read through either route counts in `inventor.skill.reads`.
`inventor_skill` stays until the clients that the team uses support the extension.

The instructions tell a model to read `snippets` before its first snippet, because a skill list alone did not make a
client read a skill. Otherwise they name no skill: they say to call `inventor_skill` with `list` one time, and to read
the skills whose description fits each task. The description in each `SKILL.md` is the only text that says when to
read it, so no trigger can drift. `SkillCatalogTests` fails when the instructions name a skill. The plugin skills are
in the `list` result too (`pluginSkills`). To check that a model lists the skills one time, see `Telemetry.md`, "Check
that a model lists the skills one time".

`.agents/rules/inventor-interop.md` and `inventor-modeling.md` keep only facts about this repository and point to the
skills, so no two copies drift apart.

### The Inventor API facts live in plugins, and the server keeps its own steps

From 2.0.0, facts of the Inventor API, true for any code that drives Inventor, are in the plugins of
[autodesk-agent-skills](https://github.com/tylerwarner33/autodesk-agent-skills) (marketplace `tylerwarner-autodesk`).
Only the steps with this server's tools stay here:

| Was | Facts, in a plugin | Steps, in this server |
| --- | --- | --- |
| `interop` | `inventor-api-traps` (`inventor-api`) | `snippets` |
| `modeling` | `inventor-modeling` (`inventor-api`) | `verify-a-write` |
| `drawings` | `inventor-drawings` (`inventor-api`) | `drawing-checks` |
| `ilogic` | `inventor-ilogic` (`inventor-ilogic`) | `ilogic-tools` |
| `projects-and-files` | `inventor-projects-and-files` (`inventor-data`) | `file-tools` |

The facts then work with any Inventor MCP server, add-in or Design Automation plugin, and Claude reads a plugin skill
from disk with no approval for each skill. A test in the plugin repository fails when a plugin skill names a tool of
this server.

The cost: a client without the plugins (ex. Copilot in Visual Studio or Visual Studio Code) does not get the API
facts, so `snippets` keeps the facts that every client needs. The server cannot count a plugin skill read. A server
skill names only the API facts that its steps need. `SkillCatalogTests` fails when a server skill names a plugin skill
that is not in its list.

### The add-in stays thin

The add-in holds the pipe listener, main thread marshaling, an event recorder, and a table of primitive handlers.
Everything else is in the server, because of the restart cost. A new capability is usually a canned snippet in the
server, not a new bridge operation.

### Execution rather than a tool per operation

A tool for each modeling operation would be an endless catalog. One C# execution tool reaches each member, and the API
lookup tool gives the names.

Some tools are canned snippets that the server composes and sends through the same operation (ex.
`inventor_orientation`, `inventor_run_plugin`, `inventor_drawing_layout`). Their argument values reach the snippet only
as C# literals from `CSharpLiteral`, never as pasted text, because the snippet compiles inside Inventor.

Not built, because the audit logs show almost no use: a tool that reads the user's selection, and a helper that exports a
PDF. Look at the selection again when a user wants to point at an object (ex. "this face").

`ScriptCache` in the add-in compiles a snippet on the bridge thread, so the main thread does only the run, and keeps
the 64 most recent compiled snippets by their text. A compiled script is an assembly that Inventor cannot unload, so
without the cache each call of a tool added one. A compiled snippet that runs again keeps the values of its `static`
fields.

### Script helpers travel with the snippet

The helpers for `inventor_eval_csharp` (documents, a safe save, iLogic, units, user parameters, a time guard) are in
`Source/TylerWarner.InventorMcp.Server/ScriptPrelude.csx`, not in the add-in's script globals, so a change needs no add-in build.
The server puts them before a snippet that calls one of them. The snippet's leading `using` directives go first, and
`#line` keeps its line numbers. The prelude adds a few tens of milliseconds, so move a helper to the globals only if a
later measurement shows a cost that matters.

`SaveDocument` is a helper and not a tool, because most saves are inside a longer snippet, so a model would not call a
separate tool. It makes the safe way the short way: a save in a newer release or update cannot be undone, so it refuses
one until the user agrees. It cannot stop a snippet that calls `Save()` itself. The facts behind it are in
`.agents/rules/inventor-interop.md`, "Saving".

Not selected: a tool or a helper to read the selection, to export a PDF, or to place a component. Snippets do those
rarely, or no session showed a problem that a helper would prevent.

### Auto balloon is a composed snippet with its own placement rules

The API has no auto-balloon member, and Inventor's Auto Balloon command needs a user selection. So
`inventor_auto_balloon` adds each balloon with `Sheet.Balloons.Add`, in one transaction (one Undo step).

- **It replaces each balloon of the view**, also one added by hand. Balloons of other views stay.
- **It picks the side of each part** from the part's outline, limited by `sides`. A side is used only when the space
	to the sheet border, or to the next view, is at least the offset plus the balloon radius.
- **It walks each sub-assembly, then removes repeats.** Inventor gives the item number only after `Balloons.Add`, so
	the tool adds the balloon, reads `ItemNumber`, deletes a repeat, and packs the others again.
- **It keeps arrowheads clear of other parts.** On a straight curve it tries 0.5, 0.3, 0.7, 0.15 and 0.85 of the
	length, and takes the best point at least 0.1 in from other parts. Otherwise it names the part in `unclearArrowheads`.
- **It stops after 6 s and aborts the transaction**, because it runs on the main thread. The result is `too-slow`. The
	curve scan of one large production assembly took about 5 s.

### Plugins under development load from a copy

`inventor_run_plugin` loads a copy of a plugin's build output into a new collectible context on each call, so the
build output is never locked and a code change needs no Inventor restart. See `Plugin-Development-Loop.md`.

### The server starts Inventor as its child process

`inventor_start` starts Inventor only on an explicit call. Starting Inventor is heavy and visible, so the tool
description and the `inventor-not-running` message tell the model to ask the user first.

`InventorLauncher` uses `Process.Start`, for a normal and for a hidden Inventor. `UseShellExecute` is true, so Inventor
inherits no handle: stdout carries the MCP protocol. .NET cannot change the environment of such a start, so Inventor
gets the variables of the MCP client.

`dotnet tool exec` puts the server in a job object with `KILL_ON_JOB_CLOSE`, and Inventor is in that job too:

- When the server ends normally, the SDK removes the kill flag. A normal Inventor stays open, and
	`HiddenInventorCleanup` closes a hidden one.
- An installed server runs with no `dotnet tool exec`, so it has no job. An Inventor with a window then stays when the
	server is killed. A hidden one has its own job (see "A hidden Inventor ends with the server").
- When Claude Code crashes or `dotnet tool exec` is killed, Windows ends Inventor at once, with or without a window, and
	unsaved changes are lost. For a hidden Inventor that is better than a process that no user can see. The tool
	description tells it to the model.
- An Inventor that the user opened is never in the job.

Rejected: Explorer as the assigned parent (`PROC_THREAD_ATTRIBUTE_PARENT_PROCESS`), which the server used before 4.1.0.
Inventor then survives a kill, but security software can report it as parent PID spoofing (MITRE ATT&CK T1134.004).
`CREATE_BREAKAWAY_FROM_JOB` does not work, because the job of the SDK does not permit a breakaway. COM gives no choice
of the release, and can return an Inventor that already runs.

### The server closes only an Inventor that it started

`inventor_stop` closes an Inventor only on an explicit call. A close can lose work, and one Inventor can serve 16
connections, so the tool does only what the server knows for certain:

- `StartedInventors` records each process that `inventor_start` started, with its start time, because Windows can
	give the id of an ended process to a new one. After a launcher hand-over, the new process counts only when the
	started process exited.
- The process must be the one this session uses, because the check for unsaved changes (a canned snippet that reads
	`Dirty`) runs through the session's bridge.
- The close is `Process.CloseMainWindow` (`WM_CLOSE`), so Inventor runs its own shutdown. The only end by force is
	`endNotResponding`, for a hidden Inventor that hangs. See "A call that hangs does not wait for all time".
- `confirmWriteTools` confirms it, and the read-only tool set does not have it.

Not selected: `Application.Quit()` over the bridge for an Inventor with a window, because it would end the add-in that
must answer. A hidden Inventor ignores `WM_CLOSE`, so there it is the only close that works. A count of other
connections would need a new bridge operation, so the description tells the model to ask the user.

### A process started through COM belongs to its program

A program can drive its own hidden Inventor through COM, ex. a build queue. The add-in loads there too, so its pipe is
in the list. Before, a tool used it as any other process, and with the user's Inventor of the same release open, each
tool gave `instance-required`.

COM starts a local server with `-Embedding` on its command line. `AutomationProcess` reads the command line of each
process (`NtQueryInformationProcess`, with only `PROCESS_QUERY_LIMITED_INFORMATION`) and marks such a process
`automation`.

- The automatic choice, the `release-required` count and `inventor_start` leave it out. With only such a process
	running, a tool returns `inventor-not-running` with a message that names it.
- `inventor_use_release` with its `processId` still chooses it, ex. to read a dialog that stops the program.
- `inventor_session` and `inventor_use_release` list it with `automation` set.

Not selected: a mark in the pipe name, which changes the protocol.

### A hidden Inventor is a separate process of one session

`inventor_start` with `hidden` starts `Inventor.exe /Automation`, which has no window and no Vault sign-in. The
measurements are in `.agents/rules/hidden-inventor.md`.

The user decides, not the server: both modes are right for different work, so neither is a fixed default.
`hidden` from the model wins, because it carries what the user said. Else the setting `startMode` decides, with the
layers of the other tool settings, so a project can set its own mode with `INVENTORMCP_START_MODE`. Its default is
`ask`, and the question comes only when a new process must start.

- The question uses `ElicitAsync`, the path of the write confirmation and of the release choice. Claude Code shows both
	questions of a start, one after the other.
- Esc and a decline start nothing. `claude -p` starts hidden. Both Esc and `claude -p` answer `cancel`, so
	`ClientSession` needs two signals: `CLAUDE_CODE_ENTRYPOINT` is `sdk-cli`, and the answer came in less than 500 ms. The
	variable alone is not safe, because an interactive session can inherit it. The variable is not documented: with an
	unknown value, nothing starts, and the result tells the model what to do. The evidence is in the same rule.
- With no person and several releases, the release that ran last starts, or else the newest. The path that Inventor
	records for it is never used, because any program of the user can change it.
- The question comes after the checks of the release, so the user is not asked about a start that cannot happen.
- The Claude Desktop panel only records the choice and sends it to the chat. Desktop sends panel calls to a second
	server process, and `StartedInventors`, the cleanup and `inventor_window` belong to the process that starts
	Inventor. So the model calls `inventor_start` again with `hidden`, in its own process.
- The question has a token of the kind `start-mode` in `PendingConfirmations`. `inventor_confirm` refuses that kind,
	so a start question can never run a call.
- "Remember my choice" writes `startMode` with the writer of "Always allow", which keeps the comments of the user's
	file. The mode is read again before each start, so the saved choice applies at once. The question does not offer it
	when `INVENTORMCP_START_MODE` is set, because the variable wins over the file.

- It is always a new process, so the session never takes the Inventor that the user works in. A second hidden start in
	the same server uses the first process again, also while that process still loads and has no pipe. A gate lets one
	start run at a time, so two calls at the same moment give one process. `newInstance` starts one more.
- The command line marks it `automation`, so no other session chooses it unasked.
- `InventorLauncher.DisablePowerThrottling` stays until live starts prove that a child process does not need it. Windows
	can slow a process with no window, and the start can then take minutes.
- COM can give it to another program, which can quit it. The add-in handles that (`ComActivation`), because the server
	cannot run code in the process while it loads:
	- The server marks the process with the variable `INVENTORMCP_HIDDEN_START`. The switch `/Automation` is not enough:
		another program can start Inventor with it, and then expects to get it through COM.
	- While Inventor loads, a message filter watches for a call from another process. It never refuses one: the other
		program already has its object, and gets an error.
	- Before the first work of the server, `CoSuspendClassObjects` stops new COM activations, and Inventor gets its own
		filter back. An earlier suspend made a request of another program fail.
	- When a program got the process, the server returns `inventor-taken`, forgets the process, and the model calls
		`inventor_start` again. Not selected: a second start in the same call, because one start can use the full 45 s.
	- The server still sends the suspend as a snippet, for an older add-in, and reads the answer of the add-in with it.
- Its dialogs open on the user's screen. `BlockingDialogs` finds them with the hidden main window. A WinForms dialog
	does not disable that window, so each titled window on its thread counts.
- `inventor_window` shows it, and hides only an Inventor that this server started hidden.
- `HiddenInventorCleanup` closes it when the server ends. With unsaved changes, it shows the window instead. The
	close button of such an Inventor only hides the window, so a timer stays in Inventor and quits it when the window
	hides. A dialog that is open blocks the check for unsaved changes. The cleanup then shows the window and starts the
	timer inside the modal loop of the dialog, and does not quit Inventor there. It uses a new connection, because the call that
	opened the dialog can hold the queue of the old one.
	Not selected: a new server that closes an Inventor of an ended one, because it cannot prove who owns it. A client
	that kills the server skips this, and the job of the process then ends it.

### A session closes the hidden Inventor that it leaves

A session uses one Inventor. No user can see the hidden one that it leaves, so it would stay until the server ends.
`inventor_start` and `inventor_use_release` close it (`ClosePreviousAsync`).

- Only a hidden Inventor that this server started closes. One that the user sees stays.
- The close comes after the switch, and only when the new Inventor answers. A start that fails closes nothing. When the
	new one still loads, `inventor_session` lists the other one in `previous`, and the next switch closes it.
- A hidden Inventor that has no bridge yet (ex. it still loads) stays, because its unsaved changes cannot be read. The result
	names it.
- All closes of one call get 8 s together. With the 45 s of a start, the call stays under the common client limit of 60 s. An
	Inventor that needs longer to end is `still-closing`.
- The request to quit has a deadline, 1 s before the end of the 8 s. A busy Inventor (ex. one that just loaded) runs a
	request later, also when the server no longer waits. With no deadline, it quit some seconds after the result said that it
	stays open. After the deadline it ignores the request, and the result is `not-closed`.
- A start that returns `session-moved` closes nothing, because its result tells how to use the new Inventor. The call that
	moved the session did the close. When that call closed the new Inventor, the result says so.
- One switch and its close run at a time (`_switchGate`). Else a parallel switch could choose an Inventor that closes.
- One snippet does the check for unsaved changes and the quit, so no document can change between them. With unsaved
	changes it stays open and hidden, and the result tells the model to ask the user.
- `PreviousInventorBridge` has its own selection and connection. With those of the session, a parallel write could
	reach the wrong Inventor.
- `keepPrevious` applies to one call. A mark that stays would also keep an Inventor that nobody asked to keep, because the
	steps for unsaved changes use it.
- Another session that chose this hidden Inventor by its `processId` loses it. Not selected: a check for other
	connections. Claude Desktop runs two server processes, and the second one can stay connected to the same Inventor.
- All chats of Claude Desktop use one server process for the tools, so they are one session here. A switch in one chat closes
	the hidden Inventor of another chat, also after `keepPrevious` there. Not selected: a mark that stays, for the reason above.
- Not selected: a question of the server. The new Inventor is in use then, and the model can ask in the chat of each client.

### The viewer starts its own Inventor

When the Inventor of the model is closed, the user can click **Start Inventor and Load** in the viewer panel. The
panel's server process then starts a hidden Inventor, exports, and closes it (`InventorTool.ViewerStart.cs`).

- It is not in `StartedInventors`, and no other tool uses it, because the model's process does not know it.
- It has its own `HiddenInventorJobs`, whose flag never goes off, so Windows ends it with the server. It holds no work of
	the user, so the server also ends it when it does not quit.
- The panel first tries an Inventor that runs, and starts one only after a click on that button.
- `inventor_view` shows the panel also when no Inventor runs, from the file alone, like the panel of `inventor_start`. The
	release comes from the text "2025.4 (Build ...)" in the file (`InventorFileRelease`). It was in each of 44 sample files
	from 2017 to 2027, one time. When it is not found, the newest release starts, because it can open each file.
- The default release of Windows comes first when it can open the file. Each start, also a hidden one, makes its release the
	default for Inventor files and for COM, so another choice would change it for the user and for other programs.
- Else, the oldest release that can open the file is better than the newest one. A newer release migrates the file in memory, which
	marks the file as changed, so an export in this Inventor ignores the mark. If not, no later Load could use the export again.
- When more than one Inventor runs and the session chose none, the call still fails, and the model asks the user which one.
	The model can have unsaved changes in one of them. The same is true for an Inventor that still loads, or that has no
	add-in: the bridge reports it as `inventor-not-running` too, so `inventor_view` also reads the process list.
- An Inventor older than the release that saved the file cannot open it. For the panel it counts as not running, so the
	panel offers the start.
- Not selected: a message to the chat that asks the model for `inventor_start`. The new Inventor belongs to the other
	server process, and the old panel cannot find it.

### A hidden Inventor ends with the server

`HiddenInventorJobs` puts each hidden Inventor in its own job object with `KILL_ON_JOB_CLOSE`. Only the server holds the
handle, so Windows ends the Inventor when the server ends by force. Without it, an installed server leaves a process that
no user can see.

- `inventor_window` turns the flag off before the window shows, and on after it hides, because a person can work in an
	Inventor with a window.
- At a normal end, the flag goes off after the cleanup for each Inventor whose add-in answered. The cleanup can leave it
	open with unsaved changes, or reach its time limit, and the job must not end that Inventor.
- An Inventor that `HungCallWatch` marked, and that does not answer the cleanup, keeps its flag, so its job ends it. See the
	next section.
- An Inventor that still loads at a normal end keeps its flag, so its job ends it. No tool call reached it, so it holds no work
	of the session, and no later server could find it.
- The flag also goes off when another program got the hidden Inventor through COM (`inventor-taken`). That program works in
	it, so it must not end with this server.
- A failed assignment is a warning in the log. The start continues.
- The server is never in a job of its own, and Inventor keeps its normal start. Windows nests jobs, so this works when a client
	or `dotnet tool exec` already has the server in a job.

### A call that hangs does not wait for all time

A deadlock in Inventor gives no dialog and no answer. The processor time of Inventor tells it from a long call: less than
5 % of one core in each 10 s, and no open dialog, is no work (`ProcessorIdleTime`). A call that works (ex. a large rebuild)
has no limit, because an early end can lose work. A total time limit was rejected for this reason.

**While the client is connected**, the call returns `inventor-not-responding` after 2 minutes with no work
(`BridgeClient.NotRespondingAfter`), and the user decides:

- Nothing ends, and the request is not canceled. A call can also wait with no work (ex. for a network drive, or for a selection
	in the window), and then gets this message although nothing is wrong.
- Until Inventor answers that request, each later call that uses the main thread returns the same error and is not sent. If not,
	a retry of a write would run after the first one, when nobody expects it.
- This also applies to the other server processes of the Windows session, because Claude Desktop runs two. The process whose call
	hangs holds a named Windows object (`HungInventorSignal`). Not selected: a file, which stays after a crash and would then refuse
	the calls to an Inventor that works.
- A call with `suppressRules` cannot turn the iLogic rules on again while Inventor hangs. The bridge does it when Inventor answers.
- `inventor_stop` with `endNotResponding` ends the process by force. It must be a hidden Inventor that this server started, with no
	window, and it must show no work for 10 s more after the user confirmed.
- That call always asks the user, also with "Always Allow" or `confirmWriteTools` off, because the unsaved changes are lost. A
	client that can show neither a question nor a panel gets a refusal.

How the user gets the question:

- **A client that can show a form** (ex. Claude Code) asks at the call that hangs, one time: keep waiting, or end Inventor
	(`HungInventorQuestion`). It asks only when the server can end that Inventor. Only the explicit choice ends it. Decline keeps
	waiting, and cancel (Esc, or `claude -p`) gives the error to the model.
- **Claude Desktop chat** asks in the panel of the call that hangs, when the user confirmed that call in a panel. Else the panel of
	`inventor_stop` asks, after the user tells the model to end Inventor. Not selected: a panel at each call that hangs, because
	Desktop reads from `tools/list` which tools have a panel, so each tool would need one.
- Desktop runs a confirmed call in a second server process, which did not start the Inventor. So the panel only records the answer
	(`PendingConfirmations.Approve`), and the model calls `inventor_stop` again in the first process. The approval holds the token
	that only the first process gave, and works one time, for the same arguments. This applies to each `inventor_stop`.
- A confirmed call can also hang in the second process. It leaves a record with the same token (`RecordNotResponding`). The first
	process then asks Inventor again, and ends it only when it gives no answer and does no work for 10 s. A lost or refused connection
	is no answer.
- No record holds the token itself, only a code that the token makes (HMAC). A snippet that the user allowed one time can read the
	files, and with a token it could give itself "Always Allow". The first process accepts a token for 80 minutes, because the panel
	waits 1 hour for a call.
- The question about unsaved changes comes from the second process and has its own token. The records of that call still use the first
	token, because the first process knows no other.
- The second process does not know if the server can end that Inventor, so the first process writes it in the pending call
	(`canEnd`). The second process asks. After End Inventor, it leaves a request with the token of the first question, because the
	first process trusts only a token that it gave. The first process (`HungInventorEnder`) runs `inventor_stop` with all of its
	checks, and writes the result back. Not selected: a message that tells the model to call `inventor_stop`. The model did not
	propose that call, and Claude refused it, because a message of a panel is not text of the user.
- Desktop can build the panel again while a call runs, and the result then goes to a page that is gone. So the second process keeps
	the run and its next question in memory, and the new page asks for them. Only one page sends the message to the model.

**When the client closes stdin or crashes**, the MCP library lets the running calls finish, with no time limit. `HungCallWatch`
then stops the host after 5 minutes with no work, which cancels the call:

- `HiddenInventorCleanup` still asks the Inventor for 20 s. One that answers closes, or shows its window with unsaved changes. One
	that does not answer ends with its job, because nobody can see it or save its work.
- When the call already returned `inventor-not-responding`, no call runs, so the host stops at once. The cleanup then ends the
	Inventor after 20 s more with no answer and with no work in the last 10 s. It tries again when the connection fails, because an
	add-in whose runtime is blocked answers no handshake. An Inventor that worked in the last 10 s stays, also when `HungCallWatch`
	found it hung before. Without this, the hidden process stays for all
	time. The first 10 s do not count, because the add-in works for the new connection also when the main thread hangs.
- The risk: a call that waits that long with no work and then does not answer loses its unsaved changes.
- An Inventor with a window stays in each case. Only the server ends.

### The install command

`install` and `uninstall` of the package on nuget.org install and remove the server and the add-in. The guide is
`Docs/Install-With-NuGet.md`, and the code is in `Source/TylerWarner.InventorMcp.Server/Setup/PackageSetup.cs`.

- **A command, and not only an entry in the client**, because Inventor needs the add-in in a folder of the user. The add-in for each
	release is in the same package, so the two parts always have the same version.
- **Not an MCP tool.** A model must not install software in Inventor through a tool call.
- **The clients start a copy, not `dotnet tool exec`.** The SDK puts its tool in a job that ends Inventor when the client crashes (see
	"The server starts Inventor as its child process"). The copy also starts with no package feed, and NuGet cannot delete it.
- **One folder for each version, and a link `Current` to the installed one.** A running server locks its files, so an update needs a
	new folder. The entry of a client names the link, so it stays the same, and an update also works while Claude Desktop runs. The
	link is a junction, because a symbolic link needs an administrator.
- **The old add-in moves out of `ApplicationPlugins` during an update**, because Inventor would load it a second time. Windows refuses
	the move while a program uses the add-in, so the update changes all or nothing. The new link is made before the move, because
	Windows or a company policy can refuse it.
- **The command finds out where Windows really puts a new folder.** An app from the Microsoft Store can have a private copy of the
	application data, and a terminal in it too. The files would then be there, but Inventor would not see them.
- **`install.json` in the add-in folder** says that `install` made the folder, and which releases the user selected. The MSI and a developer
	build do not write it, so each installer refuses the folder of another one.
- **The package id is `TylerWarner.Inventor.Mcp`, but the code names stay `TylerWarner.InventorMcp`.** The id follows the other
	packages of the owner. In a namespace `TylerWarner.Inventor.*`, C# reads `Inventor.Application` as a member of that namespace, and
	not of the interop, and the build fails.
- **`RollForward` is `Major`**, so the server also starts when the user has only a later .NET.
- Rejected: a new client entry for each version (each client that `install` does not know would break at an update), and an `.mcpb`
	bundle or a Claude Code plugin (neither can install the add-in, but each can use `install` later).

### The update message

`Services/UpdateCheck.cs` asks nuget.org for a newer version, and the call tool filter adds the message to a tool result.
`Docs/Tool-Settings.md`, "Update check", has what the user sees.

- **In a tool result, for the model.** A client hides stderr of a stdio server, so the message that other servers write there (ex.
	`chrome-devtools-mcp`) reaches a log and not the user. Claude Desktop chat shows no log message and does not give the server
	instructions to the model. A question (elicitation) would stop the work, and a Windows notification goes away in seconds.
- **One request each day**, as `gh`, the npm package `update-notifier` and `chrome-devtools-mcp` do. The time is in a file, because each
	client starts its own server. The server writes it before the request, so a PC with no internet does not ask at each start.
- **An answer is good for one day.** A new check removes the old answer first, because its version can be unlisted since then. With no
	new answer, there is no message.
- **One server at a time changes the file**, with a named mutex and a move of a complete file. A file that cannot be read stops the
	check for that time. As an empty state, it would cause a second request and a second message.
- **One message for each version, then one each week.** A command-line tool can print a line each day. Here each message is a part of an
	answer of the model.
- **At a tool call, not at the start.** Claude Desktop runs a server for days, and a client starts servers that nobody uses.
- **The registration of nuget.org**, because the shorter list of versions (the flat container) also has the unlisted ones. It is on the
	same host as the package. GitHub is not used: a run can fail after the push to nuget.org and before the GitHub release.
- **Only a text that is a version gets into the message**, so an answer from the internet cannot give the model an instruction.
- **The server never updates itself.** The add-in needs Inventor closed, and a model must not install software.

### The installer

Each GitHub release has the MSI, for a PC with no .NET SDK. One MSI for each user, with the server as one self-contained file and the add-in for each release. The guide is
`Docs/Install-With-MSI.md`. The steps of a release and of the code signing are in `.agents/rules/release-signing.md`.

- **Self-contained**, because the setup of Inventor does not guarantee .NET 10. Inventor 2025 and 2026 bring .NET 8, only the
	2026.4 update and 2027 bring .NET 10, and that setup ignores a failed runtime install. We must then release each .NET
	security fix: the .NET SDK of the build selects the runtime version in the file.
	Rejected: a .NET runtime in the installer (it needs administrator rights), and trimming or Native AOT (the MCP SDK and the
	JSON contract use reflection).
- **For one user**, so it needs no administrator. `InventorInstallations.IsAddInDeployed` reads only the folders of the user.
	An install for all users needs a change there. `SECURITY.md` says why an IT department can want one.
- **No check for a new version on the internet.** The user gets a new MSI by hand.
- **WiX 5**, pinned in `Build-Installer.ps1`. Version 6 has a maintenance fee when the release makes revenue.
- **`register` is a command of the server**, not a second program, which would add a second .NET runtime of 70 MB. Claude Code
	owns its configuration, so the command calls `claude mcp`. Claude Desktop has no such command, so its file is edited.
- **The last page shows the result of `register` in a window**, because Windows Installer discards the output of a page. Claude
	Desktop often runs during a first install, and the entry then fails until the user quits it and selects Retry.
- **`claude mcp get` starts the server** for its connection check, so `unregister` waits for that process before the uninstall
	deletes the file.
- **The same version is an upgrade**, because each build of the MSI has a new product code.
- **The installer never closes a program.** It stops when Inventor or the server runs, and Restart Manager is off, because it
	can end Inventor in an install with no pages.
- **The checks have an exact place in the sequence.** The process check is before `InstallValidate`: its default place is after
	the old version is removed. The feature checks are after `MigrateFeatureStates`, where an upgrade gets the old selection.
- **Four ICE checks are off**, with the reasons in `Build-Installer.ps1`. `wix build` does not run ICE checks, so the script does.
- **Stage and Package are separate**, so the upgrade test gets a second MSI with no second build of the files.
- **The MSI of a preview has the version with no preview number**, because Windows Installer has only numbers. The file name has the
	preview number. The final version then installs over the preview, because the same version is an upgrade.
- **The release has 4 jobs.** The build runs code of many packages, so it holds no token that can write or publish. The package and the
	MSI each have a test job, because each needs a runner with no data folder, and they test the files that the last job publishes. A version on nuget.org cannot be deleted, so the
	publishing comes after the test.

### The server waits for Inventor, not the model

`inventor_start` waits up to 45 s, and a start with a sign-in or recovery dialog takes longer. So `inventor_session`
takes `waitSeconds` (0 to 45), and polls the bridge every 2 s. It never starts Inventor. It uses the same connection
as each other call, so it keeps the session's release and refuses a pipe host that is not this user's Inventor. It
sends no request until the pipe connects, so a startup dialog cannot block it, and it never runs longer than
`waitSeconds`. A client limit of 60 s for one call is common, so 45 s leaves room for the report. The instructions say
to wait with `waitSeconds`, never with a shell loop, because a pipe name in a shell listing does not prove that the
add-in accepts calls.

The release is resolved before anything starts. The tool offers only installed releases with a deployed manifest. When
several qualify, it asks through MCP elicitation with `ElicitAsync`, as each other question of the server does. The call waits
in memory for the answer, so no state goes through the client, and nothing needs a signature. Not selected:
`InputRequiredException`, which works on a stateless HTTP server, but the tool must then sign its `requestState`, and this
server uses only stdio. Read the
client's capabilities from the request's server, because 2026-07-28 declares them per request. A client without
elicitation gets `version-required`. Claude Code 2.1.355 shows the form (see `.agents/rules/mcp-clients.md`).

After the start, the tool only connects to the pipe and sends no request, because a request can block on a dialog,
and a canceled read would leave the stream out of step.

### A call that waits behind another call says so

The server sends one bridge call at a time, so a second call waits with no answer. `BridgeClient` reports that wait as
MCP progress (ex. "Waiting behind run.csharp, which has run for 12 s."): first after 2 s, then each 5 s. The call tool
filter puts the progress of the call in an `AsyncLocal` (`CallProgress`), so no tool passes it on. A request with no
progress token gets no report. A report holds only operation names and times.

The wait is one `SemaphoreSlim.WaitAsync` next to a timer, not a wait in steps. A wait in steps gives up its place in
the queue at each step, which changes the order of the calls.

Claude Code sends a token with each tool call, but progress does not extend its time limit. See
`.agents/rules/mcp-clients.md`, "Progress".

### The interop comes from a package

`Autodesk.Inventor.Interop.dll` and its documentation come from the NuGet package
[`TylerWarner.Inventor.Api.Interop`](https://www.nuget.org/packages/TylerWarner.Inventor.Api.Interop), so the
repository builds and tests with no Inventor installed. Neither file ships: at run time, the add-in and the server use
the files of the installed Inventor. `InventorInteropPackageVersion` in `Directory.Build.props` selects it.

- **Always the first build of the release (`<year>.0.0`).** The add-in binds to the interop that Inventor loaded, and
	.NET refuses a loaded assembly with a lower version than the compiled one. The build also fails if the code uses a
	member that only a later update has. Dependabot ignores the package.
- **Compile time only.** The package holds only a `ref/` assembly, and `AddInLoadContext` defers the interop to
	Inventor's copy. The types are not embedded, because embedded types cannot carry the event interfaces of the
	activity feed.
- **The server reads the documentation that Inventor installed.** Inventor puts `Autodesk.Inventor.Interop.xml` in
	`Bin\Public Assemblies` and `Bin` of each release, and the registry gives the install folder. The server ships no
	copy, so no package or installer of the server holds an Autodesk file. `inventor_api_lookup` covers only the
	installed releases. For another release, or on a PC with no Inventor, it gives the error `documentation-not-found`: an
	empty list means that the member does not exist, and an answer from another release can name a wrong member. The installed file is the documentation of the
	installed update, so a snippet and the lookup agree.
- **The tests get the documentation through `PackageDownload`**, one package for each release, copied to
	`InventorApi\<year>.xml` beside the tests, because CI has no Inventor. `InventorApiDocumentationVersions` in
	`TylerWarner.InventorMcp.Server.Tests.csproj` names the packages of the latest updates. Raise a version by hand when
	a newer update is published. The build fails when a supported release has no package. The installed files of
	2025.5, 2026.4 and 2027.2 are the same bytes as these packages.

`inventor_api_lookup` uses the file of the connected release, because the 2027 file names members that 2025 does not
have.

### Only the add-in is version bound

The server never references interop and the contract is pure data, so three releases need one thin assembly built
three times. `AutodeskVersion` in `Directory.Build.props` drives the rest:

| Inventor | Software version | Target framework | Isolation |
| --- | --- | --- | --- |
| 2025 | 29 | `net8.0-windows` and `net10.0-windows` | `TylerWarner.InventorMcp.AddIn.Loader` |
| 2026 | 30 | `net8.0-windows` and `net10.0-windows` | `TylerWarner.InventorMcp.AddIn.Loader` |
| 2027 | 31 | `net10.0-windows` | Inventor's own, through `UseInventorAssemblyContext` |

An add-in loads into Inventor's running CLR, so the target framework is a hard requirement. The add-in builds to
`bin\<configuration>\<version>` (and `...\App\<target framework>` for 2025 and 2026). A shared output path lets the
builds overwrite each other, and the wrong build fails in `Activate` with a type load error that does not name the
cause.

One bundle holds each release. Each manifest has `SupportedSoftwareVersionEqualTo`, so each Inventor loads only its
own. Inventor finds `.addin` manifests under `ApplicationPlugins` with no `PackageContents.xml`.

**Inventor 2025 is the oldest supported release. 2020 to 2024 are out of scope, by decision.** They run on .NET
Framework 4.8, with no `AssemblyLoadContext`, so iLogic's Roslyn and the execution tools' Roslyn cannot both load.
Inventor 2024 leaves Autodesk support when 2028 releases.

#### Inventor 2025 and 2026 moved to .NET 10 in an update

| Release | Updates on .NET 8 | Updates on .NET 10 |
| --- | --- | --- |
| 2025 | 2025.0 to 2025.4 | 2025.5 and later |
| 2026 | 2026.0 to 2026.3 | 2026.4 and later |

Autodesk's [announcement](https://blog.autodesk.io/autodesk-desktop-products-2025-2026-net-10-updates/) says that the
API does not change. A process holds one .NET runtime, which Inventor's native CLR host starts from
`Bin\ClrAddinLoader.runtimeconfig.json`. Nothing reads the add-in's own target framework. So a `net8.0` add-in runs on
a .NET 10 host, and a `net10.0` add-in cannot load on a .NET 8 host.

**The 2025 and 2026 add-in builds for both runtimes, and the loader picks one.** The loader targets `net8.0-windows`,
so it loads in each update. It loads the add-in from `App\<target framework>\`, the highest build whose major version
is not above `Environment.Version` (`AddInLoadContext.FindAddInAssemblyPath`). `AddInTargetFrameworks` in
`Directory.Build.props` lists the builds, and `TylerWarner.InventorMcp.Contracts` builds for `net8.0` and `net10.0` to match. A
`net8.0` build on .NET 10 carries its own copies of out of band packages (ex. `System.Text.Json`), and the `net10.0`
build uses the runtime's, as the 2027 add-in does.

Delete the `net8.0` build when the project supports 2025.5 and 2026.4 and later only:

1. Delete the `AddInTargetFrameworks` value `net8.0-windows` of 2025 and 2026 in `Directory.Build.props`, and set
	their `AddInTargetFramework` to `net10.0-windows`.
2. Delete `net8.0` from `TylerWarner.InventorMcp.Contracts.csproj`.
3. Delete the `Lock` alias in `GlobalUsings.cs`, which maps `System.Threading.Lock` to `object` below .NET 9.
4. Write the minimum update of 2025 and 2026 in `README.md`.

Keep the interop package for each release and keep the loader (see "The add-in runs in its own assembly load context").

### Telemetry is optional, and goes through a Collector

The server can export traces and metrics over OTLP: the time and failures of each tool, the main thread time of a
snippet, the skill reads, the connections to each release, and the dialogs. The runbook is `Docs/Telemetry.md`, and the
facts behind the setup are in `.agents/rules/telemetry.md`.

1. **The OpenTelemetry .NET SDK, with the .NET APIs.** The code calls `ActivitySource` and `Meter`
	(`Telemetry/ServerTelemetry.cs`). Only `Telemetry/TelemetryRegistration.cs` knows about OpenTelemetry.
2. **The MCP library's span for each tool call.** The server adds its tags to `tools/call <tool>`, and starts its own
	span only for each bridge round trip.
3. **OTLP only, to a Collector**, which applies the second guard and pushes to Tempo and Prometheus. Prometheus takes
	OTLP, not a scrape, because OTLP has the start time of each counter, and each server is a short process.
4. **Off by default, with the standard variables.** On only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set and
	`OTEL_SDK_DISABLED` is not `true`. The server sets an export timeout of 500 ms and a metric interval of 10 s.
5. **Serilog stays.** With telemetry on, each log line ends with its trace ID.
6. **Nothing on stdout.** No console exporter.
7. **The repository holds config, not data.** The programs and the data are in
	`%LOCALAPPDATA%\TylerWarner\InventorMcp\Telemetry` or in container volumes.
8. **Two guards for privacy.** `AllowlistProcessor` removes each span tag that is not in `TelemetryTags.Allowed`, and
	the span status text. A metric view keeps only the allowed tags. The Collector applies the same lists, and a test
	fails when they differ. A value from outside the server is sent only when it is a known value, and the library's
	span name is made again from known values.
9. **Trace context from a client is accepted** from `_meta`. Claude Code sends none to a stdio server.
10. **Each source and meter is named**, never `"*"`, so another package cannot export a value. The library's meter is
	left out, because its metrics have the client's tool and method names. `LibraryTelemetryTests` fails when a library
	update changes a name or adds a tag.
11. **No sensitive attribute.** Never `gen_ai.tool.call.arguments`, `gen_ai.tool.call.result` or
	`gen_ai.prompt.variable.*`, and no log export. `TelemetryRegistration` adds the exporter to the traces and to the
	metrics, not with `UseOtlpExporter()`, which turns on the logs too.

Not done: telemetry in the add-in, trace context over the pipe, a shared backend, a log store, and alerts.

### The build enforces the code rules

A coding agent reads the output of `dotnet build`, not the rule files, and skips a rule in a document when its context
is full. So each rule that a tool can check is a build error:

- `Directory.Build.props` sets `AnalysisLevel` `latest`, `AnalysisMode` `Recommended`, `EnforceCodeStyleInBuild`, and
	`TreatWarningsAsErrors`.
- `.editorconfig` sets the severity of each rule. A style rule is `warning` only when the code already obeys it.
- `Directory.Packages.props` adds `Meziantou.Analyzer`, `Roslynator.Analyzers` and `SonarAnalyzer.CSharp` as a
	`GlobalPackageReference`, at build time only, so no analyzer reaches an output folder. Each Roslynator rule is a
	warning, so a rule that a new version adds is enforced too.
- `global.json` keeps the build on the .NET 10 SDK (`rollForward` `latestFeature`), because `AnalysisLevel` `latest`
	takes its rules from the SDK that compiles, and a newer SDK adds errors to code that did not change. Dependabot does
	not update it. Change it by hand in the pull request that moves the target framework.
- `.gitattributes` sets `eol=lf`, and `.editorconfig` asks for `lf`.

Rules that are wrong for this code, and why:

- CA2007 and MA0004 (`ConfigureAwait(false)`): the server has no `SynchronizationContext`, and in the add-in the
	context can be Inventor's main thread, where the COM calls must run.
- CA1031 (a catch of `Exception`): each bridge handler and COM boundary must catch all, or one failure ends Inventor.
- IDE0100, RCS1049 and S1125: all report `x is false` as redundant.
- RCS1238 and S3358 (nested `?:`), RCS1217 (an interpolated string with no value), S3267 (a loop that LINQ could
	replace): each reports a form that this code uses.
- RCS1181: it makes a `//` comment on a private member into a doc comment.
- RCS1161 (explicit enum values): no enum is stored or sent as a number.
- RCS1194 and S3871 (exception constructors, a public exception): each exception is internal.
- MA0048 (one type for each file): `InventorTool` is one `partial` class over files named `InventorTool.<Part>.cs`.
- CA1725, RCS1168, S927 and CA1001 in `StandardAddInServer` and `IsolatedAddInServerProxy`: the interop names the
	parameters of `ApplicationAddInServer`, and Inventor ends the lifetime with `Deactivate`.
- S1118 in the tests: xUnit finds a collection definition by its class, which must not be static.
- MA0051 (method over 60 lines) is a suggestion: most long methods are tools that only a live session can test, so
	a split waits for a change that is tested anyway.

Each suppression on one statement has its reason on the line above (ex. `GC.Collect` when the add-in unloads, S1215).
Each class logs through `[LoggerMessage]` methods in its `<Type>.Log.cs` file. Each tool sets `Name` on
`[McpServerTool]`, so the `Async` suffix does not change a tool name. A field or property that is not public starts
with `_`.

Not used: `AnalysisMode` `All`, because most of its extra findings are rules that are wrong for this code (ex. CA2007).
NuGet lock files, because the add-in's target framework changes with `AutodeskVersion`. `xunit.analyzers`
is not added, because `xunit.v3` brings it.

### Parameter writes are one Undo step

`inventor_set_parameters` and `inventor_set_parameter` run one composed snippet (`ComposeSetParametersSnippet`), which
groups its writes in one transaction, `MCP: Set Parameters`. One Undo reverts the call, and a failure halfway does not
leave the document half changed. The facts behind these rules are in `.agents/rules/inventor-interop.md`, "Transactions":

- The step starts on the document that is written, not on the active document.
- `document.Update()` and `runRuleAfter` are inside the step. A nested transaction joins the outer one.
- A batch with failed entries keeps the successes and ends the step, so the model repeats only the failed entries. An
	exception outside the loop (ex. from `Update`) aborts the step. A failure of `Abort` is logged, and the first
	exception is thrown again.
- The restore of `RulesEnabled` is after the step, in a `finally`, because an abort does not restore it.
- `inventor_set_parameter` uses the same snippet, so there is one write path and the same checks. The add-in operation
	`parameters.set` was removed with bridge version 3.
- For one Undo step in its own snippet, a model calls the prelude helper `InTransaction(document, "MCP: Name", () => { ... })`.
	`inventor_eval_csharp` has no `transactionName`, because a wrapper breaks a snippet that declares a method or
	returns at the top level.
- Not wrapped: `inventor_auto_balloon` (its own transaction), tools that make one change (`inventor_set_property`,
	`inventor_update`), and tools that save, close or copy.

### suppressRules says which rules did not run

A write with `suppressRules` returns `rulesNotRun`, the active rules of the document apart from `runRuleAfter`, with
`rulesNote` (`InventorTool.RulesNotRunNote`), when the rules were on before the call. The server cannot know which
rules a change would trigger, so it lists each active rule and lets the model decide.

`suppressRules` on `inventor_eval_csharp` turns the rules off and on in separate bridge calls
(`WithRulesSuppressedAsync`). A dialog that blocks the snippet also blocks the call that turns the rules on again. So
the result says that the rules are still off, and the bridge owes the restore (`BridgeClient.OweILogicRulesRestore`).
It turns the rules on before its next main thread call, in the same Inventor process only. If the session ends while
the dialog is open, the rules stay off, and the result told the model. The tools that turn the rules off inside one
snippet restore them in its `finally`, which runs after the dialog closes.

### Each tool finds its document the same way

A tool sends `documentName` to the add-in, which resolves it (`ResolveDocument`, with the pure function
`DocumentNameMatch`). A composed snippet uses the `Document` global through `ToolDocument()`, so no snippet has its
own resolver.

1. **No name:** `ActiveEditDocument`, else `ActiveDocument`, else `no-active-document`. During an edit in place, the
	part.
2. **A name:** each open document whose full document name, path or display name equals it (no case) matches. The
	matches are grouped by full document name, because an open model state has two documents with one name: the
	factory and the member. The factory wins, because Inventor edits a model state through it.
3. **One group** is the document. **More than one** gives `ambiguous-document`, with each full document name. A path
	with two model states open is ambiguous, because a path alone opens the primary model state. **No match** gives
	`not-found`.

A tool that may open a file sends the snippet again on `not-found` when the name is a full path of a file that exists,
with a line that opens it with the rules off. A write does not open a file, because a change to a document that the
call opens is lost when it closes. `OpenOrReuseDocument` and `FindOpenDocument` of the prelude use the same rules.
`inventor_orientation` always reads the camera of the active view.

### The guard for unsaved changes protects the work of a person

`inventor_eval_csharp`, `inventor_run_ilogic` and `inventor_set_parameters` do not change a document with unsaved
changes, unless the call passes `allowUnsavedChanges`. The saved file is the only safe restore point: when a call
damages a document that has unsaved changes, a close with no save also loses those changes.

The consent comes from the user, not from the model. While `confirmWriteTools` is on and the client can ask or shows
panels, the call filter drops the `allowUnsavedChanges` of the model for these three tools
(`ToolPipeline.GuardedTools`). When the add-in refuses with `unsaved-changes`, `ToolPipeline.UnsavedChangesAsync` asks
the user about the document, sets the flag, and runs the call again. The question is separate from the question of the
write tool, and its Always Allow sets `alwaysAllowUnsavedChanges`, for each tool. In Claude Desktop chat, the refusal
gives a pending call of the kind `unsaved-changes`, both from the process of the model and from `inventor_confirm` in
the process of the panel after the user allowed the write, so the panel shows a second question. A second run after
the consent changes the document only one time: the first run stopped at the guard, before the snippet ran.

The guard asks only for the changes of a person. `UnsavedChangeTracker` in the add-in reads Inventor's events
(`OnDocumentChange`, Undo and Redo) into `UnsavedChangeLedger`:

- A change while a bridge call runs on the main thread (`MainThreadDispatcher.IsRunningWork`) comes from the call,
	unless `PersonActivityProbe` finds that a person can have made it: a modal window of Inventor is open (ex. an iLogic
	message box or form, also one with no owner), or a person gave input to Inventor, in front, after the call started (ex. a pick). Then the
	change counts as a person's. A change at another time comes from a person or another program. It also marks each
	referenced document with unsaved changes, for an edit in place. This walk runs only for an assembly or a drawing.
- A bridge change to a document that had unsaved changes before it and no record counts as a person's, so a bridge
	change does not fill a gap.
- A document that a bridge call opened or made counts as changed by the call, also when the open marks it changed (ex.
	a migration, or the update of a generated drawing).
- A completed save or close forgets the changes of the document. The tracker reads the key at the before event and
	forgets it at the after event, and only when the document has no unsaved changes then. A canceled or failed save or
	close keeps the record.
- The guard refuses a document with unsaved changes that did not all come from bridge calls. A document with unsaved
	changes and no record (ex. a change that fired no event) is refused too, so a gap keeps the guard on.

Before, the guard read only `Document.Dirty`. After the first change of a call, each later call had to pass the flag,
so a model passed it every time, and the flag protected nothing. Now a model needs it only when a person has unsaved
work in the document, and the error tells it to ask the user first.

The two composed snippets pass the flag of the call to the add-in, in place of a check of `Document.Dirty` of their
own, so one rule applies to each tool. An add-in of before this change keeps its check of `Document.Dirty`, which is
stricter. `inventor_set_parameter` has no guard, and `inventor_close_documents` and `inventor_stop` refuse each
document with unsaved changes, because they throw the changes away.

## Behaviors worth knowing

### The activity feed is a pull, not a push

The add-in subscribes to Inventor's events and appends to a ring buffer of 2000 entries. Claude reads it from a
sequence cursor. A push would flood the model during a tight automation loop, and the buffer is plain memory, so a read
works while Inventor is busy. `Transaction.DisplayName` gives the command name of each step, ex.
`Create Hole Feature`.

### Writes suppress Inventor's dialogs

A modal dialog owns Inventor's message pump, and the bridge posts its work to that pump, so an open dialog stalls each
tool except the activity feed. Writes set `SilentOperation` and restore it after. Inventor answers a suppressed dialog
with its default, which changes behavior, so reads never suppress.

### The server watches for dialogs from outside Inventor

`SilentOperation` does not stop every dialog (ex. the iLogic error of `RunRule`). The call that opens a modal dialog is
also the call that waits on it, so only a process outside Inventor can see it. `BridgeClient` checks the main frame 3 s
into a wait and then every 2 s, finds the dialogs with Win32, reads them with UI Automation, and:

- clicks the button that `DialogSettings.json` sets for a known dialog type,
- waits on a progress dialog set to `"Wait"` (up to `ProgressDialogWaitLimit`, 10 min), or
- stops the wait with `blocked-by-dialog`.

The settings are a file, so each user chooses the answers, and a user file in `%LOCALAPPDATA%\TylerWarner\InventorMcp\` changes
them with no build. The server reads both files only at start, so a looser setting that an agent writes has no effect
until a person restarts the server.

- The server checks that the pipe host is this user's installed Inventor before it uses the pipe, because a process of
	any user can create a pipe name first (`Bridge/PipeHost.cs`).
- Dialog reads replace the text of a password field.
- It also checks before it sends a call, because the modal loop of an open dialog still runs the add-in's work, and a
	new call would run nested in it. A `"Wait"` dialog holds the request here until it closes.
- `inventor_dialogs` and `inventor_dialog_click` use the same service with no bridge call.
- **The iLogic security dialogs have no setting and no click that allows a rule** (`DialogPolicy.CanClick`). They ask a person if a
	flagged rule is safe, so an answer of the server or of a model would remove that check. They are rare, so the wait is
	acceptable. Rejected: a setting that is off by default, because it still ships a way around the check.
- The UI Automation COM interop (`Interop.UIAutomationClient`) replaces `System.Windows.Automation`, so the server needs
	no .NET Desktop Runtime.

#### How the server finds, reads and clicks a dialog

Live tests on Inventor 2025, 2026 and 2027 found each rule. The dialogs that were read are in `.agents/rules/dialogs.md`.

- **Find windows with Win32, and read them with UI Automation.** `EnumWindows` finds each visible top-level window of
	the Inventor process, because UI Automation puts an owned window below the main frame. A disabled main frame
	(`IsWindowEnabled`) is the block signal.
- **Find a dialog with no owner by its thread.** It leaves the main frame enabled (ex. the Vault "Check In Error" from
	`Execute2(true)`). A titled `#32770` window with no owner, on the thread of the main frame, is also a block. Keep the
	test narrow, because the server sends no call while Inventor is blocked. See `.agents/rules/vault.md`, "The dialogs".
- **Walk the tree by hand**, and stop at each element of a different top-level window, so two dialogs do not mix.
- **Read each Win32 child window from its own handle too.** UI Automation sometimes misses the DevExpress buttons of
	the iLogic error, and returns no button of the migration dialog. With no button in a `#32770` dialog, each `Button`
	child is a button with its control id, and each visible `Static` adds its text.
- **Read text from `ValuePattern` or `TextPattern`**, not from `Name`, for an edit or rich text control.
- **Test visibility with Win32.** `IsOffscreen` is wrong for WinForms controls, so `IsWindowVisible` is used for a
	control with a handle, and `IsOffscreen` only for WPF.
- **Skip the buttons of title bars and scroll bars**, or the buttons never match the catalog.
- **Click a Win32 button with `WM_COMMAND`** and its control id, through `SendMessageTimeout`. `BM_CLICK` from another
	process did not work. A UI Automation button gets `InvokePattern.Invoke`.
- **Limit each read and click to 2 s.**

Before a click, the server reads the dialog again, and clicks only when it is still open, has the same title, and has
exactly one visible, enabled button of that name. The server gets the Inventor process id from the pipe
(`GetNamedPipeServerProcessId`), because a bridge call would wait on the dialog. Only the server that holds the named
mutex `Local\TylerWarner.InventorMcp.Dialogs.<processId>` clicks. The others report that the dialog was closed elsewhere.

Limits:

- If Inventor runs as administrator and the server does not, UIPI can stop the click.
- A dialog of another process (ex. Vault or a licensing service) is not in the list, although the main frame is
	disabled.
- Some third-party grids and virtualized lists give little data to UI Automation.
- `Interop.UIAutomationClient` has had no release since 2020. If it leaves nuget.org, generate it from
	`UIAutomationCore.dll` with `tlbimp`, or use the WPF framework reference.

### The add-in runs in its own assembly load context

The manifest sets `UseInventorAssemblyContext` to `0`, which isolates the add-in's dependencies. iLogic is built on
Roslyn, so Inventor loads 4.6 on 2025 and 4.13 on 2026 and 2027, while this add-in brings 4.14. Isolation keeps them
from having to agree.

Inventor 2025 and the early updates of 2026 ignore that element, so `TylerWarner.InventorMcp.AddIn.Loader` does the same job. It
must leave no copy of the add-in in the default context, because Roslyn resolves a script's globals type from the
default context first. A self isolating add-in failed for that reason. The loader sits alone and loads the add-in from
`App\<target framework>\`, so exactly one copy exists in the process.

Inventor 2026.4 honors the element, so there the add-in is isolated two times, and the interop still loads once. Keep
the loader for 2026 until the project supports 2026.4 and later only. Then set `UseAddInLoader` to false for 2026 in
`Directory.Build.props`, and build one target framework for it.

### Units

Inventor stores lengths in centimeters and angles in radians. Results report the internal value and the display form.
See "The modeling rules travel in the initialize response" for the other two paths.

## Safety

Code execution inside a CAD process is the most dangerous capability here, and it is bounded:

- Each snippet goes to an audit log before it runs, with a timestamp, the document, the client and the SHA-256 of the
	code. The add-in writes the code in full the first time in each file, and decides this from the code that it runs,
	so a caller cannot hide code from the log. The log and `addin.log` roll at 10 MB and keep 5 files.
- Execution is refused on a document with unsaved changes that a person made, until the user allows it. See "The
	guard for unsaved changes protects the work of a person".
- Roslyn loads on first use only.
- Each tool has a title and `readOnlyHint`, `destructiveHint` and `openWorldHint`. Without a hint, the MCP
	specification reads a tool as destructive and open world. `ToolPipelineTests` compares the tool list with a
	snapshot, because a name, a hint or a parameter is public API. A tool that writes also sets `idempotentHint`
	(`EveryToolSaysWhatItCanChange`). A parameter write is not idempotent, because it can run rules again.
	`inventor_ilogic_rule_get` is not read-only, because `outputFolder` writes files.
- A result that reports a failure has `isError`, set in one place (`ToolPipeline.MarkFailure`). Four pairs of tool and
	code answer the tool's question, so they are not failures: `inventor-not-running` from `inventor_session` and
	`inventor_dialogs`, and `inventor-starting-or-no-bridge` and `version-required` from `inventor_start`. A partial
	batch is not a failure either, because the flag invites a repeat of the whole batch. `inventor_set_parameters` adds
	`error: "no-parameter-set"` only when no item succeeded.
- `tools` set to `read-only` removes each tool with no `readOnlyHint`, apart from the two that select and start a
	session. `confirmWriteTools` (on by default) asks the user before each tool with `destructiveHint` and before a call
	changes a document with unsaved changes of the user: through elicitation when the client can ask, or through an MCP App panel when the
	client shows one (Claude Desktop chat). The question and the panel show the tool name and all the arguments, with each
	invisible character escaped. A call that is too long to show in full is refused. A call that cannot reach Inventor is
	refused with no question (`ToolPipeline.UsesBridge`), because the user would allow a change that cannot happen. The
	settings come from four layers (`SafetySettings`): the embedded `ToolSettings.json`, the user's file, the variables, and a policy registry key that only makes them stricter. A wrong value in the user's file
	or a variable keeps the tools of the layer below and turns the confirmation on. A wrong value of `tools` selects
	`read-only`. All are read at start. Only `alwaysAllowTools` and `alwaysAllowUnsavedChanges` are read again before each
	write, and a process trusts only the entries from start and from an answer of the user (`AlwaysAllowList`). They
	limit the model, and are not a sandbox. See `Docs/Tool-Settings.md`.
- Claude Desktop starts the server two times: one process gets the model's calls, and the other gets the panel's
	calls. The panel is the TypeScript project `Source/TylerWarner.InventorMcp.UI` (the `App` class of `@modelcontextprotocol/ext-apps`),
	which Vite builds into one HTML file because the host reads a single resource. So a call that waits for the panel is a file in `%LOCALAPPDATA%\TylerWarner\InventorMcp\Confirmations\`
	(`PendingConfirmations`), and the panel's process runs it, with the release of the model's session. The token is a
	random value of 256 bits in the result `_meta`, which the model does not see, and works one time. The file name is a hash of the token,
	so a program that lists the folder cannot answer. A digest binds the answer to the call that the panel showed. An
	"Always allow" answer leaves a grant with the token, which is how the model's process learns of it. The write tools
	declare the visibility `model` only, so a panel (ex. the viewer) cannot start a write and get its token. `inventor_confirm`,
	`inventor_choose_start`, `inventor_question_state` and `inventor_open_settings` are app-only, and a client that shows
	no panel does not see them. Claude Desktop builds a panel again from the first result when the user comes back to the
	chat, so a panel asks `inventor_question_state` if its question is closed. The answer record is one fixed word under
	the hash of the token. It changes only what the panel shows, and no call runs because of it. The state is on the
	server and not in the storage of the page, because the host decides if a panel has storage. See
	`.agents/rules/mcp-clients.md`.
- The model viewer is a second MCP App page of the same project (`viewer.html`), with its own resource and a policy that
	lets it load only the Autodesk Viewer from the Autodesk CDN. The page checks the script and the style sheet against
	pinned SHA-384 hashes. The SVF translator of Inventor exports the model in a
	canned snippet, so the add-in did not change. The page gives the viewer each model file from the app-only tool
	`inventor_view_file`, through the viewer's protocol port, so the server opens no port and the files stay on the
	computer. The export folder name is the only state, because the two Desktop processes share no memory. The name
	comes from the document name, so each model has one export, which the server start and each export delete after
	one day. The export tool sends the earlier export again when no file in its list of model files changed and
	Inventor has no unsaved changes in the model, also when no Inventor runs. The export needs the Inventor of the
	model's process, which the panel's process does not know. So the result of `inventor_view` gives the panel the process
	id, and the panel sends it with the export. `ViewerBridge` uses its own selection and connection for it, so a click
	in a panel never changes the Inventor that the other tools use. See
	`Docs/Tools.md`, "See a model in the viewer", and `.agents/rules/model-viewer.md`.
- An execution result is cut in the server, at 40,000 characters of JSON text (10,000 for a failure), below the
	limits of Claude Code. It keeps the start (70 %) and the end (30 %), because a snippet writes its summary last. The
	limit counts the characters after JSON escaping, and the tools use the relaxed encoder
	(`ToolPipeline.ResultSerializerOptions`). A cut result has `outputTruncated`, `returnValueTruncated` and
	`fullTextFile`, because cut JSON does not parse. The full text goes to `%LOCALAPPDATA%\TylerWarner\InventorMcp\Results` first,
	because a second run would repeat a write, and is deleted after 14 days. `inventor_assembly_tree` uses the same limit.
- `inventor_test_copy` sends its script to Windows PowerShell through standard input, so no script file exists that
	another process can change.

A snippet that throws returns a result, not a failed call, and compiler errors come back as diagnostics with line and
column.
