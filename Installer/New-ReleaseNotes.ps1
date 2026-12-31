#Requires -Version 7.4
<#
.SYNOPSIS
	Writes the text of the release page for the version in Directory.Build.props.
.DESCRIPTION
	Says what the program does, how to install it and how to check it, with the changelog section of the version.
.PARAMETER OutputPath
	The markdown file to write.
.PARAMETER PackageVersion
	The version of the package, for a prerelease (ex. 5.1.0-preview.1). Default: the version of the repository.
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)]
	[string] $OutputPath,

	[string] $PackageVersion
)

$ErrorActionPreference = 'Stop'

$repository = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content (Join-Path $repository 'Directory.Build.props') -Raw)).SelectSingleNode('//Version').InnerText
$changelog = Get-Content (Join-Path $repository 'CHANGELOG.md') -Raw
$section = [regex]::Match($changelog, "(?ms)^## \[$([regex]::Escape($version))\][^\n]*\n(.*?)(?=^## \[|\z)")

if (-not $section.Success) {
	throw "CHANGELOG.md has no section for $version."
}

$PackageVersion = $PackageVersion ? $PackageVersion : $version
$site = 'https://github.com/tylerwarner33/autodesk-inventor-mcp'
$source = "$site/blob/v$PackageVersion"

# A relative link works in CHANGELOG.md, but not on a release page.
$changes = $section.Groups[1].Value.Trim() -replace '\]\((?![a-z][a-z0-9+.-]*:|#|/)(?:\./)?([^)\s]+)\)', "]($source/`$1)"

Set-Content $OutputPath -Encoding utf8 @"
An MCP server that lets AI assistants read and change a live Autodesk Inventor session (2025, 2026 or 2027).

To install or update it, close Inventor and the MCP clients. Then use NuGet or the MSI, not both.

**NuGet:** run this command. It needs the .NET 10 SDK. See the [guide]($source/Docs/Install-With-NuGet.md).

``````powershell
dotnet tool exec TylerWarner.Inventor.Mcp@$PackageVersion install
``````

The command gets the package from [nuget.org](https://www.nuget.org/packages/TylerWarner.Inventor.Mcp/$PackageVersion). The package below is a copy of it.

**MSI:** download and run [TylerWarner.InventorMcp-$PackageVersion.msi]($site/releases/download/v$PackageVersion/TylerWarner.InventorMcp-$PackageVersion.msi). It needs no .NET. See the [guide]($source/Docs/Install-With-MSI.md).

The files are not signed, so Windows and security software can warn about them.

[Check a download]($source/SECURITY.md#check-a-download) | [Privacy]($source/PRIVACY.md)

## Changes in $PackageVersion

$changes
"@
