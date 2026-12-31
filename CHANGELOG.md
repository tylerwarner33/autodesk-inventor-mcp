# Changelog

The changes to the TylerWarner Inventor MCP Server that users see.
Each pull request adds one section with a new version, so many versions can have the same date.
The version is also `<Version>` in `Directory.Build.props`.
The newest version is first. The format is [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/): a `Breaking` entry bumps the major version, an `Added` entry the minor version, and other entries the patch version.
See [.agents/rules/changelog.md](.agents/rules/changelog.md).

## [5.4.1] - 2026-12-31

### Changed
- `Installer/Test-InstallerOnPC.ps1` tests the MSI on a PC that you use, and puts the server of the `install` command back at the end. See `Docs/Install-With-MSI.md`, "Test the MSI on your PC". ([PR #96](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/96))
- The test of the MSI in each build also checks an install with no Inventor release, an added release, and an install, upgrade or uninstall while Inventor or the server runs. ([PR #96](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/96))

## [5.4.0] - 2026-12-31

### Added
- `keepPrevious` in `inventor_start` and `inventor_use_release` keeps the hidden Inventor that the session used before open, ex. to compare two releases. ([PR #94](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/94))
- `inventor_session` and `inventor_use_release` list the Inventors that this session started (`startedHere`), so Claude can tell you if an Inventor is its own or was opened by you or another session. ([PR #94](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/94))

### Changed
- When a session moves to another Inventor, it closes the hidden Inventor that it started before. Before, that one stayed open with no window until the session ended. With unsaved changes it stays open, and Claude asks you what to do. ([PR #94](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/94))

## [5.3.2] - 2026-12-31

### Fixed
- `inventor_start` no longer reports the Inventor of a different process as the one that it started. Before, when the session moved to another Inventor while the start waited (ex. `inventor_use_release`), the result was `started` with the process id of that other Inventor, and nothing named the new one. Now it returns `session-moved` with the id of the new Inventor and the steps to use it, and the session stays where it moved.

## [5.3.1] - 2026-12-31

### Fixed
- **Load** in the viewer of Claude Desktop exports the model from the Inventor that Claude uses. Before, it failed when Inventor was hidden or when more than one Inventor was open, because the panel did not know which one has the model. ([PR #93](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/93))
- When the Inventor that had the model is closed, the viewer panel offers **Start Inventor and Load**. It starts a hidden Inventor for the export, closes it after, and shows the model in the same panel. Before, you had to go back to the chat, and the panel could not load the model. ([PR #93](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/93))
- When no Inventor is running, `inventor_view` shows the viewer panel for the full path of a saved part or assembly, with **Start Inventor and Load**. It starts your default Inventor release when that can open the file, or else the oldest installed one that can. Before, the call failed and showed no panel. ([PR #93](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/93))
- When you come back to a chat, the viewer panel loads its model again by itself. Before, it showed **Load** again. ([PR #93](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/93))
- The viewer panel waits up to 10 minutes for the export of a large model. Before, it stopped after 1 minute. ([PR #93](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/93))

## [5.3.0] - 2026-12-30

### Added
- Each GitHub release has the MSI, for a PC with no .NET SDK. It needs no .NET and no administrator rights. It is not signed, so Windows can warn about it. See `Docs/Install-With-MSI.md`. ([PR #92](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/92))

## [5.2.3] - 2026-12-30

### Changed
- nuget.org and GitHub show the same README. It is shorter, and has the install, update and uninstall commands first. The version badge shows the version on nuget.org. The full privacy text is now in `PRIVACY.md`. ([PR #91](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/91))
- `Docs/Tool-Settings.md` has a diagram of a write call for Claude Code, Claude Desktop chat and Visual Studio Code. ([PR #91](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/91))
- The MSI guide is now `Docs/Install-With-MSI.md`. It was `Docs/Installer.md`. ([PR #91](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/91))

### Fixed
- The nuget.org page no longer shows a warning about a missing `server.json` file. The "MCP Server" tab now shows an entry for Visual Studio Code. That entry does not install the Inventor add-in, so run the `install` command first. See `Docs/Install-With-NuGet.md`. ([PR #91](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/91))

### Removed
- `Docs/Migrating-To-4.0.md`, the guide to move a 3.x install to 4.0. The 4.0.0 entry below links to the last copy. ([PR #91](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/91))

## [5.2.2] - 2026-12-30

### Changed
- An official release is published on GitHub at the same time as on nuget.org. Before, it was a draft until a person published it. A preview is published as a prerelease. ([PR #89](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/89))

## [5.2.1] - 2026-12-30

### Fixed
- A hidden Inventor 2027 no longer starts its first document while .NET loads network DLLs in the background. The two could wait for each other, and Inventor then hung for all time. ([PR #90](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/90))

## [5.2.0] - 2026-12-30

### Added
- Install with one command from nuget.org: `dotnet tool exec TylerWarner.Inventor.Mcp install`. It installs the add-in for each Inventor release on the PC, installs the server, and adds the server to Claude Code and Claude Desktop. `uninstall` removes all of it. It needs the .NET 10 SDK. See `Docs/Install-With-NuGet.md`. ([PR #86](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/86))
- Claude tells you when a newer version is on nuget.org, with the command that installs it. The installed server asks nuget.org at most one time each day, and tells you one time for each version, then at most one time each week. It never installs an update. To turn it off, set `checkForUpdates` to `false` in `ToolSettings.json`, or `INVENTORMCP_CHECK_FOR_UPDATES` to `false`. See `Docs/Tool-Settings.md`. ([PR #87](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/87))

### Changed
- The package id is now `TylerWarner.Inventor.Mcp`. It was `TylerWarner.InventorMcp.Server`. A client entry that starts the package from a feed needs the new id. ([PR #86](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/86))
- A release is now a package on nuget.org. The MSI gets no release, but you can build it from the source. ([PR #86](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/86))
- `register` and `unregister` also work for a server from nuget.org. ([PR #86](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/86))
- When the add-in is missing, `inventor_start` also names the `install` command. ([PR #86](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/86))

## [5.1.0] - 2026-12-29

### Added
- `inventor_stop` with `endNotResponding` ends a hidden Inventor that hangs, by force. It asks you each time, because the unsaved changes are lost. ([PR #88](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/88))
- When a call hangs in a hidden Inventor, Claude Code asks you at once: keep waiting, or end Inventor. In Claude Desktop chat, the panel of the call asks. When that call had no panel, the panel of `inventor_stop` asks. ([PR #88](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/88))

### Changed
- A tool call returns `inventor-not-responding` when Inventor does no work for 2 minutes and shows no dialog. Before, the call waited for all time. Nothing is ended, and later calls are not sent until Inventor answers. With `suppressRules`, the iLogic rules are turned on again when Inventor answers. ([PR #88](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/88))

### Fixed
- `inventor_stop` works in Claude Desktop chat after you allow it in the panel. Before, it always failed with `not-started-here`. ([PR #88](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/88))
- The confirmation panel waits for a call that takes more than 1 minute. Before, it showed an error while the call still ran. ([PR #88](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/88))
- The confirmation panel shows how long a call runs. When you leave the chat while the call runs and come back, the panel shows how the call ended, or the next question. Before, that was lost. ([PR #88](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/88))
- The server ends when the client is gone and a tool call hangs. Before, the server and a hidden Inventor stayed until someone ended them. The server now waits while Inventor works, and ends 5 minutes after the work stops. A hidden Inventor that then does not answer ends too, and its unsaved changes are lost. ([PR #88](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/88))

### Security
- The secret token of a confirmation panel is a random value of 256 bits, not a GUID. ([PR #88](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/88))

## [5.0.8] - 2026-12-28

### Changed
- How to check a download is in `SECURITY.md`. ([PR #84](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/84))

### Removed
- The code signing policy page, and the setup for the SignPath signing service, which is not used. ([PR #84](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/84))

## [5.0.7] - 2026-12-28

### Changed
- The release guide says that release branches cannot be deleted, and what to do when a release run fails. ([PR #82](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/82))

### Fixed
- The `.sha256` file of a release works with `sha256sum -c`. Its Windows line ending made that check fail, although the checksum was correct. ([PR #82](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/82))

## [5.0.6] - 2026-12-28

### Fixed
- A hidden Inventor no longer stays with no window when the server ends while a dialog is open in it. Its window now shows, so you can close the dialog, save your work and close Inventor. ([PR #79](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/79))

## [5.0.5] - 2026-12-28

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.362 to 3.0.365. ([PR #81](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/81))
- Update the NuGet package `Roslynator.Analyzers` from 5.1.0 to 5.1.1. ([PR #81](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/81))

## [5.0.4] - 2026-12-28

### Changed
- Update the npm package `vite` from 8.4.4 to 8.4.6. ([PR #80](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/80))

## [5.0.3] - 2026-12-28

### Changed
- Update the workflow action `actions/create-github-app-token` from 3.4.0 to 3.5.0. ([PR #76](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/76))

## [5.0.2] - 2026-12-23

### Fixed
- The links in the notes on a release page open the document of that version. A link to a file of the repository did not work there.

## [5.0.1] - 2026-12-23

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.359 to 3.0.362. ([PR #77](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/77))

## [5.0.0] - 2026-12-23

### Breaking
- The server no longer answers the iLogic Security Alert or the iLogic Security Advisor. The values `"Run the rule"`, `"Don't run the rule"` and `"OK"` of `iLogicSecurityAlert` and `iLogicSecurityAdvisor` in `DialogSettings.json` are gone. If your own file has them, remove them, and answer these dialogs in Inventor. See `Docs/Dialog-Settings.md`. ([PR #73](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/73))

### Added
- An installer (MSI) for a PC with no .NET SDK, no Node.js and no administrator rights. It installs the server and the add-in for the Inventor releases that you select, and can add the server to Claude Code and Claude Desktop. It is not signed yet, so it is for testing only. See `Docs/Install-With-MSI.md`. ([PR #73](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/73))
- `TylerWarner.InventorMcp.Server.exe register` and `unregister` add and remove the server in Claude Code and Claude Desktop. An entry that starts another command stays, unless you give `--force`. The last page of the installer shows the result, and can try again (ex. after you quit Claude Desktop). ([PR #73](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/73))
- A [code signing policy](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/601745d1d381ea2ea6de210bad2dca6517c78ae8/CODE_SIGNING_POLICY.md), and a privacy section in the README. ([PR #73](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/73))

### Changed
- A hidden Inventor ends when the server is ended by force, also when the server runs without `dotnet tool exec`. After `inventor_window` shows it, it stays. One that still loads when the server ends no longer stays with no window. ([PR #73](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/73))
- Each file of the server and the add-in has the product name `TylerWarner Inventor MCP Server`. ([PR #73](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/73))
- `inventor_api_lookup` reads the API documentation of each installed Inventor release (`Autodesk.Inventor.Interop.xml` in its `Bin\Public Assemblies` folder). It answers for the installed update of each release. For a release that is not installed, it returns the error `documentation-not-found`, and never an answer from another release. ([PR #73](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/73))

### Removed
- The server package no longer holds a copy of Autodesk's API documentation. It ships no Autodesk file. The build property `BundleInventorApiDocumentation` of 4.1.0 is gone. ([PR #73](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/73))

### Security
- `inventor_dialog_click` refuses each button that runs or trusts an iLogic rule in these two dialogs, so only a person at Inventor can allow a rule that iLogic flagged. `inventor_dialogs` lists these buttons in `onlyTheUserCanClick`. ([PR #73](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/73))

## [4.2.0] - 2026-12-23

### Added
- The snippet helper `SaveDocument` of `inventor_eval_csharp` saves a document only when the save is safe. It refuses, and saves nothing, when the save would change a file to a newer Inventor release or update (ex. 2025.2 to 2025.4), when a file is read-only, when the document was never saved, or when a referenced document has unsaved changes. Claude asks you before it changes the release of a file.
- `Docs/Tool-Settings.md` explains each tool setting: the tools that a model gets, when the server asks you, Always Allow, and how Inventor starts. The text was in `Docs/Tools.md`.

### Changed
- A write tool no longer asks you when the server cannot reach Inventor (ex. Inventor is closed). It returns the error at once. `inventor_dialog_click`, `inventor_test_copy` and `inventor_stop` still ask, because they can work with no connection.
- The research documents of finished work are now short rules for coding agents in `.agents/rules/` (ex. `dialogs.md`, `mcp-clients.md`), and `Docs/Architecture.md` points to them.

### Removed
- 15 documents in `Docs/Research/`, and the finished documents in `Docs/Tasks/`. The checks that need a live Inventor or a person are in `.agents/rules/live-checks.md`.

## [4.1.0] - 2026-12-21

### Added
- `inventor_start` has `hidden`, which starts a separate Inventor with no window and no Vault sign-in prompt, for this session only. It does not touch an Inventor that you have open. When another program asks Windows for Inventor at the same moment and gets the hidden one, `inventor_start` leaves it to that program and returns `inventor-taken`, and Claude starts another one. Update the add-in for this. It closes when the server ends, or shows its window if a document has unsaved changes. That Inventor then closes with its close button, after you save or close the documents. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))
- `inventor_window` shows the Inventor of the session, or hides one that was started with `hidden`. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))
- The setting `startMode` (`ask`, `visible` or `hidden`) decides how `inventor_start` starts Inventor when the request does not say. The default `ask` asks you only when a new Inventor must start: a question in Claude Code, or a panel in Claude Desktop chat, with **Remember my choice**. Esc starts nothing. `claude -p`, where nobody can answer, starts Inventor hidden: the release that ran last, or else the newest one with the add-in. `INVENTORMCP_START_MODE` sets the mode for one client entry, ex. one project. See "Start Inventor hidden or visible" in `Docs/Tools.md`. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))
- `inventor_api_lookup` reads Autodesk's API documentation from the folder of each installed Inventor when the server has no copy of it. Build the server with `-p:BundleInventorApiDocumentation=false` to leave the copy out, ex. for an installer. `Docs/Tasks/Install-Without-Sdk.md` plans that installer. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))

### Changed
- `inventor_start` starts Inventor as a normal child process, and no longer assigns Explorer as its parent, which security software can report. Inventor stays open when the client closes normally. When the client crashes or is ended by force, an Inventor that the server started ends at once, also one with a window, and unsaved changes are lost. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))

### Fixed
- `inventor_dialogs` and the blocked-call check find a dialog of an Inventor that has no window. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))
- A Claude Desktop panel under a write tool that Always Allow lets run no longer shows "Settings" and "No settings problems". It shows the message of the result. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))
- A Claude Desktop panel that you answered no longer looks open when you come back to the chat. It shows your answer, and its buttons are off. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))
- When the add-in is not deployed for a release, `inventor_start` tells Claude to ask you, so Claude no longer builds and deploys the add-in by itself. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))
- Claude no longer tells you to click Always Allow when the panel does not have that button. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))
- The result of `inventor_start` for a new instance names an Inventor that already ran only when one did. ([PR #70](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/70))

## [4.0.3] - 2026-12-21

### Changed
- The Visual Studio Code notes in `Docs/Connecting-Clients.md` say how the tools picker shows the server: the TW icon, the title and the key. They also say why a client without MCP Apps lists fewer tools. ([PR #69](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/69))
- The message that the panel sends to the chat after your answer starts with the answer and the tool, and says what happened on the next line (ex. "Denied: inventor_update (Rebuild a document)."). After Always Allow, it says if Always Allow was saved. ([PR #69](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/69))
- After Deny, the panel shows one line and no JSON. ([PR #69](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/69))
- A long argument or result in the panel shows 5 lines, not 10, before you scroll or click Show all. ([PR #69](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/69))
- A tool call that waits behind another call tells the client why, as MCP progress (ex. "Waiting behind run.csharp, which has run for 12 s."), after 2 s and then each 5 s. This needs a client that asks for progress (ex. Claude Code). ([PR #69](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/69))

### Fixed
- When the server refuses a Deny (ex. in an old panel, for a call that already ran), the message to the chat no longer says that nothing changed. ([PR #69](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/69))
- The message to the chat no longer says that the result is in the context of Claude, because Claude Desktop can accept the result and not give it to Claude. It tells Claude to check the result with a read tool. ([PR #69](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/69))

### Removed
- `Docs/Tasks/Tool-Settings-Plan.md`, because the tool settings are in the server since 3.0.0, and `Docs/Tasks/Skills-Over-Mcp-Plan.md`, which moved to another repository. ([PR #69](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/69))

## [4.0.2] - 2026-12-21

### Changed
- Update the npm package `typescript` from 7.0.2 to 7.1.2. ([PR #71](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/71))

## [4.0.1] - 2026-12-21

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.358 to 3.0.359. ([PR #72](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/72))

## [4.0.0] - 2026-12-18

### Breaking
- The server is now `TylerWarner.InventorMcp`. To move a 3.x install, follow the [migration guide](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/6becb48/Docs/Migrating-To-4.0.md). No 4.0 code reads a 3.x name. The tools and the `INVENTORMCP_*` variables keep their names. ([PR #68](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/68))
	- The package is `TylerWarner.InventorMcp.Server`. Change `InventorMcp.Server` in each client entry.
	- The add-in is `TylerWarner.InventorMcp.AddIn`, "TylerWarner Inventor MCP Bridge". Remove the 3.x add-in, and deploy the add-in again.
	- The settings, the logs and the local feed are in `%LOCALAPPDATA%\TylerWarner\InventorMcp`. Move your own `ToolSettings.json` and `DialogSettings.json` there.
	- The policy key is `SOFTWARE\Policies\TylerWarner\InventorMcp`.
	- The telemetry service name is `TylerWarner.InventorMcp.Server`.
	- The bridge pipe is `TylerWarner.InventorMcp.Bridge.<year>.<process id>`, with no protocol version in the name. The handshake checks the bridge version: an older add-in gives `bridge-outdated`, and a newer one gives `version-mismatch`. The server no longer looks for the pipes of protocol 1 and 2.

### Added
- The server identifies itself to the client as `tylerwarner-inventor-mcp`, with the title "TylerWarner Inventor MCP", a website, and the TW icon. ([PR #68](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/68))

### Changed
- The panel and the model viewer show the TW icon in place of the yellow "I" tile, and the title "TylerWarner Inventor MCP". ([PR #68](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/68))
- The buttons of the panel and the model viewer look like the prompts of the host: compact, with no border, Deny or Cancel on the left, and the main button in the host's inverse colors on the right. ([PR #68](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/68))
- The docs use `tylerwarner-inventor-mcp` as the key of the client entry, in place of `autodesk-inventor-mcp-server`. ([PR #68](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/68))

## [3.0.2] - 2026-12-18

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.355 to 3.0.358. ([PR #67](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/67))

## [3.0.1] - 2026-12-18

### Changed
- A wrong value of `tools` in your own `ToolSettings.json` or in `INVENTORMCP_TOOLS` (ex. `readonly`) selects the read-only tools, as before version 3.0.0. In 3.0.0 it kept all the tools. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- A variable that version 3.0.0 removed (`INVENTORMCP_CONFIRM_RISKY_CALLS`, `INVENTORMCP_AUTOCLOSE_DIALOGS`, `INVENTORMCP_ACCEPT_MIGRATION_DIALOG`, `INVENTOR_MCP_RELEASES`) and that is still set is now a settings problem, with the name that replaces it. Before, it had no effect and no notice. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- `inventor_update` asks before it runs, like the other write tools, because a rebuild can change a document. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- The question for `inventor_close_documents` with `allowUnsavedChanges` says that the unsaved changes are lost. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- The panel shows each argument in its own box, under its name. A text value shows as the text itself, so a snippet shows with its line breaks. The result shows as indented JSON. A long argument or result shows 10 lines with a scroll bar, and a Show all button that shows all of it (Collapse goes back). Before, each box stopped at 180 pixels with no button, and the result stopped at 4,000 characters. The Allow button is now Allow Once, as in Claude Desktop. The Esc key denies the call, and the Deny button shows it. No key allows a call. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- After you answer the panel, Claude continues by itself: the panel sends a short message to the chat for you, in a client that takes messages from a panel (ex. Claude Desktop). The message is fixed text with your answer, and never the result, so text from Inventor or a file never reaches the model as your words. Before, you had to tell Claude to continue. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- When you click Load, the model viewer moves to the side pane of the chat and fills its height, in a client that has this mode (ex. Expand view in Claude Desktop). Before, the viewer moved up and out of view as the chat grew. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- The server build needs Node.js 22.12 or later, and stops with a clear message when it is missing or older. The Setup guide lists it. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))

### Fixed
- `inventor_start` with no release starts only a release that `INVENTORMCP_RELEASE` lists. Before, it could start another deployed release. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- The guard for your unsaved changes: ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
	- A tool call to a document with your unsaved changes and no record of them no longer removes the guard.
	- A save or a close that is canceled or fails keeps the record of your changes.
	- Your edit while a call waits for an iLogic dialog, a form or a pick counts as your change, not as the call's. This includes a dialog with no owner.
- An `inventor_eval_csharp` snippet that does not compile no longer asks you first: the server compiles it before the question, and the model gets the errors at once. Before, you allowed a call that could not run, and in Claude Desktop the model did not see why it failed. A compile error for a property that C# cannot read (ex. `UserParameter.Units`) carries a `HINT` with the accessor method to call, and the tool description names this trap. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- A write call with no value for a required argument does not run, with `invalid-arguments`, and asks nothing. Before, it asked you about a call that could not run. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- An answer to a panel whose call was already answered or expired says so. Before, it told you to ask Claude to make the change again, also for a call that ran. This happens when Claude Desktop shows a chat again after a restart, with its old panels. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- After Always Allow, the panel tells you if it saved Always Allow also when the call fails. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- The model viewer: a Load no longer shows an earlier export of changes that you discarded, two Loads of one model at the same time both work, and a failed Load can be tried again. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))

### Security
- The question and the panel show all the arguments of a call. Before, they cut them at 2,000 or 4,000 characters, and the rest ran unseen. A call with more than 32,000 characters of arguments does not run. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- The arguments show each invisible character, and each character that changes the order of text on the screen, as `\uXXXX`. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- An entry in `alwaysAllowTools` or `alwaysAllowUnsavedChanges` that a snippet or another program writes while the server runs has an effect only after the next start. Only your answer adds a trusted entry at once. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- The panel binds your answer to the call that it showed, and a pending call file no longer has the token in its name. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- A panel can no longer call a write tool. The model viewer checks the Autodesk viewer script and style sheet with Subresource Integrity. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- The settings problems that go to the model name `%LOCALAPPDATA%` in place of the folder with your user name. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))
- The panel build runs `npm ci` with no install scripts. Dependabot updates the npm packages of the panel. ([PR #66](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/66))

## [3.0.0] - 2026-12-17

### Breaking
- The server asks you before each tool that writes (each tool with `destructiveHint`), and before a call changes a document with your own unsaved changes. Before, it asked only before `inventor_dialog_click`, `inventor_close_documents` and `inventor_stop`, and only when you set the variable. To turn it off, set `"confirmWriteTools": false` in your own `ToolSettings.json`, or `INVENTORMCP_CONFIRM_WRITE_TOOLS=false`. To skip the question for one tool, answer Always Allow. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- `INVENTORMCP_CONFIRM_RISKY_CALLS` no longer has an effect. Use `INVENTORMCP_CONFIRM_WRITE_TOOLS` in the client entry, or `confirmWriteTools` in your own `ToolSettings.json`. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- `INVENTORMCP_AUTOCLOSE_DIALOGS` and `INVENTORMCP_ACCEPT_MIGRATION_DIALOG` no longer have an effect. Use your own `DialogSettings.json`: `"Ask"` for each entry in place of `INVENTORMCP_AUTOCLOSE_DIALOGS=false`, and `"migration": "OK"` in place of `INVENTORMCP_ACCEPT_MIGRATION_DIALOG=true`. See `Docs/Dialog-Settings.md`. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- `INVENTOR_MCP_RELEASES` no longer has an effect. `INVENTORMCP_RELEASE` now takes a list of releases (ex. `2025,2027`). ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- A build of the server needs Node.js 22.12 or later, because the build type checks and builds the panel in `Source/InventorMcp.UI`. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))

### Added
- `ToolSettings.json`: the safety settings in layers. The server reads the shared default in the server, your own `%LOCALAPPDATA%\InventorMcp\ToolSettings.json`, the variables, and a policy registry key that an IT department sets (`HKLM` or `HKCU\SOFTWARE\Policies\InventorMcp`, values `Tools` and `ConfirmWriteTools`). A policy value only makes the settings stricter. See `Docs/Tools.md`, "Limit what a model can do". ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- In Claude Desktop chat, a panel under a write call asks you, with the tool, its arguments, Allow, Always Allow and Deny. The panel runs the call when you click Allow, and shows the result. Before, Desktop chat refused each confirmed call with `confirmation-not-supported`. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- Always Allow: the panel button, or "Yes, and don't ask again for ..." in Claude Code, adds the tool to `alwaysAllowTools` in your own `ToolSettings.json`, and the tool then runs with no question. It is offered for each write tool. Only `inventor_close_documents` with `allowUnsavedChanges`, which throws away unsaved changes, always asks. A variable or a policy that sets the confirmation turns Always Allow off. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- A separate question before a call changes a document with your own unsaved changes, in Claude Code and in the Desktop chat panel. The server runs the call again when you allow it, and drops an `allowUnsavedChanges` that the model sends while the client can ask. Its Always Allow sets `alwaysAllowUnsavedChanges` in your own `ToolSettings.json`, for each tool. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- The question in Claude Code shows the arguments from the model, as JSON on one line. When Always Allow is not possible, the question has no field, so Accept or Decline answers it with one click. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- A settings problem reaches you: a banner with an Open File button in each panel, one question in Claude Code at the first tool call, and `settingsProblems` in each tool result. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- `INVENTORMCP_RELEASE` takes a list of releases. The server uses the listed release that runs, and drops a listed release that has no add-in. When no listed release has the add-in, a tool returns `addin-not-deployed`. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- `inventor_view` shows a part or an assembly in a 3D viewer (the Autodesk Viewer v8) in a panel in Claude Desktop, after you click Load. The SVF translator of Inventor exports the model on this computer, and the model files go to the panel through the server, not to Autodesk. The viewer follows the theme of Claude. It needs Inventor 2025 or later. Each model keeps one export, with only the files that the viewer reads, for one day. Load uses that export again when no file of the model changed and Inventor has no unsaved changes, also when Inventor is not running. See `Docs/Tools.md`, "See a model in the viewer". ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- `Docs/Tasks/Tool-Settings-Plan.md`, and `Docs/Research/Tool-Settings-Checks.md`. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))

### Changed
- When `INVENTORMCP_RELEASE` names a release that does not run and another release runs, a tool returns `release-required`, and Claude asks you. Before, it returned `inventor-not-running`. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- A wrong value of `INVENTORMCP_TOOLS` no longer selects the read-only tools. The server ignores it, keeps the tools of the layer below, and asks before each write. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- A call that you deny returns `denied-by-user`. Before, it returned `declined-by-user`. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))
- The guard for unsaved changes stops a call only for changes that a person made, ex. your own edits in Inventor. Unsaved changes from earlier tool calls no longer need `allowUnsavedChanges`. Before, each call after the first change needed it, so a model passed it every time. The add-in tells the two apart by Inventor's events, and a save or a close clears the record. Deploy the add-in again to get it. `inventor_run_ilogic` with `ruleName` and `inventor_set_parameters` use the same guard as `inventor_eval_csharp`. ([PR #65](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/65))

## [2.6.0] - 2026-12-15

### Added
- `inventor_vault_status` reads the Vault status of files: checked in, checked out to this user or to a different user, or not in the vault. It only reads. No tool checks a file in or out. ([PR #64](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/64))

### Fixed
- The server finds a Vault dialog that has no owner window, ex. "Check In Error" after a snippet that calls `Execute2(true)`. Before, `inventor_dialogs` gave `blocked: false`, and the call waited until a person closed the dialog. ([PR #64](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/64))
- When the text of a blocking dialog cannot be read, the error says so, in place of an empty text. ([PR #64](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/64))

## [2.5.0] - 2026-12-15

### Added
- `Docs/Research/Vault-Check-In.md`: what the Inventor Vault add-in can do from a tool (check in, check out, undo check out) on Inventor 2025 and 2027, and a recommendation. No tool changes. ([PR #63](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/63))

## [2.4.3] - 2026-12-14

### Changed
- With telemetry on, the server no longer reads the OpenTelemetry variables for one signal (ex. `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT`). Use the variables in `Docs/Telemetry.md` (ex. `OTEL_EXPORTER_OTLP_ENDPOINT`), which apply to the traces and the metrics. ([PR #62](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/62))

### Security
- With telemetry on, the server sends traces and metrics only, as `Docs/Telemetry.md` says. Before, it also sent its log lines to the OTLP endpoint, and a log line can hold a path, a dialog text or text from the client. The Collector in `Tools/Telemetry` has no logs pipeline, so it kept none of them. Telemetry is off by default. ([PR #62](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/62))

## [2.4.2] - 2026-12-14

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.350 to 3.0.355. ([PR #61](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/61))
- Update the NuGet package `OpenTelemetry.Exporter.OpenTelemetryProtocol` from 1.21.0 to 1.22.0. ([PR #61](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/61))
- Update the NuGet package `OpenTelemetry.Extensions.Hosting` from 1.21.0 to 1.22.0. ([PR #61](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/61))
- Update the NuGet package `Roslynator.Analyzers` from 5.0.1 to 5.1.0. ([PR #61](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/61))

## [2.4.1] - 2026-12-11

### Changed
- The README and the guides in `Docs/` are shorter. Each topic has one guide, and the other guides point to it. `Docs/Connecting-Clients.md` shows one JSON entry and a table of what is different for each client. ([PR #60](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/60))
- `Docs/Architecture.md` keeps each decision and its reason. The measurements and the change history are in `Docs/Research/Architecture-Evidence.md`, and the plugin loop checks are in `Docs/Research/Plugin-Loop-Checks.md`. ([PR #60](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/60))
- The research notes in `Docs/Research/` keep the facts and the decisions, with no dates, log counts or run times that a reader does not need. ([PR #60](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/60))

## [2.4.0] - 2026-12-10

### Added
- `inventor_session` and `inventor_use_release` mark each Inventor process with `automation`: true for a process that a program started through COM (`-Embedding` on its command line). ([PR #58](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/58))

### Changed
- A session no longer uses an Inventor that a program started through COM unless a tool chooses it, ex. the hidden Inventor of a build queue. The other tools use the user's Inventor, and `inventor_start` starts one when only such a process runs. With only such a process, a tool returns `inventor-not-running` and names the process. `inventor_use_release` with its `processId` still chooses it. ([PR #58](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/58))

## [2.3.6] - 2026-12-10

### Changed
- Update the NuGet packages `ModelContextProtocol`, `ModelContextProtocol.Core` and `ModelContextProtocol.Extensions.Skills` from 2.4.0 to 2.4.1. ([PR #59](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/59))
- Update the NuGet package `Microsoft.Extensions.Hosting` from 10.0.15 to 10.0.16. ([PR #59](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/59))
- Update the NuGet package `Meziantou.Analyzer` from 3.0.344 to 3.0.350. ([PR #59](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/59))

### Security
- The add-in for Inventor 2025 and 2026 on .NET 8 uses `System.Text.Json` 10.0.16, which corrects CVE-2026-128145 ([GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)). Version 10.0.13 came from `ModelContextProtocol.Core`, and the build stopped on it (NU1903). Deploy the bundle again to get it. ([PR #59](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/59))

## [2.3.5] - 2026-12-05

### Changed
- `Docs/Architecture.md` and `.agents/rules/addin-isolation.md` record that Inventor 2026.4 honors `UseInventorAssemblyContext`, and loads `InventorMcp.AddIn.Loader` into a context of its own. Inventor 2025.4 still loads the loader into the default context. The add-in works on both, so the loader stays for 2026. ([PR #57](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/57))

## [2.3.4] - 2026-12-05

### Changed
- The add-in for Inventor 2025 and 2026 builds for .NET 8 and for .NET 10, and the loader picks the build for the runtime that Inventor starts. Inventor 2025.5 and 2026.4 moved to .NET 10, and the earlier updates of those releases use .NET 8. On .NET 10 the add-in now uses the runtime's own `System.Text.Json` and other system assemblies, as the 2027 add-in does. Rebuild the bundle to get the new layout. ([PR #56](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/56))
- `inventor_api_lookup` reads the documentation of the latest update of each release (2025.5, 2026.4 and 2027.2), so it finds the members that an update added. A snippet can use those members, because it compiles against the interop of the running Inventor. ([PR #56](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/56))
- `Docs/Architecture.md` records that Inventor 2025 is the oldest supported release, and how Inventor changes its runtime in an update. ([PR #56](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/56))

## [2.3.3] - 2026-12-04

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.343 to 3.0.344. ([PR #55](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/55))
- Update the NuGet package `Serilog.Extensions.Logging` from 11.0.0 to 11.0.1. ([PR #55](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/55))
- Update the NuGet package `Serilog.Sinks.File` from 7.0.0 to 8.0.0. ([PR #55](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/55))
- Update the NuGet package `SonarAnalyzer.CSharp` from 10.37.0.15768 to 10.38.0.16364. ([PR #55](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/55))
- Update the NuGet package `xunit.v3` from 4.0.3 to 4.0.4. ([PR #55](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/55))
- Change `DialogSnapshot.ClickableButtons` from a property to the method `GetClickableButtons()`, because Sonar 10.38 reports a property that copies a collection (S2365). ([PR #55](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/55))

## [2.3.2] - 2026-12-04

### Changed
- The add-in for each Inventor release now compiles against the first build of that release, from the NuGet package `TylerWarner.Inventor.Api.Interop`. The add-in can then load in each update of the release. Before, the 2025 and 2026 add-ins compiled against later updates. ([PR #54](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/54))
- `inventor_api_lookup` reads the documentation of the first build of each release, so it does not name members that only a later update has. ([PR #54](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/54))
- `Docs/Architecture.md` records that Inventor 2025.5 and 2026.4 moved to .NET 10, and why the add-in for 2025 and 2026 stays on .NET 8, so that it loads in each update. ([PR #54](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/54))

### Removed
- The `Libs` folder with the copied interop assemblies. A build gets them from NuGet. Inventor is still not necessary to build. ([PR #54](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/54))

## [2.3.1] - 2026-11-30

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.342 to 3.0.343. ([PR #53](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/53))

## [2.3.0] - 2026-11-24

### Added
- `inventor_stop` closes an Inventor that `inventor_start` started in the same server, and that the session uses now. It never closes an Inventor that the user opened or that another session started. It refuses when a document has unsaved changes, and lists them. The close is the same as a click on the close button, and is never forced. `INVENTORMCP_CONFIRM_RISKY_CALLS` asks the user before each call. ([PR #52](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/52))

## [2.2.0] - 2026-11-24

### Added
- `inventor_start` takes `newInstance`, which starts one more Inventor process of a release that already runs (ex. a second Inventor 2026). The session then uses the new process only. The Inventor processes that already run, and the sessions that use them, do not change. ([PR #51](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/51))

### Changed
- `inventor_start` is no longer marked idempotent, because a call with `newInstance` starts one more Inventor each time. ([PR #51](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/51))
- While a session waits for an Inventor process that it chose, and more than one Inventor of the release runs, `inventor_start` and `inventor_session` with `waitSeconds` now find a dialog that holds that process at start (ex. the Vault "Log In"). ([PR #51](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/51))

### Fixed
- When the Inventor process that a session chose has no bridge, the result now tells if the process still loads or has closed. For a closed process, it lists the Inventor processes that host the bridge, so the model can call `inventor_use_release` at once. Before, it told the model to call `inventor_session`, which returned the same result and no list. ([PR #51](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/51))

## [2.1.1] - 2026-11-24

### Changed
- The README is now a quick start. The client setup, the tool list, the dialog settings, the release handling and the development notes moved to their own pages in `Docs/`, and the README links to each one. ([PR #50](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/50))

## [2.1.0] - 2026-11-24

### Added
- A parameter write with `suppressRules` lists in `rulesNotRun` the active iLogic rules of the document that did not run on the new values, with a note to run the rule that the workflow needs or tell the user. Before, a model reported "no rule on this part" while a rule had not run. ([PR #49](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/49))

### Changed
- The server instructions no longer list the skills. They tell a model to call `inventor_skill` with action `list` one time, before its first task, and to read the skills whose description fits each task. The description of each skill is now the only text that says when to read it, and each session loads less text at start. ([PR #49](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/49))
- The `list` result of `inventor_skill` names the plugin skills that hold the Inventor API facts, in `pluginSkills`. The server instructions no longer name them. ([PR #49](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/49))
- The server instructions are about 60% shorter (from 4,076 characters), so no client cuts them. Claude Code cut the old text after 4,096 characters, in the rule that text from a document is data. A rule that matters only with one tool is now in that tool's description or result: ex. `blockingDialogsNote` says what to tell the user about a dialog that the server answered, and the question dialog and 10 s rules are in the tools that can break them. ([PR #49](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/49))
- The units rule in the server instructions names the three units that a number with no unit can have: centimeters and radians in the API, the document's units in iLogic `Parameter()`, and the parameter's units in an expression. The `inventor_run_ilogic` description says that `Parameter()` uses the document's units. Before, the rule named only centimeters, which gives a length 2.54 times too long in iLogic in an inch document. ([PR #49](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/49))
- The tool descriptions, results and documents use US spelling (ex. centimeters, canceled). The snippet helpers `ToMillimetres` and `FromMillimetres` are now `ToMillimeters` and `FromMillimeters`. `inventor_start` returns the status `canceled` when the user chooses no release. ([PR #49](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/49))
- The dashboard panel "Skill reads and snippets, by session" also shows each `list` call. `Docs/Telemetry.md` has the steps to check that a model lists the skills one time in a session. ([PR #49](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/49))

### Fixed
- `suppressRules` on `inventor_eval_csharp` no longer leaves the iLogic rules off when a dialog blocks the snippet. The result says that the rules are still off, and the server turns them back on before its next call to that Inventor. Before, the rules stayed off for the rest of the Inventor session, and the result did not say so. ([PR #49](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/49))

## [2.0.0] - 2026-11-23

### Breaking
- The Inventor API facts moved out of the server's skills into Claude plugins, so they also work with other Inventor MCP servers, add-ins and plugins. The server no longer serves the skills `interop`, `modeling`, `drawings`, `ilogic` and `projects-and-files`. To keep the facts, install the plugins `inventor-api`, `inventor-ilogic` and `inventor-data` from the marketplace `tylerwarner-autodesk` ([tylerwarner33/autodesk-agent-skills](https://github.com/tylerwarner33/autodesk-agent-skills)): ([PR #48](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/48))
  - `claude plugin marketplace add tylerwarner33/autodesk-agent-skills`
  - `claude plugin install inventor-api@tylerwarner-autodesk`, and the same for `inventor-ilogic` and `inventor-data`.

### Added
- The skills `snippets`, `verify-a-write`, `drawing-checks`, `ilogic-tools` and `file-tools`. They keep the steps with this server's tools from the moved skills: the snippet host and its helpers, the checks after a write, the drawing tools, the iLogic tools and dialogs, and the file tools. ([PR #48](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/48))

### Changed
- The server instructions and the description of `inventor_eval_csharp` tell a model to read `snippets` before its first snippet, and `inventor-api-traps` when the client has the plugin. ([PR #48](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/48))

## [1.1.2] - 2026-11-23

### Changed
- Update the workflow action `actions/create-github-app-token` from 3.3.0 to 3.4.0. ([PR #46](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/46))

## [1.1.1] - 2026-11-23

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.341 to 3.0.342. ([PR #47](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/47))
- Update the NuGet package `Microsoft.Extensions.TimeProvider.Testing` from 10.11.0 to 10.11.1. ([PR #47](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/47))
- Update the NuGet package `SonarAnalyzer.CSharp` from 10.36.0.15337 to 10.37.0.15768. ([PR #47](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/47))

## [1.1.0] - 2026-11-20

### Added
- The dialog type `vaultDownloadProgress` (the Vault "Download progress", ex. after a project switch) with the new value `"Wait"`, the default. A call waits until the dialog closes by itself, for up to 10 minutes, in place of `blocked-by-dialog`. The server never clicks its `Cancel`, which stops the download. The result lists the dialog in `blockingDialogs`. ([PR #45](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/45))

## [1.0.1] - 2026-11-19

### Changed
- The README and the docs give the version of a development build as `<version>-dev.<UTC time>`, where the version is the one in `Directory.Build.props` (ex. `1.0.0-dev.20261119181710`). Before, they gave `0.1.0-dev.<UTC time>`. ([PR #44](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/44))

## [1.0.0] - 2026-11-19

### Breaking
- The add-in and the server use bridge protocol version 3. Close Inventor, build and deploy the add-in again for each release (see the README), start Inventor, and restart the MCP client. A new add-in with an old server, or an old add-in with a new server, does not connect: the old server reports `inventor-not-running`, and the new server reports `bridge-outdated`.
- The pipe name is now `InventorMcp.Bridge.v3.<year>.<process id>`, one for each Inventor process, in place of one for each release.
- The server and the add-in now speak MCP on the pipe (version `2026-07-28`, pinned on both sides), through the C# MCP SDK, in place of a line protocol of this repository. An add-in built before this release does not complete the handshake, and the server reports `bridge-outdated`: deploy the add-in again for each release.
- With no `documentName`, a tool now uses the document in edit. During an edit in place of a part in an assembly, that is the part, not the assembly.

### Added
- A `documentName` can be a full document name (the path with the model state, ex. `C:\Parts\Bracket.ipt<State2>`), to name one model state of a file. A name that matches more than one open document (ex. a path whose file has two model states open, or two documents with one display name) returns the new code `ambiguous-document`, with the full document names to use.
- `inventor_session` gives the full document name and the model state of each document, and the document in edit during an edit in place (`activeEditDocument`).
- `inventor_activity` answers while a long call runs, because it no longer waits behind a call to Inventor's main thread.
- A canceled tool call now reaches the add-in, and a call that still waits for Inventor then does not run. A call that already runs ends normally.
- A second Inventor process of the same release now has its own bridge. When two run, a tool returns `instance-required` with the id, the start time and the window title of each process, and `inventor_use_release` takes a `processId` to choose one. `inventor_session` lists the processes with the same description. A session keeps its process while it runs. The retry of a call after a dropped connection never goes to another process. After a restart of Inventor, the next call uses the new process when it is the only one.
- `version-mismatch` tells the user to restart the MCP client when an add-in is newer than the server.

### Changed
- The bridge pipe refuses a client from another computer (a deny entry for the `NETWORK` SID), and only the first instance can claim the name.
- After a connect, the server compares the process id in the pipe name with the process that hosts the pipe. A different id refuses the pipe with `untrusted-bridge-host`.
- `bridge-outdated` now also covers a pipe of protocol version 2.
- Each line of `addin.log` has the id of its Inventor process, because two processes of one release write to the same file. An append that finds the file open in another process is tried again, so a line is not lost.
- After an unload and a load of the add-in in one Inventor, the bridge tries to claim its pipe name 5 times before it stops.
- The `untrusted-bridge-host` message for a refused account also names a server that runs with a network logon (ex. through SSH or WinRM).
- Every tool finds its document with the same rules, in the add-in. Before, a name matched the first document with that path or display name, so a tool could use the wrong model state of a file, or the wrong one of two documents with one display name, with no message.
- The add-in runs the calls of one server one at a time, so a canceled call and the next call never run at the same time.
- `inventor_orientation` says that it reads the camera of the active view, which belongs to the top document, also during an edit in place.

### Removed
- The add-in operation `parameters.set`. `inventor_set_parameter` uses the same snippet as `inventor_set_parameters` since version 0.5.0.

## [0.5.1] - 2026-11-19

### Changed
- Update the NuGet package `Serilog.Extensions.Logging` from 10.0.0 to 11.0.0. ([PR #43](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/43))

## [0.5.0] - 2026-11-19

### Added
- `InTransaction(document, name, () => { ... })` for `inventor_eval_csharp` snippets. It runs the action as one Undo step on that document, and aborts the step if the action throws.

### Changed
- `inventor_set_parameters` now makes one Undo step in Inventor, named `MCP: Set Parameters`. Before, each parameter made its own step. A failure outside the loop over the parameters (ex. in the rebuild) reverts the document. A batch with failed entries keeps the parameters that were written.
- `inventor_set_parameter` now uses the same path. A numeric expression that Inventor cannot parse gives `invalid-expression`, and an unknown name gives `not-found`. The result has `valueKind`, `expression`, `internalValue`, `displayValue`, `units` and `transaction`, and no longer has `parameterType`, `isDriven`, `isKey` and `comment`: read them with `inventor_parameters`.
- When Inventor writes a parameter but cannot read it back, the entry is still a success, with `readBackError`. A repeat of the write is not necessary.
- `runRuleAfter` of `inventor_set_parameters` now runs inside the Undo step, so one Undo reverts what the rule changed too.
- The `interop` skill says that a user parameter cannot have the name of a unit (ex. `A` or `T`).

## [0.4.13] - 2026-11-19

### Changed
- A result of `inventor_eval_csharp` over 40,000 characters (10,000 for a failed result) now keeps its start and its end, with a `[TRUNCATED: ...]` marker line between them. Before, it kept only the start and cut at 60,000 characters. The marker names a file in `%LOCALAPPDATA%\InventorMcp\Results` with the full text, because the audit log does not keep the output. The server deletes these files after 14 days.
- The limit now covers the whole JSON text of the result, in place of each of the output lines and the return value. It counts the characters after escaping, and the diagnostics and the exception message are in it. A line longer than 30 % of the limit is cut to it, so the last line keeps its end.
- A result that was cut has `outputTruncated`, `returnValueTruncated` and `fullTextFile`.
- Tool results now write a quote in a string as `\"` and keep characters that are not ASCII, in place of `"` and `\uXXXX`. A result is shorter, and its JSON is the same.
- `inventor_assembly_tree` now uses the same limit of 40,000 characters, in place of 60,000.
- A result with more than 50 diagnostics keeps the first 50 and gives the number that was left out.

## [0.4.12] - 2026-11-19

### Changed
- A call that only reports that Inventor cannot be reached is no longer marked as an error: `inventor_session` and `inventor_dialogs` with `inventor-not-running`, and `inventor_start` with `inventor-starting-or-no-bridge` or `version-required`. The result tells the model what to do next, and is not a failure of the call.
- `inventor_set_parameters` now gives the counts `requested`, `succeeded` and `failed`. When no parameter was set, the result has the error `no-parameter-set`. A batch with some successes is not an error.
- The line of each tool call in the server log now says if the result was an error (`Result ok`, `error` or `exception`).

## [0.4.11] - 2026-11-19

### Changed
- Each tool that writes now says if a second call with the same arguments gives the same result (`idempotentHint`). Closing documents, setting an iProperty, rebuilding a document and reading a rule are idempotent. Parameter writes, rule writes, auto balloon, dialog clicks, test copies and the code execution tools are not.
- `inventor_update` is no longer marked as destructive (`destructiveHint: false`). A rebuild changes no value that the user set.

## [0.4.10] - 2026-11-19

### Changed
- A connection that fails now gives the cause. A bridge with every connection in use gives the new code `bridge-connections-in-use`, and the message tells the model to ask the user to close an MCP client, not to wait and not to start Inventor.
- When Inventor runs but its add-in has no bridge, the message now says if the add-in is not deployed, is probably still loading (Inventor started less than 120 s ago), or is not loaded. Each message keeps the code `inventor-not-running` and tells the model not to start a second Inventor.
- A pipe that refuses the Windows account now gives `untrusted-bridge-host`, not an unreadable error.
- `inventor_start` now returns a readable result when the connection fails during its wait.
- The server log now says if the process of a dropped connection still runs.

## [0.4.9] - 2026-11-19

### Changed
- Update the NuGet package `Microsoft.Extensions.Hosting` from 10.0.14 to 10.0.15. ([PR #35](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/35))

## [0.4.8] - 2026-11-19

### Changed
- Dependabot no longer opens pull requests for the .NET SDK version in `global.json`. A patch update changes nothing, because `rollForward` `latestFeature` already uses the newest .NET 10 SDK. Change `global.json` by hand when the target framework moves.

## [0.4.7] - 2026-11-16

### Changed
- Dependabot no longer proposes a new major version of the .NET SDK or of the `Microsoft.Extensions.*` packages, because the projects target .NET 10.

## [0.4.6] - 2026-11-16

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.322 to 3.0.341. ([PR #30](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/30))
- Update the NuGet package `OpenTelemetry.Exporter.OpenTelemetryProtocol` from 1.20.1 to 1.21.0. ([PR #30](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/30))
- Update the NuGet package `OpenTelemetry.Extensions.Hosting` from 1.20.1 to 1.21.0. ([PR #30](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/30))
- Update the NuGet package `SonarAnalyzer.CSharp` from 10.35.0.4138 to 10.36.0.15337. ([PR #30](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/30))

## [0.4.5] - 2026-11-16

### Changed
- The build uses the .NET 10 SDK that `global.json` gives, not the newest SDK on the machine. Dependabot updates the SDK version. ([PR #31](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/31))

### Fixed
- The tools that parse the JSON result of a snippet (ex. `inventor_styles`) release the buffer of the parser. ([PR #31](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/31))
- The build no longer fails with CA2026 on a machine that has the .NET 11 SDK. ([PR #31](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/31))

## [0.4.4] - 2026-11-10

### Changed
- Update the NuGet package `Meziantou.Analyzer` from 3.0.307 to 3.0.322. ([PR #26](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/26))
- Update the NuGet package `Microsoft.Extensions.Hosting` from 10.0.9 to 10.0.14. ([PR #26](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/26))
- Update the NuGet package `Microsoft.Extensions.TimeProvider.Testing` from 10.10.0 to 10.11.0. ([PR #26](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/26))
- Update the NuGet package `xunit.v3` from 4.0.2 to 4.0.3. ([PR #26](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/26))

## [0.4.3] - 2026-11-09

### Fixed
- The changelog entry of a grouped Dependabot update gives the old version of each package, not only the new one. ([PR #28](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/28))

## [0.4.2] - 2026-11-09

### Changed
- Update the workflow action `actions/checkout` from 5.1.0 to 7.0.1. ([PR #25](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/25))
- Update the workflow action `actions/setup-dotnet` from 5.4.0 to 6.1.0. ([PR #25](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/25))

## [0.4.1] - 2026-11-09

### Changed
- Each Dependabot pull request gets its version in `CHANGELOG.md` and `Directory.Build.props` from a workflow, with one entry for each updated package. See `.agents/rules/changelog.md`, "Dependabot pull requests". ([PR #27](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/27))

## [0.4.0] - 2026-11-09

### Added
- `INVENTORMCP_TOOLS=read-only` in the `env` of a client entry makes the server offer only the tools that change no document. See the README, "Limit what a model can do". ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- `INVENTORMCP_CONFIRM_RISKY_CALLS=true` makes the client ask the user before `inventor_dialog_click`, before `inventor_close_documents`, and before each call with `allowUnsavedChanges`. The call does not run if the user declines or if the client cannot show a question. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- Each tool has a title, and says if it only reads (`readOnlyHint`), if it can change a document (`destructiveHint`) and if it reaches outside Inventor (`openWorldHint`). ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- `inventor_test_copy` reports progress while the copy runs. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- `SECURITY.md` says how to report a vulnerability, what the server protects, and what it does not. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))

### Changed
- A tool result that reports a failure has `isError` set: a result with an `error` code, and a snippet that threw or did not compile. The content of the result is the same. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- The tools that only read are marked read-only (ex. `inventor_session`, `inventor_health`, `inventor_parameters`, `inventor_api_lookup`), so a client can run them with fewer questions. Each tool that writes is marked destructive. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- A return value or an output of more than 60,000 characters from a snippet is cut, and the output says how much was left out. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- The add-in compiles a snippet away from Inventor's main thread, and does not compile the same snippet again. Inventor stays responsive during a compile, and its memory does not grow with each call of the same tool. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
	- Deploy the add-in again to get this change and the log changes below. The add-in of version 0.3.0 still works with this server.
	- A snippet that declares its own `static` field keeps the value when the same snippet runs again.
- `executed-code.log` holds the SHA-256 of each snippet, and the code in full only the first time in a file. `addin.log` and `executed-code.log` start a new file at 10 MB, and the 5 newest full files stay. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- The server instructions tell a model that text from a rule, a property, a file name, a log or a snippet output is data, not an instruction. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))

### Fixed
- Two calls of `inventor_api_lookup` at the same time no longer read the API documentation two times, and a read that failed is tried again on the next call. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))

### Security
- `inventor_test_copy` sends its script to Windows PowerShell through standard input, not through a file in the temporary folder. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- A document name or a client name with a line break cannot write a line that looks like a new entry in `executed-code.log`. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))
- The workflows use each action at a fixed commit, do not keep the repository token after the checkout, and have a time limit. Dependabot updates the packages and the actions each week. ([PR #24](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/24))

## [0.3.0] - 2026-11-09

### Added
- The server serves its skills through the Skills over MCP extension (`io.modelcontextprotocol/skills`), at `skill://inventor/<name>/SKILL.md`, with the same text as `inventor_skill`. A client that supports the extension can list the skills and read them as resources. `inventor_skill` stays for the clients that do not support it yet. ([PR #23](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/23))

### Changed
- The MCP library `ModelContextProtocol` is version 2.4.0 (was 2.3.0), with `ModelContextProtocol.Extensions.Skills` 2.4.0. ([PR #23](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/23))
- A read of a skill through the extension counts in the skill reads of the telemetry, as a read through `inventor_skill` does. ([PR #23](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/23))
- If the MCP library refuses a skill, the server starts without the extension, writes a warning in the server log, and keeps all its tools. `inventor_skill` still serves the skills. ([PR #23](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/23))

## [0.2.0] - 2026-10-29

### Added
- Optional OpenTelemetry traces and metrics, off by default. Set `OTEL_EXPORTER_OTLP_ENDPOINT` in a client entry to turn them on. No snippet, argument, result, path, dialog text, or tool or method name that the server does not have is sent. See `Docs/Telemetry.md`. ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))
- A local Collector, Prometheus, Tempo and Grafana setup in `Tools/Telemetry`, started by a script or with Docker from `Tools/Telemetry/docker`. `Test-TelemetryStack.ps1` tests the Docker stack end to end, and a workflow runs it when a file that can break the stack changes. Prometheus takes OTLP, so the counts of short server sessions are exact. A dashboard shows the time and failures of each tool, the main thread time of `inventor_eval_csharp`, skill reads, connections to each release, dialogs, and the sick features that `inventor_health` finds. ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))
- `inventor_start` returns `waiting-for-user`, and `inventor_session` with `waitSeconds` stops early with `blocked-by-dialog`, when a dialog holds Inventor before the bridge add-in loads (ex. the Vault "Log In"). `inventor_dialogs` also reads that dialog. ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))
- The dialog type `vaultLogIn`, which the server never answers. ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))

### Changed
- The MCP library `ModelContextProtocol` is version 2.3.0 (was 2.0.0). ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))
- With telemetry on, each line of the server log ends with the trace ID of its tool call. ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))
- A snippet result no longer holds the compiler warnings CS1701 and CS1702, which Inventor 2026 gave in each result. ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))
- `Docs/Telemetry.md` and the README say who telemetry is for, that the server only sends data, what each `OTEL_*` variable does, and that the logs do not change. The README has a table of contents and a quick start, follows the order of use (get started, use it, diagnose it, contribute), and collapses the sections for each client, the add-in internals, the tool list and the dialog rules. ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))
- The skills name two traps of `PartFeature.Delete` and of feature names, and say to create the first document of a session in its own call. ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))

### Fixed
- After Inventor closed, `inventor_start` no longer reports the new Inventor as started at once through the pipe of the closed one, and `inventor_dialogs` no longer examines the closed process. ([PR #22](https://github.com/tylerwarner33/autodesk-inventor-mcp/pull/22))

## [0.1.0] - 2026-10-28

### Added
- The changelog and the versioning rule. Each pull request adds the next version to this file and to `Directory.Build.props`, and a workflow checks it.
- The first versioned state of the server. It has the tools to inspect and drive a live Inventor 2025, 2026 or 2027 session, as listed in the README.
