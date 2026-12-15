<#
.SYNOPSIS
  Read-only: report whether a bundled chathistory CLI is new enough (knows the metadata-only `schema` command added with schema-10 support).
.DESCRIPTION
  Runs `chathistory.exe schema`, which reads no chats, titles or messages. An older CLI rejects the command with error code `usage`.
  Exits 0 when supported (even if the store is missing or unreadable), 1 when the CLI is absent or too old. Prints one status line.
  Modifies nothing.
.PARAMETER Path
  CLI to check. Default: tools\chathistory\chathistory.exe at the repository root.
#>
param([string]$Path = (Join-Path $PSScriptRoot '..\..\tools\chathistory\chathistory.exe'))
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Path)) { Write-Output 'ABSENT: chathistory.exe not found. Run scripts\agent\Publish-ChatHistoryCli.ps1.'; exit 1 }
$output = (& $Path schema 2>&1 | Out-String)
if ($output -match '"code"\s*:\s*"usage"') {
    Write-Output 'STALE: this chathistory.exe predates schema-10 support. Run scripts\agent\Publish-ChatHistoryCli.ps1.'
    exit 1
}
Write-Output 'OK: chathistory.exe supports the schema command.'
exit 0
