# Install With the MSI

The installer puts the server and the add-in on a PC with Autodesk Inventor 2025, 2026 or 2027.
It needs no .NET SDK, no Node.js, no copy of this repository and no administrator rights.

Download it from the [releases](https://github.com/tylerwarner33/autodesk-inventor-mcp/releases). To check the file, see
`SECURITY.md`, "Check a download". To install from nuget.org, see `Docs/Install-With-NuGet.md`.

> **The installer is not signed.** Windows SmartScreen and security software can warn about it or block it.

## Install

1. Close Inventor, and quit each AI client that uses the server (Claude Desktop: quit from the tray).
2. Run `TylerWarner.InventorMcp-<version>.msi`. If you used the `install` command before, run its `uninstall` command first.
3. Select the add-in for each Inventor release that you use. All are selected at the start.
4. On the last page, keep **Add the server to Claude Code and Claude Desktop** selected, or add the entry by hand (see
	`Docs/Connecting-Clients.md`, "The installed server"). A window shows the result for each client. If Claude Desktop runs, quit
	it from the tray, and select **Retry**.
5. Start Inventor and a new session of the client.

| What | Where |
| --- | --- |
| Server | `%LOCALAPPDATA%\Programs\TylerWarner\InventorMcp\Server` |
| Add-in | `%APPDATA%\Autodesk\ApplicationPlugins\TylerWarner.InventorMcp.AddIn` |
| Logs and settings | `%LOCALAPPDATA%\TylerWarner\InventorMcp` |

## When the installer stops

The installer changes nothing when one of these is true, and says which one:

- Inventor or the server runs. The installer never closes a program.
- A development copy of the add-in exists for a release that you selected, or an add-in folder that the installer did not
	make. Inventor would load the add-in two times.
- No Inventor release is selected.

## Update, change and remove

- **Update:** run the MSI of the newer version. Claude does not tell you about a newer version, so look at the releases. The MSI keeps the selected releases, the settings and the client entries.
- **Change the releases:** Windows Settings, Apps, Installed apps, Modify. If Windows shows no Modify, run the same MSI again.
- **Remove:** Windows Settings, Apps, Installed apps, Uninstall. It removes the client entries that start this server. The logs
	and the settings stay. Delete that folder by hand if you do not need them.

## Install with no pages

```powershell
msiexec /i TylerWarner.InventorMcp-<version>.msi /qn /l*v install.log REGISTERCLAUDE=1
```

- `REGISTERCLAUDE=1` adds the server to the Claude apps. Leave it out to change no client.
- `ADDLOCAL=Product,AddIn2027` installs only the named releases. Without it, all are installed.
- Run it as the user who uses Inventor. The install is for one user.

## Register a client later

```powershell
& "$env:LOCALAPPDATA\Programs\TylerWarner\InventorMcp\Server\TylerWarner.InventorMcp.Server.exe" register all
```

- `--show-result` shows the result in a window, as the last page of the installer does.
- `register` and `unregister` take `claude-code`, `claude-desktop` or `all`.
- An entry with the same name that starts another command (ex. the development setup) stays. `--force` replaces it.
- Claude Desktop must be closed, because it can write over its configuration file. The old file stays as
	`claude_desktop_config.json.bak`. A file that is not valid JSON is not changed.
- Claude Code gets the entry through its own `claude mcp` command, for all projects of the user.

## Build the installer

```powershell
pwsh Installer/Build-Installer.ps1
```

It needs PowerShell 7.4, the .NET 8 and .NET 10 SDKs and Node.js. The MSI goes to `artifacts\installer`. It does not touch the
add-in or the server that you use.

`Installer/Test-Installer.ps1` installs, changes, upgrades and removes the real MSI. It runs in the `Build` workflow. Run
it by hand only on a virtual machine: it uses the real folders of the user, and stops when they already exist.

## Test the MSI on your PC

`Installer/Test-InstallerOnPC.ps1` tests an MSI on a PC that you use, with your Inventor and your Claude apps. It removes the server of
the `install` command first, and puts the same version back at the end, also after a failure.

1. Put the MSI in `artifacts\installer-test`. To test an upgrade too, put another build with the same or a higher version in
	`artifacts\installer-test\upgrade`. Git ignores both folders.
2. Compare the MSIs, and see what stops the test on this PC. This changes nothing:

	```powershell
	pwsh Installer/Test-InstallerOnPC.ps1
	```

3. Close Inventor and each AI client, also each Claude Code session in a terminal. Quit Claude Desktop from the tray. Then
	run all phases in PowerShell or Windows Terminal, not as administrator:

	```powershell
	pwsh Installer/Test-InstallerOnPC.ps1 -Phase All -StartInventor 2025,2026,2027
	```

`-StartInventor` starts each named release hidden, and checks that the add-in loads. To try the installed server yourself, run the
phases one at a time (`Install`, `Upgrade`, `Uninstall`, `Restore`), and use Inventor and Claude after `Install`. If the test stops in the
middle, run `-Phase Restore`. It puts back the package and the client entries, with their `env`. It changes nothing when no test
waits, so an MSI that you installed yourself stays.

Claude Code can also run the test. Close the programs of step 3, start Claude Code with no MCP server in a terminal in the repository
folder, and ask it to run the command of step 3:

```powershell
claude --strict-mcp-config
```

If your Claude Code entry has its own `env`, Claude Code cannot put it back from its own session. The test then says so, and you run
`-Phase Restore` in a terminal outside Claude Code.
