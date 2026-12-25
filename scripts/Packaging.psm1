#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

$ErrorActionPreference = 'Stop'
# Reuse the dependency instance: forcing its reload would remove commands
# imported by callers when Packaging is reimported in a child scope.
Import-Module (Join-Path $PSScriptRoot 'ReleaseManifest.psm1')

function Get-PackageInputs([string]$Directory) {
    $files = @(Get-ChildItem -LiteralPath $Directory -Recurse -Force)
    if (@($files | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Package inputs contain a reparse point.' }
    $manifest = @(foreach ($file in $files | Where-Object { !$_.PSIsContainer } | Sort-Object FullName) {
        $architecture = $null
        if ($file.Extension -in @('.exe', '.dll')) {
            $stream = [IO.File]::OpenRead($file.FullName)
            try {
                $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
                try {
                    $headers = $pe.PEHeaders
                    $machine = [int]$headers.CoffHeader.Machine
                    $managed = $null -ne $headers.CorHeader
                    $flags = if ($managed) { [int]$headers.CorHeader.Flags } else { 0 }
                    # I386 is valid only for architecture-neutral managed IL, never native x86.
                    if ($machine -ne 0x8664 -and !($machine -eq 0x14c -and $managed -and ($flags -band 1) -and !($flags -band 0x20002))) {
                        throw "Unsupported PE architecture: $($file.FullName) machine=$machine flags=$flags"
                    }
                    $architecture = if ($machine -eq 0x8664) { 'AMD64' } else { 'AnyCPU-IL' }
                } finally { $pe.Dispose() }
            } finally { $stream.Dispose() }
        }
        @{ path = [IO.Path]::GetRelativePath($Directory, $file.FullName); sha256 = (Get-FileHash -LiteralPath $file.FullName).Hash; architecture = $architecture }
    })
    if (!$manifest.Count) { throw 'Package input is empty.' }
    return $manifest
}

Export-ModuleMember -Function Get-PackageInputs
