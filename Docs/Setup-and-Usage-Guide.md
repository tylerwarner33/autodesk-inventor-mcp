# Setup and Usage Guide

How to install the TylerWarner Inventor MCP server and use it from Claude.

The server lets Claude see and drive a running Inventor session, 2025 through 2027: read documents, parameters,
iProperties and feature health, watch an automation loop as it runs, and change or create geometry.

Most users install it with one command: see `Docs/Install-With-NuGet.md`, then continue here at "Inventor must be running".
The steps below build the server from the source, for a person who changes it.

## Requirements to build

- Autodesk Inventor 2025, 2026 or 2027, to run. It is not needed to build.
- .NET 10 SDK
- Node.js 22.12 or later, to build. The server build runs `npm` for the panel and the model viewer. Get it from https://nodejs.org.

## Install

```
dotnet build TylerWarner.InventorMcp.slnx
dotnet build Source/TylerWarner.InventorMcp.AddIn/TylerWarner.InventorMcp.AddIn.csproj -p:AutodeskVersion=2027 -p:DeployAddIn=true
```

The second command writes the add-in manifest to `%APPDATA%\Autodesk\Inventor 2027\Addins`. Run it once for each
release you use, with that `AutodeskVersion`.

Restart Inventor, then check the log of that release:

```
type %LOCALAPPDATA%\TylerWarner\InventorMcp\2027\addin.log
```

`Bridge started on pipe 'TylerWarner.InventorMcp.Bridge.2027.<id>' in process <id>` means it works. If the line is missing,
open **Tools > Add-Ins** in Inventor, and make sure **TylerWarner Inventor MCP Bridge** is loaded with **Load Automatically** on.

The Debug build of the server also fills `%LOCALAPPDATA%\TylerWarner\InventorMcp\Feed`, which the development setup of each
client starts the server from. Build before you connect a client.

### Release style install

A self contained bundle in `%APPDATA%\Autodesk\ApplicationPlugins\TylerWarner.InventorMcp.AddIn`, which does not point back into a
build folder:

```
dotnet build Source/TylerWarner.InventorMcp.AddIn/TylerWarner.InventorMcp.AddIn.csproj -c Release -p:AutodeskVersion=2027 -p:DeployBundle=true
```

Run it once for each release. Use the bundle or the manifest, not both, or Inventor loads the add-in two times.

## Connect a client

The client starts the server, so there is no port and nothing to leave running. Add the server once to the user
configuration of each client. `Docs/Connecting-Clients.md` has each entry.

| Client | Where the entry goes | After a server change |
| --- | --- | --- |
| Claude Code | `claude mcp add-json ... -s user` | `/mcp`, then Reconnect |
| Claude Desktop | Settings, Developer, Edit Config | Quit from the tray and start again |
| Visual Studio 2022 17.14 or later, or 2026 | `%USERPROFILE%\.mcp.json` | Restart from the CodeLens in that file |
| Visual Studio Code | "MCP: Open User Configuration" | Restart from "MCP: List Servers" |

In Visual Studio and Visual Studio Code, use Copilot Chat in **Agent** mode, and turn the server's tools on.

## Inventor must be running

The bridge runs inside Inventor. With Inventor closed, each tool returns `inventor-not-running`, and Claude asks
whether to start Inventor. Say "start Inventor", or "start Inventor 2025" for a specific release.
You can close and open Inventor again without a restart of Claude.

`Docs/Inventor-Releases.md` tells how Claude starts and closes Inventor, and how to use more than one release.

## What you can ask for

| Area | Examples |
| --- | --- |
| Session | "Start Inventor", "What is Inventor working on?", "Which documents are open?" |
| Parameters | "List the parameters", "Set width to 6 in", "What does `width / 4 + 10 mm` evaluate to?" |
| Properties | "Show the iProperties", "Set the part number" |
| Health | "Is anything sick?", "Why did that feature fail?" |
| Activity | "What did my automation just do?" |
| Geometry | "Add four 9 mm holes on the top face, one in each corner, 20 mm from the edges", "Fillet the vertical edges by 5 mm" |
| Viewer | "Show me `C:\Temp\Mounting Plate.ipt` in the chat" (Claude Desktop) |
| Drawings | "Auto-balloon the isometric view, and correct balloons that overlap" |
| iLogic | "Explain the iLogic rules of this assembly: what starts each one, and what it changes" |
| Test copies | "Make a test copy of this assembly, set Width to 80 in on the copy, and list what is different" |
| API help | "What arguments does `AddDrilledByDistanceExtent2` take?" |
| Plugin development | "Run my plugin's build against these payloads", "Measure the balloons on that drawing" |

The README has a full example for most of these. When a model uses library parts, name its project (`.ipj`) in the request: with
another project active, Inventor does not find those parts, and a rule or a balloon can fail with no clear message.

For work that no tool covers (ex. geometry), Claude writes and runs a C# snippet against the Inventor API.

- **Faces.** "The top face" is a face of the **ViewCube**, also when the document redefines it. Inventor's vertical
	axis is Y, not Z.
- **Units.** Inventor stores lengths in centimeters and angles in radians, so `2 in` is stored as `5.08`. Results
	show both values.
- **Activity.** `inventor_activity` is a log of Inventor's own events, ex. `Create Hole Feature`. Ask "what has
	happened since?" and Claude reads only what is new.

## Safety

- **Code does not run on a document with your own unsaved edits**, unless you allow it. Claude Code or the Desktop
	panel asks you, and "don't ask again" applies to each tool. Changes from Claude's earlier calls do not stop it. Save
	your own edits before you ask for geometry.
- **Each snippet is logged** to `executed-code.log` (see "Logs").
- **Dialogs.** The server closes an information dialog with only `OK` (ex. an iLogic error) and gives Claude its text.
	It leaves other dialogs open (ex. "Save changes?"), and Claude asks you which button to click.
	`Docs/Dialog-Settings.md` tells how to change each answer.

To limit a model to read-only tools, or to turn off the confirmation of each write, see `Docs/Tool-Settings.md`.

## Troubleshooting

| Symptom | Cause |
| --- | --- |
| "No Inventor session is hosting the MCP bridge" | Inventor is closed, or the add-in is not loaded |
| "Autodesk Inventor 2025 is not hosting the MCP bridge" | The release this session uses is closed. Start it, or ask Claude to use another release. |
| `release-required`, `instance-required` | More than one release, or more than one Inventor of a release, runs. Tell Claude which one to use. |
| `bridge-outdated` | The add-in is too old. Close Inventor, deploy the add-in again for each release, and start Inventor. |
| `version-mismatch` | The add-in is newer than the server. Restart the MCP client. |
| The add-in is missing from **Tools > Add-Ins** | The manifest is not deployed for that release. Run the install command with its `AutodeskVersion`. |
| `<year>\addin.log` has no entry for today on 2025 or 2026 | The loader failed. Read `<year>\addin-startup.log`. |
| "Inventor rejected the call because it is busy" | A command or a modal dialog is open. Finish it and try again. |
| "Inventor is blocked by a modal dialog" | A dialog waits. Answer it, or ask Claude what it says. |
| A tool reports success but the model looks wrong | Ask for a health check. An API call can succeed while the feature cuts nothing. |
| A change to the add-in has no effect | Close Inventor before you build the add-in. Unloading it is not sufficient. |
| The client cannot start the server | The feed is empty. Run `dotnet build` once. |
| A change to the server has no effect | Restart the server in the client. |
| Copilot shows no MCP tools | Copilot Chat is in Ask mode, or the organization policy "MCP servers in Copilot" is off. |

## Logs

| Path, under `%LOCALAPPDATA%\TylerWarner\InventorMcp\` | Contents |
| --- | --- |
| `<year>\addin.log` | Add-in start, stop and failures of that release |
| `<year>\addin-startup.log` | Loader failures on 2025 and 2026, before `addin.log` exists |
| `<year>\executed-code.log` | Each snippet that ran, and each dialog the server clicked |
| `server-<date>.log` | One file for each server process, with a line for each tool call |
| `Results\<date>-<id>.txt` | The full text of an `inventor_eval_csharp` result that was cut to fit |
| `addin.log`, `executed-code.log` | Lines written before the release was known |

A Claude Desktop server that did not start logs to `%APPDATA%\Claude\logs\mcp-server-tylerwarner-inventor-mcp.log`.

`addin.log` and `executed-code.log` roll at 10 MB and keep 5 old files. The server deletes its own logs and results
after 14 days. Telemetry (`Docs/Telemetry.md`) does not change the logs, but adds the trace ID to each line of a
tool call.
