#Requires -Version 7.4
<#
.SYNOPSIS
	Writes the notices of the third-party packages that the installer ships.
.DESCRIPTION
	Reads the packages of the .NET projects from their project.assets.json, and those of the panel from node_modules.
	Build-Installer.ps1 calls it.
.PARAMETER AssetsPath
	Each project.assets.json. The add-in has a different one for each Inventor release, at the same path.
.PARAMETER OutputPath
	The text file to write.
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)]
	[string[]] $AssetsPath,

	[Parameter(Mandatory)]
	[string] $OutputPath
)

$ErrorActionPreference = 'Stop'

$repository = Split-Path $PSScriptRoot -Parent
$packages = [ordered]@{}

function Add-LicenseText([Collections.Generic.List[string]] $Lines, [string] $Folder) {
	# Not the RTF copy that some packages have beside the text.
	$files = Get-ChildItem $Folder -File |
		Where-Object { $_.Name -match '^(licen[cs]e|(third-?party-?)?notices?)([.\-].*)?$' -and $_.Extension -ne '.rtf' } |
		Sort-Object Name

	foreach ($file in $files) {
		$Lines.Add('')
		$Lines.Add((Get-Content $file.FullName -Raw).Trim())
	}
}

# The .NET packages, with the runtime that a self-contained publish adds.
foreach ($asset in $AssetsPath) {
	$content = Get-Content $asset -Raw | ConvertFrom-Json -AsHashtable
	$cache = @($content.packageFolders.Keys)[0]
	$folders = @(foreach ($library in $content.libraries.Values) { if ($library.type -eq 'package') { $library.path } })
	$folders += @(foreach ($framework in $content.project.frameworks.Values) {
			foreach ($download in $framework.downloadDependencies) {
				if ($download.name -match '^Microsoft\.NETCore\.App\.Runtime\.win-x64$') {
					"$($download.name.ToLowerInvariant())/$(($download.version -split '[\[\], ]+' | Where-Object { $_ })[0])"
				}
			}
		})

	foreach ($folder in $folders) {
		$path = Join-Path $cache $folder
		$specification = Get-ChildItem $path -Filter '*.nuspec' -ErrorAction SilentlyContinue | Select-Object -First 1

		# The interop package and the analyzers are for the build only.
		if (-not $specification -or $folder -match '^(tylerwarner\.inventor\.api\.interop|.*analyzers?.*|sonaranalyzer.*)/') {
			continue
		}

		$metadata = ([xml](Get-Content $specification.FullName -Raw)).package.metadata
		$license = $metadata.license.'#text' ?? $metadata.licenseUrl ?? 'See the project page'
		$lines = [Collections.Generic.List[string]]::new()
		$lines.Add("$($metadata.id) $($metadata.version)")
		$lines.Add("License: $license")

		if ($metadata.copyright) { $lines.Add($metadata.copyright) }
		if ($metadata.projectUrl) { $lines.Add($metadata.projectUrl) }

		Add-LicenseText $lines $path
		$packages["$($metadata.id) $($metadata.version)"] = $lines
	}
}

# The JavaScript packages that Vite puts in the panel.
$panel = Join-Path $repository 'Source\TylerWarner.InventorMcp.UI'
$lock = Get-Content (Join-Path $panel 'package-lock.json') -Raw | ConvertFrom-Json -AsHashtable

foreach ($entry in $lock.packages.GetEnumerator()) {
	$path = Join-Path $panel $entry.Key

	if (-not $entry.Key -or $entry.Value.dev -or $entry.Value.devOptional -or $entry.Value.optional -or -not (Test-Path $path)) {
		continue
	}

	$name = $entry.Key -replace '^.*node_modules/', ''
	$lines = [Collections.Generic.List[string]]::new()
	$lines.Add("$name $($entry.Value.version)")
	$lines.Add("License: $($entry.Value.license ?? 'See the project page')")
	Add-LicenseText $lines $path
	$packages["$name $($entry.Value.version)"] = $lines
}

if ($packages.Count -lt 10) {
	throw "Found only $($packages.Count) packages. Restore the projects first."
}

$separator = '-' * 80
$text = @(
	'TylerWarner Inventor MCP Server uses the third-party packages below. Each one has its own license.'
	foreach ($key in $packages.Keys | Sort-Object) {
		''
		$separator
		$packages[$key]
	}
)

Set-Content $OutputPath $text -Encoding utf8
Write-Host "Wrote the notices of $($packages.Count) packages."
