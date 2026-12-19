# Progress in Clients

What each client does with MCP progress for a tool call. The decision is in `Docs/Architecture.md`, "A call that waits
behind another call says so".

## Claude Code 2.1.353, on 2026-12-19

The probe was a small stdio server with one tool that takes 20 s. Claude Code ran in print mode (`claude -p`) with
`MCP_TOOL_TIMEOUT=8000`. One run sent `notifications/progress` every 2 s, and the other sent none.

| Question | Result |
| --- | --- |
| Does a tool call carry `_meta.progressToken`? | Yes, in both runs. The protocol version was 2025-11-25. |
| Does progress restart the time limit of the call? | No. Both runs ended with "timed out after 8s", and the client canceled the request. |
| Does the client show the message? | Not checked. Print mode shows no progress. |

## Other clients

| Client | Result |
| --- | --- |
| Claude Desktop | Not checked with a current version. Its logs of February 2026 show `tools/call` requests with no `_meta`. |
| Visual Studio Code | Not checked. |

The open checks are in `Docs/Tasks/Live-Verification.md`, "Clients and tools".
