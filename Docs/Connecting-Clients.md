# Connecting clients

How to add the TylerWarner Inventor MCP server to Claude Code, Claude Desktop, Visual Studio and Visual Studio Code.

The client starts the server over stdio, so there is no port and nothing to leave running. Add the server to the
**user** configuration of each client, so it is available in every folder. The repository holds no client configuration.

Most users need nothing from this page: the `install` command adds the server to Claude Code and Claude Desktop. See
`Docs/Install-With-NuGet.md`. This page is for other clients, for a team feed, and for development.

## Pick a setup

| | Using the server | Developing the server |
| --- | --- | --- |
| Who | Anyone who uses the tools | Anyone who changes the server in this repository |
| Feed | A team feed: a file share or an internal NuGet feed | `%LOCALAPPDATA%\TylerWarner\InventorMcp\Feed`, filled by each Debug build |
| Versions | Releases (ex. `0.1.0`) | `<version>-dev.<UTC time>`, so the entry needs `--prerelease` |
| Needs the repository | No | Yes |

Both setups need the add-in for each release in use. See `Docs/Setup-and-Usage-Guide.md`, "Install".

To use the server that `install` or the MSI installed, see "The installed server".

No team feed exists yet. `<team feed>` is its path or URL, ex. `\\server\share\InventorMcp` (write
`\\\\server\\share\\InventorMcp` in JSON) or an Azure Artifacts URL. A feed that needs a sign-in also needs a NuGet
credential provider on each machine.

## The installed server

`install` (`Docs/Install-With-NuGet.md`) and the MSI (`Docs/Installer.md`) add the entry to Claude Code and Claude Desktop. For another
client, or by hand, the entry after `install` is:

```json
"tylerwarner-inventor-mcp": {
	"type": "stdio",
	"command": "dotnet",
	"args": ["${env:LOCALAPPDATA}\\Programs\\TylerWarner\\InventorMcp\\Current\\TylerWarner.InventorMcp.Server.dll"]
}
```

The path is the same after each update. After the MSI, the entry has only a command:

```json
"tylerwarner-inventor-mcp": {
	"type": "stdio",
	"command": "${env:LOCALAPPDATA}\\Programs\\TylerWarner\\InventorMcp\\Server\\TylerWarner.InventorMcp.Server.exe"
}
```

- Visual Studio Code expands `${env:LOCALAPPDATA}`. Claude Desktop and Visual Studio need the absolute path.
- Replace the entry of another setup. Two entries start two servers.

## Claude Code

**Using the server:**

```
claude mcp add-json tylerwarner-inventor-mcp -s user '{"type":"stdio","command":"dotnet","args":["tool","exec","TylerWarner.InventorMcp.Server","--source","<team feed>","--yes"],"env":{"DOTNET_NOLOGO":"1","DOTNET_CLI_TELEMETRY_OPTOUT":"1"}}'
```

**Developing the server:**

```
claude mcp add-json tylerwarner-inventor-mcp -s user '{"type":"stdio","command":"dotnet","args":["tool","exec","TylerWarner.InventorMcp.Server","--prerelease","--source","${LOCALAPPDATA}/TylerWarner/InventorMcp/Feed","--yes"],"env":{"DOTNET_NOLOGO":"1","DOTNET_CLI_TELEMETRY_OPTOUT":"1"}}'
```

- To change the entry, run `claude mcp remove tylerwarner-inventor-mcp -s user`, then add it again.
- In Git Bash, use forward slashes in a path. `claude mcp add-json` rejects escaped backslashes there.
- `claude mcp list` starts each server and reports Connected or Failed.
- After a server change, run `/mcp` and Reconnect. A new or changed tool can need a new session.
- An entry of the same name at another scope must be the same text, or `/mcp` reports "Conflicting scopes".
- Replace an entry that still runs `bin\Debug\TylerWarner.InventorMcp.Server.exe`. It locks the build output.

## Claude Desktop, Visual Studio and Visual Studio Code

These clients take the same JSON entry, with small differences:

| Client | Configuration file | Top key | Local feed path |
| --- | --- | --- | --- |
| Claude Desktop | Settings, Developer, Edit Config | `mcpServers` | Absolute. No variables. |
| Visual Studio 2022 17.14 or later, or 2026 | `%USERPROFILE%\.mcp.json` (create it if missing) | `servers` | Absolute. Variables reach `dotnet` as text. |
| Visual Studio Code | "MCP: Open User Configuration" (`%APPDATA%\Code\User\mcp.json`) | `servers` | `${env:LOCALAPPDATA}\\TylerWarner\\InventorMcp\\Feed` |

The entry for developing the server, as Visual Studio Code writes it:

```json
{
	"servers": {
		"tylerwarner-inventor-mcp": {
			"type": "stdio",
			"command": "dotnet",
			"args": [
				"tool", "exec", "TylerWarner.InventorMcp.Server",
				"--prerelease",
				"--source", "${env:LOCALAPPDATA}\\TylerWarner\\InventorMcp\\Feed",
				"--yes"
			],
			"env": {
				"DOTNET_NOLOGO": "1",
				"DOTNET_CLI_TELEMETRY_OPTOUT": "1"
			}
		}
	}
}
```

- **Using the server:** remove `"--prerelease"`, and set `--source` to `<team feed>`.
- **Claude Desktop and Visual Studio:** write the feed as an absolute path, ex.
	`C:\\Users\\<you>\\AppData\\Local\\TylerWarner\\InventorMcp\\Feed`. Claude Desktop needs no `"type"`.
- Keep the other servers that the file already holds.

<details>
<summary><b>Claude Desktop notes</b></summary>

- Edit Config opens the correct file, also for a Microsoft Store installation.
- After each change, quit Claude Desktop from the tray and start it again. Closing the window leaves it running.
- Settings, Developer shows the server as Running when it started.
- One entry starts two servers, one for chat and one for agent mode.
- A failed start is logged in `%APPDATA%\Claude\logs\mcp-server-tylerwarner-inventor-mcp.log`.

</details>

<details>
<summary><b>Visual Studio notes</b></summary>

- Use Copilot Chat in **Agent** mode. Ask mode does not call tools.
- Trust the server when asked, then turn its tools on in the tools picker. Visual Studio adds them turned off.
- After a server change, restart the server from the CodeLens in `%USERPROFILE%\.mcp.json`.
- From 18.7, Visual Studio asks for trust again when the server's instructions or tools change.
- If the tools picker shows no MCP servers, check the organization policy "MCP servers in Copilot".
- The log is in `%TEMP%\VSGitHubCopilotLogs\`.

</details>

<details>
<summary><b>Visual Studio Code notes</b></summary>

- Use Copilot Chat in **Agent** mode, and trust the server on its first start.
- "MCP: List Servers" starts, stops and restarts the server. "Show Output" opens its log.
- "MCP: Reset Cached Tools" clears the cached tool list, when a new tool does not appear.
- The tools picker shows the server as the TW icon, the title "TylerWarner Inventor MCP", and the key of the entry,
	`tylerwarner-inventor-mcp`. A client without MCP Apps lists fewer tools, because the panel and viewer tools need MCP
	Apps. Visual Studio Code has MCP Apps, so it lists all of them.
- Automatic restart (`dev.watch`) works only from a workspace `.vscode/mcp.json`, with a relative path, ex.
	`"watch": "Source/TylerWarner.InventorMcp.Server/obj/Debug/LocalFeed.stamp"`. That file adds a second entry beside the user entry.
- If `chat.mcp.discovery.enabled` includes `claude-desktop`, Visual Studio Code also starts the Claude Desktop entry.

</details>

<details>
<summary><b>How a client starts the server</b></summary>

```
dotnet tool exec TylerWarner.InventorMcp.Server [--prerelease] --source <feed> --yes
```

- The server runs from the NuGet cache, not from the build output, so a build succeeds while clients are connected.
- `dotnet tool exec` runs the newest package in the feed. A client gets a new version when it restarts the server.
- `--source` makes the feed the only source, so a package of the same name on nuget.org is never used.
- `--yes` skips a prompt that nobody can answer, because the client owns stdin.
- `DOTNET_NOLOGO=1` stops the first run banner, which would corrupt the protocol on stdout.

The server sends its modeling rules in the `initialize` response, so each client gets them. The text is
`Source/TylerWarner.InventorMcp.Server/ServerInstructions.md`.

</details>

<details>
<summary><b>More than one client</b></summary>

Each client starts its own server. The add-in accepts 16 connections and runs each call on Inventor's main thread, so
calls from different clients wait in a queue. Each client reads the same `inventor_activity` feed with its own cursor.
When all connections are in use, a server waits 3 s, then returns `inventor-not-running` and says not to call
`inventor_start`.

</details>
