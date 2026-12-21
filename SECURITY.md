# Security Policy

## Supported versions

Only the newest version on `master` gets security fixes. The version is in `CHANGELOG.md`.

## Report a vulnerability

Do not open a public issue for a vulnerability.

Use **Report a vulnerability** on the **Security** tab of the repository on GitHub. This opens a private report that
only the maintainers can read. Include the version, the Inventor release, the steps to reproduce the problem, and what
an attacker can do with it.

Do not put private data in a report: no client name, no file from a client project, no machine or user name, and no
log that is copied without a check. See `AGENTS.md`, "No Private Data in the Repository".

## What the server protects

The server lets an AI model run code in a live Autodesk Inventor session of the same Windows user. These are the
limits that the project keeps:

- **Only the same Windows user can connect.** The named pipe of the add-in admits only the user that runs Inventor.
	The server checks the session, the executable path and the owner of the process that hosts the pipe before it sends
	a request.
- **Each snippet is recorded.** The add-in writes each snippet to `%LOCALAPPDATA%\TylerWarner\InventorMcp\<year>\executed-code.log`
	before it runs, with the client that sent it.
- **Unsaved work is guarded.** A snippet does not run on a document with unsaved changes that a person made, until
	the user allows it in a separate question. The model cannot skip that question while the client can ask. The add-in
	tells the changes of a tool call from the changes of a person by Inventor's events.
- **Each write asks first by default.** The client asks the user before each tool that writes, and before a call
	changes a document with unsaved changes of the user: a question in Claude Code, a panel in Claude Desktop chat. A settings
	problem keeps the confirmation on. The user sees all of the arguments, and a call that is too long to show does not
	run. Always Allow skips the question for one tool. While the server runs, only the user's answer adds a trusted tool
	to that list: an entry that a snippet or another program writes waits for the next start. A close that throws away unsaved changes always asks. An IT department that wants a question
	before each write sets the confirmation with the policy, which turns Always Allow off.
- **A user or an IT department can limit the tools.** `tools` set to `read-only` removes each tool that changes a
	document. An IT department can lock the settings with a policy registry key in `HKLM`, which only makes them
	stricter. The server enforces these settings, not the add-in: a program of the same user can still send a request to
	the add-in's named pipe. See `Docs/Tools.md`, "Limit what a model can do".
- **A hidden Inventor does not outlive the server.** When the server is ended by force, Windows ends each hidden Inventor
	that it started, so no process runs code that nobody can see.
- **Telemetry is off by default**, and sends only values from a fixed list. See `Docs/Telemetry.md`.

## What is not a vulnerability

- **Code that runs as the same Windows user.** A process of the same user can connect to the pipe and run code in
	Inventor. Windows does not isolate the processes of one user from each other, so the pipe is not a boundary
	against them.
- **A user who changes the program.** The policy lock stops a change of the settings, not a change of the files. In a
	per-user install the user owns the server files and can replace them. An IT department that must enforce read-only
	needs a per-machine install and its own application control.
- **What a snippet can do.** `inventor_eval_csharp`, `inventor_run_ilogic` and `inventor_run_plugin` run code with
	the rights of the user, by design. Use the read-only tool set when a model must not have that.
- **Instructions in document text.** The text of a rule, a property, a file name or a dialog can try to instruct a
	model. The server tells the model to treat that text as data, but a model can still make an error. Use the
	approval prompts of the MCP client, and the two settings above.
