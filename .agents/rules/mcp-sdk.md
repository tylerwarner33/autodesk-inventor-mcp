---
name: MCP SDK
description: The behaviors of the MCP C# SDK that the bridge and the server work around, and what to check when the SDK is updated
triggers:
  - Updating a ModelContextProtocol package
  - Editing Source/TylerWarner.InventorMcp.AddIn/Bridge/, BridgeClient.cs, BridgeResult.cs or the call tool filter in ToolPipeline.cs
  - A bridge call that never completes, or an opaque "An error occurred" from a tool
globs:
  - "Source/TylerWarner.InventorMcp.AddIn/Bridge/**"
  - "Source/TylerWarner.InventorMcp.Contracts/Bridge*.cs"
---

The decision is in `Docs/Architecture.md`, "The bridge speaks MCP". `BridgeEndToEndTests` runs the real listener and the
real client, so most changes of the SDK fail there. For telemetry, see `.agents/rules/telemetry.md`, "A library update".

## Check again on each SDK update

Behavior of `ModelContextProtocol.Core` 2.4.0:

| Behavior | What the code does | Test, or how to check |
| --- | --- | --- |
| A handler that returns null gives a response with no `result` and no `error`, and the SDK client never completes the call | Each result is an object with its value in `value` (`BridgeResult`). It stays also after a fix, because an MCP result must be an object | `ANullResultCompletesTheCall` |
| `McpServerRequestHandler` is experimental (`MCPEXP002`) | A suppression in `.editorconfig` for the files that make handlers | Remove it when the attribute is gone |
| On `2026-07-28` the SDK adds `_meta` to each custom result and to the params of each request | The reader reads `value` only, and the dispatcher removes `_meta` from the params | Not a defect |
| The client puts "Request failed (remote): " before `error.message` | The message is also in `error.data.message` | `AFailureKeepsItsCodeItsMessageAndItsDetail` |
| The SDK answers `ping` before a custom handler of that name | The bridge operation is `bridge.ping` | `TheRealServerAndTheRealClientTalkOnTheNameOfTheProcess` |
| The SDK runs the requests of one connection at the same time | A queue for each connection in the add-in | `TheAddInRunsTheRequestsOfOneConnectionOneAtATime` |
| `RequestContext.Server` is not one object for each connection | `BridgeServer` makes the queue for each connection and gives it to the handlers | The same test |

## A question to the user

Ask with `McpServer.ElicitAsync`. The tool waits in memory, and the SDK sends the question in the form of the protocol version.
Do not throw `InputRequiredException` with a `requestState`: the client can change that text, the SDK does not sign it (2.4.1 and
2.5.0), and its documentation shows plain text. The specification says that a state which influences the work must have a
signature, an expiry and a digest of the call. A server on stateless HTTP needs that way, because `ElicitAsync` does not work there.

## The protocol version

- With `McpClientOptions.ProtocolVersion` set, the client asks for exactly that version and does not fall back. With
	`McpServerOptions.ProtocolVersion` set to `2026-07-28`, the server refuses each older version. Set both: otherwise the
	result depends on the two SDK versions that meet.
- `2026-07-28` has no `initialize`. The client sends `server/discover`, and each request has the version in its `_meta`.
- The SDK refuses `2026-07-28` through `initialize`, so a client that uses `initialize` gets `2025-11-25`.

## Errors and results of a tool

- An exception that is not a protocol exception becomes `isError: true` with "An error occurred invoking '<tool>'." and no
	message. So `SafeAsync` returns an error object.
- An object becomes one text block with JSON. A `CallToolResult` is returned with no change.
- **A cancel is a request, not a guarantee.** Under load, a canceled call can still run. Never report "not done" after a
	cancel: read the model back.
- `[McpServerTool]` sends only the hints that the attribute sets. `ReadOnly = false` is not the same as no value.

## In the add-in

The SDK adds about 3 MB of assemblies. On .NET 8, `System.Text.Json` 10 and `System.Diagnostics.DiagnosticSource` 10 load
in the isolated context beside the version 8 of the default context. On 2027, another add-in can load an older
`ModelContextProtocol.Core` in its own context with no conflict.
