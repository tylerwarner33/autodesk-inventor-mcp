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

Needs no .NET. The MSI has no download yet, so first [build it](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Installer.md#build-the-installer) from the source on a development PC.

## Uninstall

Removes the add-in, server and client entries. Local settings and logs remain. Inventor and the MCP clients must be closed when running.

### NuGet

```powershell
dotnet tool exec TylerWarner.Inventor.Mcp uninstall
```

### MSI

Open Windows `Settings` => `Apps` => `Installed apps`, and uninstall `TylerWarner Inventor MCP Server`.

## Usage

Start Inventor and a new session of the client, then ask. Examples:

- "Which documents are open?"
- "Set width to 6 in"
- "Why did that feature fail?"
- "Add four holes on the top face"

See the [Setup and Usage Guide](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Setup-and-Usage-Guide.md#what-you-can-ask-for) for more.

## Resources

- Use: [NuGet Install](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Install-With-NuGet.md), [MSI Install](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Installer.md), [Clients](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Connecting-Clients.md), [Inventor Releases](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Inventor-Releases.md), [Tools](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tools.md)
- Configure: [Tool Settings](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tool-Settings.md), [Dialog Settings](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Dialog-Settings.md), [Telemetry](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Telemetry.md)
- Develop: [Build From Source](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Setup-and-Usage-Guide.md#requirements-to-build), [Development](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Development.md), [Plugin Development Loop](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Plugin-Development-Loop.md), [Architecture](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Architecture.md)
- Project: [Changelog](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/CHANGELOG.md), [Migrate to 4.0](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Migrating-To-4.0.md), [Security](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/SECURITY.md), [Report a Problem](https://github.com/tylerwarner33/autodesk-inventor-mcp/issues)

## Privacy

The server runs on your PC and sends no data to the author. Your AI client can send the tool results to its AI provider.
Please see [PRIVACY](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/PRIVACY.md) for more details.

## License

This project is licensed under the terms of the [MIT License](https://opensource.org/licenses/MIT).
Please see the [LICENSE](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/LICENSE) file for more details.
