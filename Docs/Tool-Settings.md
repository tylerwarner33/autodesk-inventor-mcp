# Tool settings

These settings say which tools a model gets, when the server asks you before a tool writes, how Inventor starts, and if the
server looks for updates. No tool lets a model change them. Each tool also has `readOnlyHint` or `destructiveHint`, which a client uses to decide when to
ask you itself.

| Setting | Values | Effect |
| --- | --- | --- |
| `tools` | `all` (default) or `read-only` | `read-only` offers only the tools that change no document, and `inventor_start`, `inventor_use_release` and `inventor_window`. There is no `inventor_eval_csharp`, `inventor_run_ilogic`, `inventor_run_plugin`, `inventor_dialog_click` and no tool that sets a value. |
| `confirmWriteTools` | `true` (default) or `false` | `true` asks you before each tool that writes (each tool with `destructiveHint`), and before a call changes a document with your own unsaved changes. If you deny, the call does not run. |
| `alwaysAllowTools` | A list of tool names (default `[]`) | The write tools that run with no question while `confirmWriteTools` is `true`. Always Allow adds a tool to it. See "Always Allow". |
| `alwaysAllowUnsavedChanges` | `true` or `false` (default) | `true` lets each tool change a document with your own unsaved changes with no question. Always Allow in that question sets it. See "Your unsaved changes". |
| `startMode` | `ask` (default), `visible` or `hidden` | How `inventor_start` starts Inventor when the request does not say. A preference, not a limit: no policy locks it. See "Start mode". |
| `checkForUpdates` | `true` (default) or `false` | `true` lets the installed server ask nuget.org for a newer version. See "Update check". |

The server reads the settings at start, and reads `alwaysAllowTools`, `alwaysAllowUnsavedChanges` and `startMode` again
before it uses them. For the dialogs of Inventor, see `Docs/Dialog-Settings.md`.

## Where the settings come from

The server reads four layers. The first three replace each other, key by key. The policy is a lock: the stricter value
wins, so a user can make a locked install stricter, never less strict.

| Layer | Where | Who changes it |
| --- | --- | --- |
| 1. Shared default | `ToolSettings.json`, embedded in the server | This repository |
| 2. Your own file | `%LOCALAPPDATA%\TylerWarner\InventorMcp\ToolSettings.json` | You. An installer never writes or removes it. |
| 3. Variables | `INVENTORMCP_TOOLS`, `INVENTORMCP_CONFIRM_WRITE_TOOLS`, `INVENTORMCP_START_MODE` and `INVENTORMCP_CHECK_FOR_UPDATES` in the `env` of the MCP entry | You, for one client entry (ex. one project) |
| 4. Policy | Values `Tools` (string) and `ConfirmWriteTools` (DWORD 0 or 1) in `HKLM\SOFTWARE\Policies\TylerWarner\InventorMcp` or `HKCU\SOFTWARE\Policies\TylerWarner\InventorMcp` | An IT department. Only `HKLM` is a lock: a standard user cannot write it. A user can delete a value in `HKCU` until Group Policy writes it again. A value in either key can only make the settings stricter. |

Your own file has the same keys as the shared default, and comments are allowed:

```json
{
	// Do not ask before each write.
	"confirmWriteTools": false
}
```

A change of a file or a variable has an effect after you restart the server (in Claude Desktop, restart Claude).

## How the client asks you

Claude Code shows a question in the terminal. Claude Desktop chat shows a panel under the call. You see all of the
arguments, and you are not asked about a call that cannot run.

<details>
<summary><b>Details</b> (each client, and which calls fail with no question)</summary>

| Client | How |
| --- | --- |
| Claude Code | A question in the terminal, with the tool, and all the arguments from the model as JSON on one line after the label "Arguments from the model (not checked by the server)". When Always Allow is possible, the form has the field "Allow this call?" with the words of the Claude Code permission prompt: "Yes", "Yes, and don't ask again for <tool>", and "No". Select one, then Accept. When it is not possible, the form has no field: Accept allows the call, and Decline denies it. |
| Claude Desktop chat | A panel under the tool call, with the tool, each argument in its own box under its name (a text value shows as the text itself, ex. a snippet with its line breaks), and the buttons Allow Once, Always Allow and Deny. Esc also denies, and no key allows. A long argument or result shows 5 lines with a scroll bar, and Show all shows all of it. Esc works after you click in the panel, because a panel gets no keys from the chat. The panel runs the call when you click Allow Once or Always Allow, and shows the result. Then it sends a short message to the chat so Claude continues. The message is fixed text with your answer, never the result. Claude Desktop asks you first to allow a message from the panel: click Always allow there to stop that question. After Always Allow, it says whether Always Allow was saved, also when the call fails. |
| A client that can show neither | The call does not run, with `confirmation-not-supported`. Set `confirmWriteTools` to `false` for that client, or use the read-only tool set. |

You are not asked about a call that cannot run. When the server cannot reach Inventor (ex. Inventor is closed or still
loads), a write call fails at once (ex. with `inventor-not-running`). This does not apply to `inventor_dialog_click`,
`inventor_test_copy` and `inventor_stop`, which can work with no connection. A write call with no value for a required
argument fails with `invalid-arguments`. The server compiles an `inventor_eval_csharp` snippet before it asks, and a
snippet that does not compile returns its compile errors to the model. An add-in older than version 3.0.1 cannot compile
with no run, so then the server asks as before.

You see all of the arguments that run. A call with arguments longer than 32,000 characters does not run, with
`arguments-too-long-to-confirm`, because you could not read them all. The arguments show each invisible character, and
each character that changes the order of text on the screen (ex. a right-to-left override), as `\uXXXX`, so the text
that you read is the text that runs. A question for `inventor_close_documents` with `allowUnsavedChanges` says that the
unsaved changes are lost.

When you come back to a chat in Claude Desktop, the panel shows your answer, and its buttons are off. For this, the
server keeps your answer (ex. `hidden` or `deny`, with no tool name and no arguments) in
`%LOCALAPPDATA%\TylerWarner\InventorMcp\Confirmations\` for 30 days. A question that you do not answer expires after 10
minutes.

</details>

## A write call in each client

The path to Inventor is the same in each client. Only the question before a write is different. A read has no question. The client can
also show its own permission prompt before the call reaches the server.

<details>
<summary><b>Claude Code</b> (a question in the terminal)</summary>

The server asks through MCP elicitation, and the call waits for your answer.

```mermaid
sequenceDiagram
    actor U as You
    participant C as Claude Code
    participant S as MCP server
    participant A as Add-in in Inventor
    C->>S: Tool call
    S->>C: Question (elicitation)
    C->>U: Question in the terminal
    alt You allow the call
        U->>C: Yes
        C->>S: Accept
        S->>A: Request
        A-->>S: Response
        S-->>C: Tool result
    else You deny the call
        U->>C: No
        C->>S: Decline
        S-->>C: Denied, nothing was done
    end
```

</details>

<details>
<summary><b>Claude Desktop chat</b> (a panel under the call)</summary>

Claude Desktop does not offer elicitation to a local server, so the server shows an MCP App panel. The first call ends when the panel
shows. Claude Desktop runs the server two times: one process gets the calls of Claude, and the other gets the clicks in the panel.

```mermaid
sequenceDiagram
    actor U as You
    participant C as Claude Desktop
    participant S1 as MCP server<br/>(calls of Claude)
    participant S2 as MCP server<br/>(clicks in the panel)
    participant A as Add-in in Inventor
    C->>S1: Tool call
    S1-->>C: The call waits for you (MCP App panel)
    C->>U: Panel under the call
    alt You allow the call
        U->>C: Allow Once or Always Allow
        C->>S2: Your answer
        S2->>A: Request
        A-->>S2: Response
        S2-->>C: Result in the panel
    else You deny the call
        U->>C: Deny
        C->>S2: Your answer
        S2-->>C: Denied, nothing was done
    end
    note over U,C: The panel sends a short message<br/>to the chat, so Claude continues
```

</details>

<details>
<summary><b>Visual Studio Code</b> (a form of Visual Studio Code)</summary>

The server asks through MCP elicitation, as in Claude Code. Visual Studio Code also has MCP App panels, but the server uses a panel for the
question only when the client has no elicitation. In Autopilot, Visual Studio Code cancels the question, so the write does not run.
This is from the [Visual Studio Code documentation](https://code.visualstudio.com/api/extension-guides/ai/mcp). It was not tested with this
server.

```mermaid
sequenceDiagram
    actor U as You
    participant C as Visual Studio Code
    participant S as MCP server
    participant A as Add-in in Inventor
    C->>S: Tool call
    S->>C: Question (elicitation)
    alt You allow the call
        C->>U: Form
        U->>C: Yes
        C->>S: Accept
        S->>A: Request
        A-->>S: Response
        S-->>C: Tool result
    else You deny the call
        C->>U: Form
        U->>C: No
        C->>S: Decline
        S-->>C: Denied, nothing was done
    else Autopilot
        C->>S: Cancel, with no form
        S-->>C: Denied, nothing was done
    end
```

</details>

## Always Allow

Always Allow lets one tool run with no question, in each client. To be asked again, remove its name from
`alwaysAllowTools`.

<details>
<summary><b>Details</b> (how it is saved, and when it is not offered)</summary>

Always Allow in the panel, or "Yes, and don't ask again for <tool>" in Claude Code, allows this call and adds the tool to
`alwaysAllowTools` in your own `ToolSettings.json`. The server makes the file when it does not exist, and keeps your
comments and other keys. After that, the tool runs with no question, in each client. To be asked again, remove the name
from the list. A removal has an effect at the next call, with no restart.

A snippet that you allowed runs as you, so it can also write your file. So the server trusts only the entries that the
file had when the server started, and the entries that your answer added while it runs. An entry that another program
adds (ex. a snippet, a script of the model, or an editor) has an effect only after you restart the client, which keeps a
person in the loop. Until then, the tool asks, and you can answer Always Allow.

Always Allow is not offered, and the list has no effect:

- For `inventor_close_documents` with `allowUnsavedChanges`, because that call throws away your unsaved changes.
- For `inventor_stop` with `endNotResponding`, for the same reason. This call asks also when `confirmWriteTools` is off.
- When `INVENTORMCP_CONFIRM_WRITE_TOOLS` is set, when a policy sets `ConfirmWriteTools`, or while a settings problem
	exists. Then each write asks.

Always Allow is offered for each write tool, also for the tools that run code (ex. `inventor_eval_csharp`). It does not
cover a change of a document with your own unsaved changes. That is a separate question.

</details>

## Your unsaved changes

A tool that runs code or sets parameters asks you a second question before it changes a document that you edited and did
not save.

<details>
<summary><b>Details</b> (which tools ask, and what each answer does)</summary>

`inventor_eval_csharp`, `inventor_run_ilogic` and `inventor_set_parameters` do not change a document with unsaved
changes that you made in Inventor (not a tool call), because a call that damages them cannot give them back. The add-in
refuses the call. Then the server asks you, with the document name, and runs the call again when you allow it:

| Client | How |
| --- | --- |
| Claude Code | A second question: "Yes", "Yes, and don't ask again for documents with my unsaved changes", and "No". Accept with no answer selected is "Yes". |
| Claude Desktop chat | After you click Allow Once, the same panel asks the second question, with Allow Once, Always Allow and Deny. |

The question is about your unsaved changes, not about the tool. Always Allow sets `alwaysAllowUnsavedChanges` to `true`
in your own `ToolSettings.json`, and then no tool asks about your unsaved changes. To be asked again, set it to `false`.
The same settings that turn the "Always allow" list off turn it off.

The model cannot skip the question: while the client can ask, the server drops an `allowUnsavedChanges` that the model
sends to these three tools. A client that can neither ask nor show a panel gets the refusal of the add-in, and the
model may pass `allowUnsavedChanges` after you agree in the chat. With `confirmWriteTools` set to `false`, nothing asks,
and the flag of the model applies.

Only your answer adds a trusted entry while the server runs. `inventor_confirm` is a tool that only the panel can call,
and no tool of the server writes the file for a model. A snippet that you allowed can still write it (see "Always
Allow"), and its change waits for the next start. Check the list after a session that ran code you did not read.

</details>

## Start mode

By default, the server asks you how to start Inventor, only when a new Inventor must start. `Docs/Tools.md`, "Start
Inventor hidden or visible", tells what each mode does.

<details>
<summary><b>Details</b> (how the mode is chosen, and how each client asks)</summary>

When you say how Inventor must start (ex. "start Inventor hidden"), Claude sets `hidden`, and that wins. Else the
setting `startMode` decides:

- `visible` or `hidden`: Inventor starts that way, with no question.
- `ask` (the default): the server asks you, only when a new Inventor must start. An Inventor that already hosts the
	bridge needs no answer, and neither does the hidden Inventor that this session started. The question comes last,
	after the checks that the release is installed and has the add-in.

| Client | How it asks |
| --- | --- |
| Claude Code | A question in the terminal, with the window choice and **Remember my choice**. Decline and Esc start nothing. |
| `claude -p` | No question: nobody can answer, so Inventor starts hidden. See "A run with no person". |
| Claude Desktop chat | A panel under the call, with **Show It**, **Hidden**, **Don't Start** (Esc) and **Remember my choice**. The panel sends your choice to the chat, and Claude calls `inventor_start` again with it. |
| A client that can do neither | `start-mode-required`: Claude asks you in the chat, then calls again. |

**Remember my choice** writes `startMode` to your own `ToolSettings.json` (see "Where the settings come from"). Set it
to `"ask"` to be asked again. The server reads the file again before each start, so the change applies at once.

To give one project its own mode, set `INVENTORMCP_START_MODE` in the `env` of its MCP entry, ex. `hidden` for a
project where Claude always works alone. The variable wins over the file, so the question then shows no **Remember my
choice**.

</details>

## A run with no person

`claude -p` starts Inventor hidden on the first call when `startMode` is `ask`. `visible` still wins.

When several releases have the add-in, and neither the prompt nor the session names one, the server starts:

1. The release that ran last. Windows also opens that one when you double-click an Inventor file.
2. Else the newest release that has the add-in.

The result names the release. Each release that runs, also hidden, becomes the default of Windows: Inventor does that
itself. For the same release each time, name it in the prompt or set `INVENTORMCP_RELEASE`.

Another client that closes the question with no answer gets `start-mode-required`, and nothing starts. Set
`INVENTORMCP_START_MODE` to `hidden` for such a run.

## Update check

When a newer version is on nuget.org, Claude tells you at the end of an answer, with the command that installs it. The server
never installs an update, because Inventor must be closed for it.

<details>
<summary><b>Details</b> (when it asks, when it tells you, and how to turn it off)</summary>

- **When it asks nuget.org:** at most one time each day for all clients together, in the background, and only while you use the
	tools. With no internet, nothing happens, and it tries again the next day.
- **When it tells you:** one time for each new version. If you do not update, again after a week at the earliest.
- **Previews:** only when you installed a preview. It never offers an unlisted version.
- **Only the server that `install` made.** A development build and the MSI do not look for updates, and a run with no person
	(`claude -p`) does not either.
- **What nuget.org sees:** a request for the public list of versions, and your IP address. The request does not say which version you
	have.

To turn it off, set `checkForUpdates` to `false` in your own `ToolSettings.json`, or `INVENTORMCP_CHECK_FOR_UPDATES` to `false` in the
`env` of the MCP entry. While a settings problem exists, it is off too. `UpdateCheck.json` in
`%LOCALAPPDATA%\TylerWarner\InventorMcp` has the time of the last check and the last message.

</details>

## A settings problem

A wrong value never gives a model more tools. The server asks before each write until you fix it, and tells you.

<details>
<summary><b>Details</b> (what the server does with a wrong value)</summary>

A wrong value in your file or in a variable (a value that is not known, a key that is not a setting, a file that is not
valid JSON) does not give a model more tools. The server ignores the wrong value and asks before each write until you
fix it. A wrong value of `tools` (ex. `readonly`) selects `read-only`, because the server cannot know which set you
meant. Each other wrong value keeps `tools` from the layer below. A variable that version 3.0.0 removed (ex.
`INVENTORMCP_AUTOCLOSE_DIALOGS`) and that is still set is a settings problem too, because it now has no effect. The
server tells you:

- In Claude Desktop chat, each panel shows a banner with the problem, the file and the line. An **Open File** button
  opens your `ToolSettings.json`. While a problem exists, the read tools show the banner too.
- In Claude Code, the first tool call asks you one time, with the problem in the question.
- Each tool result has `settingsProblems`, so the model can tell you.
- The server log has a warning.

A wrong policy value selects `read-only` and asks before each write. Only the IT department can fix it.

</details>

## Limits

The read-only tool set is not a sandbox: a read-only tool still runs the server's own snippet in Inventor, and the
server still answers the dialogs that `Docs/Dialog-Settings.md` permits. The policy locks the settings, not the
program: in a per-user install the user can replace the server files. See `SECURITY.md`.
