#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

param([string]$ArtifactsDirectory = 'artifacts')
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$run = Join-Path ([IO.Path]::GetFullPath($ArtifactsDirectory, $root)) "coverage-fixtures/$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $run -Force | Out-Null
$checker = Join-Path $PSScriptRoot 'Test-CoveragePolicy.ps1'
$checks = @()
$cases = @{
    passing = $null; boundary80 = $null; uncovered = 'Coverage below 80%'; empty = 'Empty coverage report'
    duplicate = $null; conflict = 'Conflicting duplicate report'; missing = 'Missing coverage report'
    missingTarget = 'Missing coverage target'; malformed = $null; missingScope = 'Missing scoped coverage'
    partialFailure = 'Coverage below 80%'; noNewLogic = $null; invalidEmptyScope = 'Empty coverage report'
    conflictingLines = 'Conflicting source line inventory'; malformedHits = 'Malformed coverage line'
    union = $null
}
foreach ($case in $cases.Keys | Sort-Object) {
    $directory = Join-Path $run $case
    New-Item -ItemType Directory -Path $directory | Out-Null
    'fixture source' | Set-Content -LiteralPath (Join-Path $directory 'Logic.cs')
    'other source' | Set-Content -LiteralPath (Join-Path $directory 'Other.cs')
    # Synthetic targets retain cross-report failure checks without restoring a retired runtime.
    $policy = @{version=1;targets=@('fixture-a','fixture-b');minimumLinePercent=80;newLogic=@('Logic.cs');scopeReason='fixture'}
    if ($case -in @('noNewLogic','invalidEmptyScope')) { $policy.newLogic=@() }
    $policy | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $directory 'policy.json')
    $reports = @()
    foreach ($target in $policy.targets) {
        if ($case -eq 'missingTarget' -and $target -eq 'fixture-b') { continue }
        $covered = if ($case -eq 'passing') {5} elseif ($case -eq 'uncovered' -or ($case -eq 'partialFailure' -and $target -eq 'fixture-b')) {3} else {4}
        $lines = (1..5 | ForEach-Object { '<line number="' + $_ + '" hits="' + [int]($_ -le $covered) + '" />' }) -join ''
        if ($case -eq 'union') {
            $lines = (1..5 | ForEach-Object { '<line number="' + $_ + '" hits="' + [int]($_ -in @(1,2,3)) + '" />' }) -join ''
        }
        $source = if ($case -eq 'missingScope') {'Other.cs'} else {'Logic.cs'}
        $xml = '<coverage><sources><source>' + [Security.SecurityElement]::Escape($directory) + '</source></sources><packages><package name="Production"><classes><class name="Logic" filename="' + $source + '"><lines>' + $lines + '</lines></class></classes></package></packages></coverage>'
        if ($case -in @('empty','invalidEmptyScope')) { $xml = '<coverage><packages /></coverage>' }
        if ($case -eq 'malformed') { $xml = '<coverage>' }
        if ($case -eq 'malformedHits') { $xml=$xml.Replace('hits="1"','hits="no"') }
        $path = Join-Path $directory "$target.xml"
        if ($case -ne 'missing') { $xml | Set-Content -LiteralPath $path }
        $reports += @{project='suite';framework=$target;report=$path}
        if ($case -eq 'duplicate') { $reports += @{project='suite';framework=$target;report=$path} }
        if ($case -eq 'union') {
            $second = Join-Path $directory "$target-complement.xml"
            $complement = (1..5 | ForEach-Object { '<line number="' + $_ + '" hits="' + [int]($_ -in @(3,4)) + '" />' }) -join ''
            $xml.Replace($lines, $complement) | Set-Content -LiteralPath $second
            $reports += @{project='complement';framework=$target;report=$second}
        }
        if ($case -in @('conflict','conflictingLines')) {
            $second = Join-Path $directory "$target-second.xml"
            $xml.Replace('<line number="5" hits="0" />','') | Set-Content -LiteralPath $second
            $reports += @{project=$(if($case -eq 'conflict') {'suite'} else {'other-suite'});framework=$target;report=$second}
        }
    }
    $output = Join-Path $directory 'result.json'
    $failure = $null
    $failureRecord = $null
    try { & $checker -Reports $reports -RepositoryRoot $directory -PolicyPath (Join-Path $directory 'policy.json') -OutputPath $output } catch { $failure=$_.Exception.Message; $failureRecord=$_ }
    if ($case -eq 'malformed') {
        $xmlFailure = $false
        $exception = if ($failureRecord) { $failureRecord.Exception } else { $null }
        for (; $exception; $exception=$exception.InnerException) {
            if ($exception -is [System.Xml.XmlException]) { $xmlFailure=$true; break }
        }
        if (!$failure -or !$xmlFailure) { throw "Malformed XML did not fail with an XmlException: $failure" }
    } elseif ($cases[$case]) {
        if (!$failure -or $failure -notlike "*$($cases[$case])*") { throw "Fixture $case mismatch: $failure" }
    } elseif ($failure) { throw "Fixture $case failed: $failure" }
    $result = Get-Content -LiteralPath $output -Raw | ConvertFrom-Json
    if (!$failure) {
        if (!$result.succeeded -or $result.targets.Count -ne 2) { throw "Incomplete result: $case" }
        if ($case -eq 'duplicate' -and @($result.targets | Where-Object reportCount -ne 1).Count) { throw 'Duplicate reports earned extra credit.' }
        if ($case -eq 'boundary80' -and @($result.targets.files | Where-Object { $_.percent -ne 80 -or $_.total -ne 5 }).Count) { throw '80% boundary mismatch.' }
        if ($case -eq 'union' -and @($result.targets.files | Where-Object { $_.covered -ne 4 -or $_.total -ne 5 -or $_.percent -ne 80 }).Count) { throw 'Suite union counted a shared line more than once or lost complementary hits.' }
    } elseif ($result.succeeded) { throw 'Failure reported success.' }
    $checks += @{scenario=$case;passed=$true;expectedFailure=$failure;result=$output;observedAt=[DateTime]::UtcNow.ToString('o')}
}
foreach ($case in @('complete-outputs', 'missing-cobertura', 'missing-summary', 'empty-html')) {
    $directory = Join-Path $run $case
    New-Item -ItemType Directory -Path $directory | Out-Null
    foreach ($name in @('index.html','Cobertura.xml','Summary.json')) { 'fixture output' | Set-Content -LiteralPath (Join-Path $directory $name) }
    if ($case -eq 'missing-cobertura') { Remove-Item -LiteralPath (Join-Path $directory 'Cobertura.xml') }
    if ($case -eq 'missing-summary') { Remove-Item -LiteralPath (Join-Path $directory 'Summary.json') }
    if ($case -eq 'empty-html') { [IO.File]::WriteAllText((Join-Path $directory 'index.html'), '') }
    $failure = $null
    try { & (Join-Path $PSScriptRoot 'Assert-CoverageOutputs.ps1') -Directory $directory } catch { $failure = $_.Exception.Message }
    if ($case -eq 'complete-outputs') {
        if ($failure) { throw $failure }
    } elseif (!$failure -or $failure -notlike '*Missing or empty merged coverage output*') { throw "Output contract did not fail correctly: $case" }
    $checks += @{scenario=$case;passed=$true;expectedFailure=$failure;directory=$directory;observedAt=[DateTime]::UtcNow.ToString('o')}
}
$checks | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $run 'summary.json')
Write-Host "Coverage contracts: $($checks.Count) passed. Evidence: $run/summary.json"
