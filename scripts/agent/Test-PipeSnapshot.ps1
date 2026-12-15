<#
.SYNOPSIS
  Read-only: verify a local tray handshake/snapshot without printing account identity or chat data.
.PARAMETER PipePrefix
  Local pipe prefix; the current user's SID is appended in memory only.
.PARAMETER Protocol
  Expected protocol major version.
.PARAMETER TimeoutMilliseconds
  Maximum connection or individual frame wait.
.PARAMETER MaximumFrameCharacters
  Reject larger frames before JSON parsing.
.PARAMETER ExpectedLocalErrorCode
  Optional exact local error code required for the probe to pass.
.NOTES
  Modifies nothing. Subscribes without a chat/repository context; never requests refresh or sign-in.
#>
[CmdletBinding()]
param(
    [string]$PipePrefix = 'CopilotUsageMeter.v1',
    [ValidateRange(1,100)][int]$Protocol = 1,
    [ValidateRange(100,60000)][int]$TimeoutMilliseconds = 5000,
    [ValidateRange(1,1048576)][int]$MaximumFrameCharacters = 65536,
    [ValidatePattern('^[a-z_]{1,80}$')][string]$ExpectedLocalErrorCode
)
$ErrorActionPreference = 'Stop'
function Read-Frame($Reader) {
    $pending = $Reader.ReadLineAsync()
    if (-not $pending.Wait($TimeoutMilliseconds)) { throw 'Pipe response timed out.' }
    $line = $pending.Result
    if ($null -eq $line -or $line.Length -gt $MaximumFrameCharacters) { throw 'Invalid pipe frame size.' }
    try { $line | ConvertFrom-Json }
    catch { throw 'Invalid pipe JSON.' }
}
function Safe-Code($Value) {
    if ($null -ne $Value -and $Value -notmatch '^[a-z_]{1,80}$') { throw 'Unexpected snapshot code shape.' }
    $Value
}
$pipeName = $PipePrefix + '.' + [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$pipe = New-Object IO.Pipes.NamedPipeClientStream('.', $pipeName, [IO.Pipes.PipeDirection]::InOut, [IO.Pipes.PipeOptions]::Asynchronous)
try {
    $pipe.Connect($TimeoutMilliseconds)
    $reader = New-Object IO.StreamReader($pipe)
    $writer = New-Object IO.StreamWriter($pipe, (New-Object Text.UTF8Encoding($false)))
    $writer.AutoFlush = $true
    $writer.WriteLine((@{ protocol = $Protocol; type = 'Hello' } | ConvertTo-Json -Compress))
    $hello = Read-Frame $reader
    if ($hello.type -ne 'HelloAck' -or $hello.protocol -ne $Protocol) { throw 'Unexpected pipe handshake.' }
    $writer.WriteLine((@{ protocol = $Protocol; type = 'Subscribe'; contextVersion = 0 } | ConvertTo-Json -Compress))
    $frame = Read-Frame $reader
    if ($frame.type -ne 'Snapshot' -or $null -eq $frame.snapshot) { throw 'Unexpected snapshot response.' }
    $snapshot = $frame.snapshot
    [pscustomobject]@{
        HandshakeVerified = $true
        IsDemo = $snapshot.IsDemo
        LocalStatus = Safe-Code $snapshot.Local.Status
        LocalErrorCode = Safe-Code $snapshot.Local.ErrorCode
        AccountStatus = Safe-Code $snapshot.Account.Status
        IsPaused = $snapshot.IsPaused
    }
    if ($ExpectedLocalErrorCode -and $snapshot.Local.ErrorCode -ne $ExpectedLocalErrorCode) {
        throw 'The expected local error code was not observed.'
    }
}
finally { $pipe.Dispose() }