# Install Without the .NET SDK: Checks

Measured on 2026-12-20, on a developer PC, with the code of version 4.0.0. The plan that uses these results is
`Docs/Tasks/Install-Without-Sdk.md`. No check ran on a clean PC, and no check started Inventor.

## Publish options

Server, `-c Release`, `win-x64`:

| Publish | Files | Installed | Compressed (`tar.gz`) | Time to the `initialize` result, one run |
| --- | --- | --- | --- | --- |
| Self-contained folder | 239 | 119 MB | 41 MB | 0.50 s |
| Self-contained, `PublishSingleFile` | 4 | 111 MB | 37 MB | 0.58 s |
| Framework-dependent | 54 | 42 MB | 6 MB | 0.47 s, with .NET 10 available |

- The 3 `InventorApi` XML files are approximately 35 MB of each installed size.
- Each self-contained server ran with `DOTNET_ROOT` set to an empty folder and a `PATH` of only the Windows folders.
	It listed 37 tools, answered `inventor_api_lookup`, and ended with code 0 when stdin closed.
- The framework-dependent server in the same conditions ended at once with "You must install .NET to run this
	application" on stderr. Its `runtimeconfig.json` needs only `Microsoft.NETCore.App` 10.0.0.
- The self-contained server held .NET 10.0.15, while .NET 10.0.16 was also on the PC. The SDK of the build selects the
	version, not the newest runtime.
- In the self-contained folder, 16 of 234 `.dll` and `.exe` files had no signature: ours, and those of the MCP SDK,
	OpenTelemetry, Serilog and the UI Automation interop.

The add-in bundle built to another folder with `-p:InventorBundleDir=<folder>` and no change to the project. The 2025
part is 40 MB (2 runtimes), and the 2027 part is 19 MB. 2026 was not built in this check.

## The API documentation that Inventor installs

Checked on 2026-12-21, on the same developer PC, with Inventor 2025, 2026 and 2027 installed:

- Each release has `Autodesk.Inventor.Interop.xml` in `Bin` and in `Bin\Public Assemblies`, beside the interop DLL.
- Each file is the same bytes as the file in `TylerWarner.Inventor.Api.Interop` 2025.5.0, 2026.4.1 and 2027.2.0: 34,803,
	34,889 and 35,588 members. The 2025 file has a 2024 date while its DLL has a 2025 date, so an update does not change it.
- A self-contained single-file server, published with `-p:BundleInventorApiDocumentation=false`, is one file of 81 MB
	with no XML. With `DOTNET_ROOT` set to an empty folder, `inventor_api_lookup` answered for each release, and its log
	named the file in `Bin\Public Assemblies` of each release. `DWGUnderlays` was found for 2025 and 2027 and not for
	2026, the same as the installed files.
- After the bundled copy was removed from the server (the flag no longer exists), a framework-dependent Release build
	gave the same results for the same 6 lookups.
- The PC has developer tools, so a clean VM must confirm that a normal Inventor install has the file.

## The MSI

Measured on 2026-12-21 with a build of this change, on a developer PC (its number was 4.2.0 before it became
4.3.0). The MSI was built and unpacked there, not installed.

- The MSI is 39 MB: a server of 81 MB in one file, and the add-in for 3 releases. It holds no Autodesk file.
- The builds for 2025 and 2026 ship 6 `System.*` packages that the build for 2027 does not, so the notices read the
	packages of each release.
- `Installer/Test-Installer.ps1` installs the MSI on a GitHub-hosted runner. Its result is in the `Installer` job of each run.

## The .NET runtime that the Autodesk installer brings

From the package metadata that the Autodesk installer keeps in `%ProgramData%\Autodesk\ODIS\metadata`:

| Install | Runtime package |
| --- | --- |
| Inventor 2025 | Windows Desktop Runtime 8.0.11 |
| Inventor 2026 | Windows Desktop Runtime 8.0.11 |
| Inventor 2026.4 update | Windows Desktop Runtime 10.0.7 |
| Inventor 2027 | Windows Desktop Runtime 10.0.0 |

- Each one is Microsoft's `windowsdesktop-runtime-<version>-win-x64.exe`, run with `/install /quiet /norestart`.
	Microsoft's installer of that name also holds `Microsoft.NETCore.App`.
- Each one has `ignoreFailure="true"`, so an Inventor install can succeed with no runtime from it.
- No package is an SDK.

This is metadata, not a result. The clean VM check must prove what is on the disk.

## Job object

A test program started `cmd.exe`, which ran `ping`, with a shell start. It put `cmd.exe` in a new job with
`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`, and then it was ended by force:

| Kill flag | `cmd.exe` | `ping` |
| --- | --- | --- |
| On | Ended | Ended |
| Set, then removed with `SetInformationJobObject` | Stayed | Stayed |

`cmd.exe` was already in a different job, so the nested job worked.

## External facts

Read on 2026-12-20. Check them again before a purchase.

- [Code signing options for Windows](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options):
	Artifact Signing is for organizations in the USA, Canada, the EU and the UK, and for individuals in the USA and
	Canada. It gives no immediate SmartScreen trust.
- [Artifact Signing pricing](https://azure.microsoft.com/pricing/details/artifact-signing/): the basic plan is 9.99 USD
	each month.
- [SignPath Foundation terms](https://signpath.org/terms): free for open source, with no proprietary component, and
	with SignPath Foundation as the publisher.
- [Inno Setup](https://jrsoftware.org/isorder.php) asks commercial users to buy a license, but does not require it.
	The [WiX maintenance fee](https://docs.firegiant.com/wix/osmf/) applies to its binary releases from version 6, when
	they are used to make revenue.
- [MCPB manifest](https://github.com/modelcontextprotocol/mcpb/blob/main/MANIFEST.md): the server type `binary` runs an
	`.exe` on Windows. The documents do not say how an installed bundle gets an update, or if it needs a signature.
- [Nested jobs](https://learn.microsoft.com/windows/win32/procthread/nested-jobs): a child process joins each job of
	its parent when it starts.

## SignPath example workflows

Read on 2026-12-21 at <https://github.com/SignPath> and in the workflows of public projects.

- `demo-github-actions` sends one finished MSI. Its artifact configuration signs the files in the MSI and then the MSI. The
	documentation calls this deep signing.
- `rabbitstack/fibratus` also sends the finished MSI. `stevencohn/OneMore` and `domcyrus/rustnet` send the files first and the
	MSI after, in separate requests.
- The action waits 600 seconds by default. `domcyrus/rustnet` sets 7200, because a person must approve.
- The artifact configuration is in SignPath. The file in the demo repository is a copy that a person adds there.
- The demo also signs an SBOM. The terms do not require one now.

## SignPath SLSA attestations

Read on 2026-12-21 in the SignPath documentation (`/artifact-configuration/attestations`, `/slsa-attestations` and
`/slsa-attestations/definitions`). Not used, because the SignPath open source page does not name them.

- SignPath makes an SLSA provenance and a verification summary (VSA) from the origin data that it checked, and signs
	them (`dsse` or `cms`). They are separate files beside the signed artifact, with no public log.
- The configuration is on the root `<zip-file>` (`<create-provenance-file>`, `<create-verification-summary-file>`,
	`<create-attestation-signature>`, `<include-in-provenance />`), so the MSI would go in a ZIP.
- GitHub Actions has full support for Build L1 to L3. L3 needs a new GitHub-hosted runner for each job, the signing key
	only in SignPath, and no cache that can change the output.
- A user verifies them with `slsa-verifier verify-vsa` and the SignPath SLSA public key.
- No page says which plans include them.

## SignPath Foundation terms compared with the repository

Read on 2026-12-21 at <https://signpath.org/terms>. The page is headed "Code of conduct" and says that it is a draft.
The repository state is of the branch `feat/install-without-sdk` on the same day.

- The terms have conditions for each free subscription (an OSI license for each component, no proprietary component,
	no malware, actively maintained, already released in the form to sign, functions described on the download page),
	and more conditions when SignPath Foundation issues the certificate (own source and binaries only, no hacking tools,
	privacy, warnings before system changes, an uninstaller, MFA, the three roles, the code signing policy, file metadata).
- Unsigned third-party binaries can be in a signed package, such as an MSI. SignPath can later require that each file
	in a signed package is signed. It can also require an SBOM later.
- No hacking tools: no feature made to find or use a security weakness, or to get around a security measure of the
	system where the software runs. The server can click "Run the rule" in the iLogic Security Alert, and "OK" in the
	iLogic Security Advisor, when `DialogSettings.json` says so. The default of each is `Ask`.
- Privacy: a privacy policy shown during the install, and an option to turn the function off, are necessary only for
	data sent to a system that the user did not specify. The terms accept one fixed sentence in place of a privacy
	policy link.
- Reputation: the terms give no number. SignPath can refuse a project, with no appeal.
- Before version 4.3.0 the repository had no GitHub release, no code signing policy or privacy section in the README, and no
	`<Product>` in `Directory.Build.props`. The license is MIT.
- The application form at <https://signpath.org/apply> is made by a script, and a fetch of the page showed only its
	heading. The field list in the task was not checked against the form.
