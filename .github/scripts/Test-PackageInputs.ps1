#requires -Version 7.0
param([string]$ArtifactsDirectory = 'artifacts/package-input-checks')
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$run = Join-Path ([IO.Path]::GetFullPath($ArtifactsDirectory, $root)) ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
Import-Module (Join-Path $root 'scripts/Packaging.psm1') -Force
$original = [IO.File]::ReadAllBytes([System.Management.Automation.PSObject].Assembly.Location)
$peOffset = [BitConverter]::ToInt32($original, 0x3c)
$stream = [IO.MemoryStream]::new($original, $false)
$reader = [System.Reflection.PortableExecutable.PEReader]::new($stream)
try { $corOffset = $reader.PEHeaders.CorHeaderStartOffset } finally { $reader.Dispose(); $stream.Dispose() }
$checks = @()
$probe = Join-Path $run 'makensis.ps1'
foreach ($case in @(
    @{ output='v3.09'; accept=$false }
    @{ output='v3.10'; accept=$true }
    @{ output='v3.13'; accept=$true }
    @{ output='v3.10.1'; accept=$true }
    @{ output='v4.0'; accept=$true }
    @{ output='v3.10beta'; accept=$false }
    @{ output='unknown'; accept=$false }
    @{ output='v3.13'; accept=$false; code=1 }
)) {
    Set-Content -LiteralPath $probe -Value "if (`$args[0] -ne '/VERSION') { exit 2 }; '$($case.output)'; exit $([int]$case.code)"
    $caught = $null
    try { $resolved = Resolve-Nsis $probe } catch { $caught = $_ }
    if ($case.accept) {
        if ($caught -or $resolved -cne $probe) { throw "Expected NSIS $($case.output) to resolve: $caught" }
    } elseif (!$caught -or $caught.Exception.Message -notlike 'Expected NSIS 3.10 or newer*') {
        throw "Expected NSIS $($case.output) with exit $([int]$case.code) to fail version validation: $caught"
    }
    if ($LASTEXITCODE -ne [int]$case.code) { throw "Unexpected NSIS probe exit $LASTEXITCODE for $($case.output)" }
    # GitHub's pwsh wrapper propagates LASTEXITCODE even after a caught rejection.
    # Consume only the nonzero exit that this fixture just verified.
    if ($case.code) { $global:LASTEXITCODE = 0 }
    $checks += @{ scenario="nsis-$($case.output)-exit-$([int]$case.code)"; passed=$true; expectedRejection=!$case.accept; observedAt=[DateTime]::UtcNow.ToString('o') }
}
foreach ($scenario in @('anycpu', 'amd64', 'arm64', 'managed32', 'malformed', 'empty')) {
    $directory = Join-Path $run $scenario
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    $bytes = $original.Clone()
    $machine = switch ($scenario) { amd64 {0x8664} arm64 {0xaa64} default {0x14c} }
    [BitConverter]::GetBytes([uint16]$machine).CopyTo($bytes, $peOffset + 4)
    [BitConverter]::GetBytes([uint32]$(if ($scenario -eq 'managed32') {3} else {1})).CopyTo($bytes, $corOffset + 16)
    if ($scenario -eq 'malformed') { $bytes = [byte[]]@(1, 2, 3) }
    if ($scenario -ne 'empty') { [IO.File]::WriteAllBytes((Join-Path $directory 'fixture.dll'), $bytes) }
    $caught = $null
    try { $inputs = @(Get-PackageInputs $directory) } catch { $caught = $_ }
    $expectedPass = $scenario -in @('anycpu', 'amd64')
    if ($expectedPass -and ($caught -or $inputs.Count -ne 1)) { throw "Architecture fixture $scenario unexpectedly failed: $caught" }
    if (!$expectedPass -and !$caught) { throw "Architecture fixture $scenario unexpectedly passed" }
    $checks += @{ scenario = $scenario; passed = $true; expectedRejection = !$expectedPass; observedAt = [DateTime]::UtcNow.ToString('o') }
}
foreach ($scenario in @('clean', 'warning')) {
    $log = Join-Path $run "$scenario.log"
    Set-Content -LiteralPath $log -Value $(if ($scenario -eq 'clean') { 'Output: installer.exe' } else { 'warning 9100: generating version information without standard attribute' })
    $caught = $null
    try { Assert-NsisLog $log } catch { $caught = $_ }
    if (($scenario -eq 'warning') -ne ($null -ne $caught)) { throw "NSIS log fixture $scenario failed" }
    $checks += @{ scenario = "nsis-$scenario"; passed = $true; expectedRejection = $scenario -eq 'warning'; observedAt = [DateTime]::UtcNow.ToString('o') }
}
$checks | ConvertTo-Json | Set-Content (Join-Path $run 'checks.json')
Write-Host "Package input contracts: $($checks.Count) passed. Evidence: $run/checks.json"
