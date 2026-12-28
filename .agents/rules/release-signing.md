---
name: Release and Code Signing
description: How a release is made, what proves where it came from, and what a change must not break
triggers:
  - Making or publishing a release, or pushing a release branch
  - Editing release.yml or the release notes script
  - Adding code signing
globs:
  - ".github/workflows/release.yml"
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
must change, make a new version. Keep the branch of each release: the attestation names it.

GitHub settings that this needs:

- Environment `release`: a required reviewer, and only the branches `releases/v*`.
- Ruleset for the branches `releases/v*`: no update, no force push and no delete, so the branch stays on the commit that was
	built. It has no bypass, also not for an admin. To delete a branch on purpose, turn off the ruleset first, and turn it on
	again after.
- Ruleset for the tags `v*`: no update, no force push and no delete, so a published version always has the same source.

## What proves where a release came from

The GitHub artifact attestation in `release.yml` names the workflow, the commit and the run that built the file. It needs no account
and no secret. A person checks it with `gh attestation verify`.

It is not a code signature: Windows, SmartScreen and endpoint security do not read it. If you add a signature, sign before the
attestation, because a signature changes the bytes. `Installer/Test-Signature.ps1` checks the signatures of an MSI and of our files
in it.

## What a change must not break

- **No proprietary file in the installer.** The build stops on an Autodesk file.
- **The same product name and version in each of our files.** `Build-Installer.ps1` checks it, so no file of an earlier build gets in.
- **GitHub-hosted runners only, and no `actions/cache`** in `release.yml`. Another workflow can write to a cache.
- **A manual approval for each release.**
- **The README has the "Privacy" section.** Each new connection to another system goes in it.
