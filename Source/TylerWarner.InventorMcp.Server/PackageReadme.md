# TylerWarner Inventor MCP Server

An MCP server that lets an AI client (ex. Claude) read and change a live Autodesk Inventor session, 2025 through 2027.
It is not an Autodesk product, and Autodesk does not support it.

## Install

You need Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and Autodesk Inventor 2025, 2026 or 2027.
You need no administrator rights. Close Inventor, quit Claude Desktop from the tray, then run this in PowerShell:

```
dotnet tool exec TylerWarner.InventorMcp.Server --yes -- install
```

It installs the add-in for each Inventor release on the PC, installs the server, and adds the server to Claude Code and Claude
Desktop. Then start Inventor, and start a new session of the client.

- **Update:** run the same command again.
- **Uninstall:** the same command with `uninstall` in place of `install`.

To add this package to a client as an MCP server is not sufficient: Inventor also needs the add-in, which only the `install` command adds.

## More

- [Install guide](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Install-With-NuGet.md)
- [Tools](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/Docs/Tools.md)
- [Security](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/SECURITY.md) and
	[privacy](https://github.com/tylerwarner33/autodesk-inventor-mcp/blob/master/README.md#privacy)
- [Report a problem](https://github.com/tylerwarner33/autodesk-inventor-mcp/issues)

The files are not signed. Security software can warn about them or block them.
