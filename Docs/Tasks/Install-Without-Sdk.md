# Install Without the .NET SDK

Created: 2026-12-20. Updated: 2026-12-21.

Status: **task, research continues.** This is a feature that we want, but it is not ready to implement. The draft pull
request of this document does not implement the installer. It does one preparation: the server reads the Inventor API
documentation only from the Inventor install, and ships no copy (see "The Autodesk API documentation").

## Goal

A user who has only Autodesk Inventor can install, connect, update and remove the MCP server. The PC has no .NET SDK,
no Node.js and no copy of this repository. The user needs no administrator rights.

## Recommendation

**A per-user WiX v5 MSI that holds a self-contained `win-x64` server (one `.exe`), the add-in for 2025, 2026 and 2027,
and a small registration program for the Claude apps.** Build and sign it with GitHub Actions in this repository, and
publish it on GitHub Releases. Keep `dotnet tool exec` for the people who develop the server.

An earlier prototype of this installer exists in a private repository, built for version 2.4.3 (before the rename to
`TylerWarner.InventorMcp`). It is implemented and tested on a developer PC. **Move it into this repository instead of
starting again.** "Move the prototype" below lists what changes.

### Server publish

| | 1. Self-contained | 2. Framework-dependent | 3. `dotnet tool exec` |
| --- | --- | --- | --- |
| Needs on the PC | Nothing | .NET 10 runtime | .NET 10 SDK, and a package feed |
| Only Inventor 2025.4 on the PC | Works | Fails: only .NET 8 is there | Fails |
| Size, installed (the server only) | 81 MB, with no API XML | 42 MB | 42 MB, and the SDK |
| .NET security fixes | We must release each one | Microsoft Update, or IT | The user updates the SDK |
| Job object that ends a hidden Inventor | We must add it | We must add it | From the SDK |
| Update | The installer | The installer | Automatic at the next client start |

Why not option 2: the Inventor installer does not guarantee .NET 10. Inventor 2025 and 2026 list .NET 8, and their
setup ignores a failed runtime install.

Why not option 3: the SDK is a developer tool, and `dotnet tool exec` itself is part of the SDK.

Also rejected: a .NET 10 runtime in our installer (it needs administrator rights), and trimming or Native AOT (the MCP
SDK, the JSON contract and the UI Automation interop use reflection).

The measurements are in `Docs/Research/Install-Without-Sdk.md`.

## What the prototype already does

- **One per-user MSI** (`Scope="perUser"`), no administrator rights.
- **One feature for each Inventor release** (`AddIn2025`, `AddIn2026`, `AddIn2027`), below the required feature
	`Product`. The user selects them on the feature tree page, and all are selected by default. A silent install must
	name them with `ADDLOCAL`. An upgrade keeps the selection. At least one release must stay selected.
- **Checks before it copies a file:** Inventor runs, the server runs, a development manifest exists for a selected
	release, or a bundle exists that the MSI did not install. Each check stops the install with a message.
- **A registration program** (`register` and `unregister`, for `claude-code`, `claude-desktop` or `all`). It uses the
	`claude` command for Claude Code. It edits `claude_desktop_config.json` for Claude Desktop, only when the app is
	closed and the file is valid JSON, with a backup copy and an atomic replace. It keeps an entry that starts another
	command, unless `--force`. The last page of the installer has a checkbox for it, and a silent install uses
	`REGISTERCLAUDE=1`.
- **Keeps the data folder** (logs and settings) through an upgrade and an uninstall.
- **Tests:** unit tests of the registration program, a test that `Product.wxs` has a feature for each supported release,
	and PowerShell scripts that install, upgrade, change and uninstall the real MSI.
- **Pipelines:** a build validation pipeline (tests and an unsigned MSI) and a manual release pipeline (sign our files,
	build the MSI, sign it, check the signatures).

## Move the prototype

| Prototype | This repository |
| --- | --- |
| Git submodule of this repository | The source is here. Remove the submodule. |
| Names `InventorMcp.*` | `TylerWarner.InventorMcp.*`: the bundle folder, the manifests, the server `.exe` |
| Client entry name `autodesk-inventor-mcp-server` | `tylerwarner-inventor-mcp`, so the tool permissions of a user stay |
| Data folder `%LOCALAPPDATA%\InventorMcp\` | `%LOCALAPPDATA%\TylerWarner\InventorMcp\` |
| Registry values under the name of a company | `HKCU\Software\TylerWarner\InventorMcp` |
| Manufacturer and signer: a company | The owner. See "Code signing". |
| Server as a folder, because the API lookup read `InventorApi\<year>.xml` beside it | One `.exe`. The server ships no API XML. |
| Azure DevOps pipelines with shared templates | GitHub Actions workflows (see "Build and release") |
| The signed MSI committed to the repository | A GitHub Release asset |

Do not copy text from the prototype documents without a check for private data. They name a company, an Azure
DevOps organization, a wiki and a certificate.

Keep these decisions of the prototype:

- **The development manifest checks run after `CostFinalize`**, as error actions, because a Launch condition runs
	before the user selects a feature.
- **The process checks run before `InstallValidate`.** The util extension schedules its check after
	`RemoveExistingProducts`, which is too late in an upgrade.
- **The checks of the user profile are in `Package`, not in a `Fragment`.** A property in a condition does not link a
	fragment, so WiX dropped the searches.
- **Four ICE checks are suppressed, each with a reason** (ICE38, ICE61, ICE64, ICE91). `wix build` does not run ICE
	checks, so the build script runs them.
- **The registration program is a console program**, started by `WixQuietExec64`, so a silent MSI writes its output to
	the MSI log.
- **Claude Desktop is found by its executable path**, because Claude Code is also `claude.exe`.

## The Autodesk API documentation

**Done.** The server ships no Autodesk file, in the installer or in the tool package. Inventor installs
`Autodesk.Inventor.Interop.xml` in `Bin\Public Assemblies` and `Bin` of each release, and the server reads only that
file. The interop DLL already was compile time only: the package has only a `ref/` assembly, and the add-in uses the
interop that Inventor loaded.

- The package `TylerWarner.Inventor.Api.Interop` gives the DLL and the XML to the build and the tests only. The test
	project copies the XML of each release, because CI has no Inventor.
- `inventor_api_lookup` covers only the installed releases. This is sufficient, because the server needs Inventor.
	It gives no results on a PC with no Inventor.
- The installed files of 2025, 2026 and 2027 on the test PC are the same bytes as the packages of the latest updates.
- Check on a clean VM that a normal Inventor install, with no developer tools, has the file.

## Build and release

Port the logic of the shared Azure DevOps templates into workflows of this repository. Do not call the templates.

| Template step | GitHub Actions |
| --- | --- |
| Read `Version` with MSBuild | `dotnet msbuild -getProperty:Version` |
| Test a project | `dotnet test`, as `build.yml` does today |
| Install WiX v5 and its extensions | `dotnet tool install --global wix --version 5.*`, and `wix extension add` with the same version |
| Sign files (AzureSignTool and a key vault) | The action of the signer that decision 1 selects, with OpenID Connect and no stored secret |
| Check signatures | `Get-AuthenticodeSignature`, and check the subject |
| Publish the MSI | A **draft** GitHub release with the MSI, its SHA-256 value, the changelog section and the third-party notices. A person publishes it. |
| Commit the MSI and open a pull request | Not necessary |

Workflows:

1. **`build.yml` (exists):** add the installer build and its tests, with an unsigned MSI as an artifact.
2. **`release.yml` (new):** starts from a tag `v<version>`, in a protected environment that needs an approval. Check
	that the tag is the `<Version>` in `Directory.Build.props`, test, publish the server and build the three bundles,
	sign our files, build the MSI, sign it, check the signatures, add the attestations, and make the draft release.
	The order of the signing and the attestations is in "Two kinds of proof".

Rules from the prototype:

- Sign the files before the MSI build. A file inside an MSI cannot be signed later.
- Sign only our own files. A signature on a third-party file says that we made it.
- Build the bundle with `-p:InventorBundleDir=<staging>`. Without it, the build replaces the real bundle of the
	person who builds. Do not run the `Clean` target of the add-in project.
- Build in Release. A Debug build writes a package to the local development feed.

## Code signing

An unsigned, new program that starts `Inventor.exe`, opens a named pipe and runs code looks like malware to endpoint
security. **Do not publish an unsigned installer as a release.** The one exception is the pre-release of step 6,
which SignPath needs before it accepts the project.

| Option | Publisher shown | Cost | Against |
| --- | --- | --- | --- |
| **SignPath Foundation.** Apply first | SignPath Foundation | Free for open source | They must accept the project. Each release needs a manual approval. |
| **Azure Artifact Signing.** If SignPath refuses | The owner | Approximately 10 USD each month | Individuals only in the USA and Canada |
| OV certificate from a CA | The owner | Approximately 150 to 500 USD each year | The key needs a hardware token or a cloud HSM |

- **Do not use a certificate of an employer.** The signature names that company as the publisher, the company is the
	subscriber of the certificate, and the use is outside its purpose.
- **Add GitHub artifact attestations in all cases.** See "Two kinds of proof".
- Add a timestamp, so a signature stays valid after the certificate expires.
- SmartScreen trust grows with the downloads. Tell the first users which publisher to expect.

What SignPath needs (from its terms, read on 2026-12-21; the terms page says that it is a draft, so read it again
before you apply). The state of this repository is on the right. The notes are in
`Docs/Research/Install-Without-Sdk.md`, "SignPath Foundation terms compared with the repository".

| Requirement | State |
| --- | --- |
| An OSI license for each component, with no commercial dual license | Done: MIT |
| No proprietary component in what is signed | See question 1 |
| Already released in the form to sign: release one unsigned MSI first | Not done: no GitHub release exists. Step 6. |
| The functions are described on the download page | Not done: each release page must describe the tool. Step 6. |
| A code signing policy on the home page (the README), with the attribution line, the team roles and a privacy statement. "Code signing policy" also on each release page, as a heading or a link | Not done. Keep the policy in `CODE_SIGNING_POLICY.md`, and link it from the README. See "The SignPath application". |
| Product name and product version metadata on each signed file, the same in each build, and enforced with the file metadata restrictions of SignPath | Not done: `Directory.Build.props` has no `<Product>`, so each assembly has its own name. Steps 4 and 8. |
| A build from source on CI that SignPath can verify, and a manual approval for each release | Not done: `release.yml`, steps 6 and 8 |
| An uninstaller, or uninstall instructions | Not done: the MSI, step 4 |
| No change to the system configuration with no warning | The MSI writes only per-user files, and the registration program edits client files only when the user selects it |
| MFA for each team member, on GitHub and on SignPath | Check it on both accounts before you apply |
| A team member reviews each change of a person who is not a committer | The owner reviews each pull request, Dependabot pull requests included |
| No feature that gets around a security measure of the system where it runs | See question 3 |

- **Ask them before you apply:**
	1. The build downloads the package `TylerWarner.Inventor.Api.Interop`, which holds Autodesk files but is not
		shipped. The tool needs Inventor, which is proprietary, to run. Is that accepted?
	2. How does a release that starts from a tag `v<version>` meet the branch rule of a signing policy?
	3. The server can answer the iLogic Security Alert and the iLogic Security Advisor. `DialogPolicy.cs` clicks "Run
		the rule" only when the user sets `iLogicSecurityAlert` in `DialogSettings.json` to it, and "OK" in the advisor,
		which trusts the rule from now on, only when the user sets `iLogicSecurityAdvisor` to it. The default of each is
		`Ask`, which leaves the dialog for the user. Also, `inventor_dialog_click` clicks a button of an Inventor
		dialog, and `inventor_eval_csharp` runs code in Inventor, both by request of the user's AI client. Is that
		accepted, or must the installed server remove the two settings? Describe these functions in the application.
		Do not wait for SignPath to find them.

### Two kinds of proof

Use both. They answer different questions for different readers.

| | SignPath signature, with origin verification | GitHub artifact attestation |
| --- | --- | --- |
| What it proves | A trusted publisher signed the file. Before it signs, SignPath checks that a GitHub workflow of this repository built the file: the repository, the branch, the commit and the run. | Which workflow, commit and run built the file, signed by GitHub's Sigstore instance. |
| Who checks it | Windows, SmartScreen and endpoint security, with no action of the user | A person or a script, with `gh attestation verify <file> --repo tylerwarner33/autodesk-inventor-mcp` |
| Where the proof is | In the file (Authenticode) | Beside the file, in GitHub's attestation store |
| Cost | Free for open source, after SignPath accepts the project | Free for a public repository |

The order in `release.yml`:

1. Build on GitHub-hosted runners only. SignPath requires them for open source projects, and its origin verification
	needs a build from source control with no cache from an earlier build. Do not use `actions/cache` in this workflow.
2. Upload our files with `actions/upload-artifact` (v4 or later), and send the artifact id to
	`signpath/github-action-submit-signing-request`. The SignPath GitHub connector checks that the workflow made the
	artifact. A person approves the request in SignPath.
3. Download the signed files, build the MSI, and send the MSI for signing the same way. That is a second request and a
	second approval.
4. **Attest the signed MSI** with `actions/attest-build-provenance`, after step 3. A signature changes the bytes, so an
	attestation of the unsigned file does not match the file that users download.
5. Check the signatures, then make the draft release.

Configure SignPath to match: the repository URL in the project, the allowed branches or tags in the release signing
policy, GitHub-hosted runners only, and no reruns (its `github-build-policies`). See question 2 in "What SignPath needs".

**Not used: the SignPath SLSA attestations.** SignPath can also make an SLSA provenance and a verification summary,
but its open source page does not name them as part of the free plan. The SignPath signature and the GitHub attestation are
sufficient. The findings are in `Docs/Research/Install-Without-Sdk.md`, if the decision changes.

SignPath sources (read on 2026-12-21): <https://docs.signpath.io/trusted-build-systems/github> and
<https://docs.signpath.io/origin-verification>.

## The SignPath application

Apply at <https://signpath.org/apply> after the first unsigned release exists, and after the README has the code
signing policy and the privacy statement. A project with no release and few users is usually refused, because the form
asks for its reputation. The terms give no number for the reputation, and SignPath decides with no appeal.

**Check the fields below against the form before you apply.** The form is made by a script on the page, and a fetch
of the page on 2026-12-21 did not show it. The field names come from an earlier read, not from that check.

| Field | Value |
| --- | --- |
| Project Name | `TylerWarner Inventor MCP Server`, the README title. Do not start it with "Autodesk", a trademark of Autodesk. |
| Repository URL, Homepage URL | `https://github.com/tylerwarner33/autodesk-inventor-mcp` |
| Download URL | `https://github.com/tylerwarner33/autodesk-inventor-mcp/releases`. Each release page mentions SignPath, with a link to the code signing policy. |
| Privacy Policy URL | The privacy statement in the README (ex. `...#privacy`) |
| Wikipedia URL | Empty |
| Tagline | An MCP server that lets AI assistants read and change a live Autodesk Inventor session. |
| Category | AI Tools |
| Description | See below. |
| Reputation | Only facts: the release history in `CHANGELOG.md`, the CI on each pull request, the downloads of the releases, and links to public posts about the tool. Write a post before you apply if there is none. |
| Maintainer Type | Individual maintainer(s) |
| Build System | GitHub Actions |
| Name, Email | The owner and a personal address. The project has no company sponsor. |
| Company Name | **Empty.** The project is personal. An employer here connects the employer to the project. |
| Primary Discovery Channel | AI / LLM tools |

Description:

> TylerWarner Inventor MCP Server connects AI assistants, such as Claude, to Autodesk Inventor on the user's own PC
> through the Model Context Protocol. An Inventor add-in runs the requests on Inventor's main thread, and the server
> gives tools to read and change models, drawings, parameters and iLogic rules, and to look up the Inventor API. It runs
> only on the local machine and needs no cloud service.

The privacy statement must say what the server sends: nothing, unless the user sets `OTEL_EXPORTER_OTLP_ENDPOINT`. Then
it sends traces and metrics only to that endpoint (see `Docs/Architecture.md`, the telemetry section).

- **Use the privacy sentence of the SignPath terms, word for word.** The terms accept that sentence in place of a
	privacy policy: the program sends no information to other networked systems, unless the user or the person who
	installs or operates it asks for it. The OpenTelemetry export fits it, because the user sets the endpoint. Then add
	one sentence about `OTEL_EXPORTER_OTLP_ENDPOINT`.
- The terms require a privacy policy shown during the install, and an install option to turn the function off, only
	for data sent to a system that the user did not specify. The server sends none, so the MSI needs neither.
- The terms also ask for the privacy policies of third-party components or services that affect the users. The
	server uses none. Inventor and the AI client are the user's own programs, with their own policies.

The README sections to add. Copy the attribution line and the privacy sentence from the SignPath terms when you add
them, because the terms can change:

```markdown
## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

- Authors: the owner.
- Reviewers: the owner reviews each pull request of a contributor or of Dependabot.
- Approvers: the owner approves each signing request.

## Privacy

<The privacy sentence of the SignPath terms.> If the user sets OTEL_EXPORTER_OTLP_ENDPOINT, the server sends traces
and metrics only to that endpoint.
```

The roles are the three of the terms: authors change the source with no review, reviewers review each change of a
person who is not a committer, and approvers approve each signing request. A role can link to a GitHub permission
group in place of names.

## Process lifetime

| Event | `dotnet tool exec` today | Server that runs directly, with no change |
| --- | --- | --- |
| The client closes stdin, or the client process ends | `HiddenInventorCleanup` closes a hidden Inventor | The same |
| The client ends the server process by force | The job of the SDK ends each Inventor that the server started | **A hidden Inventor stays, and no user can see it** |
| The client ends the process tree by force | Each child ends | The same |

Add a job object for each hidden Inventor (ex. `HiddenInventorJob` in `Services/`), with
`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`. Only the server holds the handle, and the handle is not inheritable. Never put the
server itself in a job.

| State of the Inventor | Job | When the server is ended by force |
| --- | --- | --- |
| Hidden | Kill flag on | Inventor ends. Unsaved changes are lost, as today. |
| Started hidden, then shown with `inventor_window` | Kill flag off, before the window shows | Inventor stays |
| Hidden again | Kill flag on, after the window hides | Inventor ends |
| Started with a window, or opened by the user | No job | Inventor stays |

- Assign the job in `StartAsync` in `InventorTool.Start.cs`, just after the start. Accept the gap of some milliseconds.
- If the assignment fails, log a warning and continue.
- **The normal end needs a change too.** `CloseHiddenAsync` lets a hidden Inventor with unsaved changes stay, visible.
	Turn the flag off when the cleanup leaves an Inventor open, fails, or reaches its time limit. If not, the job ends
	that Inventor when the server exits, and the work is lost.
- Keep the process start as it is: `Process.Start`, with no assigned parent.

## Client configuration

The registration program makes the entries for Claude Code and Claude Desktop. Add an "Installed" setup to
`Docs/Connecting-Clients.md` for the other clients, with no arguments and no `DOTNET_*` variables:

```json
"tylerwarner-inventor-mcp": {
	"type": "stdio",
	"command": "${env:LOCALAPPDATA}\\Programs\\TylerWarner\\InventorMcp\\Server\\TylerWarner.InventorMcp.Server.exe"
}
```

- Visual Studio Code expands `${env:LOCALAPPDATA}`. Claude Desktop and Visual Studio need the absolute path.
- A user of the developer setup replaces the entry. Two entries start two servers.
- Later, for Claude Desktop only: an `.mcpb` bundle. It does not install the add-in, so it does not replace the MSI.

## Test on a clean PC

The prototype passed its install, upgrade and uninstall phases and its process stop tests on a developer PC. It did
not run on a clean VM. Use a Windows 11 VM with a snapshot for each row, with no .NET, no Visual Studio and no Node.js,
and a standard user.

| VM | What it proves |
| --- | --- |
| Windows only, no Inventor | The server starts, lists its tools, and `inventor_start` gives a clear error |
| Inventor 2025.4 | .NET 8 only: the server and the `net8.0` add-in work together |
| Inventor 2026.4 or 2025.5 | The loader selects the `net10.0` add-in |
| Inventor 2027 | The add-in with no loader |

On each VM, first record the runtimes that the Inventor installer brought, and check that
`Bin\Public Assemblies\Autodesk.Inventor.Interop.xml` exists. Then:

- [ ] The MSI installs with no administrator prompt. Record what SmartScreen and Microsoft Defender show.
- [ ] Inventor loads the add-in one time, and `addin.log` says that the bridge started.
- [ ] `claude mcp list` shows the server as connected, and Claude Desktop shows it as running.
- [ ] `inventor_session`, `inventor_eval_csharp`, `inventor_api_lookup`, `inventor_test_copy` and the panel work.
- [ ] Hidden start, then: close stdin, end only the server by force, and end the client by force. No `Inventor.exe`
	stays.
- [ ] Hidden start, unsaved change, then close stdin: Inventor shows its window and stays with the change.
- [ ] The rest of the prototype test list: registration with each app and with neither, an existing entry, an invalid
	Claude Desktop file, upgrade, silent install, uninstall, and a user name with a space.

Also test one PC with endpoint security software, with the approval of its IT department, before a public release.

## Steps

Each step is one pull request, unless it says otherwise.

1. **API documentation from the Inventor install.** Done in the pull request of this plan, with unit tests and a
	check of a published single-file server.
2. **Research (no pull request).** Make the decisions below. Ask SignPath the three questions in "What SignPath
	needs". Apply later, in step 7.
3. **Job object.** Add `HiddenInventorJob` with tests that use a harmless child process, not Inventor. It also works in
	the developer setup, so it can ship first.
4. **Move the prototype.** Add the WiX source, the registration program, the build script and their tests, with the
	changes in "Move the prototype". Add the installer build to `build.yml`. Set `<Product>` in
	`Directory.Build.props` to `TylerWarner Inventor MCP Server`, so each of our files has the same product name and the
	`<Version>` as its product version. Add a test that reads them from each file of the staged output.
5. **Clean VM check of the unsigned MSI (no pull request).** Record the results in `Docs/Research/Install-Without-Sdk.md`.
6. **Code signing policy and the unsigned pre-release.** Add `CODE_SIGNING_POLICY.md` and the README sections of "The
	SignPath application". Add `release.yml` with no signing step, and publish one GitHub pre-release of the unsigned
	MSI, marked as unsigned and for testing. SignPath accepts only software that is already released.
7. **Apply to SignPath (no pull request).** After the answers to the three questions, apply with the values in "The
	SignPath application".
8. **Signing.** After SignPath accepts the project, add the signing and attestation steps to `release.yml` in the order
	of "Two kinds of proof". In SignPath, enforce the product name and the product version with its file metadata
	restrictions. If SignPath refuses, use the next option in "Code signing".
9. **Documentation.** Add the "Installed" setup to `Docs/Connecting-Clients.md`, `Docs/Setup-and-Usage-Guide.md` and the
	quick start of `README.md`. Update `Docs/Architecture.md` and `SECURITY.md`.
10. **Full VM test of the signed MSI, then publish the first signed release (no pull request).** Move the decisions to
	`Docs/Architecture.md` and delete this file.

## Open decisions for the owner

1. **Who signs?** Recommended: apply to SignPath Foundation, and use Azure Artifact Signing if they refuse.
2. **WiX v5, v6 or later?** The prototype uses v5. Read the support status of v5, and the terms of the maintenance fee
	of v6, which applies when a release makes revenue.
3. **Does the registration program stay in the first release?** Recommended: yes, as the prototype has it, with the
	checkbox selected. It is tested, and the Claude Desktop file edit has strict rules.
4. **Can the server look for a new version on the internet?** Recommended: not in the first release.
5. **Only for the current user, or for all users too?** Recommended: only the current user. An install for all users
	needs administrator rights and a change in `InventorInstallations.IsAddInDeployed`. `SECURITY.md` says that an IT
	department needs it to enforce read-only.
