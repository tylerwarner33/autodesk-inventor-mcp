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

Start a new session of the client, then ask in your own words. Examples:

- **Work in the background:** "Start a hidden Inventor 2027. Create a 100 x 60 x 10 mm plate with a 6 mm hole in each corner, 10 mm from the edges. Check the health, save it to my Documents folder as Plate.ipt, and show me the window."
- **See a model in the chat (Claude Desktop):** "Show me the active assembly in the 3D viewer." Click Load, then turn, section and measure it in the chat.
- **Review a model:** "Review the active assembly. List the suppressed parts, the sick features and the parts with no part number, and tell me what to fix first."
- **Find a problem:** "Why did the last feature fail? Explain the cause, and suggest a fix before you change anything."
- **Change a design:** "Set Width to 24 in and Height to 36 in with one rebuild. Then tell me which features or constraints broke."
- **Check a drawing:** "Look at each sheet of this drawing. Find overlapping balloons and dimensions, balloon the assembly view again, and show me an image before and after."
- **Work with iLogic:** "Read all iLogic rules in this assembly, explain what each one does, and find the rule that sets the material."
- **Test an automation safely:** "Make a test copy of this assembly, run the Configure rule on the copy, and list everything that Inventor did, in order."
- **Develop a plugin:** "Build my plugin, run it in Inventor against this part, and correct the code until the drawing has no overlaps."
- **Learn the API:** "How do I create a drilled hole with the Inventor API? Look it up, then try it in a new part."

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
