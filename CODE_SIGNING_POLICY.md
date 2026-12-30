# Code signing policy

> [!NOTE]
> The releases are **not signed yet**. Each installer is an unsigned pre-release for testing, until
> SignPath Foundation accepts the project. The rest of this page applies to the signed releases.

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

## Check a file

Windows shows the signature in the file's **Properties > Digital Signatures**, with the name **SignPath Foundation**.
To see that GitHub built the file from this repository, signed or not:

```powershell
gh attestation verify <file>.msi --repo tylerwarner33/autodesk-inventor-mcp
```

## Report a problem

If a file has a wrong or missing signature, or does something that it should not,
**[open a private report](https://github.com/tylerwarner33/autodesk-inventor-mcp/security/advisories/new)**. Only the maintainer
can read it, and you need a GitHub account. Give the file name, where you got the file, and its hash (`Get-FileHash <file>`).

## What is signed

- The installer, and our own files in it (`TylerWarner.*`). Third-party files keep the signature of their publisher, or have
	none. The installer has no Autodesk file.
- Only files that GitHub Actions builds from a release branch of this repository.

## Who is responsible

**Author, reviewer and approver:** [Tyler Warner](https://github.com/tylerwarner33), who reviews each change from another
person, and approves each signing request by hand. Each account with a role uses multi-factor authentication.

## Privacy

See [Privacy](README.md#privacy).
