#Requires -Version 7.4
<#
.SYNOPSIS
	Fails when a file has no valid signature, or a signature of another publisher.
.DESCRIPTION
	The release workflow runs it after each signing request, before it makes the release.
.PARAMETER Path
	Files or folders. A folder gives each TylerWarner.*.exe, .dll and .msi below it.
.PARAMETER ExpectedSubject
	Text that the subject of each certificate must hold (ex. the publisher).
.EXAMPLE
	pwsh Installer/Test-Signature.ps1 -Path artifacts/installer -ExpectedSubject 'SignPath Foundation'
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)]
	[string[]] $Path,

	[Parameter(Mandatory)]
	[string] $ExpectedSubject
)

$ErrorActionPreference = 'Stop'

$files = @(Get-ChildItem $Path -Recurse -File -Include 'TylerWarner.*.exe', 'TylerWarner.*.dll', 'TylerWarner.*.msi')

if (-not $files) {
	throw "No file to check in $($Path -join ', ')."
}

$failures = foreach ($file in $files) {
	$signature = Get-AuthenticodeSignature $file.FullName

	if ($signature.Status -ne 'Valid') {
		"$($file.Name): $($signature.Status)"
	}
	elseif (-not $signature.SignerCertificate.Subject.Contains($ExpectedSubject, [StringComparison]::OrdinalIgnoreCase)) {
		"$($file.Name): signed by $($signature.SignerCertificate.Subject)"
	}
	elseif (-not $signature.TimeStamperCertificate) {
		"$($file.Name): no timestamp, so the signature ends with the certificate"
	}
}

if ($failures) {
	throw "$(@($failures).Count) of $($files.Count) files failed:`n$($failures -join "`n")"
}

Write-Host "$($files.Count) files have a valid signature of '$ExpectedSubject'."
