# Migrate to 4.0

Version 4.0 renames the server to `TylerWarner.InventorMcp`. The tools keep their names (`inventor_*`), and the
variables keep their names (`INVENTORMCP_*`).

No 4.0 code reads a 3.x name. Do these steps one time on each machine, with Inventor and each MCP client closed.

| Item | 3.x | 4.0 |
| --- | --- | --- |
| Key of the client entry | `autodesk-inventor-mcp-server` | `tylerwarner-inventor-mcp` |
| Package | `InventorMcp.Server` | `TylerWarner.InventorMcp.Server`, and `TylerWarner.Inventor.Mcp` from 5.1.0 |
| Add-in | `InventorMcp.AddIn`, "Inventor MCP Bridge" | `TylerWarner.InventorMcp.AddIn`, "TylerWarner Inventor MCP Bridge" |
| Data folder | `%LOCALAPPDATA%\InventorMcp` | `%LOCALAPPDATA%\TylerWarner\InventorMcp` |
| Local feed | `%LOCALAPPDATA%\InventorMcp\Feed` | `%LOCALAPPDATA%\TylerWarner\InventorMcp\Feed` |
| Policy key | `SOFTWARE\Policies\InventorMcp` | `SOFTWARE\Policies\TylerWarner\InventorMcp` |
| Telemetry service name | `InventorMcp.Server` | `TylerWarner.InventorMcp.Server` |

## 1. Remove the 3.x add-in

Delete these, if present:

- The folder `%APPDATA%\Autodesk\ApplicationPlugins\InventorMcp.AddIn`.
- The files `%APPDATA%\Autodesk\Inventor <year>\Addins\InventorMcp.AddIn.addin`, for each release. Only a development
	deploy (`-p:DeployAddIn=true`) writes them.

The 4.0 add-in has the same GUID as the 3.x add-in, so Inventor keeps its Load Automatically setting. If an old manifest
stays, Inventor has two manifests with one GUID and loads only one of them.

## 2. Move your data

Move the folder `%LOCALAPPDATA%\InventorMcp` to `%LOCALAPPDATA%\TylerWarner\InventorMcp`. In PowerShell:

```powershell
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\TylerWarner"
Move-Item "$env:LOCALAPPDATA\InventorMcp" "$env:LOCALAPPDATA\TylerWarner\InventorMcp"
```

The folder holds your `ToolSettings.json` (with the Always Allow list), your `DialogSettings.json`, the logs, the local
feed, and the telemetry data. To start clean, delete it.

## 3. Move a policy (IT only)

If a policy sets `Tools` or `ConfirmWriteTools`, set it again under `HKLM\SOFTWARE\Policies\TylerWarner\InventorMcp`
(or `HKCU`), and delete `SOFTWARE\Policies\InventorMcp`. The 4.0 server does not read the old key.

## 4. Deploy the 4.0 add-in

Build and deploy the add-in for each release that you use (see the `README.md` quick start, or
`Docs/Setup-and-Usage-Guide.md`). Start Inventor, and check in **Tools > Add-Ins** that **TylerWarner Inventor MCP
Bridge** is loaded.

## 5. Change each client entry

In each entry, change the key, the package, and (for the local feed) the feed path. Keep the `env` block.

**Claude Code:**

```
claude mcp remove autodesk-inventor-mcp-server -s user
claude mcp add-json tylerwarner-inventor-mcp -s user '<the JSON from Docs/Connecting-Clients.md>'
claude mcp list
```

`claude mcp list` must show `tylerwarner-inventor-mcp` as Connected. Remove the old entry at each scope where it is.

Then replace `mcp__autodesk-inventor-mcp-server__` with `mcp__tylerwarner-inventor-mcp__` in each place that names a
tool with its prefix:

- `permissions.allow`, `ask` and `deny` in `%USERPROFILE%\.claude\settings.json`, and in each project's
	`.claude\settings.json` and `.claude\settings.local.json`.
- The `matcher` of a hook.
- The `tools:` list of a subagent, and a skill or a command.

Claude Code asks again for each tool that you allowed under the old prefix.

**Claude Desktop:** open Settings, Developer, Edit Config. In `mcpServers`, rename the key to `tylerwarner-inventor-mcp`,
and change the package and the feed path. Quit Claude Desktop from the tray, and start it again. Settings, Developer
must show `tylerwarner-inventor-mcp` as Running. Its log is `%APPDATA%\Claude\logs\mcp-server-tylerwarner-inventor-mcp.log`.

**Visual Studio** (`%USERPROFILE%\.mcp.json`) **and Visual Studio Code** ("MCP: Open User Configuration"): in
`servers`, rename the key, and change the package and the feed path. Trust the server again, and turn its tools on in
the tools picker. In Visual Studio Code, run "MCP: Reset Cached Tools" if the old name stays.

## 6. Clean up (optional)

- The NuGet cache keeps the old package in `%USERPROFILE%\.nuget\packages\inventormcp.server`. You can delete that
	folder.
- The telemetry data of 3.x has the old service name, so the dashboard does not show it. See `Docs/Telemetry.md`.
