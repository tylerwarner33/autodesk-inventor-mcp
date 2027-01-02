# Verify That an MSI Upgrade Replaces the Files

Created: 2027-01-02.

Status: **open.** Do it with the MSI of the next pre-release or release after `v5.4.0-preview.1`.

The upgrade tests until now used two MSIs with the same files and different version numbers. They prove that Windows lists
the new version and that the server answers. They do not prove that the upgrade replaces the server and the add-in.

## Goal

After an upgrade from an older release to a newer one, the server and the add-in of each Inventor release are from the new
release, and the add-in loads.

## What you need

- The old MSI: `TylerWarner.InventorMcp-5.4.0-preview.1.msi`, from the GitHub release `v5.4.0-preview.1`.
- The new MSI, from the GitHub release that you test. Its version must be higher than 5.4.0 with the preview number left
	out (ex. `5.4.1-preview.1`). The server reports no preview number, so two previews of one version look the same.

## Steps

Obey `Docs/Install-With-MSI.md`, "Test the MSI on your PC". Use a PowerShell 7 window outside Claude Code, with Inventor and
all AI clients closed.

1. Put the old MSI in `artifacts\installer-test`, and the new MSI in `artifacts\installer-test\upgrade`. Remove the other MSIs.
2. Install the old MSI, then upgrade it:

	```powershell
	pwsh Installer/Test-InstallerOnPC.ps1 -Phase Install
	```

	```powershell
	pwsh Installer/Test-InstallerOnPC.ps1 -Phase Upgrade
	```

	**Expect:** "The server answers and lists its tools" shows the old version after the first command, and the new version after
	the second one.
3. Read the version of each installed file of this product:

	```powershell
	Get-ChildItem "$env:LOCALAPPDATA\Programs\TylerWarner\InventorMcp", "$env:APPDATA\Autodesk\ApplicationPlugins\TylerWarner.InventorMcp.AddIn" -Recurse -Include TylerWarner.*.dll, TylerWarner.*.exe | ForEach-Object { "$($_.VersionInfo.ProductVersion)  $($_.FullName)" }
	```

	**Expect:** each line shows the new version, and no line shows 5.4.0.
4. Start each installed Inventor release by hand, then close it. **Expect:** the add-in loads, and `addin.log` says that the bridge
	started. The `Upgrade` phase does not start Inventor, also with `-StartInventor`.
5. Put your setup back, also after a failure:

	```powershell
	pwsh Installer/Test-InstallerOnPC.ps1 -Phase Restore
	```

## When it is done

- If the files are replaced, delete this file and its line in `.agents/rules/live-checks.md`.
- If a file stays old, it is a defect of the installer. Keep this task open until the correction passes these steps.
