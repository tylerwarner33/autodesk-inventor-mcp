---
name: Release and Code Signing
description: How a release is made and signed, how to set up Azure Artifact Signing, and what a change must not break
triggers:
  - Making or publishing a release, or pushing a release branch
  - Editing release.yml, the release notes script or the signature check
  - Changing the code signing service
globs:
  - ".github/workflows/release.yml"
  - "Installer/New-ReleaseNotes.ps1"
  - "Installer/Test-Signature.ps1"
---

## Make a release

Do not publish an unsigned installer: a new program that starts `Inventor.exe`, opens a named pipe and runs code looks like
malware to endpoint security. The release workflow has no path that makes one.

1. Do the checks in `.agents/rules/live-checks.md`, "The installer on a clean PC".
2. Push the branch `releases/v<version>` from a commit on `master`. The version must be the `<Version>` in
	`Directory.Build.props`. Ex. `git push origin origin/master:refs/heads/releases/v5.0.0`.
3. Approve the `sign` job, which waits in the environment `release`. This is the only approval, and it lets the workflow sign.
4. The last job makes a **draft**, which only people with write access can see. Check it on the Releases page, then select
	Publish. GitHub then makes the tag `v<version>` on the commit of the branch.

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

## Two kinds of proof

| | Signature | GitHub artifact attestation |
| --- | --- | --- |
| What it proves | Who published the file, and that nobody changed it | Which workflow, commit and run built the file |
| Who checks it | Windows, SmartScreen and endpoint security, with no action of the user | A person or a script, with `gh attestation verify` |
| Where the proof is | In the file (Authenticode) | Beside the file, in GitHub's attestation store |

A signature does not remove the SmartScreen warning at once. SmartScreen gives a reputation to the publisher and to each file, and
a new publisher starts with none. An EV certificate does not change this.

## Set up Azure Artifact Signing

In Azure, with a paid subscription (a free, trial or sponsored one is refused):

1. Register the resource provider `Microsoft.CodeSigning`, and make an Artifact Signing account. Its region gives the endpoint.
2. Give yourself the role **Artifact Signing Identity Verifier**, and make a **Public** identity validation. For a person, the
	billing account must have the type Individual, and its name and address must match the government ID.
3. Make a certificate profile of the type **Public Trust** from that identity. Do not include the street address or the postal
	code: each user can read the certificate.
4. Make an app registration in Microsoft Entra ID, with no secret and no certificate.
5. Give it the role **Artifact Signing Certificate Profile Signer** on the certificate profile only, not on the account or the
	subscription.
6. Give it one federated credential: issuer `https://token.actions.githubusercontent.com`, audience `api://AzureADTokenExchange`,
	and the subject `<prefix>:environment:release`. Read the prefix with the command below. It holds the ID numbers of the owner and
	the repository, so the subject without numbers in most examples does not match.

```powershell
gh api repos/tylerwarner33/autodesk-inventor-mcp/actions/oidc/customization/sub --jq .sub_claim_prefix
```

In GitHub, in the environment `release` and not in the repository, so no other workflow can read them:

| Kind | Name | Value |
| --- | --- | --- |
| Secret | `AZURE_CLIENT_ID` | The application (client) ID of the app registration |
| Secret | `AZURE_TENANT_ID` | The directory (tenant) ID |
| Variable | `SIGNING_ENDPOINT` | The endpoint of the region (ex. `https://eus.codesigning.azure.net`). Another region gives error 403 |
| Variable | `SIGNING_ACCOUNT` | The name of the Artifact Signing account |
| Variable | `SIGNING_PROFILE` | The name of the certificate profile |
| Variable | `SIGNING_PUBLISHER` | The exact name (CN) in the certificate |

The logs of this repository are public, so they show the variables. None of the 6 values is a password: GitHub signs in with a
token that it makes for each run.

## What a change must not break

- **The files are signed before the MSI is built, and the MSI after.** A signature on the MSI only does not cover a file after the
	install.
- **Attest and test the signed MSI.** A signature changes the bytes.
- **Each signature has a timestamp.** The certificates are valid for 3 days, so a file with no timestamp stops being valid after
	that. `Installer/Test-Signature.ps1` checks it.
- **Only the `sign` job can sign.** It is the only job with the environment `release`. Do not run the build, the tests or a script of a
	package in it.
- **No cache in `release.yml`**, also not in the signing action, which has one by default. Another workflow can write to a cache.
- **Do not compare the thumbprint of the certificate.** It changes each day. Compare the publisher.
- **Only our own files are signed** (`TylerWarner.*`), and no Autodesk file is in the installer. `Build-Installer.ps1` checks both the
	version of our files and the Autodesk files.
- **A manual approval for each release.** Microsoft can revoke the certificate when a signed file is harmful.

## Sources

<https://learn.microsoft.com/azure/artifact-signing/quickstart>, <https://learn.microsoft.com/azure/artifact-signing/faq>,
<https://learn.microsoft.com/azure/artifact-signing/concept-certificate-management>,
<https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation> and
<https://github.com/Azure/artifact-signing-action>.
