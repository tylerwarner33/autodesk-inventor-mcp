# Install With One Command

One command installs the server and the Inventor add-in from
[nuget.org](https://www.nuget.org/packages/TylerWarner.Inventor.Mcp), and adds the server to Claude Code and Claude Desktop.

You need:

- Windows, with Autodesk Inventor 2025, 2026 or 2027 (not Inventor LT).
- The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). `dotnet --version` shows it.
- No administrator rights, no Node.js and no copy of this repository.

> **The files are not signed.** Security software can warn about them or block them.

## Install

1. Close Inventor, and quit Claude Desktop from the tray.
2. Run this in PowerShell or Windows Terminal:

	```powershell
	dotnet tool exec TylerWarner.Inventor.Mcp install
	```

	If .NET asks to download the package, answer `y`.

3. Start Inventor, and start a new session of the client.

The command shows what it did for the add-in, the server and each client. If one client failed (ex. Claude Desktop runs), correct
the problem and run the same command again.

`dotnet tool exec` gets the package from nuget.org and runs it. `dotnet tool install` is another command, of .NET itself, and does not
install the add-in.

| What | Where |
| --- | --- |
| Server | `%LOCALAPPDATA%\Programs\TylerWarner\InventorMcp`. `Current` in it is a link to the installed version |
| Add-in | `%APPDATA%\Autodesk\ApplicationPlugins\TylerWarner.InventorMcp.AddIn` |
| Logs and settings | `%LOCALAPPDATA%\TylerWarner\InventorMcp` |

## Options

| Option | What it does |
| --- | --- |
| `--release 2026` | Installs the add-in for this release only. Repeat it for more releases. The next `install` keeps the selection |
| `--release all` | Installs the add-in for each release on the PC again. This is the default |
| `--force` | Replaces an entry with the same name that starts another command (ex. the development setup) |

## Update and uninstall

- **Update:** close Inventor, and run the `install` command again. The clients can stay open: they use the new version after a
	reconnect or a new session. Claude tells you when there is a newer version. It never installs it. See `Docs/Tool-Settings.md`,
	"Update check".
- **One version:** put it after the name (ex. `TylerWarner.Inventor.Mcp@5.2.0`). An older version works in the same way. A
	preview always needs its version (ex. `TylerWarner.Inventor.Mcp@5.2.0-preview.1`).
- **After you install a new Inventor release:** run `install` again.
- **Uninstall:** close Inventor and the clients, and run the command below. The logs and the settings stay. Delete that folder by hand
	if you do not need them.

	```powershell
	dotnet tool exec TylerWarner.Inventor.Mcp uninstall
	```

## When the install stops

The command changes nothing when one of these is true, and says which one:

- Inventor runs. The command never closes a program. `uninstall` also stops when the server runs.
- No supported Inventor release is on the PC, or not the one that you selected.
- A development copy of the add-in, or an add-in folder that this command did not make, exists. Inventor would load the add-in two
	times.
- The server is installed with the MSI (`Docs/Install-With-MSI.md`). Uninstall it first.
- The terminal is in an app that has a private copy of the application data (ex. Claude Desktop from the Microsoft Store). Inventor
	would not see the add-in. Use PowerShell or Windows Terminal.

## Another client

`install` adds the server to Claude Code and Claude Desktop. For another client (ex. Visual Studio Code), see
`Docs/Connecting-Clients.md`, "The installed server".

Do not add `dotnet tool exec TylerWarner.Inventor.Mcp` to a client, or the `dnx` entry that nuget.org shows in the "MCP Server" tab.
Each one starts a server, but Inventor has no add-in. Also, when
the client crashes, Windows ends an Inventor that this server started, and unsaved work is lost.
