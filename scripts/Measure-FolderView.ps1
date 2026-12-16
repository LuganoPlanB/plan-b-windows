#requires -Version 7.0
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
    $sources = @('global.json','Directory.Build.props','Directory.Packages.props','Cairo Desktop/CairoDesktop.Common/FolderView.cs','Cairo Desktop/CairoDesktop.Common/CairoDesktop.Common.csproj','Cairo Desktop/CairoDesktop.Common/packages.lock.json','Cairo Desktop/Tests/CairoDesktop.FolderView.Benchmarks/Program.cs','Cairo Desktop/Tests/CairoDesktop.FolderView.Benchmarks/CairoDesktop.FolderView.Benchmarks.csproj','Cairo Desktop/Tests/CairoDesktop.FolderView.Benchmarks/packages.lock.json')
    $inventory = @($sources | ForEach-Object { @{ path=$_; sha256=(Get-FileHash -LiteralPath (Join-Path $repo $_)).Hash } })
    @{ startedUtc=[DateTime]::UtcNow.ToString('o'); head=(& git -C $repo rev-parse HEAD); sources=$inventory; os=@{description=[Runtime.InteropServices.RuntimeInformation]::OSDescription;version=[Environment]::OSVersion.Version.ToString();architecture=[Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()} } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'inputs.json')
    Run-Dotnet @('--info') (Join-Path $OutputDirectory 'dotnet-info.log')
    $project = Join-Path $repo 'Cairo Desktop/Tests/CairoDesktop.FolderView.Benchmarks/CairoDesktop.FolderView.Benchmarks.csproj'
    # WPF temporary projects must not share cross-target intermediate directories.
    foreach ($framework in @('net10.0-windows','net480')) {
        $build = Join-Path $OutputDirectory "build/$framework"
        Run-Dotnet @('build',$project,'-c','Release','-f',$framework,'-p:RestoreLockedMode=true','--artifacts-path',$build) (Join-Path $OutputDirectory "build-$framework.log")
    }
    foreach ($framework in @('net10.0-windows','net480')) {
        $folder = Join-Path $OutputDirectory "build/$framework/bin/CairoDesktop.FolderView.Benchmarks/release_$framework"
        $result = Join-Path $OutputDirectory "$framework.json"
        if ($framework -eq 'net480') {
            $started = [DateTime]::UtcNow.ToString('o')
            & (Join-Path $folder 'CairoDesktop.FolderView.Benchmarks.exe') $FixtureDirectory $result *> (Join-Path $OutputDirectory "$framework.log")
            $code = $LASTEXITCODE
            $commands.Add(@{ executable='CairoDesktop.FolderView.Benchmarks.exe'; arguments=@($FixtureDirectory,$result); startedUtc=$started; completedUtc=[DateTime]::UtcNow.ToString('o'); exit=$code })
            if ($code) { throw 'Legacy benchmark failed.' }
        } else {
            Run-Dotnet @((Join-Path $folder 'CairoDesktop.FolderView.Benchmarks.dll'),$FixtureDirectory,$result) (Join-Path $OutputDirectory "$framework.log")
        }
    }
    $modern = Get-Content -LiteralPath (Join-Path $OutputDirectory 'net10.0-windows.json') -Raw | ConvertFrom-Json
    $legacy = Get-Content -LiteralPath (Join-Path $OutputDirectory 'net480.json') -Raw | ConvertFrom-Json
    for ($i = 0; $i -lt 2; $i++) {
        if ($modern.results[$i].inputHash -ne $legacy.results[$i].inputHash -or $modern.results[$i].sourceOrderHash -ne $legacy.results[$i].sourceOrderHash -or $modern.results[$i].orderHash -ne $legacy.results[$i].orderHash) { throw 'Cross-target input or exact order mismatch.' }
    }
    Write-Output 'Both serialized Release benchmarks passed exact fixture and ordering checks.'
} finally {
    $commands | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'commands.json')
}
