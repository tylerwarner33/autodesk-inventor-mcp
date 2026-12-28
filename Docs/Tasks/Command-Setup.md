# Plan: install with one command

Goal: a person with the .NET 10 SDK installs the server and the add-in with one command from nuget.org. No MSI and no paid
certificate. The MSI stays in the repository, but gets no release until there is a need for it.

```powershell
dotnet tool exec TylerWarner.InventorMcp.Server --yes -- setup
```

| Command | What it does |
| --- | --- |
| `setup` | Copies the server and the add-in, and adds the server to Claude Code and Claude Desktop |
| `setup` of a newer version | Updates both |
| `remove` | Removes the entries, the add-in and the server. Settings and logs stay |

## How it works

1. The package holds the server and the add-in for each Inventor release (approximately 35 MB. The limit of nuget.org is 250 MB).
2. `setup` checks the PC first. When a check fails, it changes nothing and says what to do.
3. It copies the add-in for each installed release to `%APPDATA%\Autodesk\ApplicationPlugins\TylerWarner.InventorMcp.AddIn`. This is
	the folder of the MSI, and `InventorInstallations.IsAddInDeployed` already reads it.
4. It copies the server to `%LOCALAPPDATA%\Programs\TylerWarner\InventorMcp\<version>`.
5. It adds an entry to the clients that starts `dotnet <that folder>\TylerWarner.InventorMcp.Server.dll`.

## Decisions

- **The clients start the copy, not `dotnet tool exec`.** The SDK puts its tool in a job, and an Inventor that the server started is
	in that job too. When the client crashes, Windows then ends Inventor, and unsaved work is lost. See `Docs/Architecture.md`,
	"The server starts Inventor as its child process". The copy also starts with no package feed.
- **One folder for each version.** A running server locks its files. With a new folder, an update does not need Claude closed for
	the copy of the server. The next `setup` deletes the old folders that no server uses.
- **`setup` never closes a program.** When Inventor runs, it stops and asks the user to close it.
- **`setup` is a command in the terminal, not an MCP tool.** A model must not install software in Inventor through a tool call.
- **No `.mcpb` bundle and no Claude Code plugin now.** Each can use `setup` later.

## The checks before a change

The same rules as in `Installer/Package.wxs`:

- Inventor does not run.
- At least one supported release is installed.
- No development copy of the add-in (`TylerWarner.InventorMcp.AddIn.addin` in the `Addins` folder of a release).
- The add-in folder is new, or `setup` made it. A file with the version in the folder says so. A folder of the MSI or of a
	developer build stays, with a message.

If a copy fails, `setup` puts the old add-in back.

## Steps

Each step is one pull request.

### 1. Add `setup` and `remove`

- New `Setup/AddInInstaller.cs` and `Setup/ServerInstaller.cs`, and the 2 verbs in `Setup/SetupCommand.cs`.
- `ClaudeCodeClient` and `ClaudeDesktopClient` get a command with arguments, not only one path. **Now `register` uses
	`Environment.ProcessPath`. In the package that is `dotnet.exe`, so the entry would start nothing useful.**
- An entry that an older version of `setup` made is replaced with no `--force`. An entry of a developer stays.
- `Installer/Build-Installer.ps1 -Stage Stage` already makes the add-in files. A pack property adds them to the package. The
	development package stays without them, so a Debug build stays quick. `setup` in that package says that it has no add-in.
- A test for each check, for an update, for a failed copy, and for `remove`. The tests use temporary folders.

Done when: `setup` and `remove` work from a package in a local feed.

### 2. Test it on a clean PC and in Inventor

- In CI: `setup`, an update, and `remove` on a clean runner, like `Installer/Test-Installer.ps1`.
- By hand, before the first release: each Inventor release loads the add-in, and Claude Code and Claude Desktop connect.
- Run `setup` one time from the terminal of Claude Desktop. Windows can give that app a private copy of a new folder in
	`%APPDATA%` or `%LOCALAPPDATA%`, which Inventor does not see. If that happens, `setup` must stop and say to use a normal terminal.
- Look at the first start of the add-in: does Inventor or the security software ask or block?

### 3. Publish to nuget.org

- `release.yml` publishes the package, in place of the MSI. Keep the branch `releases/v<version>`, the version check, and the one
	approval in the environment `release`.
- Use trusted publishing: nuget.org trusts the workflow and the environment, and GitHub stores no key.
- **A version on nuget.org cannot be deleted, only hidden.** So the workflow runs the full test before the approval, and test
	versions stay in a local feed.
- Then make a GitHub release with the notes. The workflow must not say that `gh attestation verify` works for a file from nuget.org
	before a test shows it: nuget.org adds its own signature, which changes the file.
- Add a package README, an icon, the license and the third-party notices.

Your steps on nuget.org: sign in with the account that has `TylerWarner.Inventor.Api.Interop`, and add the trusted publishing policy.
The name `TylerWarner.InventorMcp.Server` was free when this plan was written. Reserve the prefix `TylerWarner.`, so no other
person can publish a similar name.

### 4. Change the documents

- `README.md` and `Docs/Connecting-Clients.md`: the command is the first way to install.
- `Docs/Architecture.md`: the decisions above, and the MSI as a later option.
- `SECURITY.md`: how to check where the package came from.
- Delete this plan.

## What stays open

- **Unsigned files.** Security software of a company can block the add-in, as with an unsigned MSI. Step 2 shows how Inventor
	reacts. A certificate can solve it. There are 2 draft pull requests for the MSI: Azure Artifact Signing and SignPath Foundation.
	Compare them after the first release and the feedback. For this package, the signing must cover the files in it, and not only
	the MSI.
- **People with no .NET SDK.** They need the SDK first, or the MSI later. Ask the first users before more work on the MSI.

## Decide before step 1

1. Does `setup` add the add-in for each installed release, or ask? Recommended: each one, with an option `--release 2026`.
2. Does the MSI keep its test in CI? Recommended: yes. It costs little, and the MSI then still works when you need it.
