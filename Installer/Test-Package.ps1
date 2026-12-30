#Requires -Version 7.4
#Requires -RunAsAdministrator
<#
.SYNOPSIS
	Runs the install and uninstall commands of the real package, and checks the result of each step.
.DESCRIPTION
	For a PC that holds nothing to lose, ex. a GitHub-hosted runner or a virtual machine. It writes to the real add-in
	folder and the real Claude Desktop configuration of the user, so it stops when one of them already exists.
	It needs no Inventor. It writes the registry keys of Inventor 2026 and 2027, which is why it needs an administrator, and a
	copy of ping.exe with the name Inventor.exe stands for the program. It removes the keys at the end.
.PARAMETER Package
	The package to install.
.PARAMETER UpgradePackage
	The same content with a higher version.
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)]
	[string] $Package,

	[Parameter(Mandatory)]
	[string] $UpgradePackage
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_NOLOGO = '1'

$name = 'tylerwarner-inventor-mcp'
$installRoot = "$env:LOCALAPPDATA\Programs\TylerWarner\InventorMcp"
$current = "$installRoot\Current"
$bundle = "$env:APPDATA\Autodesk\ApplicationPlugins\TylerWarner.InventorMcp.AddIn"
$claude = "$env:APPDATA\Claude"
$claudeConfig = "$claude\claude_desktop_config.json"
$dataFolder = "$env:LOCALAPPDATA\TylerWarner\InventorMcp"
$developmentFolder = "$env:APPDATA\Autodesk\Inventor 2026\Addins"
$registry = 'HKLM:\SOFTWARE\Autodesk\Inventor'

foreach ($path in $installRoot, $bundle, $claude, $dataFolder, $developmentFolder, $registry) {
	if (Test-Path $path) {
		throw "$path exists. This test changes it, so it runs only on a clean PC."
	}
}

$work = (New-Item (Join-Path ([IO.Path]::GetTempPath()) "inventor mcp $([Guid]::NewGuid())") -ItemType Directory).FullName

function New-Feed([string] $Name, [string] $Path) {
	$folder = (New-Item (Join-Path $work $Name) -ItemType Directory).FullName
	Copy-Item (Resolve-Path $Path) $folder
	$folder
}

$feed = New-Feed 'first' $Package
$upgradeFeed = New-Feed 'second' $UpgradePackage

# .NET does not find a package that has only a prerelease version without this option.
function Get-PrereleaseOption([string] $Feed) {
	if ((Get-PackageVersion "$Feed\*.nupkg").Contains('-')) { '--prerelease' }
}

# Runs the command that a user types, with a local feed in place of nuget.org.
function Invoke-Package([string] $Feed, [string[]] $Arguments, [int] $ExpectedCode = 0) {
	$options = @(Get-PrereleaseOption $Feed)
	$text = (dotnet tool exec TylerWarner.Inventor.Mcp --source $Feed @options @Arguments 2>&1 | Out-String)
	Write-Host ($text.Trim() -replace '(?m)^', '    ')

	if ($LASTEXITCODE -ne $ExpectedCode) {
		throw "'$Arguments' ended with $LASTEXITCODE, not $ExpectedCode."
	}

	$text
}

function Assert([bool] $Condition, [string] $Text) {
	if (-not $Condition) { throw "Failed: $Text" }
	Write-Host "  ok: $Text"
}

function Get-Entry {
	(Get-Content $claudeConfig -Raw | ConvertFrom-Json).mcpServers.$name
}

# Starts the server with the command of the Claude Desktop entry, and reads the version in its first answer.
function Start-Server {
	$entry = Get-Entry
	$start = [Diagnostics.ProcessStartInfo]::new($entry.command)
	$entry.args | ForEach-Object { $start.ArgumentList.Add($_) }
	$start.RedirectStandardInput = $true
	$start.RedirectStandardOutput = $true
	$start.UseShellExecute = $false
	$process = [Diagnostics.Process]::Start($start)
	$process.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"package-test","version":"1"}}}')
	$answer = $process.StandardOutput.ReadLineAsync()

	if (-not $answer.Wait(30000)) {
		$process.Kill()
		throw 'The server gave no answer in 30 s.'
	}

	[pscustomobject]@{ Process = $process; Version = ($answer.Result | ConvertFrom-Json).result.serverInfo.version }
}

function Stop-Server($Server) {
	$Server.Process.StandardInput.Close()

	if (-not $Server.Process.WaitForExit(30000)) {
		$Server.Process.Kill()
		throw 'The server did not end after its input closed.'
	}
}

function Get-PackageVersion([string] $Path) {
	(Split-Path (Resolve-Path $Path) -Leaf) -replace '^TylerWarner\.Inventor\.Mcp\.|\.nupkg$', ''
}

$version = Get-PackageVersion $Package
$upgradeVersion = Get-PackageVersion $UpgradePackage

try {
	Write-Host 'Checks that stop the install'
	$text = Invoke-Package $feed 'install' 1
	Assert ($text -match 'No Inventor release was found') 'a PC with no Inventor stops the install with a message'

	foreach ($release in @{ Year = 2026; Key = 30 }, @{ Year = 2027; Key = 31 }) {
		$folder = Join-Path $work "Inventor $($release.Year)"
		$null = New-Item "$folder\Bin" -ItemType Directory
		Copy-Item "$env:SystemRoot\System32\ping.exe" "$folder\Bin\Inventor.exe"
		$key = New-Item "$registry\RegistryVersion$($release.Key).0" -Force
		$null = New-ItemProperty $key.PSPath -Name InstallLocation -Value $folder
	}

	$running = Start-Process "$work\Inventor 2027\Bin\Inventor.exe" -ArgumentList '-n 300 127.0.0.1' -PassThru -WindowStyle Hidden

	try {
		$text = Invoke-Package $feed 'install' 1
		Assert ($text -match 'Autodesk Inventor is running') 'a running Inventor stops the install with a message'
		Assert (-not $running.HasExited) 'the install does not end Inventor'
	}
	finally {
		if (-not $running.HasExited) { $running.Kill() }
		$running.WaitForExit()
	}

	$null = New-Item $developmentFolder -ItemType Directory -Force
	Set-Content "$developmentFolder\TylerWarner.InventorMcp.AddIn.addin" '<Addin />'
	$text = Invoke-Package $feed 'install' 1
	Assert ($text -match 'A development copy of the add-in is deployed') 'a development manifest stops the install with a message'
	Remove-Item "$developmentFolder\TylerWarner.InventorMcp.AddIn.addin"

	$null = New-Item $bundle -ItemType Directory -Force
	$text = Invoke-Package $feed 'install' 1
	Assert ($text -match 'did not install exists') 'an add-in of another source stops the install with a message'
	Remove-Item $bundle
	Assert (-not (Test-Path $installRoot)) 'nothing is installed'

	Write-Host 'Install'
	$null = New-Item $claude -ItemType Directory
	Set-Content $claudeConfig '{ "mcpServers": { "other": { "command": "other.exe" } } }'
	$text = Invoke-Package $feed 'install'
	Assert ($text -match 'Claude Desktop: added') 'the text says that Claude Desktop has the entry'

	foreach ($release in 2026, 2027) {
		Assert (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.$release.addin") "the manifest of $release is installed"
		$assembly = ([xml](Get-Content "$bundle\TylerWarner.InventorMcp.AddIn.$release.addin")).SelectSingleNode('//Assembly').InnerText
		Assert (Test-Path (Join-Path $bundle $assembly)) "the manifest of $release names a file that exists"
	}

	Assert (-not (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.2025.addin")) 'the add-in of 2025, which is not on the PC, is not installed'
	Assert ((Get-Entry).args[0] -eq "$current\TylerWarner.InventorMcp.Server.dll") 'the entry names the installed server'

	$server = Start-Server
	Assert ($server.Version -eq $version) "the server of the entry answers with version $version"

	Write-Host 'Update while the server runs'
	$null = Invoke-Package $upgradeFeed 'install', '--release', '2027'
	Assert (-not $server.Process.HasExited) 'the old server still runs'
	Stop-Server $server
	$server = Start-Server
	Assert ($server.Version -eq $upgradeVersion) "the server of the same entry now answers with version $upgradeVersion"
	Assert (-not (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.2026.addin")) 'the add-in of 2026 is removed, because only 2027 is selected'

	Write-Host 'Uninstall while the server runs'
	$text = Invoke-Package $upgradeFeed 'uninstall' 1
	Assert ($text -match 'Nothing changed. The server runs') 'a running server stops the uninstall with a message'
	Assert (Test-Path "$current\TylerWarner.InventorMcp.Server.dll") 'the server stays'
	Assert (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.2027.addin") 'the add-in stays'
	Assert ([bool](Get-Entry)) 'the Claude Desktop entry stays'
	Stop-Server $server

	Write-Host 'Install again, then uninstall'
	$null = Invoke-Package $upgradeFeed 'install'
	Assert ((Get-ChildItem "$installRoot\Versions" -Directory).Name -eq $upgradeVersion) 'only the new version is left'
	Assert (-not (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.2026.addin")) 'the install keeps the selection'
	$null = Invoke-Package $upgradeFeed 'uninstall'
	Assert (-not (Test-Path $installRoot)) 'the server folder is gone'
	Assert (-not (Test-Path $bundle)) 'the add-in folder is gone'
	Assert (-not (Get-Entry)) 'the Claude Desktop entry is gone'
	Assert ((Get-Content $claudeConfig -Raw | ConvertFrom-Json).mcpServers.other.command -eq 'other.exe') 'the other entry stays'
	Assert (Test-Path $dataFolder) 'the data folder stays'

	Write-Host 'Install through dotnet tool install'
	$options = @(Get-PrereleaseOption $feed)
	dotnet tool install TylerWarner.Inventor.Mcp --tool-path "$work\tool" --source $feed @options
	$tool = "$work\tool\tylerwarner-inventor-mcp.exe"
	& $tool install
	Assert ($LASTEXITCODE -eq 0) 'the installed tool runs the install command'
	Assert ((Split-Path (Get-Entry).command -Leaf) -eq 'dotnet.exe') 'the entry does not name the program of the tool'
	Assert ((Get-Entry).args[0] -eq "$current\TylerWarner.InventorMcp.Server.dll") 'the entry names the installed server'
	$server = Start-Server
	Stop-Server $server
	Assert ($server.Version -eq $version) "the server of the entry answers with version $version"
	& $tool uninstall
	Assert ($LASTEXITCODE -eq 0 -and -not (Test-Path $installRoot)) 'the installed tool runs the uninstall command'
}
finally {
	Remove-Item $registry -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host 'Each check passed.'
