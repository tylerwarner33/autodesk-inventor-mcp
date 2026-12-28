#Requires -Version 7.4
<#
.SYNOPSIS
	Builds the per-user MSI of the server and the add-in.
.DESCRIPTION
	Stage: publishes the server as one self-contained file, builds the add-in for each supported Inventor release into a
	staging folder, writes the notices, and checks the version metadata of our files.
	Package: builds the MSI from the staging folder.
	The 2 stages are separate, so a second MSI with a different version needs no second build of the files.
	Nothing is signed here. The release workflow signs our files between the 2 stages, and the MSI after them.
	See .agents/rules/release-signing.md.
	Changes nothing outside the output folder and the bin and obj folders. It does not touch a deployed add-in.
.PARAMETER Stage
	All (default), Stage or Package.
.PARAMETER OutputFolder
	The folder for the staging folder and the MSI. Default: artifacts\installer in the repository.
.PARAMETER PackageVersion
	The version of the MSI only. Default: the version of the repository. Test-Installer.ps1 uses it to test an upgrade.
.EXAMPLE
	pwsh Installer/Build-Installer.ps1
#>
[CmdletBinding()]
param(
	[ValidateSet('All', 'Stage', 'Package')]
	[string] $Stage = 'All',

	[string] $OutputFolder,

	[string] $PackageVersion
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# The extensions must have the version of the tool. Read the maintenance fee terms of WiX before a move to version 6.
$wixVersion = '5.0.2'

$repository = Split-Path $PSScriptRoot -Parent
$OutputFolder = $OutputFolder ? [IO.Path]::GetFullPath($OutputFolder, $PWD.Path) : (Join-Path $repository 'artifacts\installer')
$staging = Join-Path $OutputFolder 'staging'
$tools = Join-Path $OutputFolder 'tools'
$serverFolder = Join-Path $staging 'Server'
$bundleFolder = Join-Path $staging 'Bundle'
$serverProject = Join-Path $repository 'Source\TylerWarner.InventorMcp.Server\TylerWarner.InventorMcp.Server.csproj'
$addInProject = Join-Path $repository 'Source\TylerWarner.InventorMcp.AddIn\TylerWarner.InventorMcp.AddIn.csproj'

function Get-ProjectProperty([string] $Name) {
	$value = "$(dotnet msbuild $serverProject -nologo "-getProperty:$Name")".Trim()

	if (-not $value) {
		throw "The property '$Name' has no value in $serverProject."
	}

	$value
}

function New-Staging {
	if (Test-Path $staging) {
		Remove-Item $staging -Recurse -Force
	}

	# PackAsTool does not go together with a self-contained publish.
	dotnet publish $serverProject -c Release -r win-x64 --self-contained -o $serverFolder -nologo `
		-p:PackAsTool=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none

	$assets = Join-Path $OutputFolder 'assets'
	$null = New-Item $assets -ItemType Directory -Force
	Copy-Item (Join-Path (Split-Path $serverProject) 'obj\project.assets.json') (Join-Path $assets 'server.json')

	foreach ($release in $releases) {
		# InventorBundleDir: without it, the build replaces the bundle that the person who builds uses.
		dotnet build $addInProject -c Release -nologo "-p:AutodeskVersion=$release" -p:DeployBundle=true "-p:InventorBundleDir=$bundleFolder"

		# The restore of the next release replaces this file, and the packages differ by release.
		Copy-Item (Join-Path (Split-Path $addInProject) 'obj\project.assets.json') (Join-Path $assets "$release.json")
	}

	Get-ChildItem $staging -Recurse -File -Filter '*.pdb' | Remove-Item

	Copy-Item (Join-Path $repository 'LICENSE') (Join-Path $serverFolder 'LICENSE.txt')
	& (Join-Path $PSScriptRoot 'New-ThirdPartyNotices.ps1') -AssetsPath (Get-ChildItem $assets -Filter '*.json').FullName `
		-OutputPath (Join-Path $serverFolder 'THIRD-PARTY-NOTICES.txt')

	Assert-Staging
}

function Assert-Staging {
	# A file of an earlier build must not get into a signed release.
	$files = @(Get-ChildItem $staging -Recurse -File -Include 'TylerWarner.*.exe', 'TylerWarner.*.dll')

	if (-not $files) {
		throw "No file of this repository is in $staging."
	}

	foreach ($file in $files) {
		$information = $file.VersionInfo

		if ($information.ProductName -ne $product -or ($information.ProductVersion -split '\+')[0] -ne $version) {
			throw "$($file.Name) has the product '$($information.ProductName)' $($information.ProductVersion), not '$product' $version."
		}
	}

	$autodeskFiles = @(Get-ChildItem $staging -Recurse -File -Include 'Autodesk.*')

	if ($autodeskFiles) {
		throw "The installer must hold no Autodesk file: $($autodeskFiles.Name -join ', ')."
	}

	foreach ($release in $releases) {
		if (-not (Test-Path (Join-Path $bundleFolder "TylerWarner.InventorMcp.AddIn.$release.addin"))) {
			throw "The bundle has no manifest for Inventor $release."
		}
	}

	Write-Host "Staged $($files.Count) files of this repository, version $version."
}

function New-LicenseRtf([string] $Path) {
	$text = (Get-Content (Join-Path $repository 'LICENSE') -Raw) -replace '([\\{}])', '\$1' -replace '\r?\n', "\par`r`n"
	Set-Content $Path "{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\fs18 $text}" -Encoding ascii
}

function New-Package {
	if (-not (Test-Path $serverFolder)) {
		throw "$staging does not exist. Run the Stage part first."
	}

	# In the output folder, so the build changes no global tool.
	$wix = Join-Path $tools 'wix.exe'

	if (-not (Test-Path $wix)) {
		dotnet tool install wix --version $wixVersion --tool-path $tools
	}

	$licenseRtf = Join-Path $OutputFolder 'License.rtf'
	New-LicenseRtf $licenseRtf

	$msi = Join-Path $OutputFolder "TylerWarner.InventorMcp-$PackageVersion.msi"

	# An extension without --global goes to .wix in the current folder.
	Push-Location $OutputFolder

	try {
		& $wix extension add "WixToolset.UI.wixext/$wixVersion" "WixToolset.Util.wixext/$wixVersion"

		& $wix build (Join-Path $PSScriptRoot 'Package.wxs') -arch x64 -o $msi `
			-ext WixToolset.UI.wixext -ext WixToolset.Util.wixext `
			-d "ProductVersion=$PackageVersion" -d "Staging=$staging" -d "LicenseRtf=$licenseRtf" `
			-pdbtype none

		# wix build does not run the ICE checks.
		# ICE38, ICE64 and ICE91: each file goes to the user profile, which is the purpose of a per-user install.
		# ICE61: the upgrade also accepts the same version, which it reports as a warning.
		& $wix msi validate $msi -sice ICE38 -sice ICE64 -sice ICE91 -sice ICE61
	}
	finally {
		Pop-Location
	}

	Write-Host "Built $msi ($([Math]::Round((Get-Item $msi).Length / 1MB)) MB)."
}

$version = Get-ProjectProperty 'Version'
$PackageVersion = $PackageVersion ? $PackageVersion : $version
$product = Get-ProjectProperty 'Product'
$releases = (Get-ProjectProperty 'SupportedAutodeskVersions') -split ';'

$null = New-Item $OutputFolder -ItemType Directory -Force

if ($Stage -ne 'Package') {
	New-Staging
}

if ($Stage -ne 'Stage') {
	New-Package
}
