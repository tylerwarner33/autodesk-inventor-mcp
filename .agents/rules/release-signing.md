---
name: Release and Code Signing
description: How a release is made, how to set up SignPath and add the signing to release.yml, and what a change must not break
triggers:
  - Making or publishing a release, or pushing a release branch
  - Editing release.yml, CODE_SIGNING_POLICY.md, .signpath/ or the release notes script
  - Changing the code signing service
globs:
  - ".github/workflows/release.yml"
  - ".signpath/**"
  - "CODE_SIGNING_POLICY.md"
  - "Installer/New-ReleaseNotes.ps1"
  - "Installer/Test-Signature.ps1"
---

## Make a release

The installer is **not signed yet**, so each release is a pre-release for testing. Do not publish an unsigned installer as a
normal release: a new program that starts `Inventor.exe`, opens a named pipe and runs code looks like malware to endpoint security.

1. Do the checks in `.agents/rules/live-checks.md`, "The installer on a clean PC".
2. Push the branch `releases/v<version>` from a commit on `master`. The version must be the `<Version>` in
	`Directory.Build.props`. Ex. `git push origin origin/master:refs/heads/releases/v5.0.0`.
3. Approve the `publish` job, which waits in the environment `release`.
4. The job makes a **draft**, which only people with write access can see. Check it on the Releases page, then select Publish.
	GitHub then makes the tag `v<version>` on the commit of the branch.

If you change a draft through the API, send `tag_name` in the same request. Without it, GitHub replaces the tag of the draft with a
placeholder (`untagged-...`), and publishing then makes the wrong tag.

Each version has its own branch and its own tag. Do not push the tag yourself, and do not name a branch `v<version>`: git
cannot tell a branch and a tag with the same name apart.

If a run fails for a reason outside the code, delete the draft, if there is one, and select **Re-run failed jobs**. If the code
must change, or SignPath signs the release (its policy refuses a run that was started again), make a new version. Keep the
branch of each release: the attestation names it, and SignPath checks its name.

GitHub settings that this needs:

- Environment `release`: a required reviewer, and only the branches `releases/v*`.
- Ruleset for the branches `releases/v*`: no update, no force push and no delete, so the branch stays on the commit that was
	built. It has no bypass, also not for an admin. To delete a branch on purpose, turn off the ruleset first, and turn it on
	again after.
- Ruleset for the tags `v*`: no update, no force push and no delete, so a published version always has the same source.

## Two kinds of proof

| | SignPath signature, with origin verification | GitHub artifact attestation |
| --- | --- | --- |
| What it proves | A trusted publisher signed the file, after a check of the repository, branch, commit and run that built it | Which workflow, commit and run built the file |
| Who checks it | Windows, SmartScreen and endpoint security, with no action of the user | A person or a script, with `gh attestation verify` |
| Where the proof is | In the file (Authenticode) | Beside the file, in GitHub's attestation store |
| State | Not set up | In `release.yml`. It needs no account and no secret |

## Set up SignPath

In SignPath:

1. Add the predefined trusted build system **GitHub.com** to the organization, and link it to the project.
2. In the project, set the repository URL, and paste `.signpath/artifact-configurations/default.xml` as the default artifact
	configuration. SignPath does not read the file in the repository, so change both.
3. Make a **CI user** for this project. Its API token shows one time only. Give it no role other than submitter.
4. Make two signing policies, `test-signing` and `release-signing`, with the CI user as the submitter. For `release-signing`, set:
	- The approval process, with the owner as the approver.
	- Verify origin, with `releases/*` as the only allowed branch name.
	- A pipeline policy with `github-build-policies`: `disallow_reruns: true`, and GitHub-hosted runners only.

In GitHub:

1. Make an environment `signing`, with only the branches `releases/v*` allowed and no reviewer. The approval in SignPath is the lock.
2. In that environment, add the secret `SIGNPATH_API_TOKEN` (the token of the CI user). A repository secret would be open to
	each workflow of the repository.
3. Add the repository variable `SIGNPATH_ORGANIZATION_ID`. It is not a secret.
4. The SignPath GitHub App is necessary only for policies that read the audit log. We use none.

## Add the signing to release.yml

A new job `sign` goes between `build` and `test-installer`. The order is: build, sign, check the signatures, test the install,
attest, draft. **Attest the signed MSI, not the unsigned one**: a signature changes the bytes.

- `build` must upload the MSI alone in its own artifact, with an `id` on the step, and give the artifact id as a job output.
- `sign` needs `environment: signing`, and the permissions `actions: read` and `contents: read`.
- Pin the action to the full commit of a v3 release, as the other actions.

```yaml
- uses: signpath/github-action-submit-signing-request@<commit> # v3.x
  with:
    api-token: ${{ secrets.SIGNPATH_API_TOKEN }}
    organization-id: ${{ vars.SIGNPATH_ORGANIZATION_ID }}
    project-slug: <slug of the project>
    signing-policy-slug: release-signing
    github-artifact-id: ${{ needs.build.outputs.msi-artifact-id }}
    parameters: |
      version: "<Version>+${{ github.sha }}"
    output-artifact-directory: signed
    wait-for-completion-timeout-in-seconds: 7200
```

- A person approves each request in SignPath, and the action waits only 600 seconds by default. Give the job a longer
	`timeout-minutes` than the wait.
- `parameters` takes one `name: "value"` on each line, and the value must be a JSON string.
- Run `Installer/Test-Signature.ps1` on the result, and upload the signed MSI for the next jobs. The install test must use it,
	because SignPath makes the MSI again.
- Then remove the unsigned warnings from `New-ReleaseNotes.ps1`, `CODE_SIGNING_POLICY.md`, `Docs/Installer.md` and the README, and
	`--prerelease` and the title text from `release.yml`. Say on each release page that SignPath Foundation signs the files.

## What a change must not break

The terms of SignPath Foundation (<https://signpath.org/terms>) make these conditions. A break can end the signing.

- **No proprietary file in the installer**, and an OSI license for each component. The build stops on an Autodesk file.
- **Only our own files are signed**, with the same product name and version in each one. `Build-Installer.ps1` checks it, and
	`InstallerPackageTests` compares the names with `.signpath`.
- **GitHub-hosted runners only, and no `actions/cache`** in `release.yml`.
- **A manual approval for each release.**
- **The README has the "Code signing policy" and "Privacy" sections.** Each new connection to another system goes in the
	privacy section. Do not replace the text with the fixed sentence of the terms, which says that nothing leaves the PC
	unless the user asks: the model viewer gets a script from Autodesk, and the AI client can send results to its provider.
- **An uninstaller, and a warning before a change of the system.**
- **No feature that gets around a security measure of Windows or Inventor.** So only a person answers the iLogic security
	dialogs. See `.agents/rules/dialogs.md`, "Rules".
- Multi-factor authentication for each person with a role.

## Sources

<https://docs.signpath.io/trusted-build-systems/github>, <https://docs.signpath.io/projects>, <https://docs.signpath.io/users>,
<https://docs.signpath.io/artifact-configuration> and <https://github.com/SignPath/github-action-submit-signing-request>.
