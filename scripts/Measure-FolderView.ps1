#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

[CmdletBinding()]
param([string]$FixtureDirectory, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $FixtureDirectory) { $FixtureDirectory = Join-Path $repo 'artifacts/benchmarks/fixtures/seed-314159' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $repo ('artifacts/benchmarks/runs/' + [guid]::NewGuid().ToString('N')) }
foreach ($path in @($FixtureDirectory, $OutputDirectory)) {
    $full = [IO.Path]::GetFullPath($path)
    if (-not $full.StartsWith($repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Benchmark fixtures and outputs must stay inside the checkout.' }
    $ancestor = $full
    while ($ancestor) {
        if ((Test-Path -LiteralPath $ancestor) -and ((Get-Item -LiteralPath $ancestor).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Benchmark paths cannot contain links.' }
        $ancestor = Split-Path $ancestor -Parent
    }
}
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Benchmark output must be fresh.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$FixtureDirectory = [IO.Path]::GetFullPath($FixtureDirectory)
$commands = [Collections.Generic.List[object]]::new()
function Run-Dotnet([string[]]$Arguments, [string]$Log) {
    $started = [DateTime]::UtcNow.ToString('o')
    & dotnet @Arguments *> $Log
    $code = $LASTEXITCODE
    $commands.Add(@{ executable='dotnet'; arguments=$Arguments; startedUtc=$started; completedUtc=[DateTime]::UtcNow.ToString('o'); exit=$code })
    if ($code) { throw "Benchmark command failed; inspect $Log" }
}
try {
    $sources = @('global.json','Directory.Build.props','Directory.Packages.props','scripts/Measure-FolderView.ps1','PlanB Desktop/PlanBDesktop.Common/FolderView.cs','PlanB Desktop/PlanBDesktop.Common/PlanBDesktop.Common.csproj','PlanB Desktop/PlanBDesktop.Common/packages.lock.json','PlanB Desktop/Tests/PlanBDesktop.FolderView.Benchmarks/Program.cs','PlanB Desktop/Tests/PlanBDesktop.FolderView.Benchmarks/PlanBDesktop.FolderView.Benchmarks.csproj','PlanB Desktop/Tests/PlanBDesktop.FolderView.Benchmarks/packages.lock.json')
    foreach ($optional in @('PlanB Desktop/PlanBDesktop.Common/FolderSortSnapshot.cs','PlanB Desktop/PlanBDesktop.Common/FileTimestampReader.cs','PlanB Desktop/PlanBDesktop.Common/FolderPropertyChangeListener.cs','PlanB Desktop/PlanBDesktop.Common/FolderCollectionView.cs')) {
        if (Test-Path -LiteralPath (Join-Path $repo $optional) -PathType Leaf) { $sources += $optional }
    }
    $inventory = @($sources | ForEach-Object { @{ path=$_; sha256=(Get-FileHash -LiteralPath (Join-Path $repo $_)).Hash } })
    @{ startedUtc=[DateTime]::UtcNow.ToString('o'); head=(& git -C $repo rev-parse HEAD); sources=$inventory; os=@{description=[Runtime.InteropServices.RuntimeInformation]::OSDescription;version=[Environment]::OSVersion.Version.ToString();architecture=[Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()} } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'inputs.json')
    Run-Dotnet @('--info') (Join-Path $OutputDirectory 'dotnet-info.log')
    $project = Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.FolderView.Benchmarks/PlanBDesktop.FolderView.Benchmarks.csproj'
    $framework = 'net10.0-windows'
    $build = Join-Path $OutputDirectory 'build/x64'
    Run-Dotnet @('build',$project,'-c','Release','-f',$framework,'-p:Platform=x64','-r','win-x64','-p:RestoreLockedMode=true','--artifacts-path',$build) (Join-Path $OutputDirectory 'build-x64.log')
    $folder = Join-Path $build "bin/PlanBDesktop.FolderView.Benchmarks/release_$framework`_win-x64"
    Run-Dotnet @((Join-Path $folder 'PlanBDesktop.FolderView.Benchmarks.dll'),$FixtureDirectory,(Join-Path $OutputDirectory "$framework.json")) (Join-Path $OutputDirectory "$framework.log")
    Write-Output 'AMD64 Release benchmark passed exact fixture and ordering checks.'
} finally {
    $commands | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'commands.json')
}
