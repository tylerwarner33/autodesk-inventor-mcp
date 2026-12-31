# Development

How the server is built, and how to work on it.

## How it is built

| Hop | Transport | Notes |
| --- | --- | --- |
| Client to server | stdio | The client starts the server with `dotnet tool exec`. |
| Server to add-in | Named pipe `TylerWarner.InventorMcp.Bridge.<year>.<process id>`, one for each Inventor process | Only the current Windows user on this computer can connect. |
| Add-in to Inventor | In-process COM | Each call runs on Inventor's main thread. |

The server targets `net10.0` and holds every MCP tool. The add-in builds for `net8.0-windows` and `net10.0-windows`
on Inventor 2025 and 2026, and for `net10.0-windows` on 2027.

**The add-in stays thin**: pipe listener, dispatch, and main thread marshaling. Inventor must be closed to rebuild it,
because unloading it in the Add-In Manager does not release the assembly. A server change needs no Inventor restart.

| Project | Purpose |
| --- | --- |
| `Source/TylerWarner.InventorMcp.Contracts` | The pipe messages. No Inventor interop, so the server builds without Inventor. |
| `Source/TylerWarner.InventorMcp.AddIn` | The Inventor add-in: pipe listener and main thread dispatch. |
| `Source/TylerWarner.InventorMcp.AddIn.Loader` | Isolates the add-in on Inventor 2025 and 2026. Unused on 2027. |
| `Source/TylerWarner.InventorMcp.Server` | The MCP server, with every tool, and the `register` command of the installer. |
| `Installer` | The MSI (WiX), its build and its tests. See `Docs/Install-With-MSI.md`. |

## Debugging the add-in

The add-in project sets `StartProgram` to Inventor, so F5 starts Inventor with the debugger attached. Deploy the
manifest once first, or Inventor has nothing to load.

## Assembly isolation

The manifest sets `UseInventorAssemblyContext` to `0`, which loads the add-in in its own `AssemblyLoadContext`, so
its dependencies do not clash with those of Inventor and other add-ins. Inventor 2025 and 2026 ignore that element.
There, the manifest names `TylerWarner.InventorMcp.AddIn.Loader`, which loads the add-in from an `App\` subfolder into an
isolated context.

Keep the `Autodesk.Inventor.Interop` reference `Private=false`. The interop must come from Inventor, and the add-in's
own packages from its output folder.

## Which coding agents read AGENTS.md

| Agent | Reads the root `AGENTS.md` |
| --- | --- |
| Claude Code | Yes, from v2.1.277, when no `CLAUDE.md`, `.claude/CLAUDE.md` or `CLAUDE.local.md` exists in the working folder or above it. Not with telemetry disabled, on a third-party provider (ex. Amazon Bedrock), or in the first session after an upgrade. |
| GitHub Copilot in Visual Studio Code | Yes, through the setting `chat.useAgentsMdFile`. |
| GitHub Copilot in Visual Studio | No. It reads `.github/copilot-instructions.md`, which this repository does not have. |

No tool reads `.agents/` by itself. `AGENTS.md` lists each rule with its trigger, and an agent opens a rule only when
a task matches it, so a rule uses no context until it is needed.
