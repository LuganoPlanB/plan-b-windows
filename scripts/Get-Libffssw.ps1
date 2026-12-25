# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

#requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$pin = Import-PowerShellDataFile "$PSScriptRoot/Libffssw.psd1"
$filesToStage = @($pin.Files | Where-Object {
    $file = Join-Path $OutputDirectory $_.Path
    !(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-FileHash -LiteralPath $file).Hash -ine $_.Sha256
})
if (!$filesToStage.Count) { return }

$work = [IO.Directory]::CreateTempSubdirectory('planb-libffssw-')
try {
    $version = $pin.Version
    $asset = "libffssw-$version-windows-x64.zip"
    $download = Join-Path $work.FullName $asset
    Invoke-WebRequest "https://github.com/LuganoPlanB/libffssw/releases/download/v$version/$asset" -OutFile $download `
        -MaximumRetryCount 3 -RetryIntervalSec 5 -TimeoutSec 90
    if ((Get-FileHash -LiteralPath $download).Hash -ine $pin.ArchiveSha256) {
        throw "Unexpected SHA-256 for $asset."
    }

    $archive = [IO.Compression.ZipFile]::OpenRead($download)
    try {
        foreach ($file in $filesToStage) {
            $entry = $archive.GetEntry($file.Entry)
            if (!$entry) { throw "libffssw release is missing $($file.Entry)." }
            $output = Join-Path $OutputDirectory $file.Path
            $candidate = Join-Path $work.FullName (Split-Path $output -Leaf)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $candidate)
            if ((Get-FileHash -LiteralPath $candidate).Hash -ine $file.Sha256) {
                throw "Unexpected SHA-256 for $($file.Entry)."
            }
            [void][IO.Directory]::CreateDirectory((Split-Path $output))
            # Move within the target directory so a concurrent reader only sees verified bytes.
            $pending = "$output.$([Guid]::NewGuid().ToString('N')).tmp"
            try {
                [IO.File]::Copy($candidate, $pending)
                [IO.File]::Move($pending, $output, $true)
            } finally { [IO.File]::Delete($pending) }
        }
    } finally { $archive.Dispose() }
} finally {
    $work.Delete($true)
}
