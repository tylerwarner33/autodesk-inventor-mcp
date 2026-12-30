#Requires -Version 7.4
<#
.SYNOPSIS
	Writes the text of the release page for the version in Directory.Build.props.
.DESCRIPTION
	Says what the program does, that the MSI is unsigned, and how to check it, with the changelog section of the version.
	Remove the unsigned warning when the release workflow signs the MSI.
.PARAMETER OutputPath
	The markdown file to write.
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)]
	[string] $OutputPath
)

$ErrorActionPreference = 'Stop'

$repository = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content (Join-Path $repository 'Directory.Build.props') -Raw)).SelectSingleNode('//Version').InnerText
$changelog = Get-Content (Join-Path $repository 'CHANGELOG.md') -Raw
$section = [regex]::Match($changelog, "(?ms)^## \[$([regex]::Escape($version))\][^\n]*\n(.*?)(?=^## \[|\z)")

if (-not $section.Success) {
	throw "CHANGELOG.md has no section for $version."
}

$site = 'https://github.com/tylerwarner33/autodesk-inventor-mcp'

# A relative link works in CHANGELOG.md, but not on a release page.
$changes = $section.Groups[1].Value.Trim() -replace '\]\((?![a-z][a-z0-9+.-]*:|#|/)(?:\./)?([^)\s]+)\)', "]($site/blob/v$version/`$1)"

Set-Content $OutputPath -Encoding utf8 @"
An MCP server that lets AI assistants read and change a live Autodesk Inventor session (2025, 2026 or 2027).
The installer needs no .NET SDK and no administrator rights. See the [guide]($site/blob/v$version/Docs/Installer.md).

> [!WARNING]
> This MSI has no signature. It is for testing. Windows SmartScreen and security software can warn about it or block it.

Check that GitHub built the file from this repository:

``````powershell
gh attestation verify TylerWarner.InventorMcp-$version.msi --repo tylerwarner33/autodesk-inventor-mcp
``````

[Code signing policy]($site/blob/v$version/CODE_SIGNING_POLICY.md) | [Privacy]($site/blob/v$version/README.md#privacy)

## Changes in $version

$changes
"@
