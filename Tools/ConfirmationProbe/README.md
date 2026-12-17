# Confirmation Probe

`elicit-probe.js` is a small stdio MCP server in Node.js, with no packages. It made the checks in
`Docs/Research/Tool-Settings-Checks.md`, and it is the reference for the panel in `Docs/Tasks/Tool-Settings-Plan.md`:
the panel HTML, the host bridge, the token store and the app-only tools.

It simulates a server with a settings problem. It writes no Inventor file and needs no Inventor.

## Run it

Add an entry to the client. The only argument is the absolute path of a log file. The probe writes its other files in
the same folder.

Claude Desktop, in `claude_desktop_config.json` (close Desktop before you edit the file):

```json
{
	"mcpServers": {
		"elicit-probe": {
			"command": "C:/Program Files/nodejs/node.exe",
			"args": ["<repository>/Tools/ConfirmationProbe/elicit-probe.js", "<log folder>/elicit-probe.log"]
		}
	}
}
```

Claude Code:

```
claude mcp add elicit-probe -- node <repository>/Tools/ConfirmationProbe/elicit-probe.js <log folder>/elicit-probe.log
```

Then ask Claude to call `probe`, `probe_read` or `probe_read_declared`. Remove the entry after the checks.

## Tools

| Tool | Visibility | What it does |
| --- | --- | --- |
| `probe` | Model and app | A simulated write. It asks through elicitation, or returns a token for the confirmation panel. |
| `probe_read` | Model | A simulated read. Only its result carries `_meta.ui`, so Desktop shows no panel. |
| `probe_read_declared` | Model and app | A simulated read that declares the notice panel in `tools/list`. |
| `probe_confirm` | App | The panel sends the answer and the token. A token works one time only. |
| `probe_open_settings` | App | Opens the probe's own `probe-settings/ToolSettings.json` in its default app. It takes no path. |
| `probe_app_report` | App | The panel logs what the host gave it (ex. the theme and the style variables). |

Each channel has a code word, so the log and the chat show which channel reached the user:

| Code word | Channel |
| --- | --- |
| `PROBE-RESULT-7` | `settingsProblems` in each tool result |
| `PROBE-APP-7` | The banner in the confirmation panel |
| `PROBE-NOTICE-7` | The banner in the notice panel of a read tool |
| `PROBE-ELICIT-7` | The one-time notice through elicitation, at the first tool call |

## Files in the log folder

| File | Contents |
| --- | --- |
| The log | Each message in and out, and each panel report |
| `elicit-probe-tokens\` | One file for each pending token. Claude Desktop starts the server two times, so a token in memory is lost. |
| `probe-settings\ToolSettings.json` | A settings file with a bad value on line 3, for "Open File" |
| `elicit-probe-icon.svg` or `.png` | Optional. Replaces the letter tile in the panel header. |

The log holds each message in full, which can include the text of a chat. Do not commit it.
