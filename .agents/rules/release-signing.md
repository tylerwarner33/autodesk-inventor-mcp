---
name: Release and Code Signing
description: How a release is made, what proves where it came from, and what a change must not break
triggers:
  - Making or publishing a release, or pushing a release branch
  - Editing Release.yml or the release notes script
  - Adding code signing
globs:
  - ".github/workflows/Release.yml"
  - "Installer/New-ReleaseNotes.ps1"
  - "Installer/Build-Package.ps1"
  - "Installer/Test-Package.ps1"
  - "Installer/Test-Signature.ps1"
---

## Make a release

A release is the package `TylerWarner.Inventor.Mcp` on nuget.org, and a GitHub release with a copy of it and the MSI.

**A version on nuget.org can be hidden, but not deleted or replaced.** So test everything before you start a release. For a test version, use
a local feed: `pwsh Installer/Build-Package.ps1 -PackageVersion <version>`, then the `install` command with `--source <folder>`.

1. Do the checks in `.agents/rules/live-checks.md`, "The install command on a PC with Inventor". After a
	change of the installer, also do those in "The installer on a clean PC".
2. On GitHub, select Actions, Release, **Run workflow**. Keep the branch `master`, and select **Official Release?**.
	It releases the `<Version>` in `Directory.Build.props`.
	**This publishes the package, the MSI and the GitHub release**, when the build and the tests pass. No approval comes after it.
3. Read the release on the Releases page. The notes come from `CHANGELOG.md`, and you can edit them there. GitHub makes the tag
	`v<version>` on the commit of the run.
4. After nuget.org lists the package (some minutes), run the `install` command from the guide on one PC.

To release a commit of `master` that is not the newest, push the branch `releases/v<version>` instead. The version must be the
`<Version>` of that commit. Ex. `git push origin <commit>:refs/heads/releases/v5.1.0`. It also publishes with no approval.

### Test with a prerelease

Use it before the first release, and after a change to the workflow. It publishes to the public nuget.org, but no one gets a
prerelease who does not ask for one.

1. On GitHub, select Actions, Release, **Run workflow**, and change nothing in the form. The workflow publishes the next free number
	(ex. `<version>-preview.2` after `<version>-preview.1`). `<Version>` and `CHANGELOG.md` do not change. A prerelease can
	come from any branch, but GitHub shows the button only when `master` has the workflow. Start the next one only after nuget.org
	lists the last one, or it gets the same number and stops.
2. After nuget.org lists the package, test it: `dotnet tool exec TylerWarner.Inventor.Mcp@<version>-preview.<number> install`.
3. Unlist the version by hand on nuget.org (Manage package, Listing). The workflow cannot do it, because its policy has no scope for
	it. The exact version can still be installed, and its number stays used.

The workflow also publishes a prerelease on GitHub, with the tag `v<version>-preview.<number>`. Keep it: it shows the source of a version
that stays on nuget.org, and the ruleset blocks the delete of the tag. It never becomes the "Latest" release.

Do not push a branch `releases/v<version>-preview.<number>`: the workflow refuses it, and the ruleset then keeps the branch.

### Facts about a release

The MSI includes the .NET runtime of the SDK that built it. Make a release after a security fix of .NET 10.

If you change a draft through the API, send `tag_name` in the same request. Without it, GitHub replaces the tag of the draft with a
placeholder (`untagged-...`), and publishing then makes the wrong tag.

Each version has its own tag. Do not push the tag yourself, and do not name a branch `v<version>`: git
cannot tell a branch and a tag with the same name apart.

If a run fails for a reason outside the code, delete the draft, if there is one, and select **Re-run failed jobs**. The push skips a
version that nuget.org already has. If the code must change, make a new version. Keep a release branch: the attestation
names it.

If a published version is bad, unlist it on nuget.org, and release a new version. `install` then installs the new one.

GitHub settings that this needs:

- Repository variable `NUGET_USER`: the profile name on nuget.org (not the email address).
- Ruleset for the branches `releases/v*`: no update, no force push and no delete, so the branch stays on the commit that was
	built. It has no bypass, also not for an admin. To delete a branch on purpose, turn off the ruleset first, and turn it on
	again after.
- Ruleset for the tags `v*`: no update, no force push and no delete, so a published version always has the same source.

nuget.org needs one **Trusted Publishing** policy (your user name, Trusted Publishing), so GitHub stores no key:

| Field | Value |
| --- | --- |
| Policy name | `TylerWarner.Inventor.Mcp Release` |
| Package owner | `TylerWarner`, which has the reserved prefix `TylerWarner.` |
| Scope | Push new packages and package versions, because the first release makes a new package. No unlist scope: a person unlists a version by hand |
| Glob pattern | `TylerWarner.Inventor.Mcp` |
| Publisher | GitHub Actions |
| Repository owner | `tylerwarner33` |
| Repository | `autodesk-inventor-mcp` |
| Workflow file | `Release.yml` |
| Environment | Empty. The workflow uses no GitHub environment |

## What proves where a release came from

The GitHub artifact attestation in `Release.yml` names the workflow, the commit and the run that built the file. It needs no account
and no secret. A person checks it with `gh attestation verify`. It is valid for the file of the GitHub release only: nuget.org adds its own
signature, which changes the file.

It is not a code signature: Windows, SmartScreen and endpoint security do not read it. If you add a signature, sign before the
attestation, because a signature changes the bytes. `Installer/Test-Signature.ps1` checks the signatures of an MSI and of our files
in it.

## What a change must not break

- **No proprietary file in the package or the MSI.** Each build script stops on an Autodesk file.
- **The same product name and version in each of our files.** `Build-Installer.ps1` checks it, so no file of an earlier build gets in.
- **GitHub-hosted runners only, and no `actions/cache`** in `Release.yml`. Another workflow can write to a cache.
- **Each test runs before the `publish` job.** No person approves the job, so a failed test is the only stop.
- **The package holds the add-in.** `Build-Package.ps1` compares it with the staging folder.
- **`PRIVACY.md` lists each connection to another system.** Add a new connection to it. The README has a summary with a link.
