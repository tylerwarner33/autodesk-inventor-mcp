#Requires -Version 7.4
<#
.SYNOPSIS
	Fails when an MSI, or one of our files in it, has no valid signature or a signature of another publisher.
.DESCRIPTION
	For the release workflow, after the signing request and before the attestation. No workflow runs it yet.
	It extracts the MSI to a temporary folder, and installs nothing.
.PARAMETER Msi
	The signed MSI.
.PARAMETER ExpectedSubject
	Text that the subject of each certificate must hold (ex. the publisher).
.EXAMPLE
	pwsh Installer/Test-Signature.ps1 -Msi signed/<name>.msi -ExpectedSubject 'SignPath Foundation'
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)]
	[string] $Msi,

	[Parameter(Mandatory)]
	[string] $ExpectedSubject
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
		elseif (-not $signature.SignerCertificate.Subject.Contains($ExpectedSubject, [StringComparison]::OrdinalIgnoreCase)) {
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

Write-Host "$($files.Count) files have a valid signature of '$ExpectedSubject'."
