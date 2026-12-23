---
name: Release and Code Signing
description: How a release is made, how to add the SignPath signing to it, what SignPath needs, and the application
triggers:
  - Making or publishing a release, or pushing a version tag
  - Editing release.yml, CODE_SIGNING_POLICY.md, .signpath/ or the release notes script
  - Applying to SignPath, or choosing or changing the code signing service
globs:
  - ".github/workflows/release.yml"
  - ".signpath/**"
  - "CODE_SIGNING_POLICY.md"
  - "Installer/New-ReleaseNotes.ps1"
  - "Installer/Test-Signature.ps1"
---

## State

The installer is built and tested on CI, and is **not signed**. The owner decides each step below. When a step is done, change
this file, and move a changed decision to `Docs/Architecture.md`, "The installer".

1. **Test on a PC with Inventor.** `.agents/rules/live-checks.md`, "The installer on a clean PC".
2. **Publish the unsigned pre-release.** Push the tag `v<version>` of a commit on `master`. Approve the `publish` job, which
	waits in the environment `release`. Then check and publish the draft.
3. **Ask SignPath the three questions, then apply.** See below. If SignPath refuses, use the next service in the table.
4. **Sign.** Add the signing request to `release.yml`, in the order of "The order in release.yml". Copy the artifact
	configuration to SignPath, and test it first with the test-signing policy. Remove the unsigned warnings from
	`New-ReleaseNotes.ps1`, `CODE_SIGNING_POLICY.md`, `Docs/Installer.md` and the README, and `--prerelease` from `release.yml`.
5. **Do the clean PC checks again with the signed MSI**, then publish the first signed release.

## Who signs

An unsigned, new program that starts `Inventor.exe`, opens a named pipe and runs code looks like malware to endpoint security.
**Do not publish an unsigned installer as a normal release.** The pre-release of step 2 is the one exception, because SignPath
needs it before it accepts the project.

| Service | Publisher shown | Cost | Against |
| --- | --- | --- | --- |
| **SignPath Foundation.** Apply first | SignPath Foundation | Free for open source | They must accept the project. Each release needs a manual approval |
| **Azure Artifact Signing.** If SignPath refuses | The owner | Approximately 10 USD each month | Individuals only in the USA and Canada. No immediate SmartScreen trust |
| OV certificate from a CA | The owner | Approximately 150 to 500 USD each year | The key needs a hardware token or a cloud HSM |

- Read the prices and the terms again before you choose. They were read in December 2026.
- **Do not use a certificate of an employer.** The signature names that company as the publisher, and the use is outside the
	purpose of the certificate.
- Add a timestamp, so a signature stays valid after the certificate expires.
- SmartScreen trust grows with the downloads. Tell the first users which publisher to expect.

## Two kinds of proof

Use both. They answer different questions for different readers.

| | SignPath signature, with origin verification | GitHub artifact attestation |
| --- | --- | --- |
| What it proves | A trusted publisher signed the file, after a check of the repository, branch, commit and run that built it | Which workflow, commit and run built the file |
| Who checks it | Windows, SmartScreen and endpoint security, with no action of the user | A person or a script, with `gh attestation verify` |
| Where the proof is | In the file (Authenticode) | Beside the file, in GitHub's attestation store |

SignPath can also make SLSA attestations. Not used: its open source page does not name them as part of the free plan, and the
MSI would go in a ZIP. See <https://docs.signpath.io/artifact-configuration/attestations>.

## The order in release.yml

1. Build on GitHub-hosted runners only, with no `actions/cache`. The origin verification of SignPath needs both.
2. Upload the finished MSI alone with `actions/upload-artifact`, and send the artifact id to
	`signpath/github-action-submit-signing-request`. SignPath signs our files in the MSI and then the MSI, in one request, as
	`.signpath/artifact-configurations/default.xml` says.
	- Give the parameter `version` as `<Version>+<commit>` (ex. `4.3.0+${{ github.sha }}`).
	- A person approves the request in SignPath, and the action waits only 600 seconds. Set
		`wait-for-completion-timeout-in-seconds` (ex. 7200), and a longer `timeout-minutes` for the job.
3. Check the signed MSI and the files in it with `Installer/Test-Signature.ps1`. Then run `Installer/Test-Installer.ps1` with
	it, because SignPath makes the MSI again.
4. **Attest the signed MSI, not the unsigned one.** A signature changes the bytes, so an attestation of the unsigned file does
	not match the file that users download.
5. Make the draft release.

In SignPath, set: the artifact configuration (SignPath keeps its own copy, so change both), the repository URL, the allowed
branches or tags of the release signing policy, the file metadata restrictions, GitHub-hosted runners only, and no reruns.

Sources: <https://docs.signpath.io/trusted-build-systems/github>, <https://docs.signpath.io/origin-verification>,
<https://docs.signpath.io/artifact-configuration> and <https://github.com/SignPath/demo-github-actions>.

## What SignPath needs

From <https://signpath.org/terms>. The page says that it is a draft, so read it again before you apply.

| Requirement | State |
| --- | --- |
| An OSI license for each component, with no commercial dual license | Done: MIT |
| No proprietary component in what is signed | See question 1 |
| Already released in the form to sign | Not done: step 2 |
| The functions are described on the download page | Done: `Installer/New-ReleaseNotes.ps1` |
| A code signing policy on the home page and on each release page, with the attribution line, the roles and a privacy statement | Done. The attribution line says "after SignPath accepts", because it is not true before |
| The same product name and version metadata on each signed file | Done in the build, which stops on a difference. Not done: the restrictions in SignPath |
| A build from source on CI, and a manual approval for each release | Done: the build. Not done: the approval in SignPath |
| An uninstaller, and no change to the system with no warning | Done: the MSI |
| MFA for each team member, on GitHub and on SignPath | Check both accounts before you apply |
| A team member reviews each change of a person who is not a committer | The owner reviews each pull request, Dependabot included |
| No feature that gets around a security measure of the system where it runs | See question 3 |

Unsigned third-party files can be in a signed MSI. SignPath can later require a signature on each file, or an SBOM.

**Ask them before you apply:**

1. The build downloads the package `TylerWarner.Inventor.Api.Interop`, which holds Autodesk files but is not shipped. The tool
	needs Inventor, which is proprietary, to run. Is that accepted?
2. How does a release that starts from a tag `v<version>` meet the branch rule of a signing policy?
3. The server can answer the iLogic Security Alert ("Run the rule") and the iLogic Security Advisor ("OK", which trusts the rule
	from then on), but only when the user sets `iLogicSecurityAlert` or `iLogicSecurityAdvisor` in `DialogSettings.json`. The
	default of each is `Ask`. Also, `inventor_dialog_click` clicks a button of an Inventor dialog, and `inventor_eval_csharp`
	runs code in Inventor, both by request of the user's AI client. Is that accepted, or must the installed server remove the two
	settings? Describe these functions in the application. Do not wait for SignPath to find them.

## The SignPath application

Apply at <https://signpath.org/apply> after the first unsigned release exists. The form asks for the reputation of the project,
and SignPath can refuse with no appeal. **Compare these fields with the form first.** They were not checked against it.

| Field | Value |
| --- | --- |
| Project Name | `TylerWarner Inventor MCP Server`. Do not start it with "Autodesk", a trademark of Autodesk |
| Repository URL, Homepage URL | `https://github.com/tylerwarner33/autodesk-inventor-mcp` |
| Download URL | The `/releases` page of the repository |
| Privacy Policy URL | The privacy section of the README (`#privacy`) |
| Wikipedia URL | Empty |
| Tagline | An MCP server that lets AI assistants read and change a live Autodesk Inventor session. |
| Category | AI Tools |
| Description | See below |
| Reputation | Only facts: `CHANGELOG.md`, the CI on each pull request, the downloads, and links to public posts about the tool. Write a post first if there is none |
| Maintainer Type | Individual maintainer(s) |
| Build System | GitHub Actions |
| Name, Email | The owner and a personal address |
| Company Name | **Empty.** The project is personal and has no company sponsor |
| Primary Discovery Channel | AI / LLM tools |

Description:

> TylerWarner Inventor MCP Server connects AI assistants, such as Claude, to Autodesk Inventor on the user's own PC
> through the Model Context Protocol. An Inventor add-in runs the requests on Inventor's main thread, and the server
> gives tools to read and change models, drawings, parameters and iLogic rules, and to look up the Inventor API. It runs
> only on the local machine and needs no cloud service.

**Keep our own privacy text in the README.** The SignPath terms offer a fixed sentence, which says that nothing goes to another
system unless the user asks for it. That is not the full truth here: the model viewer gets its script from Autodesk after a click
on Load, and the AI client can send tool results to its provider.
