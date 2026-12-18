<#
.SYNOPSIS
  Waits until every Visual Studio (devenv.exe) process of one installation has exited, then installs a VSIX into the MAIN (non-Exp) instance.
.DESCRIPTION
  Copies the VSIX to a private staging folder and records its SHA-256, so a later rebuild cannot change what is installed.
  Polls for devenv.exe processes under -VsRoot (Exp instances included). When none remain it uninstalls the extension id (a failure
  is tolerated: it may not be installed) and installs the staged VSIX with VSIXInstaller /quiet /instanceIds, then verifies that the
  main hive holds exactly one copy of the extension, with the expected version and DLLs identical to the package. Before installing it also
  waits for this Visual Studio's MSBuild nodes to exit, and afterwards runs devenv /UpdateConfiguration. Optionally reopens a solution and
  checks that the new window responds. Never stops, closes or signals any process unless -CloseMainVs is given. Then it does what the
  VsCopilotChatVoice deployment helper does: every main (non-Exp) Visual Studio is first inspected through its exact running-object-table
  entry (executable path, no RootSuffix, all documents saved, solution saved, design mode). If any check fails nothing is closed. Otherwise
  each gets DTE.Quit() (File > Exit); nothing is saved, debugging is not stopped and no process is killed. Exp instances are never closed;
  the install waits for them. Writes code-level status lines to a log file (no chat, repository or account data).
.PARAMETER VsixPath           VSIX to install (default: Release output of the Panel project).
.PARAMETER VsRoot             Visual Studio install root.
.PARAMETER InstanceId         Instance id of the main hive (folder 18.0_<id>).
.PARAMETER ExtensionId        Identity Id used for the uninstall and verification.
.PARAMETER PollSeconds        Seconds between checks for running Visual Studio processes.
.PARAMETER TimeoutHours       Give up (without installing) after this long. Default 24.
.PARAMETER LogPath            Status log (default %LOCALAPPDATA%\CopilotUsageMeter\logs\scheduled-vsix-install.log).
.PARAMETER MSBuildWaitSeconds Seconds to wait for MSBuild nodes of this Visual Studio to exit before installing (default 180); installs nothing on timeout.
.PARAMETER ReopenSolution   Solution path(s) to open in the main Visual Studio after a verified install; waits until each window responds. With -CloseMainVs and no
                            value, the solutions that were open in the closed main instances are reopened. Without -CloseMainVs nothing is reopened.
.PARAMETER NoReopen         Do not start Visual Studio again after the install.
.PARAMETER Replace          Uninstall the extension first, then install (needed when the same version is already installed). A failed uninstall stops the script.
.PARAMETER CloseMainVs      Opt in: after -CloseDelaySeconds, verify and gracefully quit (DTE.Quit) every main Visual Studio of this installation. Refuses, closing nothing,
                            when any has unsaved documents/solution or is debugging. Exp instances are not closed.
.PARAMETER CloseWaitSeconds Seconds to wait for each quit request to finish (default 120, maximum 120); no process is killed on timeout.
.PARAMETER CloseDelaySeconds Seconds to wait before the close request, so the chat that started this can finish its reply (default 0).
.PARAMETER InNewWindow      Run in a new visible PowerShell console that shows each step and stays open at the end; this call returns at once.
.PARAMETER DryRun Validate inputs, stage and hash the VSIX, report running Visual Studio processes, then exit without waiting or installing.
.NOTES
  Modifies: the staging folder, the log, and (after the wait) the main Visual Studio extension hive. Does not survive a reboot or logoff.
  Example (detached): Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-File','.\scripts\agent\Install-MainVsix.ps1'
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
    [ValidateRange(0, 600)][int]$MSBuildWaitSeconds = 180,
    [string[]]$ReopenSolution,
    [switch]$CloseMainVs,
    [ValidateRange(1, 120)][int]$CloseWaitSeconds = 120,
    [ValidateRange(0, 600)][int]$CloseDelaySeconds = 0,
    [switch]$InNewWindow,
    [switch]$Replace,
    [switch]$NoReopen,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
if ($InNewWindow) {
    $relaunch = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-NoExit', '-File', ('"' + $PSCommandPath + '"'))
    foreach ($name in $PSBoundParameters.Keys) {
        if ($name -eq 'InNewWindow') { continue }
        $value = $PSBoundParameters[$name]
        if ($value -is [switch]) { if ($value.IsPresent) { $relaunch += "-$name" } }
        else { $relaunch += "-$name"; $relaunch += ('"' + $value + '"') }
    }
    Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList $relaunch | Out-Null
    Write-Host 'Started a visible PowerShell window that shows the progress; it stays open when finished.'
    return
}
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
if ($ReopenSolution) {
    $ReopenSolution = @($ReopenSolution | ForEach-Object {
        if ($_ -match '["\r\n]') { throw 'Unsupported solution path.' }
        (Resolve-Path -LiteralPath $_).Path
    })
}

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
    $packageHashes = @{}
    foreach ($dll in $zip.Entries | Where-Object { $_.FullName -like '*.dll' }) {
        $stream = $dll.Open()
        try {
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $packageHashes[$dll.FullName.Replace('/', '\')] = [BitConverter]::ToString($sha.ComputeHash($stream)) } finally { $sha.Dispose() }
        } finally { $stream.Dispose() }
    }
} finally { $zip.Dispose() }
$identity = [regex]::Match($manifestText, "<Identity[^>]*Id=`"$([regex]::Escape($ExtensionId))`"[^>]*>").Value
$expected = [regex]::Match($identity, '\sVersion="([^"]*)"').Groups[1].Value
if (-not $expected) { throw "The package $([IO.Path]::GetFileName($VsixPath)) does not contain the configured extension identity." }
$displayName = [regex]::Match($manifestText, '<DisplayName>([^<]*)</DisplayName>').Groups[1].Value
if (-not $displayName -or $displayName.StartsWith('%')) { $displayName = [IO.Path]::GetFileNameWithoutExtension($VsixPath) }
$packageLabel = "$([IO.Path]::GetFileName($VsixPath)) $expected"

function Get-RunningVs {
    @(Get-CimInstance Win32_Process -Filter "Name='devenv.exe'" |
        Where-Object { $_.ExecutablePath -and [string]::Equals($_.ExecutablePath, $devenvPath, [StringComparison]::OrdinalIgnoreCase) })
}

Write-Status "[1/5] Package verified: $packageLabel, sha256=$($hash.Substring(0, 16)), instance=$InstanceId, running VS=$(@(Get-RunningVs).Count)"
if ($DryRun) { Write-Status 'dry run: no wait, no install'; return }

function Test-IsExp($process) { $process.CommandLine -match '(?i)(?:^|\s)"?[/\-]RootSuffix' }

function Invoke-DteMainVs([int]$ProcessId, [bool]$Quit) {
    $interop = Join-Path $VsRoot 'Common7\IDE\PublicAssemblies\Microsoft.VisualStudio.Interop.dll'
    Add-Type -Path $interop
    if (-not ('CumMainExit.Native' -as [type])) {
        Add-Type -ReferencedAssemblies $interop -TypeDefinition @'
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using EnvDTE;
namespace CumMainExit
{
    public static class Native
    {
        public static string Inspect(int pid, bool quit)
        {
            object[] args = { (uint)0, null };
            typeof(Marshal).GetMethod("CreateBindCtx", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
            var context = (IBindCtx)args[1];
            IRunningObjectTable rot;
            context.GetRunningObjectTable(out rot);
            IEnumMoniker iterator;
            rot.EnumRunning(out iterator);
            var monikers = new IMoniker[1];
            while (iterator.Next(1, monikers, IntPtr.Zero) == 0)
            {
                string name;
                monikers[0].GetDisplayName(context, null, out name);
                if (name != "!VisualStudio.DTE.18.0:" + pid) continue;
                object instance;
                rot.GetObject(monikers[0], out instance);
                var dte = (DTE)instance;
                if (dte.Debugger.CurrentMode != dbgDebugMode.dbgDesignMode)
                    throw new InvalidOperationException("debugging is in progress");
                if (!String.IsNullOrEmpty(dte.Solution.FullName) && !dte.Solution.Saved)
                    throw new InvalidOperationException("the solution is unsaved");
                int unsaved = 0;
                for (int i = 1; i <= dte.Documents.Count; i++)
                    if (!dte.Documents.Item(i).Saved) unsaved++;
                if (unsaved != 0) throw new InvalidOperationException(unsaved + " document(s) are unsaved");
                string solution = dte.Solution.FullName;
                if (quit) dte.Quit();
                return solution;
            }
            throw new InvalidOperationException("the exact Visual Studio running-object-table entry is unavailable");
        }
    }
}
'@
    }
    [CumMainExit.Native]::Inspect($ProcessId, $Quit)
}

$closedSolutions = @()
if ($CloseMainVs) {
    $mains = @(Get-RunningVs | Where-Object { -not [string]::IsNullOrWhiteSpace($_.CommandLine) -and -not (Test-IsExp $_) })
    if (@(Get-RunningVs | Where-Object { [string]::IsNullOrWhiteSpace($_.CommandLine) }).Count -gt 0) { Write-Status 'a Visual Studio command line cannot be inspected; nothing closed'; exit 9 }
    Write-Status "[2/5] Checking $($mains.Count) main Visual Studio instance(s) before closing: PID $(($mains | ForEach-Object ProcessId) -join ', ')"
    foreach ($vs in $mains) {
        try { $open = Invoke-DteMainVs $vs.ProcessId $false; if ($open) { $closedSolutions += $open } } catch { Write-Status "Visual Studio PID $($vs.ProcessId) not safe to close: $($_.Exception.Message); nothing was closed or installed"; exit 9 }
    }
    Write-Status "[2/5] All saved. Graceful exit (File > Exit) in $CloseDelaySeconds s. No files will be saved and no process killed."
    if ($CloseDelaySeconds) { Start-Sleep -Seconds $CloseDelaySeconds }
    foreach ($vs in $mains) {
        try { [void](Invoke-DteMainVs $vs.ProcessId $true) } catch { Write-Status "Visual Studio PID $($vs.ProcessId) could not be quit: $($_.Exception.Message); installation blocked"; exit 9 }
        $proc = Get-Process -Id $vs.ProcessId -ErrorAction SilentlyContinue
        if ($proc -and -not $proc.WaitForExit($CloseWaitSeconds * 1000)) { Write-Status "Visual Studio PID $($vs.ProcessId) still running after the quit request; nothing was killed; installation blocked"; exit 9 }
        Write-Status "Visual Studio PID $($vs.ProcessId) exited"
    }
}
$deadline = (Get-Date).AddHours($TimeoutHours)
while ($true) {
    $running = @(Get-RunningVs)
    if ($running.Count -eq 0) { break }
    if ((Get-Date) -gt $deadline) { Write-Status "timeout after $TimeoutHours h with $($running.Count) Visual Studio process(es) still running; nothing installed"; exit 2 }
    Start-Sleep -Seconds $PollSeconds
}

# Short grace period: VS can still be releasing files or a second window may be starting.
$reopenTargets = @(if ($ReopenSolution) { $ReopenSolution } else { $closedSolutions | Select-Object -Unique })
Start-Sleep -Seconds 5
if (@(Get-RunningVs).Count -gt 0) {
    Write-Status 'Visual Studio started again during the grace period; resuming the wait'
    & $PSCommandPath -VsixPath $staged -VsRoot $VsRoot -InstanceId $InstanceId -ExtensionId $ExtensionId -PollSeconds $PollSeconds -TimeoutHours $TimeoutHours -LogPath $LogPath -MSBuildWaitSeconds $MSBuildWaitSeconds -ReopenSolution $reopenTargets -NoReopen:$NoReopen -Replace:$Replace -ErrorAction Stop
    exit $LASTEXITCODE
}

# Build nodes can outlive devenv and hold files; do not start the installer while any remain.
$ideRoot = (Join-Path $VsRoot '\')
$msbuildDeadline = (Get-Date).AddSeconds($MSBuildWaitSeconds)
while ($true) {
    $nodes = @(Get-CimInstance Win32_Process -Filter "Name='MSBuild.exe'" |
        Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($ideRoot, [StringComparison]::OrdinalIgnoreCase) })
    if ($nodes.Count -eq 0) { break }
    if ((Get-Date) -ge $msbuildDeadline) { Write-Status "$($nodes.Count) MSBuild node(s) still running after $MSBuildWaitSeconds s; nothing installed"; exit 6 }
    Start-Sleep -Seconds 5
}

if ((Get-FileHash $staged -Algorithm SHA256).Hash -ne $hash) { Write-Status 'staged VSIX changed; nothing installed'; exit 3 }
Write-Status "[3/5] No Visual Studio running; installing $packageLabel (VSIXInstaller, quiet)..."
$common = @('/quiet', "/instanceIds:$InstanceId")
if ($Replace) {
    $uninstall = Start-Process $installer -ArgumentList ($common + "/uninstall:$ExtensionId") -Wait -PassThru
    Write-Status "  uninstall of $displayName finished with exit code $($uninstall.ExitCode)"
    if ($uninstall.ExitCode -ne 0) { Write-Status 'uninstall failed; nothing installed'; exit 4 }
}
$install = Start-Process $installer -ArgumentList ($common + "`"$staged`"") -Wait -PassThru
Write-Status "  install of $displayName finished with exit code $($install.ExitCode)"
if ($install.ExitCode -ne 0) { Write-Status "installer failed with exit code $($install.ExitCode)"; exit 4 }

Write-Status '  running devenv /UpdateConfiguration...'
$update = Start-Process $devenvPath -ArgumentList '/UpdateConfiguration' -Wait -PassThru
if ($update.ExitCode -ne 0) { Write-Status "devenv /UpdateConfiguration failed with exit code $($update.ExitCode)"; exit 7 }
Write-Status '[4/5] Verifying installed files against the package...'

$hive = Join-Path $env:LOCALAPPDATA "Microsoft\VisualStudio\18.0_$InstanceId\Extensions"
$installedDirs = @(Get-ChildItem $hive -Recurse -Filter extension.vsixmanifest -ErrorAction SilentlyContinue |
    Where-Object { [regex]::IsMatch((Get-Content $_.FullName -Raw), "<Identity[^>]*Id=`"$([regex]::Escape($ExtensionId))`"[^>]*\sVersion=`"$([regex]::Escape($expected))`"") } |
    ForEach-Object { $_.Directory.FullName })
if ($installedDirs.Count -ne 1) { Write-Status "install verification failed: expected exactly one installed copy of version $expected, found $($installedDirs.Count)"; exit 5 }
$mismatch = @(foreach ($name in $packageHashes.Keys) {
    $file = Join-Path $installedDirs[0] $name
    if (-not (Test-Path $file) -or ((Get-FileHash $file -Algorithm SHA256).Hash -ne ($packageHashes[$name] -replace '-', ''))) { $name }
})
if ($mismatch.Count -gt 0) { Write-Status "install verification failed: $($mismatch.Count) DLL(s) differ from the package"; exit 5 }
Write-Status "installed $packageLabel into the main hive ($($packageHashes.Count) DLL(s) match the package)"

if ($reopenTargets.Count -gt 0 -and -not $NoReopen) {
    Write-Status '[5/5] Reopening Visual Studio and waiting for it to respond...'
    foreach ($solution in $reopenTargets) {
        $reopened = Start-Process $devenvPath -ArgumentList ('"' + $solution + '"') -PassThru
        $reopenDeadline = (Get-Date).AddSeconds(120)
        do { Start-Sleep -Milliseconds 500; $reopened.Refresh() } until ($reopened.HasExited -or ($reopened.MainWindowHandle -ne 0 -and $reopened.Responding) -or (Get-Date) -ge $reopenDeadline)
        if ($reopened.HasExited -or $reopened.MainWindowHandle -eq 0 -or -not $reopened.Responding) { Write-Status 'reopened Visual Studio is not responding'; exit 8 }
        Write-Status "reopened Visual Studio (PID $($reopened.Id)) and it responds"
    }
} else {
    Write-Status "[5/5] Done. Reopen Visual Studio to load $displayName"
}
