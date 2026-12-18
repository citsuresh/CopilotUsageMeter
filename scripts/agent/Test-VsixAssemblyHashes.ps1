<#
.SYNOPSIS
  Read-only: compare selected VSIX assemblies with the corresponding build output.
.PARAMETER VsixPath
  Absolute path to the VSIX package to verify.
.PARAMETER BuildDirectory
  Directory containing the expected assembly files.
.PARAMETER AssemblyNames
  Assembly filenames to compare; defaults to the six Meter assemblies packaged by the VSIX.
.NOTES
  Modifies nothing. Prints only assembly names and match flags, never chat or account data.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$VsixPath,
    [Parameter(Mandatory)][string]$BuildDirectory,
    [ValidateNotNullOrEmpty()][string[]]$AssemblyNames = @(
        'CopilotUsageMeter.Panel.Vsix.dll', 'CopilotUsageMeter.Panel.Core.dll',
        'CopilotUsageMeter.Contracts.dll', 'CopilotUsageMeter.Core.dll',
        'CopilotUsageMeter.Client.dll', 'CopilotUsageMeter.Transport.Pipes.dll'
    )
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($VsixPath)
try {
    $results = foreach ($name in $AssemblyNames) {
        if ($name -ne [IO.Path]::GetFileName($name)) { throw 'An assembly name must be a filename only.' }
        $entries = @($archive.Entries | Where-Object { $_.Name -eq $name })
        if ($entries.Count -ne 1) { throw 'Expected exactly one matching packaged assembly.' }
        $stream = $entries[0].Open()
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            $packaged = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '')
            $built = (Get-FileHash -LiteralPath (Join-Path $BuildDirectory $name) -Algorithm SHA256).Hash
            if ($packaged -ne $built) { throw 'A packaged assembly differs from the expected build output.' }
            [pscustomobject]@{ Assembly = $name; PackagedMatchesBuild = $true }
        }
        finally { $stream.Dispose(); $sha.Dispose() }
    }
    $results
}
finally { $archive.Dispose() }
