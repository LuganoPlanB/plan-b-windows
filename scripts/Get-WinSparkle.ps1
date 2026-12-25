# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

#requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$version = '0.9.4'
$asset = "WinSparkle-$version.zip"
$archiveHash = '6037df37fc263bd1650a1c4949681a9d40ffe991d01f35892a406cb5d103c976'
$dllHash = '9b43b1c16ee39fb9a91b5bd75138767898779510e0836be2919250607cdbe8ab'
$output = Join-Path (Resolve-Path -LiteralPath $OutputDirectory).Path 'WinSparkle.dll'

if ((Test-Path -LiteralPath $output -PathType Leaf) -and
    (Get-FileHash -LiteralPath $output).Hash -ieq $dllHash) { return }

$work = New-Item -ItemType Directory -Path (Join-Path $OutputDirectory ".winsparkle-$([Guid]::NewGuid().ToString('N'))")
try {
    $download = Join-Path $work.FullName $asset
    $url = "https://github.com/vslavik/winsparkle/releases/download/v$version/$asset"
    Invoke-WebRequest -Uri $url -OutFile $download -MaximumRetryCount 3 -RetryIntervalSec 5 -TimeoutSec 90
    if ((Get-FileHash -LiteralPath $download).Hash -ine $archiveHash) {
        throw "Unexpected SHA-256 for $asset."
    }

    $candidate = Join-Path $work.FullName 'WinSparkle.dll'
    $archive = [IO.Compression.ZipFile]::OpenRead($download)
    try {
        $entry = $archive.GetEntry("WinSparkle-$version/x64/Release/WinSparkle.dll")
        if (!$entry) { throw 'WinSparkle release is missing the x64 DLL.' }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $candidate)
    } finally { $archive.Dispose() }

    if ((Get-FileHash -LiteralPath $candidate).Hash -ine $dllHash) {
        throw 'Unexpected SHA-256 for the x64 WinSparkle DLL.'
    }
    [IO.File]::Move($candidate, $output, $true)
} finally {
    Remove-Item -LiteralPath $work.FullName -Recurse -Force
}
