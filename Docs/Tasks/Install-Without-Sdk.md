# Install Without the .NET SDK

Created: 2026-12-20. Updated: 2026-12-21.

Status: **the installer is built, and is not signed.** The MSI, the `register` command, the job object, the tests, the
unsigned release workflow, the code signing policy and the guide are done. See `Docs/Installer.md`, and `Docs/Architecture.md`,
"The installer". This file has only what is open: the test on a PC with Inventor, the SignPath application, and the signing.

## Goal

A user who has only Autodesk Inventor can install, connect, update and remove the MCP server. The PC has no .NET SDK,
no Node.js and no copy of this repository. The user needs no administrator rights.

## Code signing

An unsigned, new program that starts `Inventor.exe`, opens a named pipe and runs code looks like malware to endpoint
security. **Do not publish an unsigned installer as a release.** The one exception is the pre-release of step 2,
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
| Already released in the form to sign: release one unsigned MSI first | Not done: no GitHub release exists. Step 2. |
| The functions are described on the download page | Done: `Installer/New-ReleaseNotes.ps1` |
| A code signing policy on the home page (the README), with the attribution line, the team roles and a privacy statement. "Code signing policy" also on each release page, as a heading or a link | Done: `CODE_SIGNING_POLICY.md`, the README and the release notes. The attribution line says "after SignPath accepts", because it is not true before. |
| Product name and product version metadata on each signed file, the same in each build, and enforced with the file metadata restrictions of SignPath | Done in the build, which stops on a difference. Not done: the restrictions in SignPath. Step 4. |
| A build from source on CI that SignPath can verify, and a manual approval for each release | Done: `release.yml` builds from source. Not done: the approval in SignPath. Step 4. |
| An uninstaller, or uninstall instructions | Done: the MSI |
| No change to the system configuration with no warning | Done: the MSI writes only files of the user, and the last page asks before it changes a client |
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
2. Upload the finished MSI alone with `actions/upload-artifact` (v4 or later), and send the artifact id to
	`signpath/github-action-submit-signing-request`. SignPath signs our files in the MSI and then the MSI, in one request, as
	`.signpath/artifact-configurations/default.xml` says.
	- Give the parameter `version` as `<Version>+<commit>` (ex. `4.3.0+${{ github.sha }}`).
	- A person approves the request in SignPath. The action waits only 600 seconds, so set
		`wait-for-completion-timeout-in-seconds` (ex. 7200), and a longer `timeout-minutes` for the job.
3. Check the signed MSI and the files in it with `Installer/Test-Signature.ps1`. Then run `Installer/Test-Installer.ps1` with
	it on a clean runner, because SignPath makes the MSI again.
4. **Attest the signed MSI** with `actions/attest-build-provenance`. A signature changes the bytes, so an attestation of the
	unsigned file does not match the file that users download.
5. Make the draft release.

Configure SignPath to match: the artifact configuration from `.signpath`, the repository URL in the project, the allowed branches or tags in the release signing
policy, GitHub-hosted runners only, and no reruns (its `github-build-policies`). See question 2 in "What SignPath needs".

**Not used: the SignPath SLSA attestations.** SignPath can also make an SLSA provenance and a verification summary,
but its open source page does not name them as part of the free plan. The SignPath signature and the GitHub attestation are
sufficient. The findings are in `Docs/Research/Install-Without-Sdk.md`, if the decision changes.

SignPath sources (read on 2026-12-21): <https://docs.signpath.io/trusted-build-systems/github>,
<https://docs.signpath.io/origin-verification>, <https://docs.signpath.io/artifact-configuration> and
<https://github.com/SignPath/demo-github-actions>.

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

The privacy section of the README is our own text, not the fixed sentence of the SignPath terms. The fixed sentence says that
nothing goes to another system unless the user asks for it. That is not the full truth here: the model viewer panel gets its
script from Autodesk after a click on Load, and the AI client can send tool results to its provider. The terms also accept a
privacy policy, and ask for the policies of third-party services, so the section names them.

## Test on a clean PC

`Installer/Test-Installer.ps1` runs on a clean GitHub runner for each pull request. It covers the checks, the install with no
pages, the Claude Desktop entry, the change of a release, the upgrade and the uninstall, and a server that starts with no .NET.
A runner has no Inventor, no Claude Code and no desktop, so the rest needs a person. Use a Windows 11 VM with a snapshot for
each row, with no .NET, no Visual Studio and no Node.js, and a standard user.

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
- [ ] The pages of the installer: the feature tree, and the checkbox on the last page.
- [ ] Registration in Claude Code, and in Claude Desktop while it runs: the window names the problem, and Retry works. A user
	name with a space, and one with an accent (ex. `José`), also for the uninstall.
- [ ] Registration in a new Store install of Claude Desktop, before and after its first start. Record the folder of its
	`claude_desktop_config.json`: the package can also use `%LOCALAPPDATA%\Claude-Data` or its own `LocalCache`.
- [ ] Hidden start, then close stdin while Inventor still loads: no `Inventor.exe` stays.

Also test one PC with endpoint security software, with the approval of its IT department, before a public release.

## Steps

1. **Test on a PC with Inventor (no pull request).** See "Test on a clean PC". Record the results in
	`Docs/Research/Install-Without-Sdk.md`.
2. **Publish the unsigned pre-release (no pull request).** Make the environment `release` in the repository settings, with a
	required reviewer. Push the tag `v<version>`, and check and publish the draft that `release.yml` makes.
3. **Ask SignPath the three questions, then apply (no pull request).** See "What SignPath needs" and "The SignPath
	application". If SignPath refuses, use the next option in "Code signing".
4. **Sign.** Add the signing request to `release.yml` in the order of "Two kinds of proof". Copy the artifact configuration
	to SignPath, and test it first with the test-signing policy. Remove the unsigned
	warnings from `New-ReleaseNotes.ps1`, `CODE_SIGNING_POLICY.md`, `Docs/Installer.md` and the README, and `--prerelease`
	from `release.yml`.
5. **Test the signed MSI on each VM, then publish the first signed release (no pull request).** Move the decisions to
	`Docs/Architecture.md` and delete this file.

## Decisions for the owner

The first version uses the recommended answer of each one. Change it before the first signed release if you do not agree.

1. **Who signs?** SignPath Foundation, or Azure Artifact Signing if they refuse.
2. **WiX version?** 5.0.2. Read its support status, and the maintenance fee terms of version 6.
3. **Registration in the installer?** Yes, with the checkbox selected.
4. **Look for a new version on the internet?** No.
5. **An install for all users?** No. It needs administrator rights and a change in
	`InventorInstallations.IsAddInDeployed`. `SECURITY.md` says that an IT department needs it to enforce read-only.
