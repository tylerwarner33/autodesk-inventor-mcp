# TylerWarner Inventor MCP Server

![Inventor Versions](https://img.shields.io/badge/Inventor-2025--2027-blue.svg)
[![.NET Versions](https://img.shields.io/badge/.NET-8.0--10.0-blue.svg)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/LICENSE)
[![NuGet](https://img.shields.io/nuget/v/TylerWarner.Inventor.Mcp?logo=nuget&label=NuGet&color=brightgreen)](https://www.nuget.org/packages/TylerWarner.Inventor.Mcp)

An MCP server that lets Claude inspect and drive a live Autodesk Inventor session, 2025 through 2027.
It is built for developing Inventor plugins and automation, so Claude can see what a running automation loop creates, in order, as it runs.

![How a tool call goes from the MCP client through the server and the add-in to the Inventor API, and back](https://raw.githubusercontent.com/tylerwarner33/autodesk-inventor-mcp/master/Docs/Images/Overview.png)

By default, the server asks you before a write. How it asks is different in Claude Code, Claude Desktop and Visual Studio Code: see the
[diagram for each client](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tool-Settings.md#a-write-call-in-each-client).

## Install or Update

Needs Windows and Autodesk Inventor 2025, 2026 or 2027. Inventor and the MCP clients must be closed when running. Use NuGet or the MSI, not both.

Both install the add-in and the server, and add the server to Claude Code and Claude Desktop. For Visual Studio Code, also add [this entry](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Connecting-Clients.md#the-installed-server). The files are not signed, so security software can warn about them.

### NuGet

```powershell
dotnet tool exec TylerWarner.Inventor.Mcp install
```

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). The entry in the "MCP Server" tab of nuget.org does not install the add-in.

### MSI

```powershell
msiexec /i TylerWarner.InventorMcp-<version>.msi
```

Needs no .NET. The MSI has no download yet, so first [build it](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Install-With-MSI.md#build-the-installer) from the source on a development PC.

## Uninstall

Removes the add-in, server and client entries. Local settings and logs remain. Inventor and the MCP clients must be closed when running.

### NuGet

```powershell
dotnet tool exec TylerWarner.Inventor.Mcp uninstall
```

### MSI

Open Windows `Settings` => `Apps` => `Installed apps`, and uninstall `TylerWarner Inventor MCP Server`.

## Usage

Start a new session of the client, then ask. Name the file, the Inventor release and the units. Name the project (`.ipj`) too when the model uses library parts. Examples:

- **Create a part:** "Start Inventor 2027 hidden. Create a sheet metal mounting plate: 200 x 120 mm, 3 mm thick, with a 25 mm flange up along one long edge, and four 9 mm holes, one in each corner, 20 mm from the edges. Check the features and the hole positions, and save it as `C:\Temp\Mounting Plate.ipt`. Then make the Inventor window visible with the part open, so I can review it."
- **See a model in the chat (Claude Desktop):** "Show me `C:\Temp\Mounting Plate.ipt` in the chat." Click **Load** in the panel, then turn, section and measure the model.
- **Make a drawing with balloons:** "In a hidden Inventor 2027, make a drawing of `C:\Temp\Gearbox.iam` with a front view, a top view, an isometric view and a parts list. Auto-balloon the isometric view, correct balloons that overlap and leaders that cross, and show me the sheet. Save it as `C:\Temp\Gearbox.idw`."
- **Understand the iLogic rules of a model:** "In a hidden Inventor 2027, open `C:\Temp\Conveyor.iam` and explain its iLogic rules: what each rule does, what starts it, and which parameters it changes. Change nothing."
- **Try a change on a test copy:** "Start Inventor 2027 hidden with the project `C:\Work\Work.ipj`. Make a test copy of `C:\Work\Conveyor.iam` and its drawing in `C:\Temp\Conveyor Test`. On the copy, set Width to 80 in and run the Main rule one time. Compare the copy with the original: list each part, position and dimension that is different, and each error. Do not change the original."
- **Develop a plugin with no Inventor restart:** "Build the plugin in `C:\Repos\PlatePlugin` and run `EntryPoint.Run` in a hidden Inventor 2027, on a test copy of `C:\Temp\Mounting Plate.ipt`, with a length of 300 mm. Measure the plate and the holes. If they are wrong, correct the code, build and run it again until they are right." See the [Plugin Development Loop](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Plugin-Development-Loop.md). It needs a client that can edit and build code, ex. Claude Code.
- **Use the Inventor API documentation:** "Look up HoleFeatures in the Inventor 2027 API documentation. Which method makes a counterbore hole, and what is each argument? Write a C# example, and run it on a new part in a hidden Inventor 2027 to prove that it works."

See the [Setup and Usage Guide](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Setup-and-Usage-Guide.md#what-you-can-ask-for) and [Tools](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tools.md) for more.

## Resources

- Use: [NuGet Install](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Install-With-NuGet.md), [MSI Install](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Install-With-MSI.md), [Clients](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Connecting-Clients.md), [Inventor Releases](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Inventor-Releases.md), [Tools](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tools.md)
- Configure: [Tool Settings](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tool-Settings.md), [Dialog Settings](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Dialog-Settings.md), [Telemetry](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Telemetry.md)
- Develop: [Architecture](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Architecture.md), [Build From Source](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Setup-and-Usage-Guide.md#requirements-to-build), [Development](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Development.md), [Plugin Development Loop](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Plugin-Development-Loop.md)
- Project: [Changelog](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/CHANGELOG.md), [Security](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/SECURITY.md), [Report a Problem](https://github.com/tylerwarner33/autodesk-inventor-mcp/issues)

## Privacy

The server runs on your PC and sends no data to the author. Your AI client can send the tool results to its AI provider.
Please see [PRIVACY](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/PRIVACY.md) for more details.

## License

This project is licensed under the terms of the [MIT License](https://opensource.org/licenses/MIT).
Please see the [LICENSE](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/LICENSE) file for more details.
