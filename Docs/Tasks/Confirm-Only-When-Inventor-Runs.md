# Confirm Only When Inventor Runs

Created: 2026-12-22.

Status: **open.** Server only, no add-in rebuild. Seen on 2026-12-22 in Claude Desktop 19.39161.7 chat, with the server
4.1.0: with Inventor closed, the panel asked the same question as with Inventor open. How the panel works in Claude
Desktop is in `.agents/rules/mcp-clients.md`.

With `confirmWriteTools` `true`, a write call asks the user also when no Inventor runs. The user reads the arguments
and clicks Allow Once, and only then the call fails with `inventor-not-running`. Nothing is harmed, but the question
has no use, and Claude tells the user to approve a change that cannot happen.

## Goal

A write call that cannot reach Inventor returns its error at once, with no question. This is the rule that
`Docs/Tools.md`, "How the client asks you", already gives: "You are not asked about a call that cannot run."

## Where

`ToolPipeline.GateAsync` refuses two calls before it asks: one with missing arguments, and a snippet that does not
compile. Add the new check after the missing arguments and before the compile, because the compile also needs Inventor.
`InventorTool.CompileFailureAsync` ignores a bridge error today, so a snippet asks too.

## Steps

1. Add a method to `BridgeClient` that tries to connect and returns the `InventorBridgeException`, or null when it
	connected. `TryConnectAsync` returns only `false`, and the message is lost. That message names the cause and the next
	step (see `ConnectionDiagnosis`).
2. Call it in `GateAsync` for a write call that needs the bridge, and return the error in the form that the tool gives
	today. The model must see the same code and the same text as after Allow Once.
3. Leave out the tools that work without the bridge. Read each tool with `Destructive = true` first. Known:
	`inventor_dialog_click` works while the bridge does not answer.
4. Refuse only when the connection fails. A dialog that blocks Inventor is a different case: the user can close it
	while the question is open.
5. Keep the check when the call runs. Inventor can close while the question waits.
6. Update "How the client asks you" in `Docs/Tools.md`, and add a `Changed` entry to `CHANGELOG.md`.

## Decide first

- **`release-required` and `instance-required`.** The call cannot run with these either. Recommended: refuse with no
	question, because the model must choose a release or a process first.
- **An Inventor that is starting.** Recommended: refuse. The message already tells the model to wait with
	`inventor_session`.
- **The wait for another call.** The connection check waits behind a bridge call that runs, so the question can come
	late. Recommended: skip the check when the bridge has a live connection.

## Tests

- **Unit:** with no Inventor, `inventor_set_property` returns `inventor-not-running`, for a client with panels and for
	one with elicitation. No question opens, and no file is added to the `Confirmations` folder.
- **Unit:** with a test bridge that answers, the same call asks as before.
- **Unit:** `inventor_dialog_click` still asks with no bridge.
- Many tests in `ToolPipelineTests` expect a question and have no Inventor. They need a test bridge that answers, or
	a replacement for the check.
- **Live, Claude Desktop and Claude Code:** with Inventor closed and `INVENTORMCP_CONFIRM_WRITE_TOOLS` `true`, ask to
	set the Description of the active part. **Expect:** no question, and Claude says that Inventor does not run.
	Then open Inventor with a part, and ask again. **Expect:** the question.
