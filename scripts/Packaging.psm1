#requires -Version 7.0
$ErrorActionPreference = 'Stop'

function Resolve-Nsis([string]$Path) {
    if (!$Path) {
        $command = Get-Command makensis.exe -ErrorAction SilentlyContinue
        if ($command) { $Path = $command.Source }
        elseif (${env:ProgramFiles(x86)}) { $Path = Join-Path ${env:ProgramFiles(x86)} 'NSIS/makensis.exe' }
    }
    if (!$Path -or !(Test-Path -LiteralPath $Path -PathType Leaf)) { throw 'NSIS 3.10 is required. Supply -NsisPath pointing to makensis.exe.' }
    $version = (& $Path /VERSION | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $version -cne 'v3.10') { throw "Expected NSIS v3.10; found '$version'." }
    return [IO.Path]::GetFullPath($Path)
}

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

function Assert-NsisLog([string]$Path) {
    if (Select-String -LiteralPath $Path -Pattern '^\s*warning\s+\d+:' -Quiet) { throw "NSIS compiler warnings are not permitted. See $Path" }
}

function New-CairoPackage([string]$PublishDirectory, [string]$OutputDirectory, [string]$Compiler, [string]$RepositoryRoot) {
    $manifest = @(Get-PackageInputs $PublishDirectory)
    $app = Join-Path $PublishDirectory 'CairoDesktop.exe'
    $assembly = Join-Path $PublishDirectory 'CairoDesktop.dll'
    if (!(Test-Path -LiteralPath $app) -or !(Test-Path -LiteralPath $assembly)) { throw 'Package requires CairoDesktop.exe and CairoDesktop.dll.' }
    if (@($manifest | Where-Object { $_.path -eq 'CairoDesktop.exe' -and $_.architecture -eq 'AMD64' }).Count -ne 1) { throw 'Package apphost must be AMD64.' }
    $runtime = Get-Content -LiteralPath (Join-Path $PublishDirectory 'CairoDesktop.runtimeconfig.json') -Raw | ConvertFrom-Json
    if ($runtime.runtimeOptions.tfm -ne 'net10.0') { throw 'Package requires .NET 10 publish output.' }
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly).FileVersion
    if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$' -or @($version.Split('.') | Where-Object { [int]$_ -gt 65535 }).Count) { throw "Invalid package file version: $version" }
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $output = Join-Path $OutputDirectory "CairoShell.Dev-$version-net10.0-win-x64.exe"
    $log = Join-Path $OutputDirectory 'nsis.log'
    Push-Location (Join-Path $RepositoryRoot 'Installer')
    try {
        & $Compiler /V3 "/DPACKAGE_INPUT=$PublishDirectory" "/DPACKAGE_OUTPUT=$output" "/DBUILD_VERSION=$version" CairoShell_x64.nsi *> $log
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $output)) { throw "NSIS packaging failed. See $log" }
        Assert-NsisLog $log
    } finally { Pop-Location }
    $result = @{ version = $version; profile = 'x64'; framework = 'net10.0-windows'; inputs = $manifest; installer = $output; sha256 = (Get-FileHash -LiteralPath $output).Hash; nsis = '3.10' }
    $result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'package.json')
    return $result
}
Export-ModuleMember -Function Resolve-Nsis, Get-PackageInputs, Assert-NsisLog, New-CairoPackage
