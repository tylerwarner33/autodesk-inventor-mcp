# TylerWarner Inventor MCP Server

![Inventor Versions](https://img.shields.io/badge/Inventor-2025--2027-blue.svg)
[![.NET Versions](https://img.shields.io/badge/.NET-8.0--10.0-blue.svg)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Version](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2Ftylerwarner33%2Fautodesk-inventor-mcp%2Fmaster%2FDirectory.Build.props&query=%2F%2FVersion&label=Version&color=brightgreen)](Directory.Build.props)

An MCP server that lets Claude inspect and drive a live Autodesk Inventor session, 2025 through 2027.
It is built for developing Inventor plugins and automation, so Claude can see what a running automation loop creates, in order, as it runs.

```mermaid
graph LR
    Client["MCP Client<br/>(ex. Claude Code)"]
    Server["MCP Server<br/>(TylerWarner.InventorMcp.Server)"]

    subgraph "Inventor.exe (2025, 2026 or 2027)"
        AddIn["Add-in<br/>(TylerWarner.InventorMcp.AddIn)"]
        Api["Inventor API<br/>(COM)"]
    end

    Client ---|"stdio"| Server
    Server ---|"Named pipe"| AddIn
    AddIn ---|"Main thread"| Api
```

## Documentation

The guides in `Docs/` are for people who use or develop the server. `AGENTS.md` and `.agents/rules/` are for coding
agents that work on this repository.

- **[Setup and Usage Guide](Docs/Setup-and-Usage-Guide.md)** - install, connect Claude, what to ask for, troubleshooting, logs
- **[Install With One Command](Docs/Install-With-NuGet.md)** - install, update and uninstall the server and the add-in from nuget.org
- **[Installer](Docs/Installer.md)** - build an MSI for a PC with no .NET SDK
- **[Connecting Clients](Docs/Connecting-Clients.md)** - the entry for Claude Code, Claude Desktop, Visual Studio and Visual Studio Code
- **[Starting Inventor and Releases](Docs/Inventor-Releases.md)** - start Inventor from Claude, and use Inventor 2025, 2026 and 2027 together
- **[Tools and Code Execution](Docs/Tools.md)** - every tool, and the safeguards on code execution
- **[Tool Settings](Docs/Tool-Settings.md)** - limit what a model can do, when the server asks you before a write, and how Inventor starts
- **[Dialog Settings](Docs/Dialog-Settings.md)** - how the server answers each Inventor dialog that blocks a call
- **[Plugin Development Loop](Docs/Plugin-Development-Loop.md)** - run and iterate on a plugin in a live session
- **[Telemetry](Docs/Telemetry.md)** - optional traces and metrics, off by default
- **[Development](Docs/Development.md)** - how it is built, the projects, and debugging the add-in
- **[Architecture](Docs/Architecture.md)** - the decisions and the reasons for them
- **[Security](SECURITY.md)** - what the server protects, what it does not, and how to check a download
- **[Changelog](CHANGELOG.md)**
- **[Migrate to 4.0](Docs/Migrating-To-4.0.md)** - move a 3.x install to the TylerWarner.InventorMcp names

## Quick start

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and Autodesk Inventor 2025, 2026 or 2027. Close Inventor,
quit Claude Desktop from the tray, and run this in PowerShell:

```powershell
dotnet tool exec TylerWarner.Inventor.Mcp install
```

It installs the server and the add-in, and adds the server to Claude Code and Claude Desktop. Start Inventor and a new Claude
session, then ask Claude about your Inventor session. Claude tells you when there is an update: run the same command again. See
[Install With One Command](Docs/Install-With-NuGet.md).

## Build from the source
Requirements: the .NET 10 SDK, Node.js 22.12 or later (the build type checks and builds the panel in `Source/TylerWarner.InventorMcp.UI`), and Autodesk Inventor 2025, 2026 or 2027 to run. Inventor is not needed to build.

**1. Build, and install the add-in** for each Inventor release that you use:

```
dotnet build TylerWarner.InventorMcp.slnx
dotnet build Source/TylerWarner.InventorMcp.AddIn/TylerWarner.InventorMcp.AddIn.csproj -p:AutodeskVersion=2027 -p:DeployAddIn=true
```

`AutodeskVersion` is 2025, 2026 or 2027 (default 2027). Restart Inventor, then check that
`%LOCALAPPDATA%\TylerWarner\InventorMcp\2027\addin.log` says the bridge started.

**2. Connect a client.** The client starts the server. For Claude Code:

```
claude mcp add-json tylerwarner-inventor-mcp -s user '{"type":"stdio","command":"dotnet","args":["tool","exec","TylerWarner.Inventor.Mcp","--prerelease","--source","${LOCALAPPDATA}/TylerWarner/InventorMcp/Feed","--yes"],"env":{"DOTNET_NOLOGO":"1","DOTNET_CLI_TELEMETRY_OPTOUT":"1"}}'
```

This entry runs the server from `%LOCALAPPDATA%\TylerWarner\InventorMcp\Feed`, which each Debug build fills.
For a team feed or another client, see `Docs/Connecting-Clients.md`.

**3. Ask Claude about your Inventor session.** If Inventor is closed, Claude asks before it starts it.

## Privacy

The server runs on your PC and has no service of its own. It collects no data about you, and sends none to the author.
Data leaves the PC only through these parts, which you choose to use:

- **The install command.** .NET gets the package from nuget.org, under the
	[privacy statement of Microsoft](https://privacy.microsoft.com/privacystatement).
- **The update check.** At most one time each day, while you use it, the installed server asks nuget.org for the newest version.
	nuget.org sees your IP address, but not your version. To turn it off, set `checkForUpdates` to `false`. See
	[Tool settings](Docs/Tool-Settings.md#update-check).
- **Your AI client.** The server gives the results of its tools (ex. parameters, file names, images) to the client that
	started it. The client can send them to its AI provider, under the privacy policy of that provider.
- **The model viewer.** When you click **Load** in the viewer panel, the panel gets the Autodesk Viewer script from Autodesk's
	servers, which then see your IP address. The model does not go to Autodesk. See the
	[Autodesk privacy statement](https://www.autodesk.com/company/legal-notices-trademarks/privacy-statement).
- **Telemetry.** It is off. If you set `OTEL_EXPORTER_OTLP_ENDPOINT`, the server sends traces and metrics to that
	address only. See [Telemetry](Docs/Telemetry.md).

Code that you or your AI client runs in Inventor can do more. See [Security](SECURITY.md).

## License

The code is under the MIT license (see `LICENSE`). The TW icon in `Source/TylerWarner.InventorMcp.Server/Assets` and in
the panel is the owner's mark. The MIT license does not include it. Autodesk and Inventor are registered trademarks of
Autodesk, Inc.
