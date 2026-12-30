# TylerWarner Inventor MCP Server

![Inventor Versions](https://img.shields.io/badge/Inventor-2025--2027-blue.svg)
[![.NET Versions](https://img.shields.io/badge/.NET-8.0--10.0-blue.svg)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/LICENSE)
[![Version](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2Ftylerwarner33%2Fautodesk-inventor-mcp%2Fmaster%2FDirectory.Build.props&query=%2F%2FVersion&label=Version&color=brightgreen)](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Directory.Build.props)

An MCP server that lets Claude inspect and drive a live Autodesk Inventor session, 2025 through 2027.
It is built for developing Inventor plugins and automation, so Claude can see what a running automation loop creates, in order, as it runs.

![How a tool call goes from the MCP client through the server and the add-in to the Inventor API, and back](https://raw.githubusercontent.com/tylerwarner33/autodesk-inventor-mcp/master/Docs/Images/Overview.png)

By default, the server asks you before a write. How it asks is different in Claude Code, Claude Desktop and Visual Studio Code: see the
[diagram for each client](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tool-Settings.md#a-write-call-in-each-client).

## Install or Update

You need Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and Autodesk Inventor 2025, 2026 or 2027.
Close Inventor, quit Claude Desktop from the tray, and run:

```powershell
dotnet tool exec TylerWarner.Inventor.Mcp install
```

It installs the Inventor add-in and the server, and adds the server to Claude Code and Claude Desktop. Then start Inventor and a new
Claude session. For Visual Studio Code, also add [this entry](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Connecting-Clients.md#the-installed-server).

The entry in the "MCP Server" tab of nuget.org is not sufficient, because it does not install the add-in.
The files are not signed, so security software can warn about them or block them.

## Uninstall

Close Inventor and the clients, and run:

```powershell
dotnet tool exec TylerWarner.Inventor.Mcp uninstall
```

It removes the add-in, the server and the client entries. Your settings and logs stay.

## Documentation

- **Use:** [Setup and usage](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Setup-and-Usage-Guide.md) | [Install options](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Install-With-NuGet.md) | [Clients](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Connecting-Clients.md) | [Inventor releases](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Inventor-Releases.md) | [Tools](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tools.md)
- **Configure:** [Tool settings](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tool-Settings.md) | [Dialog settings](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Dialog-Settings.md) | [Telemetry](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Telemetry.md)
- **Develop:** [Build from the source](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Setup-and-Usage-Guide.md#requirements-to-build) | [Development](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Development.md) | [Plugin development loop](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Plugin-Development-Loop.md) | [Architecture](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Architecture.md) | [MSI installer](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Installer.md)
- **Project:** [Changelog](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/CHANGELOG.md) | [Migrate to 4.0](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Migrating-To-4.0.md) | [Security](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/SECURITY.md) | [Report a problem](https://github.com/tylerwarner33/autodesk-inventor-mcp/issues)

## Privacy

The server runs on your PC, and sends no data to the author. Your AI client gets the results of the tools, and can send them to its
AI provider. See [Privacy](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/PRIVACY.md) for each connection that the server can make.

## License

The code is under the MIT license (see `LICENSE`). The TW icon in `Source/TylerWarner.InventorMcp.Server/Assets` and in
the panel is the owner's mark. The MIT license does not include it. Autodesk and Inventor are registered trademarks of
Autodesk, Inc.
