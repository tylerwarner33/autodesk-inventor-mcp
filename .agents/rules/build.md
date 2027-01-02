---
name: Build and Test
description: Build commands per Inventor release, log locations, and how to drive the stdio server by hand
triggers:
  - Running dotnet build, deploying the add-in, or building the bundle
  - Verifying a change compiles or marking a coding task complete
  - An analyzer or style error in the build (ex. CA1305, MA0009, IDE1006)
  - A file lock during a build
  - Reading logs or driving TylerWarner.InventorMcp.Server with a test client
  - Editing `README.md` or its diagram
  - Changing or building the installer or the package (`Installer/`), the install command, or the release workflow
---

## Build and test

```
dotnet build TylerWarner.InventorMcp.slnx
dotnet build Source/TylerWarner.InventorMcp.AddIn/TylerWarner.InventorMcp.AddIn.csproj -p:AutodeskVersion=2025 -p:DeployAddIn=true
dotnet build Source/TylerWarner.InventorMcp.AddIn/TylerWarner.InventorMcp.AddIn.csproj -c Release -p:AutodeskVersion=2025 -p:DeployBundle=true
```

`AutodeskVersion` selects the Inventor release and defaults to 2027. Supported: 2025, 2026, 2027.
The add-in builds to `bin\<configuration>\<version>`, so the three releases never overwrite each other.
Run the bundle command once per release: each adds its own manifest and `Contents` subfolder to one
version independent bundle, and Inventor loads only the manifest matching its own version.
See `Docs/Architecture.md`.

## The panel is a TypeScript project

`Source/TylerWarner.InventorMcp.UI` holds the two MCP App pages, in TypeScript with the `App` class of
`@modelcontextprotocol/ext-apps`: the panel (the confirmation of a write tool, and the settings notice) and the model
viewer. The target `BuildPanel` in `TylerWarner.InventorMcp.Server.csproj` runs
`npm ci` when `package-lock.json` changes, then `npm run build` (`tsc --noEmit` and `vite build`) when a source file
changes, and embeds `dist/panel.html` and `dist/viewer.html`. The single-file build takes one input, so `npm run build`
runs Vite once for each page. A type error fails the server build. The build needs Node.js 22.12 or later: the target
`CheckNodeVersion` fails the build with a message when Node.js is missing or older, and `engines` in `package.json`
names the same minimum. Keep the 2 equal. `npm ci` runs with `--ignore-scripts`, so no package runs an install script
during the build (the only package with one is `fsevents`, for macOS, which the build does not need).

- Change the panel in `src/`. Do not edit `dist/`, which the build writes and git ignores.
- `npm run typecheck` in that folder checks the types with no build.
- The folder has its own `Directory.Build.props` and `Directory.Packages.props`, which stop the .NET settings of the
	root: they break the restore of the JavaScript project.
- The `_meta` keys and the tool names in `src/panel.ts` must match `McpTools/ConfirmationPanel.cs`, and those in
	`src/viewer.ts` must match `McpTools/ModelViewer.cs`.
- The viewer version is pinned in `src/aps.ts`. Before you change it, load a model in the new version: the page uses an
	internal function of the viewer. See `.agents/rules/model-viewer.md`.

## The installer

`pwsh Installer/Build-Installer.ps1` builds the MSI to `artifacts\installer`. `Docs/Install-With-MSI.md` is the guide, and
`Docs/Architecture.md`, "The installer", has the decisions.

- Do not run `Installer/Test-Installer.ps1` on a developer machine. It uses the real add-in folder and the real Claude Desktop
	file, and stops when they exist. The `Installer` job of `Build.yml` runs it on a clean runner.
- On a developer machine, use `Installer/Test-InstallerOnPC.ps1`. See `Docs/Install-With-MSI.md`, "Test the MSI on your PC".
	An agent can run each phase only from Claude Code in a terminal that `claude --strict-mcp-config` started, with Claude Desktop
	closed. Any other session runs the server, or is in Claude Desktop, so it can run only the `Check` phase.
- `-p:InventorBundleDir=<folder>` redirects the bundle. Without it, `DeployBundle` replaces the bundle that you use.
- A new Inventor release needs its parts in `Installer/Package.wxs`. `InstallerPackageTests` names what is missing.
- `Release.yml` builds the MSI from the staging folder of the package, tests it, and attaches it to the GitHub release.

## The package

`pwsh Installer/Build-Package.ps1` builds the package for nuget.org to `artifacts\installer`, with the add-in for each release in it.
`Docs/Install-With-NuGet.md` is the guide, and `Docs/Architecture.md`, "The install command", has the decisions.

- The package of a Debug build has no add-in, and its `install` says so.
- Do not run `Installer/Test-Package.ps1` on a developer machine. It writes registry keys and uses the real add-in folder, and stops
	when they exist. The `Package` job of `Build.yml` runs it on a clean runner.
- A check before a change must be in `Setup/PackageSetup.cs` and in `Installer/Package.wxs`.
- `.github/workflows/Release.yml` starts by hand or on a branch `releases/v<version>`, and publishes the package after the tests. See
	`.agents/rules/release-signing.md`.

## The README and its diagram

The package holds `README.md`, so nuget.org shows it too. nuget.org removes a relative link, blocks HTML, and shows Mermaid as code.
Use only Markdown and full `https` URLs. `Build-Package.ps1` stops on a relative link and on a Mermaid diagram.

The diagram is `Docs/Images/Overview.png`, and its source is `Overview.mmd` in the same folder. After a change to the source, make the
PNG again with the installed Chrome, in PowerShell, and commit both files:

```powershell
$env:PUPPETEER_SKIP_DOWNLOAD = 'true'
$env:PUPPETEER_EXECUTABLE_PATH = "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"
npx --yes @mermaid-js/mermaid-cli@12.2.0 -i Docs/Images/Overview.mmd -o Docs/Images/Overview.png -b white -s 2
```

The README links to the PNG on `master`, so a new image shows only after the merge.

## Analyzer and style errors

The build runs the .NET analyzers (`AnalysisMode` `Recommended`), `Meziantou.Analyzer`, `Roslynator.Analyzers`,
`SonarAnalyzer.CSharp`, and the style rules that `.editorconfig` gives the severity `warning`.
`TreatWarningsAsErrors` makes each one an error.

- Fix the code. The error message has a link to the rule.
- Suppress a rule only when it is wrong for this code. Put the reason on the line above. Put a suppression for one
	file in a section for that file in `.editorconfig`, not in `[*.cs]`. Put a suppression for one statement in a
	`#pragma warning disable` and `restore` pair around that statement only.
- An empty `catch` block needs a comment in it that says why the failure is safe to ignore (S108).
- Log through a `[LoggerMessage]` method in the class's `<Type>.Log.cs` file, not through `ILogger.LogWarning` and
	the like (CA1848).
- A method that returns a task ends in `Async` (MA0137). A tool's name comes from `Name` on `[McpServerTool]`, so the
	method name can change freely.
- Every text file uses LF. `.gitattributes` sets it for each checkout, and IDE0055 fails a `.cs` file with CRLF.
	Do not convert a file by hand. Stage it (`git add`), delete it, and run `git checkout -- <file>`: git writes it
	from the index with LF, and the staged changes stay.
- Give a new style rule the severity `warning` only when the code obeys it. Build first with
	`-p:TreatWarningsAsErrors=false` to count the findings.
- Build the add-in for 2025 too after a change to the add-in. It also builds for .NET 8, so a .NET 9 or later API breaks only
	that build (ex. `System.Threading.Lock`, which `GlobalUsings.cs` maps to `object` there).

The decisions and the measurements are in `Docs/Architecture.md`, "The build enforces the code rules".

## Continuous integration

`.github/workflows/Build.yml` runs on each push to `master` and each pull request, on a hosted Windows runner with no
Inventor. It installs Node.js for the panel, builds the solution in Release, runs the `Unit` tests, and builds the add-in for each supported release.
The runner has no interactive desktop, so the `Desktop` tests run only on a developer machine.

`.github/workflows/TelemetryStack.yml` runs `Tools/Telemetry/docker/Test-TelemetryStack.ps1` with Docker on a Linux
runner, only when a file that can break the telemetry stack changes. See `Docs/Telemetry.md`, "Test the stack".

## Tests

`ToolPipelineTests.ToolListIsTheSameAsTheSnapshot` fails when a tool name, title, hint or parameter changes. If the
change is intended, copy `ToolList.actual.txt` from the test output folder over
`Tests/TylerWarner.InventorMcp.Server.Tests/Unit/Snapshots/ToolList.txt`. Give each new tool a `Title`, and `ReadOnly`,
`Destructive` and `OpenWorld` values: `ReadOnly = true` only when the tool changes no document and writes no file.
A file in the server's own folder under `%LOCALAPPDATA%\TylerWarner\InventorMcp` that the server deletes itself (ex. `Results`,
`Viewer`) does not count.

```
dotnet test TylerWarner.InventorMcp.slnx
dotnet test TylerWarner.InventorMcp.slnx --filter-not-trait Level=Desktop
```

`Tests/TylerWarner.InventorMcp.Server.Tests` has three levels, selected by the trait `Level`:

- `Unit` needs nothing.
- `Desktop` needs an interactive desktop, and shows real dialogs from `TylerWarner.InventorMcp.TestDialogs.exe`. A build agent
	that runs as a Windows service has no desktop, so use the second command there.
- `Live` needs Inventor with the add-in loaded, and runs only with `INVENTORMCP_LIVE_TESTS=1`. The tests create and
	close their own parts, and open and close dialogs. Do not use Inventor while they run.

The live level, in PowerShell: `$env:INVENTORMCP_LIVE_TESTS = '1'; dotnet test TylerWarner.InventorMcp.slnx --filter-trait Level=Live`.
In `cmd`, quote the assignment: `set "INVENTORMCP_LIVE_TESTS=1" && dotnet test ...`.
Start them after Inventor is fully loaded: just after a start, a test dialog can close by itself. A test that starts
Inventor as a child keeps `dotnet test` open after it ends, because Inventor holds the output handle.
The checks that no test covers are in `.agents/rules/live-checks.md`.

`Tests/TylerWarner.InventorMcp.TestDialogs` is the fixture of the desktop level. `TylerWarner.InventorMcp.TestDialogs.exe <mode>
[--close-after <ms>]` shows one modal dialog over a main window, and writes `READY <main> <dialog>` when it is
visible. The modes: `none`, `ok`, `yesno`, `okcancel`, `ilogic-like` (hidden template buttons), `wpf`, `unknown-ok`,
`advisor` and `advisor-folder` (the iLogic Security Advisor with each radio button selected), `password` (a
	user name field and a password field), `no-owner` and `no-owner-thread` (a message box with no owner, on the main
thread and on a different thread), `hidden-main` (a dialog over a hidden main window), and `hang` (a dialog that does not answer).

xunit.v3 runs on Microsoft.Testing.Platform, which the root `global.json` selects. A filter that selects no test
ends with exit code 8.
If a live test fails, a dialog can stay open in Inventor. Read it with `inventor_dialogs`. Several failed tests stack
their dialogs, and only the innermost one is enabled.

## The server runs from a local feed, never from bin

The Debug build of `TylerWarner.InventorMcp.Server` adds a tool package to `%LOCALAPPDATA%\TylerWarner\InventorMcp\Feed` with a new
version, `<version>-dev.<UTC yyyyMMddHHmmss>`, where the version is `<Version>` in `Directory.Build.props` (ex.
`1.0.0-dev.20261119181710`). Every client starts `dotnet tool exec TylerWarner.Inventor.Mcp --prerelease
--source <feed> --yes`, which runs the newest version from its own NuGet cache folder. So a client never locks
`bin\Debug`, and a server rebuild succeeds with clients connected. `LocalFeed.targets` holds all of it.

- `-p:PackToLocalFeed=false` turns the pack off. It is off for Release by default.
- The target is incremental through `obj\Debug\LocalFeed.stamp`. A build with no change adds no package.
	Delete the stamp to force a new package.
- The same target keeps the newest `LocalFeedVersionsKept` (default 5) versions in the feed and in
	`%USERPROFILE%\.nuget\packages\tylerwarner.inventormcp.server`. A cache folder is renamed to `_deleting-<version>` before it is
	deleted. Windows refuses the rename while a server runs from it, so a folder in use stays until a later build.
- A running session keeps its version. Restart the server in the client to run a new build.
- The repository holds no client configuration. Each client has one machine wide entry, listed in
	`Docs/Connecting-Clients.md`. An entry anywhere that still runs `bin\Debug\TylerWarner.InventorMcp.Server.exe` locks the build again.
- The build touches `obj\Debug\LocalFeed.stamp` only after the package exists. A Visual Studio Code workspace file
	can watch it with `dev.watch` (relative path only) to restart the server on each build.

The server targets `net10.0`, not `net10.0-windows`, because `PackAsTool` rejects a platform target framework.
An assembly level `SupportedOSPlatform("windows")` keeps CA1416 satisfied.

## Changing the add-in costs an Inventor restart

Rebuilding `TylerWarner.InventorMcp.AddIn` requires **Inventor closed**.
Unloading the add-in through the Add-In Manager runs `Deactivate` but does not release the assembly,
because Inventor's assembly load context is not collectible, so the build still fails with a file lock.

## Logs

| Path | Contents |
| --- | --- |
| `%LOCALAPPDATA%\TylerWarner\InventorMcp\<year>\addin.log` | Add-in lifecycle and handler failures of that release |
| `%LOCALAPPDATA%\TylerWarner\InventorMcp\<year>\addin-startup.log` | Loader failures on 2025 and 2026, before `addin.log` exists |
| `%LOCALAPPDATA%\TylerWarner\InventorMcp\<year>\executed-code.log` | Every snippet run through the execution tools, and each dialog the server clicked. An entry has the SHA-256 of its code, and the code in full only the first time in the file. `addin.log` and this log start a new file at 10 MB (`executed-code.1.log` is the newest full file). |
| `%LOCALAPPDATA%\TylerWarner\InventorMcp\server-<date>.log` | MCP server activity, one file for each server process. Each tool call has a line with the release it used, and if the result was an error. |
| `%LOCALAPPDATA%\TylerWarner\InventorMcp\addin.log`, `executed-code.log` | From before the folder for each release, or written before the release was known |
| `%APPDATA%\Claude\logs\mcp-server-tylerwarner-inventor-mcp.log` | Claude Desktop: a server that failed to start |

## Driving the server by hand

The server is stdio, so a test client must **hold standard input open**.
Closing it immediately makes the transport reach end of input before the host starts: handlers run, but responses
go nowhere. The log gives it away, with "transport completed reading messages" appearing before "Application started".

Drive it the way a client does, through `dotnet tool exec` with `DOTNET_NOLOGO=1`. Stdout then holds nothing before
the first MCP message. Running `bin\Debug\TylerWarner.InventorMcp.Server.exe` directly also works, but that process locks the
build output again, and one whose stdin never closes blocks every rebuild until it is stopped.

## A closed Inventor session must not wedge the server

Disposing the pipe's `StreamWriter` flushes, and that throws on a dead pipe,
so `BridgeClient.CloseAsync` tolerates `IOException`. Without that, the reconnect never runs.
