#Requires -Version 7.4
<#
.SYNOPSIS
	Installs, upgrades and uninstalls the real MSI on a PC that you use, and puts the server of the install command back.
.DESCRIPTION
	For a PC with Inventor and the Claude apps. Test-Installer.ps1 tests more cases, but only on a clean PC.
	Run it in a normal (not elevated) PowerShell 7 window outside Claude, with Inventor and all AI clients closed.

	Check      Compares the MSIs, and lists what stops the test on this PC. It changes nothing.
	Install    Records the installed package and the client entries, and uninstalls the package. Then it installs the MSI
	           with the client registration, and checks the files, the version, the entries and the answer of the server.
	Upgrade    Installs UpgradeMsi over it, and checks the same things. Skipped with no UpgradeMsi.
	Uninstall  Removes the MSI, and checks that only the logs and the settings stay.
	Restore    Removes the MSI if it is still there, installs the recorded package again, and puts the client entries back.
	           It changes nothing when no test waits, so it never removes an MSI that you installed yourself.
	All        Runs each phase in this order. Restore also runs after a failure.

	Between Install and Uninstall you can start Inventor and a client by hand. Close them before the next phase.
.PARAMETER Phase
	Check (default), Install, Upgrade, Uninstall, Restore or All.
.PARAMETER Msi
	The MSI to test. Default: the only MSI in artifacts\installer-test.
.PARAMETER UpgradeMsi
	An MSI with the same or a higher version, from another build. Default: the only MSI in artifacts\installer-test\upgrade.
.PARAMETER StartInventor
	The Inventor releases to start hidden from the installed server, ex. 2026,2027. It proves that the add-in loads.
.PARAMETER PackageSource
	The feed of the package to restore. Default: the feeds of .NET, which have nuget.org.
.PARAMETER LogFolder
	The folder for the MSI logs. Default: artifacts\installer-test\logs. The logs hold paths of the user.
.EXAMPLE
	pwsh Installer/Test-InstallerOnPC.ps1
.EXAMPLE
	pwsh Installer/Test-InstallerOnPC.ps1 -Phase All -StartInventor 2025,2026,2027
#>
[CmdletBinding()]
param(
	[ValidateSet('Check', 'Install', 'Upgrade', 'Uninstall', 'Restore', 'All')]
	[string] $Phase = 'Check',

	[string] $Msi,

	[string] $UpgradeMsi,

	# Text, because 'pwsh -File' gives '2026,2027' as one value.
	[string[]] $StartInventor = @(),

	[string] $PackageSource,

	[string] $LogFolder
)

$ErrorActionPreference = 'Stop'

$packageName = 'TylerWarner.Inventor.Mcp'
$productName = 'TylerWarner Inventor MCP Server'
$entryName = 'tylerwarner-inventor-mcp'
$releases = 2025, 2026, 2027
$installRoot = "$env:LOCALAPPDATA\Programs\TylerWarner\InventorMcp"
$server = "$installRoot\Server\TylerWarner.InventorMcp.Server.exe"
$bundle = "$env:APPDATA\Autodesk\ApplicationPlugins\TylerWarner.InventorMcp.AddIn"
$dataFolder = "$env:LOCALAPPDATA\TylerWarner\InventorMcp"
$configurations = [ordered]@{
	'Claude Code'    = "$env:USERPROFILE\.claude.json"
	'Claude Desktop' = "$env:APPDATA\Claude\claude_desktop_config.json"
}

$desktopPath = '\\WindowsApps\\Claude_|\\AnthropicClaude\\'

$testFolder = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts\installer-test'
$LogFolder = $LogFolder ? [IO.Path]::GetFullPath($LogFolder, $PWD.Path) : (Join-Path $testFolder 'logs')
# Not in LogFolder, so each phase finds it with no parameter. It exists from the first change until Restore is done.
$recordFile = Join-Path $testFolder 'installed-package.json'

$startReleases = @($StartInventor -split ',' | Where-Object { $_ } | ForEach-Object { [int] $_ })
$unknown = @($startReleases | Where-Object { $_ -notin $releases })

if ($unknown) {
	throw "The add-in does not support Inventor $($unknown -join ', ')."
}

$results = [Collections.Generic.List[object]]::new()
$script:currentPhase = $Phase

function Write-Phase([string] $Name) {
	$script:currentPhase = $Name
	Write-Host "`n=== $Name" -ForegroundColor Cyan
}

function Add-Check([string] $Name, [bool] $Passed, [string] $Detail = '') {
	$result = $Passed ? 'PASS' : 'FAIL'
	$results.Add([pscustomobject]@{ Phase = $script:currentPhase; Result = $result; Check = $Name; Detail = $Detail })
	Write-Host "  [$result] $Name$($Detail ? ": $Detail" : '')" -ForegroundColor ($Passed ? 'Green' : 'Red')
}

# The full path, because msiexec cannot open a path that holds '..'.
function Resolve-Msi([string] $Path, [string] $DefaultFolder) {
	if ($Path) {
		return (Resolve-Path $Path).Path
	}

	$found = @(Get-ChildItem $DefaultFolder -File -Filter '*.msi' -ErrorAction Ignore)

	if ($found.Count -gt 1) {
		throw "$DefaultFolder has $($found.Count) MSIs. Name one, or keep one."
	}

	$found.FullName
}

function Get-MsiProperty([string] $Path) {
	$database = (New-Object -ComObject WindowsInstaller.Installer).OpenDatabase($Path, 0)
	$view = $database.OpenView('SELECT `Property`, `Value` FROM `Property`')
	$null = $view.Execute()
	$properties = @{}

	while ($record = $view.Fetch()) {
		$properties[$record.StringData(1)] = $record.StringData(2)
	}

	$null = $view.Close()
	$properties
}

# From the Windows Installer, because a per-user MSI has no entry in the Uninstall key of the registry.
function Get-InstalledMsi {
	$perUser = 2

	foreach ($product in (New-Object -ComObject WindowsInstaller.Installer).ProductsEx('', '', $perUser)) {
		if ($product.InstallProperty('ProductName') -eq $productName) {
			[pscustomobject]@{ Code = $product.ProductCode(); Version = $product.InstallProperty('VersionString') }
		}
	}
}

function Get-InstalledPackageVersion {
	$link = Get-Item "$installRoot\Current" -ErrorAction Ignore
	$link.LinkTarget ? (Split-Path $link.LinkTarget -Leaf) : $null
}

# With the add-in. The uninstall command removes it before the server.
function Test-PackageInstalled([string] $Version) {
	(Get-InstalledPackageVersion) -eq $Version -and (Test-Path "$bundle\install.json")
}

function Get-ServerProcess {
	Get-CimInstance Win32_Process | Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match 'TylerWarner\.InventorMcp\.Server\.(dll|exe)' }
}

# The program that started a server, and the window that it is in, ex. "claude.exe 1234 in WindowsTerminal.exe, since 11:09".
function Get-ServerClient($Server) {
	$client = Get-CimInstance Win32_Process -Filter "ProcessId = $($Server.ParentProcessId)"

	# Windows can give the id of a program that ended to a new one.
	if (-not $client -or $client.CreationDate -gt $Server.CreationDate) {
		return "server $($Server.ProcessId), whose client ended"
	}

	$shells = 'pwsh.exe', 'powershell.exe', 'cmd.exe', 'bash.exe', 'node.exe'
	$window = $client

	do {
		$window = Get-CimInstance Win32_Process -Filter "ProcessId = $($window.ParentProcessId)"
	} while ($window.Name -in $shells)

	$place = $window -and $window.Name -ne 'explorer.exe' ? " in $($window.Name)" : ''
	"$($client.Name) $($client.ProcessId)$place, since $($client.CreationDate.ToString('HH:mm'))"
}

# Claude Code is also claude.exe, and can stay open when it has no server.
function Get-ClaudeDesktopProcess {
	Get-Process claude -ErrorAction Ignore | Where-Object Path -Match $desktopPath
}

# What stops the test. The programs are first, because the user can close them.
function Get-Blocker {
	$inventor = @(Get-Process Inventor -ErrorAction Ignore)
	$servers = @(Get-ServerProcess)

	if ($inventor) { "Inventor runs (process $($inventor.Id -join ', ')). Close it." }
	if ($servers) {
		$clients = $servers | ForEach-Object { Get-ServerClient $_ } | Sort-Object -Unique
		"The server runs. Close each AI client that uses it, also each Claude Code session in a terminal: $($clients -join '; ')."
	}
	if (Get-ClaudeDesktopProcess) { 'Claude Desktop runs. Quit it from the tray.' }

	# Not the service and its helpers, which have no /i and no /x.
	$installers = @(Get-CimInstance Win32_Process -Filter "Name = 'msiexec.exe'" | Where-Object CommandLine -Match '\s[/-](i|x|package|uninstall)\b')
	if ($installers) { "Windows Installer runs (process $($installers.ProcessId -join ', ')). Wait until it ends." }

	# The uninstall command changes Claude Code first, so a file that it cannot read must stop the test before that.
	try { $null = Get-ClientEntry } catch { $_.Exception.Message }

	if ([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')) {
		'This window is elevated. Use a normal window, because the MSI installs for one user.'
	}

	foreach ($release in $releases) {
		$manifest = "$env:APPDATA\Autodesk\Inventor $release\Addins\TylerWarner.InventorMcp.AddIn.addin"
		if (Test-Path $manifest) { "A development copy of the add-in is deployed: $manifest. Remove it." }
	}

	if ((Test-Path $bundle) -and -not (Test-Path "$bundle\install.json") -and -not (Get-InstalledMsi)) {
		"The install command did not make $bundle. Remove it."
	}
}

function Assert-Ready {
	# A server that 'claude mcp get' started needs some seconds to end.
	$limit = [DateTime]::UtcNow.AddSeconds(15)

	while ((Get-ServerProcess) -and [DateTime]::UtcNow -lt $limit) {
		Start-Sleep -Milliseconds 500
	}

	$blockers = @(Get-Blocker)

	if ($blockers) {
		throw "This phase cannot start.`n$($blockers -join "`n")"
	}
}

# Each entry as JSON, or '' for none. An entry can hold a secret in 'env', so show only its command (see Get-EntryCommand).
function Get-ClientEntry {
	$entries = [ordered]@{}

	foreach ($client in $configurations.Keys) {
		$file = $configurations[$client]
		$text = (Test-Path $file) ? (Get-Content $file -Raw) : ''
		$entries[$client] = ''

		if ([string]::IsNullOrWhiteSpace($text)) { continue }

		# Strict, as the setup of the server: a comment or a second property with the same name throws.
		try {
			$servers = [Text.Json.Nodes.JsonNode]::Parse($text)['mcpServers']
			$entry = $null -eq $servers ? $null : $servers[$entryName]
		}
		catch {
			throw "The configuration of $client is not valid JSON: $file. $($_.Exception.GetBaseException().Message)"
		}

		if ($null -ne $entry) { $entries[$client] = $entry.ToJsonString() }
	}

	$entries
}

function Get-EntryCommand([string] $Entry) {
	$content = $Entry ? ($Entry | ConvertFrom-Json -AsHashtable) : $null
	$content ? "$($content.command) $($content.args -join ' ')".Trim() : ''
}

# Claude Code writes the default values also when the user left them out.
function Test-SameEntry([string] $First, [string] $Second) {
	if (-not $First -or -not $Second) { return $First -eq $Second }

	$nodes = foreach ($text in $First, $Second) {
		$node = [Text.Json.Nodes.JsonNode]::Parse($text)

		foreach ($default in @{ type = '"stdio"'; args = '[]'; env = '{}' }.GetEnumerator()) {
			if ($null -ne $node[$default.Key] -and $node[$default.Key].ToJsonString() -eq $default.Value) { $null = $node.Remove($default.Key) }
		}

		$node.ToJsonString()
	}

	[Text.Json.Nodes.JsonNode]::DeepEquals([Text.Json.Nodes.JsonNode]::Parse($nodes[0]), [Text.Json.Nodes.JsonNode]::Parse($nodes[1]))
}

# Through its own command, because a session of Claude Code can write the file at the same time.
function Set-ClaudeCodeEntry([string] $Current, [string] $Entry) {
	# Claude Desktop also has a claude.exe, which takes no mcp command.
	$claude = @(Get-Command claude, "$env:USERPROFILE\.local\bin\claude.exe" -All -CommandType Application, ExternalScript -ErrorAction Ignore |
		Where-Object Source -NotMatch $desktopPath)[0]

	if (-not $claude) { throw 'The claude command was not found.' }

	# Claude Code refuses this in its own session, so that a person sees each new server. Stop before the entry is removed.
	if ($Entry -and $env:CLAUDECODE) {
		throw 'The entry has content that a session of Claude Code cannot put back (ex. env). Run -Phase Restore in a terminal outside Claude Code.'
	}

	if ($Current) {
		$null = & $claude mcp remove --scope user $entryName 2>&1
		if ($LASTEXITCODE -ne 0) { throw "'claude mcp remove' ended with $LASTEXITCODE." }
	}

	if ($Entry) {
		# From the input, so a value of 'env' is not in the command line.
		$null = $Entry | & $claude mcp add-json --scope user $entryName - 2>&1
		if ($LASTEXITCODE -ne 0) { throw "'claude mcp add-json' ended with $LASTEXITCODE." }
	}
}

# Claude Desktop is closed in each phase that changes something.
function Set-ClaudeDesktopEntry([string] $Entry) {
	$file = $configurations['Claude Desktop']
	$text = (Test-Path $file) ? (Get-Content $file -Raw) : ''
	$root = [Text.Json.Nodes.JsonNode]::Parse([string]::IsNullOrWhiteSpace($text) ? '{}' : $text)

	if ($null -eq $root['mcpServers']) { $root['mcpServers'] = [Text.Json.Nodes.JsonObject]::new() }

	$servers = $root['mcpServers']
	$null = $servers.Remove($entryName)

	if ($Entry) { $servers[$entryName] = [Text.Json.Nodes.JsonNode]::Parse($Entry) }

	$options = [Text.Json.JsonSerializerOptions]::new()
	$options.WriteIndented = $true
	$options.Encoder = [Text.Encodings.Web.JavaScriptEncoder]::UnsafeRelaxedJsonEscaping

	# In one step, so a failure leaves the old file.
	[IO.File]::WriteAllText("$file.tmp", $root.ToJsonString($options))
	[IO.File]::Move("$file.tmp", $file, $true)
}

function Invoke-Msi([string] $Name, [string[]] $Arguments) {
	$log = Join-Path $LogFolder "$Name.log"
	Write-Host "  msiexec $Arguments"
	$process = Start-Process msiexec.exe -ArgumentList ($Arguments + '/qn', '/norestart', '/l*v', "`"$log`"") -PassThru

	# No kill after the limit: an msiexec that ends in the middle leaves a part of the product.
	if (-not $process.WaitForExit(300000)) {
		throw "msiexec still runs after 5 minutes. Wait until it ends, and run the Restore phase. Log: $log"
	}

	# 3010 is a success that needs a restart. It fails here, because a file was in use.
	Add-Check "msiexec $Name" ($process.ExitCode -eq 0) "exit code $($process.ExitCode), log $log"

	if ($process.ExitCode -ne 0) {
		throw "msiexec failed. Read the log: $log"
	}
}

function Invoke-Package([string] $Version, [string[]] $Arguments) {
	$source = $script:PackageSource ? @('--source', $script:PackageSource) : @()
	dotnet tool exec "$packageName@$Version" --yes @source @Arguments | Out-Host

	if ($LASTEXITCODE -ne 0) {
		throw "'$($Arguments[0])' of the package $Version ended with $LASTEXITCODE."
	}
}

# Sends requests to the installed server as a client does, and gives the result of each one.
function Invoke-Server([scriptblock] $Use) {
	$start = [Diagnostics.ProcessStartInfo]::new($server)
	$start.RedirectStandardInput = $true
	$start.RedirectStandardOutput = $true
	$start.UseShellExecute = $false
	$process = [Diagnostics.Process]::Start($start)
	$script:requestId = 0

	function Send([string] $Method, [hashtable] $Parameters, [int] $Seconds = 30) {
		$script:requestId++
		$process.StandardInput.WriteLine((@{ jsonrpc = '2.0'; id = $script:requestId; method = $Method; params = $Parameters } | ConvertTo-Json -Depth 9 -Compress))
		$limit = [DateTime]::UtcNow.AddSeconds($Seconds)

		while ($true) {
			$line = $process.StandardOutput.ReadLineAsync()

			if (-not $line.Wait([int] [Math]::Max(0, ($limit - [DateTime]::UtcNow).TotalMilliseconds))) {
				throw "The server gave no answer to $Method in $Seconds s."
			}

			if ($null -eq $line.Result) {
				throw 'The server ended.'
			}

			$answer = $line.Result | ConvertFrom-Json -AsHashtable

			# The server also sends notifications and requests of its own.
			if ($answer.id -eq $script:requestId -and -not $answer.method) {
				return $answer.result
			}
		}
	}

	try {
		$first = Send 'initialize' @{ protocolVersion = '2025-06-18'; capabilities = @{}; clientInfo = @{ name = 'installer-test'; version = '1' } }
		$process.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
		& $Use $first
	}
	finally {
		# The server then closes the hidden Inventor that it started, and ends.
		$process.StandardInput.Close()

		if (-not $process.WaitForExit(60000)) {
			$process.Kill()
			Add-Check 'The server ends when its input closes' $false
		}
	}
}

function Test-Installed([string] $ExpectedVersion) {
	$products = @(Get-InstalledMsi)
	Add-Check "Windows lists one product, version $ExpectedVersion" ($products.Count -eq 1 -and $products[0].Version -eq $ExpectedVersion) ($products.Version -join ', ')
	Add-Check 'The server is installed' (Test-Path $server)

	foreach ($release in $releases) {
		$manifest = "$bundle\TylerWarner.InventorMcp.AddIn.$release.addin"
		$assembly = (Test-Path $manifest) ? ([xml](Get-Content $manifest -Raw)).SelectSingleNode('//Assembly').InnerText : $null
		Add-Check "The add-in of $release is installed" ([bool] $assembly -and (Test-Path (Join-Path $bundle $assembly)))
	}

	$forbidden = @(Get-ChildItem $installRoot, $bundle -Recurse -File -Include 'Autodesk.*', '*.pdb' -ErrorAction Ignore)
	Add-Check 'No Autodesk file and no symbol file is installed' ($forbidden.Count -eq 0) ($forbidden.Name -join ', ')

	foreach ($client in $configurations.Keys) {
		# The registration skips a client that this user does not have.
		if (Test-Path $configurations[$client]) {
			$entry = Get-EntryCommand (Get-ClientEntry)[$client]
			Add-Check "$client starts the installed server" ($entry -eq $server) $entry
		}
	}

	Invoke-Server {
		param($First)
		$tools = (Send 'tools/list' @{}).tools
		Add-Check 'The server answers and lists its tools' ($tools.Count -gt 0) "version $($First.serverInfo.version), $($tools.Count) tools"
	}
}

function Test-Inventor([int] $Release) {
	Invoke-Server {
		$text = (Send 'tools/call' @{ name = 'inventor_start'; arguments = @{ version = $Release; hidden = $true } } 180).content[0].text
		$started = ($text | ConvertFrom-Json -AsHashtable -ErrorAction Ignore).status -in 'started', 'still-starting'

		# Only the add-in can answer inventor_session. A slow start needs more than one wait.
		for ($attempt = 1; $started -and $attempt -le 4; $attempt++) {
			$text = (Send 'tools/call' @{ name = 'inventor_session'; arguments = @{ waitSeconds = 45 } } 90).content[0].text
			$session = ($text | ConvertFrom-Json -AsHashtable -ErrorAction Ignore).session
			if ($session) { break }
		}

		Add-Check "Inventor $Release loads the add-in" ($session.releaseYear -eq $Release) ($session ? $session.version : $text)
	}

	$limit = [DateTime]::UtcNow.AddSeconds(60)

	while ((Get-Process Inventor -ErrorAction Ignore) -and [DateTime]::UtcNow -lt $limit) {
		Start-Sleep -Seconds 1
	}

	Add-Check "The hidden Inventor $Release closes" (-not (Get-Process Inventor -ErrorAction Ignore))
}

function Invoke-CheckPhase {
	Write-Phase 'Check'
	Add-Check 'There is an MSI to test' ([bool] $Msi) ($Msi ? $Msi : "Give -Msi, or put one MSI in $testFolder")

	if ($Msi) {
		$new = Get-MsiProperty $Msi
		Add-Check "The MSI is '$productName'" ($new.ProductName -eq $productName) "$($new.ProductName) $($new.ProductVersion)"

		if ($UpgradeMsi) {
			$upgrade = Get-MsiProperty $UpgradeMsi
			Add-Check 'The upgrade has the same upgrade code' ($upgrade.UpgradeCode -eq $new.UpgradeCode) $upgrade.UpgradeCode
			Add-Check 'The upgrade is another build' ($upgrade.ProductCode -ne $new.ProductCode) $upgrade.ProductCode
			Add-Check 'The upgrade is not older' ([version] $upgrade.ProductVersion -ge [version] $new.ProductVersion) $upgrade.ProductVersion
		}
		else {
			Write-Host '  No UpgradeMsi. The Upgrade phase will be skipped.' -ForegroundColor Yellow
		}
	}

	$products = @(Get-InstalledMsi)
	Add-Check 'No MSI of the server is installed' ($products.Count -eq 0) ($products.Version -join ', ')
	Add-Check 'No test waits for the Restore phase' (-not (Test-Path $recordFile)) ((Test-Path $recordFile) ? 'Run -Phase Restore first' : '')

	$blockers = @(Get-Blocker)
	Add-Check 'Nothing stops the test on this PC' ($blockers.Count -eq 0) ($blockers -join ' ')
	$version = Get-InstalledPackageVersion
	Write-Host "  $($version ? "The package $version is installed. The test removes it and puts it back." : 'No package is installed, so there is nothing to put back.')"
}

function Invoke-InstallPhase {
	Write-Phase 'Install'

	if (-not $Msi) { throw "There is no MSI to test. Give -Msi, or put one MSI in $testFolder." }
	if (Get-InstalledMsi) { throw 'The MSI is already installed. Run the Restore phase, or uninstall an MSI of your own in the Windows settings.' }
	if (Test-Path $recordFile) { throw 'An earlier test waits. Run the Restore phase first.' }

	Assert-Ready
	$version = Get-InstalledPackageVersion
	$entries = Get-ClientEntry
	$selected = $version ? (Get-Content "$bundle\install.json" -Raw -ErrorAction Ignore | ConvertFrom-Json).Releases : $null

	# Also with no package, because the record tells Uninstall and Restore that the MSI is from this test.
	@{ Version = $version; Releases = @($selected); Entries = $entries; PackageSource = $PackageSource } | ConvertTo-Json -Depth 5 | Set-Content $recordFile

	if ($version) {
		# The same version as Restore needs, so a package that .NET cannot get stops the test before it removes anything.
		try {
			Invoke-Package $version 'uninstall'
		}
		catch {
			# A record would stop the next test. Keep it when the command stopped after it changed a client.
			$now = Get-ClientEntry
			$changed = @($entries.Keys | Where-Object { -not (Test-SameEntry $entries[$_] $now[$_]) })
			if ((Test-PackageInstalled $version) -and -not $changed) { Remove-Item $recordFile }
			throw
		}

		Add-Check "The package $version is uninstalled" (-not (Get-InstalledPackageVersion) -and -not (Test-Path $bundle))
	}

	Invoke-Msi 'install' '/i', "`"$Msi`"", 'REGISTERCLAUDE=1'
	Test-Installed (Get-MsiProperty $Msi).ProductVersion

	foreach ($release in $startReleases) {
		Test-Inventor $release
	}
}

function Invoke-UpgradePhase {
	Write-Phase 'Upgrade'

	if (-not $UpgradeMsi) {
		Write-Host '  Skipped: no UpgradeMsi.' -ForegroundColor Yellow
		return
	}

	if (-not (Test-Path $recordFile)) { throw 'No test runs. Run the Install phase first.' }
	if (-not (Get-InstalledMsi)) { throw 'The MSI is not installed. Run the Install phase first.' }

	Assert-Ready
	Invoke-Msi 'upgrade' '/i', "`"$UpgradeMsi`""
	Test-Installed (Get-MsiProperty $UpgradeMsi).ProductVersion
}

function Invoke-UninstallPhase {
	Write-Phase 'Uninstall'

	if (-not (Test-Path $recordFile)) { throw 'No test runs, so an installed MSI is not from this test. It stays.' }

	$products = @(Get-InstalledMsi)

	if (-not $products) { throw 'The MSI is not installed.' }

	Assert-Ready

	foreach ($product in $products) {
		Invoke-Msi "uninstall-$($product.Version)" '/x', $product.Code
	}

	Add-Check 'Windows lists no product' (-not (Get-InstalledMsi))
	Add-Check 'The server folder is gone' (-not (Test-Path $installRoot)) $installRoot
	Add-Check 'The add-in folder is gone' (-not (Test-Path $bundle)) $bundle
	Add-Check 'The logs and the settings stay' (Test-Path $dataFolder) $dataFolder

	foreach ($client in $configurations.Keys) {
		$entry = Get-EntryCommand (Get-ClientEntry)[$client]
		Add-Check "$client has no entry of the MSI" ($entry -ne $server) $entry
	}
}

function Invoke-RestorePhase {
	Write-Phase 'Restore'

	if (-not (Test-Path $recordFile)) {
		Write-Host "  No test waits, so there is nothing to put back.$((Get-InstalledMsi) ? ' The installed MSI is not from this test, and stays.' : '')"
		return
	}

	# Before the look for the MSI, because an msiexec that still runs can add it later.
	Assert-Ready

	if (Get-InstalledMsi) {
		Invoke-UninstallPhase
		Write-Phase 'Restore'
		Assert-Ready
	}

	$record = Get-Content $recordFile -Raw | ConvertFrom-Json -AsHashtable
	$script:PackageSource = $script:PackageSource ? $script:PackageSource : $record.PackageSource

	if ($record.Version) {
		# An uninstall command that failed at a client leaves the package.
		if (-not (Test-PackageInstalled $record.Version)) {
			$selection = @($record.Releases | Where-Object { $_ } | ForEach-Object { '--release', "$_" })
			Invoke-Package $record.Version (@('install') + $selection)
		}

		Add-Check "The package $($record.Version) is installed again" (Test-PackageInstalled $record.Version) (Get-InstalledPackageVersion)
	}

	$isRestored = -not $record.Version -or (Test-PackageInstalled $record.Version)

	foreach ($client in $configurations.Keys) {
		$isSame = Restore-ClientEntry $client $record.Entries[$client]
		$isRestored = $isRestored -and $isSame
	}

	if ($isRestored) {
		Remove-Item $recordFile
	}
	else {
		Write-Host "  The record stays: $recordFile. Correct the problem and run Restore again, or put the rest back by hand and delete the record." -ForegroundColor Yellow
	}
}

# The install command writes only the command of an entry, and adds the server to each client.
function Restore-ClientEntry([string] $Client, [string] $Entry) {
	$problem = ''

	try {
		$current = (Get-ClientEntry)[$Client]

		if (-not (Test-SameEntry $current $Entry)) {
			if ($Client -eq 'Claude Code') { Set-ClaudeCodeEntry $current $Entry } else { Set-ClaudeDesktopEntry $Entry }
		}

		$isSame = Test-SameEntry (Get-ClientEntry)[$Client] $Entry
	}
	catch {
		$isSame = $false
		$problem = $_.Exception.Message
	}

	Add-Check "$Client has the same entry as before" $isSame ($problem ? $problem : (Get-EntryCommand $Entry))
	$isSame
}

$needsMsi = $Phase -in 'Check', 'Install', 'All'
$needsUpgrade = $Phase -in 'Check', 'Upgrade', 'All'
$Msi = $needsMsi ? (Resolve-Msi $Msi $testFolder) : ''
$UpgradeMsi = $needsUpgrade ? (Resolve-Msi $UpgradeMsi (Join-Path $testFolder 'upgrade')) : ''
$null = New-Item $LogFolder, $testFolder -ItemType Directory -Force

# The record keeps it, and Restore can run in another folder.
if ($PackageSource -and (Test-Path $PackageSource)) { $PackageSource = (Resolve-Path $PackageSource).Path }

try {
	switch ($Phase) {
		'Check' { Invoke-CheckPhase }
		'Install' { Invoke-InstallPhase }
		'Upgrade' { Invoke-UpgradePhase }
		'Uninstall' { Invoke-UninstallPhase }
		'Restore' { Invoke-RestorePhase }
		'All' {
			Invoke-CheckPhase

			if ($results.Result -contains 'FAIL') {
				throw 'The Check phase failed, so nothing changed.'
			}

			try {
				Invoke-InstallPhase
				Invoke-UpgradePhase
				Invoke-UninstallPhase
			}
			catch {
				# Here, because an error of Restore would replace this one.
				Add-Check 'Each phase ran to its end' $false $_.Exception.Message
			}
			finally {
				Invoke-RestorePhase
			}
		}
	}
}
catch {
	Add-Check 'The phase ran to its end' $false $_.Exception.Message
}

$failed = @($results | Where-Object Result -EQ 'FAIL')
Write-Host "`n=== Summary" -ForegroundColor Cyan
$results | Group-Object Phase | ForEach-Object {
	[pscustomobject]@{ Phase = $_.Name; Passed = @($_.Group | Where-Object Result -EQ 'PASS').Count; Failed = @($_.Group | Where-Object Result -EQ 'FAIL').Count }
} | Format-Table -AutoSize | Out-Host
$failed | ForEach-Object { Write-Host "  FAIL $($_.Phase): $($_.Check). $($_.Detail)" -ForegroundColor Red }
Write-Host "$($results.Count - $failed.Count) passed, $($failed.Count) failed. Logs: $LogFolder"

if (Test-Path $recordFile) {
	Write-Host 'Your setup is not back yet. Run this script with -Phase Restore.' -ForegroundColor Yellow
}

exit ($failed ? 1 : 0)
