# Code signing policy

**Status: the releases are not signed yet.** The project will apply to SignPath Foundation. Until then, each installer on
the release page is an unsigned pre-release for testing.

After SignPath Foundation accepts the project, this applies to each signed release:

> Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

## Roles

| Role | Who | What |
| --- | --- | --- |
| Author | [Tyler Warner](https://github.com/tylerwarner33) | Can change the source with no review by another person |
| Reviewer | [Tyler Warner](https://github.com/tylerwarner33) | Reviews each pull request of a contributor or of Dependabot before the merge |
| Approver | [Tyler Warner](https://github.com/tylerwarner33) | Approves each signing request by hand |

Each person with a role uses multi-factor authentication for GitHub and for SignPath.

## What is signed

- Only files that `.github/workflows/release.yml` builds from a version tag of this repository, on a GitHub-hosted runner.
- Our own files (`TylerWarner.*.exe` and `TylerWarner.*.dll`) and the installer that holds them. Third-party files in the
	installer keep the signature of their publisher, or have none. `THIRD-PARTY-NOTICES.txt` in the installer lists the
	packages.
- Each signed file has the product name `TylerWarner Inventor MCP Server` and the version of the release.
	`Installer/Build-Installer.ps1` stops when a file does not. SignPath checks them again before it signs, with
	`.signpath/artifact-configurations/default.xml`.
- The installer holds no Autodesk file.

## Check a release

Each installer has a GitHub attestation, which proves the workflow and the commit that built it:

```powershell
gh attestation verify <file>.msi --repo tylerwarner33/autodesk-inventor-mcp
```

## Privacy

See [Privacy](README.md#privacy) in the README.

## Report a problem

Report a signed file that looks wrong as `SECURITY.md` says.
