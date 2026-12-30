#Requires -Version 7.4
<#
.SYNOPSIS
	Builds the NuGet package of the server, with the add-in for each supported Inventor release in it.
.DESCRIPTION
	Uses the staging folder of Build-Installer.ps1, so the package and the MSI hold the same add-in.
	Then it checks what the package holds.
	Changes nothing outside the output folder and the bin and obj folders. It does not touch the local feed.
.PARAMETER OutputFolder
	The folder for the staging folder and the package. Default: artifacts\installer in the repository.
.PARAMETER PackageVersion
	The version of the package and of the server in it. Default: the version of the repository. Test-Package.ps1 uses it to
	test an update.
.PARAMETER SkipStage
	Uses the staging folder that exists.
.EXAMPLE
	pwsh Installer/Build-Package.ps1
#>
[CmdletBinding()]
param(
	[string] $OutputFolder,

	[string] $PackageVersion,

	[switch] $SkipStage
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repository = Split-Path $PSScriptRoot -Parent
$OutputFolder = $OutputFolder ? [IO.Path]::GetFullPath($OutputFolder, $PWD.Path) : (Join-Path $repository 'artifacts\installer')
$project = Join-Path $repository 'Source\TylerWarner.InventorMcp.Server\TylerWarner.InventorMcp.Server.csproj'
$bundle = Join-Path $OutputFolder 'staging\Bundle'
$notices = Join-Path $OutputFolder 'staging\Server\THIRD-PARTY-NOTICES.txt'
$releases = "$(dotnet msbuild $project -nologo -getProperty:SupportedAutodeskVersions)".Trim() -split ';'

if (-not $PackageVersion) {
	$PackageVersion = "$(dotnet msbuild $project -nologo -getProperty:Version)".Trim()
}

if (-not $SkipStage) {
	& (Join-Path $PSScriptRoot 'Build-Installer.ps1') -Stage Stage -OutputFolder $OutputFolder
}

# nuget.org shows the same README, and there a relative link or a Mermaid diagram does not work.
$readme = Get-Content (Join-Path $repository 'README.md') -Raw

if ($readme -match '\]\((?!https://|#)[^)]*\)|```mermaid') {
	throw "README.md holds '$($Matches[0])'. Use a full https URL, or a PNG for a diagram, because nuget.org shows this file too."
}

foreach ($path in $bundle, $notices) {
	if (-not (Test-Path $path)) {
		throw "$path does not exist. Run this script without -SkipStage."
	}
}

# PublishDir: the package holds the publish output, and a file of an earlier publish must not get in.
$publish = Join-Path $OutputFolder 'package-files'

if (Test-Path $publish) {
	Remove-Item $publish -Recurse -Force
}

dotnet pack $project -c Release -nologo -o $OutputFolder "-p:Version=$PackageVersion" "-p:PublishDir=$publish\" `
	"-p:PackagedAddInDirectory=$bundle" "-p:PackagedNoticesFile=$notices" -p:DebugType=none

$package = Join-Path $OutputFolder "TylerWarner.Inventor.Mcp.$PackageVersion.nupkg"
$archive = [IO.Compression.ZipFile]::OpenRead($package)

try {
	$entries = @($archive.Entries.FullName)
	$serverJson = $archive.GetEntry('.mcp/server.json')

	if (-not $serverJson) {
		throw 'The package does not hold: .mcp/server.json.'
	}

	$reader = [IO.StreamReader]::new($serverJson.Open())

	try {
		$server = $reader.ReadToEnd() | ConvertFrom-Json
	}
	finally {
		$reader.Dispose()
	}
}
finally {
	$archive.Dispose()
}

# nuget.org makes the client entry of the package page from these values.
$listed = $server.packages[0]

if ($server.version -cne $PackageVersion -or $listed.version -cne $PackageVersion -or $listed.identifier -cne 'TylerWarner.Inventor.Mcp') {
	throw "server.json names $($listed.identifier) $($listed.version) (server $($server.version)), not TylerWarner.Inventor.Mcp $PackageVersion."
}

$root = 'tools/net10.0/any'
$expected = @('README.md', 'images/PackageIcon.png', 'THIRD-PARTY-NOTICES.txt', "$root/TylerWarner.InventorMcp.Server.dll")
$expected += @(foreach ($release in $releases) { "$root/AddIn/TylerWarner.InventorMcp.AddIn.$release.addin" })
$expected += @(foreach ($file in Get-ChildItem $bundle -Recurse -File) { "$root/AddIn/" + [IO.Path]::GetRelativePath($bundle, $file.FullName).Replace('\', '/') })
$missing = @($expected | Where-Object { $entries -cnotcontains $_ })

if ($missing) {
	throw "The package does not hold: $($missing -join ', ')."
}

$wrong = @($entries | Where-Object { $_ -match '(^|/)Autodesk\.|\.pdb$' })

if ($wrong) {
	throw "The package must not hold: $($wrong -join ', ')."
}

Write-Host "Built $package ($([Math]::Round((Get-Item $package).Length / 1MB)) MB, $($entries.Count) files)."
