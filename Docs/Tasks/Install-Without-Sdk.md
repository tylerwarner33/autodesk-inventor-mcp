# Install Without the .NET SDK

Created: 2026-12-20.

Status: **plan, not started.** Start after PR #70 (4.1.0, hidden Inventor) merges, because the process lifetime part
changes its code. The sections of `Docs/Architecture.md` that this plan names are in their 4.1.0 form.

## Goal

A user who has only Autodesk Inventor can install, connect, update and remove the MCP server. The PC has no .NET SDK,
no Node.js and no copy of this repository. The user needs no administrator rights.

## Recommendation

**Ship option 1: a self-contained `win-x64` server, as one signed `.exe`, in one signed per-user installer with the
add-in for 2025, 2026 and 2027.** Publish it on GitHub Releases. Keep `dotnet tool exec` for the people who develop
the server.

| | 1. Self-contained | 2. Framework-dependent | 3. `dotnet tool exec` |
| --- | --- | --- | --- |
| Needs on the PC | Nothing | .NET 10 runtime | .NET 10 SDK, and a package feed |
| Only Inventor 2025.4 on the PC | Works | Fails: only .NET 8 is there | Fails |
| Size, installed (the server only) | 111 MB | 42 MB | 42 MB, and the SDK |
| .NET security fixes | We must release each one | Microsoft Update, or IT | The user updates the SDK |
| Clear error when it cannot start | Not applicable | Only on stderr, in the log of the client | Only on stderr, in the log of the client |
| Job object that ends a hidden Inventor | We must add it | We must add it | From the SDK |
| Update | The installer | The installer | Automatic at the next client start |

Why not option 2: the Inventor installer does not guarantee .NET 10. Inventor 2025 and 2026 list .NET 8, and their
setup ignores a failed runtime install. The result then depends on the Inventor update and on other programs. The
saving is approximately 70 MB on disk and 32 MB in the download.

Why not option 3: the SDK is a developer tool, and no team feed exists. A self-contained tool package does not help,
because `dotnet tool exec` itself is part of the SDK.

Also rejected:

- **Option 2 with a .NET 10 runtime in our installer.** That install needs administrator rights, and it removes the
	advantage in size.
- **Trimming or Native AOT.** The MCP SDK, the JSON contract and the UI Automation COM interop use reflection. The risk
	is larger than the saving.

The measurements and the installer data are in `Docs/Research/Install-Without-Sdk.md`.

## What the user gets

One file, `TylerWarner.InventorMcp-<version>-Setup.exe`. It writes only to folders of the user:

| Part | Folder |
| --- | --- |
| Server: the `.exe` and the `InventorApi` folder | `%LOCALAPPDATA%\Programs\TylerWarner\InventorMcp\` |
| Add-in bundle, one part for each release | `%APPDATA%\Autodesk\ApplicationPlugins\TylerWarner.InventorMcp.AddIn\` |
| Data, not part of the install | `%LOCALAPPDATA%\TylerWarner\InventorMcp\` |

- **One installer for both parts**, so the bridge version of the server and the add-in always match.
- **All three releases, always.** Inventor loads only the manifest of its own version, so a part for a release that is
	not installed does nothing. A release that the user installs later then works with no new setup.
- **One `.exe` (`PublishSingleFile`), not a folder of 239 files.** One signature covers all the managed code, and an
	update replaces one program file. `InventorApi` stays a folder beside it, and `AppContext.BaseDirectory` finds it.
- **A fixed path with no version in it**, so an update does not change the client entries.
- **Inno Setup** makes the installer: per-user with no elevation, silent switches for IT, an uninstaller, and one
	script file. WiX makes an MSI, but its maintenance fee can apply. See decision 3.

The installer does these checks before it copies a file:

1. `Inventor.exe` runs: stop, and tell the user to close it. A loaded add-in locks its files.
2. The server runs: stop, and tell the user to close the MCP clients (Claude Desktop: quit from the tray). Do not end
	the server, because that ends a hidden Inventor too.
3. A development manifest (`%APPDATA%\Autodesk\Inventor <year>\Addins\TylerWarner.InventorMcp.AddIn.addin`) exists:
	tell the user to remove it. With both, Inventor finds the add-in two times.
4. A 3.x add-in exists: point to `Docs/Migrating-To-4.0.md`.

It deletes the old bundle folder first, so no file of an old layout stays. The uninstaller removes the server and the
bundle. It keeps the data folder, and says where it is.

A portable zip with the same signed files goes in the same release, for IT and for a PC that blocks installers. Windows
marks a downloaded zip as from the internet, so its instructions say to unblock it before the extraction. The VM test
finds if Inventor refuses a marked add-in.

### Build and release

A new workflow, `.github/workflows/release.yml`, starts from a tag `v<version>` only:

1. Check that the tag is the `<Version>` in `Directory.Build.props`, and run the unit tests.
2. Publish the server:

	```
	dotnet publish Source/TylerWarner.InventorMcp.Server/TylerWarner.InventorMcp.Server.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o <staging>/Server
	```

3. Build the bundle for each release into a staging folder. `InventorBundleDir` already accepts a value from the
	command line, so this needs no change to the project:

	```
	dotnet build Source/TylerWarner.InventorMcp.AddIn/TylerWarner.InventorMcp.AddIn.csproj -c Release -p:AutodeskVersion=2025 -p:DeployBundle=true -p:InventorBundleDir=<staging>/TylerWarner.InventorMcp.AddIn
	```

4. Sign our files, make the installer and the zip, and sign the installer.
5. Make a **draft** GitHub release with the 2 files, their SHA-256 values, the changelog section and the third-party
	notices. A person publishes it.

Node.js runs only here. The panel and the viewer are embedded in the server.

### Updates

- **First version: by hand.** The user downloads the new installer and runs it over the old version. The settings stay.
- **Then: a notice, not an automatic update.** `inventor_session` can report that a newer release exists. This is a
	network call that the server does not make today, so it needs decision 5. The server does not replace its own file:
	a program that downloads and runs code is a larger security risk, and the add-in needs Inventor closed.
- **Optional: winget**, after the installer is stable. `winget upgrade` then does the update.
- **We own the .NET fixes.** A self-contained server holds its own copy of .NET, which Windows does not update. Make a
	release for each .NET 10 security update that affects the runtime. The SDK of the build selects the copy, so the
	release job must install the newest .NET 10 SDK and write the runtime version in the release notes. Dependabot does
	not watch the SDK today.

## Code signing

An unsigned, new program that starts `Inventor.exe`, opens a named pipe and runs code looks like malware to endpoint
security. Windows SmartScreen also warns about it. **Do not publish an unsigned installer.**

- Sign `TylerWarner.InventorMcp.Server.exe`, each `TylerWarner.*.dll` of the bundle, the installer and the uninstaller.
	Add a timestamp, so the signature stays valid after the certificate expires.
- The libraries of other authors in the bundle (ex. `ModelContextProtocol.Core.dll`) have no signature. Do not sign
	them as ours by default. If an application control policy blocks them, decide then.
- A signature does not give immediate trust. SmartScreen trust grows with the downloads, with each type of
	certificate. Tell the first users to expect a warning, and how to check the publisher.
- Keep the process start as it is: `Process.Start`, with no assigned parent. See `Docs/Architecture.md`, "The server
	starts Inventor as its child process".
- Do not add an exclusion to the security software from our installer. For IT, document the publisher, the paths and
	the process chain (client, server, `Inventor.exe`).

| Option | Publisher shown | For | Against |
| --- | --- | --- | --- |
| **Azure Artifact Signing** (was Trusted Signing). Recommended | The owner, after an identity check | No key to keep. Works from GitHub Actions. From approximately 10 USD each month. | Individuals only in the USA and Canada. Needs an Azure subscription. |
| OV certificate from a CA | The owner | Available in more countries | Approximately 150 to 500 USD each year. The key needs a hardware token or a cloud HSM. |
| SignPath Foundation | SignPath Foundation | Free for open source | They must accept the project. No proprietary part is permitted, and the Autodesk API text and the TW icon can be a problem. |

Run the signing step in a protected GitHub environment that needs an approval, with OpenID Connect and no stored secret.

## Process lifetime

### What changes

| Event | `dotnet tool exec` today | Server that runs directly, with no change |
| --- | --- | --- |
| The client closes stdin, or the client process ends | `HiddenInventorCleanup` closes a hidden Inventor | The same |
| The client ends the server process by force | The job of the SDK ends each Inventor that the server started | **A hidden Inventor stays, and no user can see it** |
| The client ends the process tree by force | Each child ends | The same |

So the job is necessary only when the server has no time for its cleanup. Some clients do that when the server does not
end fast enough.

### Design: one job for each hidden Inventor

A new class in `Services/` (ex. `HiddenInventorJob`) owns an unnamed job object with
`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`. Only the server holds its handle, so Windows closes the job and ends the hidden
Inventor for each type of server end. A spike proved it (see the research file).

- **Assign after the start.** `InventorLauncher.Start` returns the process, and `StartAsync` in
	`InventorTool.Start.cs` assigns it at once when `hidden` is true, where it also calls `DisablePowerThrottling`.
	Between the 2 calls there is a gap of some milliseconds with no job. Accept it: `CreateProcess` with a suspended
	start closes the gap, but it needs much more native code.
- **The handle must not be inheritable.** If Inventor holds it, the job never closes.
- **If the assignment fails**, log a warning and continue. The normal cleanup still works.
- **Nested jobs work.** The developer setup keeps the job of the SDK, and the new job goes inside it.

Never put the server itself in the job.

| State of the Inventor | Job | When the server is ended by force |
| --- | --- | --- |
| Hidden | Kill flag on | Inventor ends. Unsaved changes are lost, as today. |
| Started hidden, then shown with `inventor_window` | Kill flag off, before the window shows | Inventor stays, because the user can see it and can have work in it. |
| Hidden again | Kill flag on, after the window hides | Inventor ends. |
| Started with a window | No job | Inventor stays. |
| Opened by the user | No job, never | Inventor stays. |

Windows cannot remove a process from a job, but it can remove the flag (`SetInformationJobObject`).

**The normal end needs a change too.** `CloseHiddenAsync` shows a hidden Inventor that has unsaved changes and lets it
stay. The server then exits, and the job would end that Inventor and lose the work. So turn the flag off when the
cleanup leaves an Inventor open, and also when the cleanup fails or reaches its time limit, as the SDK does today.

**A visible Inventor stays open** when the server ends in any way that we control. This is better than today, where
the end of `dotnet tool exec` by force also ends a visible Inventor. One case stays: a program that ends the full
process tree also ends a visible Inventor, because it is a normal child. Do not correct this with an assigned parent.
Tell it in `Docs/Inventor-Releases.md`.

## Client configuration

Add a third setup, "Installed", to `Docs/Connecting-Clients.md`, and make it the first one that a user reads. The entry
has no arguments and no `DOTNET_*` variables.

Claude Code:

```
claude mcp add-json tylerwarner-inventor-mcp -s user '{"type":"stdio","command":"${LOCALAPPDATA}/Programs/TylerWarner/InventorMcp/TylerWarner.InventorMcp.Server.exe"}'
```

Visual Studio Code (top key `servers`):

```json
"tylerwarner-inventor-mcp": {
	"type": "stdio",
	"command": "${env:LOCALAPPDATA}\\Programs\\TylerWarner\\InventorMcp\\TylerWarner.InventorMcp.Server.exe"
}
```

Claude Desktop (top key `mcpServers`, no `type`) and Visual Studio (top key `servers`) need the absolute path:

```json
"tylerwarner-inventor-mcp": {
	"type": "stdio",
	"command": "C:\\Users\\<you>\\AppData\\Local\\Programs\\TylerWarner\\InventorMcp\\TylerWarner.InventorMcp.Server.exe"
}
```

- The key stays `tylerwarner-inventor-mcp`, so the tool permissions of a user stay. A user of the developer setup
	replaces the entry. Two entries start two servers.
- Check that Claude Code expands a variable in `command`. The entry of today uses one only in `args`.
- The last page of the installer shows these entries with the real path, ready to copy. The installer does not edit a
	client file: the files hold other servers, and each client has its own format. See decision 4.
- **Later, for Claude Desktop only:** an `.mcpb` bundle (server type `binary`) removes the edit of the JSON file. It does
	not install the add-in, Claude Desktop then holds its own copy of the server, and its update path is not documented.
	So it does not replace the installer.

## Test on a clean PC

Use a VM with Windows 11 and a snapshot for each row. Install no .NET, no Visual Studio and no Node.js. Use a standard
user, not an administrator.

| VM | What it proves |
| --- | --- |
| Windows only, no Inventor | The server starts, lists its tools, and `inventor_start` gives a clear error |
| Inventor 2025.4 | .NET 8 only: the server and the `net8.0` add-in work together |
| Inventor 2026.4 or 2025.5 | The loader selects the `net10.0` add-in |
| Inventor 2027 | The add-in with no loader |

On each VM, first record what the Inventor installer brought. Do this before our install:

```powershell
Get-ChildItem "$env:ProgramFiles\dotnet\shared" -Directory | Get-ChildItem -Directory | Select-Object FullName
Test-Path "$env:ProgramFiles\dotnet\sdk"
```

`dotnet --list-runtimes` is not sufficient, because the command can be missing. Record `Microsoft.NETCore.App` and
`Microsoft.WindowsDesktop.App`, with the versions.

Then check on each VM with Inventor:

- [ ] The installer runs with no administrator prompt. Record what SmartScreen and Microsoft Defender show.
- [ ] `addin.log` says that the bridge started, and Inventor shows no warning about the add-in. Record any security
	prompt of Inventor.
- [ ] Each client in `Docs/Connecting-Clients.md` connects with the new entry. One is sufficient on all but one VM.
- [ ] `inventor_session`, `inventor_eval_csharp` (Roslyn), `inventor_api_lookup` (the `InventorApi` folder),
	`inventor_test_copy` (the PowerShell script) and the panel in Claude Desktop work.
- [ ] Hidden start, then: close stdin, end only the server by force, and end the client by force. The hidden Inventor
	ends each time, and no `Inventor.exe` stays.
- [ ] Hidden start, unsaved change, then close stdin: Inventor shows its window and stays with the change.
- [ ] Hidden start, show, then end only the server by force: Inventor stays. The same with a normal start.
- [ ] Repeat the 2 items above with the real clients (close, and Reconnect), because each one ends a server in its own way.
- [ ] Update over an older version, with Inventor open and with a client open: the installer stops with a clear message.
- [ ] Uninstall: the server and the bundle are gone, and the data folder stays.

Also test one PC with endpoint security software, with the approval of its IT department, before the release is public.

## Steps

Each step is one pull request, unless it says otherwise.

1. **Job object.** Add `HiddenInventorJob`, use it in the start, the window tool and the cleanup, and add tests that use
	a harmless child process, not Inventor. Update "The server starts Inventor as its child process". This also works in
	the developer setup, so it can ship first.
2. **Staging script.** Add `Pipelines/Scripts/Build-Release.ps1`: it publishes the server, builds the 3 bundles and
	makes the zip. Run it in the `Build` workflow. Start the published `.exe` there with `DOTNET_ROOT` set to an empty
	folder, and check `initialize` and `tools/list`.
3. **Clean VM check of the zip (no pull request).** Use the unsigned zip only on our own VMs. Record the results in
	`Docs/Research/Install-Without-Sdk.md`. Stop here if the runtime or the add-in is not as this plan says.
4. **License check (no pull request).** Do decision 2 and make the third-party notices.
5. **Signing.** Make the account and the certificate profile (the owner does this), and add the signing step.
6. **Installer.** Add the Inno Setup script with the checks above.
7. **Release workflow.** Add `release.yml`, which makes a draft release.
8. **Documentation.** Add the "Installed" setup to `Docs/Connecting-Clients.md`, `Docs/Setup-and-Usage-Guide.md` and the
	quick start of `README.md`. Move the build from source to `Docs/Development.md`. Update `Docs/Architecture.md` and
	`SECURITY.md`.
9. **Full VM test of the signed installer, then publish the first release (no pull request).** Move the decisions to
	`Docs/Architecture.md` and delete this file.

Later, only if users ask: winget, the update notice, `.mcpb`, and the install for all users.

## Open decisions for the owner

1. **Who signs, and with which name?** Recommended: Azure Artifact Signing as an individual, if the owner is in the USA or
	Canada. The name is public in each signature. This blocks step 5.
2. **Can a public download hold the `InventorApi` XML files?** They are Autodesk's documentation (3 files,
	approximately 35 MB), and this is the first time that our release would hold them. Check the license, or ask
	Autodesk. If the answer is no, `inventor_api_lookup` must read a file that the user already has, or download the
	package. This blocks the first public release, not the steps before it.
3. **Inno Setup or an MSI?** Recommended: Inno Setup. Select an MSI if an IT department needs one. Both have terms about
	commercial use, so read them first.
4. **Does the installer edit the client files?** Recommended: no, it shows the entry to copy.
5. **Can the server look for a new version on the internet?** Recommended: not in the first release. Later, only with a
	setting, off by default.
6. **Only for the current user, or for all users too?** Recommended: only the current user. An install for all users
	needs administrator rights, the add-in folder of the machine, and a change in `InventorInstallations.IsAddInDeployed`,
	which reads only the folders of the user. `SECURITY.md` says that an IT department needs it to enforce read-only.
