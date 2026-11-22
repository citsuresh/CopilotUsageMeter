<#
.SYNOPSIS
  Waits until every Visual Studio (devenv.exe) process of one installation has exited, then installs a VSIX into the MAIN (non-Exp) instance.
.DESCRIPTION
  Copies the VSIX to a private staging folder and records its SHA-256, so a later rebuild cannot change what is installed.
  Polls for devenv.exe processes under -VsRoot (Exp instances included). When none remain it uninstalls the extension id (a failure
  is tolerated: it may not be installed) and installs the staged VSIX with VSIXInstaller /quiet /instanceIds, then verifies that the
  main hive contains the expected identity version. Never stops, closes or signals any process. Writes code-level status lines to a
  log file (no chat, repository or account data).
.PARAMETER VsixPath           VSIX to install (default: Release output of the Panel project).
.PARAMETER VsRoot             Visual Studio install root.
.PARAMETER InstanceId         Instance id of the main hive (folder 18.0_<id>).
.PARAMETER ExtensionId        Identity Id used for the uninstall and verification.
.PARAMETER PollSeconds        Seconds between checks for running Visual Studio processes.
.PARAMETER TimeoutHours       Give up (without installing) after this long. Default 24.
.PARAMETER LogPath            Status log (default %LOCALAPPDATA%\CopilotUsageMeter\logs\scheduled-vsix-install.log).
.PARAMETER DryRun             Validate inputs, stage and hash the VSIX, report running Visual Studio processes, then exit without waiting or installing.
.NOTES
  Modifies: the staging folder, the log, and (after the wait) the main Visual Studio extension hive. Does not survive a reboot or logoff.
  Example (detached): Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-File','.\scripts\agent\Install-VsixWhenVsClosed.ps1'
#>
[CmdletBinding()]
param(
    [string]$VsixPath,
    [string]$VsRoot = 'C:\Program Files\Microsoft Visual Studio\18\Insiders',
    [string]$InstanceId = '063a2394',
    [string]$ExtensionId = 'CopilotUsageMeter.Panel.citsuresh',
    [ValidateRange(1, 600)][int]$PollSeconds = 5,
    [ValidateRange(1, 168)][int]$TimeoutHours = 24,
    [string]$LogPath = (Join-Path $env:LOCALAPPDATA 'CopilotUsageMeter\logs\scheduled-vsix-install.log'),
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
Remove-Item Env:DOTNET_ROOT -ErrorAction SilentlyContinue

function Write-Status([string]$message) {
    $line = '{0:yyyy-MM-dd HH:mm:ss} {1}' -f (Get-Date), $message
    New-Item -ItemType Directory -Force -Path (Split-Path $LogPath) | Out-Null
    Add-Content -Path $LogPath -Value $line
    Write-Host $line
}

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $VsixPath) { $VsixPath = Join-Path $repo 'src\CopilotUsageMeter.Panel.Vsix\bin\Release\net48\CopilotUsageMeter.Panel.vsix' }
$installer = Join-Path $VsRoot 'Common7\IDE\VSIXInstaller.exe'
$devenvPath = Join-Path $VsRoot 'Common7\IDE\devenv.exe'
foreach ($f in $VsixPath, $installer, $devenvPath) { if (-not (Test-Path $f)) { throw "Not found: $f" } }

$staging = Join-Path $env:LOCALAPPDATA 'CopilotUsageMeter\staging'
New-Item -ItemType Directory -Force -Path $staging | Out-Null
$staged = Join-Path $staging 'CopilotUsageMeter.Panel.staged.vsix'
Copy-Item -LiteralPath $VsixPath -Destination $staged -Force
$hash = (Get-FileHash $staged -Algorithm SHA256).Hash

# The version comes from the staged package itself, not from the working tree.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($staged)
try {
    $entry = $zip.GetEntry('extension.vsixmanifest')
    if (-not $entry) { throw 'extension.vsixmanifest not found in the VSIX.' }
    $reader = New-Object IO.StreamReader($entry.Open())
    try { $manifestText = $reader.ReadToEnd() } finally { $reader.Dispose() }
} finally { $zip.Dispose() }
$identity = [regex]::Match($manifestText, "<Identity[^>]*Id=`"$([regex]::Escape($ExtensionId))`"[^>]*>").Value
$expected = [regex]::Match($identity, '\sVersion="([^"]*)"').Groups[1].Value
if (-not $expected) { throw "The VSIX does not contain identity '$ExtensionId'." }

function Get-RunningVs {
    @(Get-CimInstance Win32_Process -Filter "Name='devenv.exe'" |
        Where-Object { $_.ExecutablePath -and [string]::Equals($_.ExecutablePath, $devenvPath, [StringComparison]::OrdinalIgnoreCase) })
}

Write-Status "staged version=$expected sha256=$($hash.Substring(0, 16)) instance=$InstanceId running=$((Get-RunningVs).Count)"
if ($DryRun) { Write-Status 'dry run: no wait, no install'; return }

$deadline = (Get-Date).AddHours($TimeoutHours)
while ($true) {
    $running = Get-RunningVs
    if ($running.Count -eq 0) { break }
    if ((Get-Date) -gt $deadline) { Write-Status "timeout after $TimeoutHours h with $($running.Count) Visual Studio process(es) still running; nothing installed"; exit 2 }
    Start-Sleep -Seconds $PollSeconds
}

# Short grace period: VS can still be releasing files or a second window may be starting.
Start-Sleep -Seconds 5
if ((Get-RunningVs).Count -gt 0) {
    Write-Status 'Visual Studio started again during the grace period; resuming the wait'
    & $PSCommandPath -VsixPath $staged -VsRoot $VsRoot -InstanceId $InstanceId -ExtensionId $ExtensionId -PollSeconds $PollSeconds -TimeoutHours $TimeoutHours -LogPath $LogPath
    exit $LASTEXITCODE
}

if ((Get-FileHash $staged -Algorithm SHA256).Hash -ne $hash) { Write-Status 'staged VSIX changed; nothing installed'; exit 3 }
Write-Status 'no Visual Studio running; installing'
$common = @('/quiet', "/instanceIds:$InstanceId")
Start-Process $installer -ArgumentList ($common + "/uninstall:$ExtensionId") -Wait | Out-Null
$install = Start-Process $installer -ArgumentList ($common + "`"$staged`"") -Wait -PassThru
if ($install.ExitCode -ne 0) { Write-Status "installer failed with exit code $($install.ExitCode)"; exit 4 }

$hive = Join-Path $env:LOCALAPPDATA "Microsoft\VisualStudio\18.0_$InstanceId\Extensions"
$found = Get-ChildItem $hive -Recurse -Filter extension.vsixmanifest -ErrorAction SilentlyContinue |
    ForEach-Object { [regex]::Match((Get-Content $_.FullName -Raw), "<Identity[^>]*Id=`"$([regex]::Escape($ExtensionId))`"[^>]*>").Value } |
    Where-Object { $_ -match "\sVersion=`"$([regex]::Escape($expected))`"" }
if (-not $found) { Write-Status "install verification failed: version $expected not found in the main hive"; exit 5 }
Write-Status "installed version $expected into the main hive; reopen Visual Studio to load it"
