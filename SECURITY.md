# Security Policy

## Report a vulnerability

**[Open a private report](https://github.com/tylerwarner33/autodesk-inventor-mcp/security/advisories/new)**. Only the maintainer
can read it. You need a GitHub account. Do not open a public issue.

Include:

- The server version and the Inventor release.
- The steps to reproduce the problem.
- What an attacker can do with it.

Remove private data first (ex. client names, project files, user names), also from logs.

Only the newest version gets security fixes, so update first.

## Check a download

Get the server only from [nuget.org](https://www.nuget.org/packages/TylerWarner.InventorMcp.Server) or from the
[releases](https://github.com/tylerwarner33/autodesk-inventor-mcp/releases) of this repository. The files have no code signature.

- **From nuget.org.** The owner of the package must be `TylerWarner`, and the package page links to this repository. nuget.org signs
	each package, and .NET checks that signature.
- **From a release.** GitHub records the commit and the workflow that built the file:

```powershell
gh attestation verify <file>.nupkg --repo tylerwarner33/autodesk-inventor-mcp
```

The second check does not work for a file from nuget.org, because the signature of nuget.org changes the file.

If the check fails, do not run the file, and open a private report. Give the file name, where you got it, and its hash
(`Get-FileHash <file>`).

## What the server protects

The server lets an AI model run code in Inventor with your rights. These are the limits:

| Protection | What it does |
| --- | --- |
| Same user only | Only your Windows user can connect to the add-in. The server also checks that the program at the other end is Inventor. |
| A question before each write | On by default. You see all of the arguments. Always Allow skips the question for one tool. |
| Unsaved work | A change to a document with your unsaved changes asks first. A close that discards them always asks. |
| Read-only mode | Removes each tool that changes a document. An IT department can lock this setting. See [Tool Settings](Docs/Tool-Settings.md). |
| A record of the code | Each snippet is written to `%LOCALAPPDATA%\TylerWarner\InventorMcp\<year>\executed-code.log` before it runs. |
| Flagged iLogic rules | Only you can allow a rule that iLogic flags as unsafe. The server cannot click that button. |
| No hidden leftovers | When the server ends, Windows ends each hidden Inventor that it started. |
| Telemetry | Off by default. See [Telemetry](Docs/Telemetry.md). |

## What it does not protect against

These are known limits, not vulnerabilities:

- **A snippet or a rule can do what you can do.** `inventor_eval_csharp`, `inventor_run_ilogic` and `inventor_run_plugin` run
	code with your rights, by design. Use read-only mode when a model must not have them.
- **Text in a document can try to instruct the model** (ex. a rule or a property). The server tells the model to treat it as
	data, but a model can make an error. Read each question before you allow it.
- **Another program of your own Windows user** can connect to the add-in and skip the settings of the server. Windows does
	not separate the programs of one user.
- **A user can replace the program files** in a per-user install. An IT department that must enforce read-only needs an install
	for all users, and application control.
