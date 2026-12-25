# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

#requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory, [switch]$SigningTool)

$ErrorActionPreference = 'Stop'
$pin = Import-PowerShellDataFile "$PSScriptRoot/WinSparkle.psd1"
$version = $pin.Version
$asset = "WinSparkle-$version.zip"
$OutputDirectory = (Resolve-Path -LiteralPath $OutputDirectory).Path
$files = if ($SigningTool) {
    @{ entry='bin/winsparkle-tool.exe'; path='winsparkle-tool.exe'; sha256=$pin.ToolSha256 }
} else {
    @{ entry='x64/Release/WinSparkle.dll'; path='WinSparkle.dll'; sha256=$pin.DllSha256 }
    @{ entry='COPYING'; path='LICENSES/WinSparkle-COPYING.txt'; sha256=$pin.LicenseSha256 }
    @{ entry='COPYING.expat'; path='LICENSES/WinSparkle-COPYING.expat.txt'; sha256=$pin.ExpatLicenseSha256 }
}
$missing = @($files | Where-Object {
    $path = Join-Path $OutputDirectory $_.path
    !(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path).Hash -ine $_.sha256
})
if (!$missing.Count) { return }

$work = New-Item -ItemType Directory -Path (Join-Path $OutputDirectory ".winsparkle-$([Guid]::NewGuid().ToString('N'))")
try {
    $download = Join-Path $work.FullName $asset
    $url = "https://github.com/vslavik/winsparkle/releases/download/v$version/$asset"
    Invoke-WebRequest -Uri $url -OutFile $download -MaximumRetryCount 3 -RetryIntervalSec 5 -TimeoutSec 90
    if ((Get-FileHash -LiteralPath $download).Hash -ine $pin.ArchiveSha256) {
        throw "Unexpected SHA-256 for $asset."
    }

    $archive = [IO.Compression.ZipFile]::OpenRead($download)
    try {
        foreach ($file in $missing) {
            $entry = $archive.GetEntry("WinSparkle-$version/$($file.entry)")
            if (!$entry) { throw "WinSparkle release is missing $($file.entry)." }
            $output = Join-Path $OutputDirectory $file.path
            $candidate = Join-Path $work.FullName (Split-Path $output -Leaf)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $candidate)
            if ((Get-FileHash -LiteralPath $candidate).Hash -ine $file.sha256) {
                throw "Unexpected SHA-256 for $($file.entry)."
            }
            [void][IO.Directory]::CreateDirectory((Split-Path $output))
            [IO.File]::Move($candidate, $output, $true)
        }
    } finally { $archive.Dispose() }
} finally {
    Remove-Item -LiteralPath $work.FullName -Recurse -Force
}
