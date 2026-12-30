#Requires -Version 7.4
<#
.SYNOPSIS
	Fails when an MSI, or one of our files in it, has no valid signature or a signature of another publisher.
.DESCRIPTION
	For the release workflow, after the signing and before the attestation.
	A signature is also valid when another trusted publisher made it, so this compares the publisher too.
	It extracts the MSI to a temporary folder, and installs nothing.
.PARAMETER Msi
	The signed MSI.
.PARAMETER Publisher
	The exact name (CN) in each certificate.
.EXAMPLE
	pwsh Installer/Test-Signature.ps1 -Msi <name>.msi -Publisher '<name in the certificate>'
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)]
	[string] $Msi,

	[Parameter(Mandatory)]
	[string] $Publisher
)

$ErrorActionPreference = 'Stop'

$package = Get-Item $Msi
$content = Join-Path ([IO.Path]::GetTempPath()) "TylerWarner.InventorMcp-$([guid]::NewGuid().ToString('N'))"

try {
	$extraction = Start-Process msiexec.exe -ArgumentList "/a `"$($package.FullName)`" /qn TARGETDIR=`"$content`"" -Wait -PassThru

	if ($extraction.ExitCode -ne 0) {
		throw "msiexec could not extract $($package.Name). Exit code: $($extraction.ExitCode)."
	}

	$ourFiles = @(Get-ChildItem $content -Recurse -File -Include 'TylerWarner.*.exe', 'TylerWarner.*.dll')

	if (-not $ourFiles) {
		throw "$($package.Name) holds no file of this repository."
	}

	$files = @($package) + $ourFiles
	$failures = foreach ($file in $files) {
		$signature = Get-AuthenticodeSignature $file.FullName
		$name = $file -eq $package ? $file.Name : [IO.Path]::GetRelativePath($content, $file.FullName)

		if ($signature.Status -ne 'Valid') {
			"${name}: $($signature.Status)"
		}
		elseif ($signature.SignerCertificate.GetNameInfo('SimpleName', $false) -cne $Publisher) {
			"${name}: signed by $($signature.SignerCertificate.Subject)"
		}
		elseif (-not $signature.TimeStamperCertificate) {
			"${name}: no timestamp, so the signature ends with the certificate"
		}
	}
}
finally {
	Remove-Item $content -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures) {
	throw "$(@($failures).Count) of $($files.Count) files failed:`n$($failures -join "`n")"
}

Write-Host "$($files.Count) files have a valid signature of '$Publisher'."
