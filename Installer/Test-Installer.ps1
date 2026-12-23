#Requires -Version 7.4
<#
.SYNOPSIS
	Installs, changes, upgrades and uninstalls the real MSI, and checks the result of each step.
.DESCRIPTION
	For a PC that holds nothing to lose, ex. a GitHub-hosted runner or a virtual machine. It writes to the real add-in
	folder and the real Claude Desktop configuration of the user, so it stops when one of them already exists.
	It needs no Inventor. A copy of ping.exe with the name Inventor.exe stands for a running Inventor.
.PARAMETER Msi
	The MSI to install.
.PARAMETER UpgradeMsi
	The same content with a higher version.
.PARAMETER RebuiltMsi
	A second build of UpgradeMsi with the same version.
.PARAMETER LogFolder
	The folder for the MSI logs.
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)]
	[string] $Msi,

	[Parameter(Mandatory)]
	[string] $UpgradeMsi,

	[Parameter(Mandatory)]
	[string] $RebuiltMsi,

	[Parameter(Mandatory)]
	[string] $LogFolder
)

$ErrorActionPreference = 'Stop'

$serverFolder = "$env:LOCALAPPDATA\Programs\TylerWarner\InventorMcp"
$server = "$serverFolder\Server\TylerWarner.InventorMcp.Server.exe"
$bundle = "$env:APPDATA\Autodesk\ApplicationPlugins\TylerWarner.InventorMcp.AddIn"
$claude = "$env:APPDATA\Claude"
$claudeConfig = "$claude\claude_desktop_config.json"
$dataFolder = "$env:LOCALAPPDATA\TylerWarner\InventorMcp"
$developmentFolder = "$env:APPDATA\Autodesk\Inventor 2026\Addins"
$developmentManifest = "$developmentFolder\TylerWarner.InventorMcp.AddIn.addin"

foreach ($path in $serverFolder, $bundle, $claude, $dataFolder, $developmentFolder) {
	if (Test-Path $path) {
		throw "$path exists. This test changes it, so it runs only on a clean PC."
	}
}

$Msi = (Resolve-Path $Msi).Path
$UpgradeMsi = (Resolve-Path $UpgradeMsi).Path
$RebuiltMsi = (Resolve-Path $RebuiltMsi).Path
$LogFolder = (New-Item $LogFolder -ItemType Directory -Force).FullName
$work = (New-Item (Join-Path ([IO.Path]::GetTempPath()) "inventor-mcp-$([Guid]::NewGuid())") -ItemType Directory).FullName

function Invoke-Msi([string] $Name, [string[]] $Arguments, [int] $ExpectedCode = 0) {
	$log = Join-Path $LogFolder "$Name.log"
	$process = Start-Process msiexec.exe -ArgumentList ($Arguments + '/qn', '/norestart', '/l*v', "`"$log`"") -PassThru

	if (-not $process.WaitForExit(120000)) {
		$process.Kill()
		throw "${Name}: msiexec did not end in 120 s. See $log."
	}

	if ($process.ExitCode -ne $ExpectedCode) {
		Get-Content $log -Tail 60 | Write-Host
		throw "${Name}: msiexec ended with $($process.ExitCode), not $ExpectedCode."
	}

	Get-Content $log -Raw
}

function Assert([bool] $Condition, [string] $Text) {
	if (-not $Condition) { throw "Failed: $Text" }
	Write-Host "  ok: $Text"
}

function Get-RegisteredCommand {
	(Get-Content $claudeConfig -Raw | ConvertFrom-Json).mcpServers.'tylerwarner-inventor-mcp'.command
}

# From the Windows Installer, because a per-user MSI has no entry in the Uninstall key of the registry.
function Get-InstalledVersion {
	$perUser = 2

	foreach ($product in (New-Object -ComObject WindowsInstaller.Installer).ProductsEx('', '', $perUser)) {
		if ($product.InstallProperty('ProductName') -eq 'TylerWarner Inventor MCP Server') {
			$product.InstallProperty('VersionString')
		}
	}
}

# Starts the installed server as a client does, with no .NET that it could find, and reads its first answer.
function Get-ServerAnswer {
	$start = [Diagnostics.ProcessStartInfo]::new($server)
	$start.RedirectStandardInput = $true
	$start.RedirectStandardOutput = $true
	$start.UseShellExecute = $false
	$start.Environment['PATH'] = "$env:SystemRoot\System32;$env:SystemRoot"
	$start.Environment['DOTNET_ROOT'] = $work
	$process = [Diagnostics.Process]::Start($start)

	try {
		$process.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"installer-test","version":"1"}}}')
		$answer = $process.StandardOutput.ReadLineAsync()

		if (-not $answer.Wait(30000)) { throw 'The server gave no answer in 30 s.' }

		$answer.Result
		$process.StandardInput.Close()

		if (-not $process.WaitForExit(30000)) { throw 'The server did not end after its input closed.' }
	}
	finally {
		if (-not $process.HasExited) { $process.Kill() }
	}
}

Write-Host 'Checks that stop the install'
$fakeInventor = Join-Path $work 'Inventor.exe'
Copy-Item "$env:SystemRoot\System32\ping.exe" $fakeInventor
$running = Start-Process $fakeInventor -ArgumentList '-n 300 127.0.0.1' -PassThru -WindowStyle Hidden

try {
	$log = Invoke-Msi 'inventor-runs' '/i', "`"$Msi`"" 1603
	Assert ($log -match 'Autodesk Inventor is running') 'a running Inventor stops the install with a message'
	Assert (-not $running.HasExited) 'the installer does not end Inventor'
	Assert (-not (Test-Path $server)) 'nothing is installed'
}
finally {
	if (-not $running.HasExited) { $running.Kill() }
	$running.WaitForExit()
}

$null = New-Item $developmentFolder -ItemType Directory -Force
Set-Content $developmentManifest '<Addin />'
$log = Invoke-Msi 'development-manifest' '/i', "`"$Msi`"" 1603
Assert ($log -match 'A development copy of the add-in is deployed') 'a development manifest stops the install with a message'
Remove-Item $developmentManifest

$null = New-Item $bundle -ItemType Directory -Force
$log = Invoke-Msi 'other-bundle' '/i', "`"$Msi`"" 1603
Assert ($log -match 'this installer did not install exists') 'a bundle of another source stops the install with a message'
Remove-Item $bundle

Write-Host 'Install'
$null = New-Item $claude -ItemType Directory
Set-Content $claudeConfig '{ "mcpServers": { "other": { "command": "other.exe" } } }'
$log = Invoke-Msi 'install' '/i', "`"$Msi`"", 'REGISTERCLAUDE=1'
Assert (Test-Path $server) 'the server is installed'

foreach ($release in 2025, 2026, 2027) {
	Assert (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.$release.addin") "the manifest of $release is installed"
	Assert ([bool](Get-ChildItem "$bundle\Contents\$release" -File)) "the add-in of $release is installed"
}

Assert ((Get-RegisteredCommand) -eq $server) 'Claude Desktop has the entry'
Assert ($log -match 'Claude Desktop: added') 'the MSI log has the output of the registration'

$answer = Get-ServerAnswer
Assert ($answer -match '"serverInfo"') 'the server answers with no .NET on the PC'
Assert (Test-Path $dataFolder) 'the server made its data folder'

Write-Host 'Change'
$null = Invoke-Msi 'remove-2025' '/i', "`"$Msi`"", 'REMOVE=AddIn2025'
Assert (-not (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.2025.addin")) 'the add-in of 2025 is removed'
Assert (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.2026.addin") 'the add-in of 2026 stays'
Assert (Test-Path $server) 'the server stays'

Write-Host 'Upgrade'
$before = Get-InstalledVersion
# The upgrade does not install 2025, so a development manifest of 2025 must not stop it.
$null = New-Item "$env:APPDATA\Autodesk\Inventor 2025\Addins" -ItemType Directory -Force
$manifest2025 = "$env:APPDATA\Autodesk\Inventor 2025\Addins\TylerWarner.InventorMcp.AddIn.addin"
Set-Content $manifest2025 '<Addin />'
$null = Invoke-Msi 'upgrade' '/i', "`"$UpgradeMsi`""
Remove-Item $manifest2025
$after = Get-InstalledVersion
Assert (@($after).Count -eq 1 -and $after -ne $before) "one version is installed: $before is now $after"
Assert (-not (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.2025.addin")) 'the upgrade keeps the selection'
Assert (Test-Path "$bundle\TylerWarner.InventorMcp.AddIn.2027.addin") 'the add-in of 2027 is installed'
Assert ((Get-RegisteredCommand) -eq $server) 'the upgrade keeps the Claude Desktop entry'
$null = Invoke-Msi 'downgrade' '/i', "`"$Msi`"" 1603
Assert ((Get-InstalledVersion) -eq $after) 'an older version does not replace a newer one'

$null = Invoke-Msi 'rebuilt' '/i', "`"$RebuiltMsi`""
Assert (@(Get-InstalledVersion).Count -eq 1) 'a second build of the same version replaces the first one'

Write-Host 'Uninstall'
$null = Invoke-Msi 'uninstall' '/x', "`"$RebuiltMsi`""
Assert (-not (Test-Path $serverFolder)) 'the server folder is gone'
Assert (-not (Test-Path $bundle)) 'the bundle folder is gone'
Assert (-not (Get-InstalledVersion)) 'Windows lists no installed version'
Assert (-not (Get-RegisteredCommand)) 'the Claude Desktop entry is gone'
Assert ((Get-Content $claudeConfig -Raw | ConvertFrom-Json).mcpServers.other.command -eq 'other.exe') 'the other entry stays'
Assert (Test-Path $dataFolder) 'the data folder stays'

Write-Host 'Each check passed.'
