#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

param(
    [ValidateSet('missing-sdk', 'failed-command', 'empty-discovery', 'missing-trx', 'publish-path', 'nested-artifacts', 'missing-coverage', 'unmapped-coverage', 'failed-test-report', 'invalid-profile', 'invalid-x86-profile', 'invalid-arm64-profile')]
    [string]$Scenario,
    [string]$FixtureRoot,
    [string]$ArtifactsDirectory = 'artifacts'
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if ($Scenario) {
    # This function exists only in the isolated fixture process.
    function global:dotnet {
        if ($Scenario -like 'invalid-*') { throw 'Invalid profile launched dotnet.' }
        $arguments = @($args)
        $global:LASTEXITCODE = 0
        if ($arguments[0] -eq '--version') {
            if ($Scenario -eq 'missing-sdk') { $global:LASTEXITCODE = 145; return }
            (Get-Content -LiteralPath (Join-Path $FixtureRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
        } elseif ($Scenario -eq 'failed-command' -and $arguments[0] -eq 'restore') {
            $global:LASTEXITCODE = 23
        } elseif ($arguments[0] -eq 'test' -and $Scenario -in @('missing-coverage', 'unmapped-coverage', 'failed-test-report')) {
            $results = $arguments[[Array]::IndexOf($arguments, '--results-directory') + 1]
            New-Item -ItemType Directory -Path $results -Force | Out-Null
            $cases = (1..10 | ForEach-Object { '<UnitTestResult testName="case' + $_ + '" outcome="Passed" />' }) -join ''
            ('<TestRun><Results>' + $cases + '</Results><ResultSummary outcome="Completed"><Counters total="10" executed="10" passed="10" failed="0" notExecuted="0"/></ResultSummary></TestRun>') | Set-Content -LiteralPath (Join-Path $results 'tests.trx')
            if ($Scenario -ne 'missing-coverage') {
                $attachment = Join-Path $results ([Guid]::NewGuid().ToString())
                New-Item -ItemType Directory -Path $attachment | Out-Null
                '<coverage><packages><package name="Wrong.Assembly"><classes /></package></packages></coverage>' | Set-Content -LiteralPath (Join-Path $attachment 'coverage.cobertura.xml')
            }
            if ($Scenario -eq 'failed-test-report') { $global:LASTEXITCODE = 1 }
        } elseif ($arguments[0] -eq 'tool' -and $arguments[1] -eq 'run') {
            $html = ($arguments | Where-Object { $_ -like '-targetdir:*' }).Substring(11)
            New-Item -ItemType Directory -Path $html -Force | Out-Null
            '<html>fixture report</html>' | Set-Content -LiteralPath (Join-Path $html 'index.html')
            '<coverage />' | Set-Content -LiteralPath (Join-Path $html 'Cobertura.xml')
            '{}' | Set-Content -LiteralPath (Join-Path $html 'Summary.json')
        } elseif ($arguments[0] -eq 'test' -and $Scenario -eq 'empty-discovery') {
            $results = $arguments[[Array]::IndexOf($arguments, '--results-directory') + 1]
            New-Item -ItemType Directory -Path $results -Force | Out-Null
            '<TestRun><Results/><ResultSummary outcome="Completed"><Counters total="0" executed="0" passed="0" failed="0" notExecuted="0"/></ResultSummary></TestRun>' |
                Set-Content -LiteralPath (Join-Path $results 'tests.trx')
        } elseif ($arguments[0] -eq 'publish' -and $Scenario -eq 'publish-path') {
            $staging = ($arguments | Where-Object { $_ -like '-p:PublishDir=*' }).Substring(14)
            New-Item -ItemType Directory -Path $staging -Force | Out-Null
            [IO.File]::WriteAllText((Join-Path $staging 'PlanBDesktop.exe'), 'fixture application')
            [IO.File]::WriteAllText((Join-Path $staging 'PlanB.Cli.exe'), 'fixture console companion')
            [IO.File]::WriteAllText((Join-Path $staging 'PlanBDesktop.deps.json'), 'fixture gui dependency manifest')
            [IO.File]::WriteAllText((Join-Path $staging 'PlanBDesktop.runtimeconfig.json'), 'fixture gui runtime manifest')
            [IO.File]::WriteAllText((Join-Path $staging 'PlanBDesktop.deps.json'), '{"libraries":{}}')
            [IO.File]::WriteAllText((Join-Path $staging 'PlanB.Cli.deps.json'), '{"libraries":{}}')
            [IO.File]::WriteAllText((Join-Path $staging 'PlanB.Cli.dll'), 'fixture console assembly')
            [IO.File]::WriteAllText((Join-Path $staging 'PlanB.Cli.pdb'), 'fixture console symbols')
            [IO.File]::WriteAllText((Join-Path $staging 'PlanB.Cli.runtimeconfig.json'), 'fixture console runtime manifest')
            [IO.File]::WriteAllText((Join-Path $staging '.fixture-asset'), 'fixture hidden asset')
        }
    }
    if ($Scenario -like 'invalid-*') {
        $rejected = switch ($Scenario) { invalid-x86-profile {'x86'} invalid-arm64-profile {'arm64'} default {'retired'} }
        try { & (Join-Path $FixtureRoot 'build.ps1') -Target Publish -Profile $rejected }
        catch {
            # Framework validation messages are localized by Windows/PowerShell.
            $parameter = $_.Exception.PSObject.Properties['ParameterName']
            @{type=$_.Exception.GetType().FullName;parameter=$(if($parameter){$parameter.Value}else{$null});id=$_.FullyQualifiedErrorId} |
                ConvertTo-Json | Set-Content -LiteralPath (Join-Path $FixtureRoot 'invalid-profile-error.json')
            exit 1
        }
    } elseif ($Scenario -eq 'publish-path') {
        & (Join-Path $FixtureRoot 'build.ps1') -Target Publish -Profile x64
    } elseif ($Scenario -eq 'nested-artifacts') {
        & (Join-Path $FixtureRoot 'build.ps1') -Target Publish -Profile x64 -ArtifactsDirectory 'PlanB Desktop/PlanB Desktop/bin/Release/net10.0-windows/publish-x64/artifacts'
    } else { & (Join-Path $FixtureRoot 'build.ps1') -Target Test }
    exit 0
}

$root = Split-Path (Split-Path $PSScriptRoot)
$run = Join-Path ([IO.Path]::GetFullPath($ArtifactsDirectory, $root)) "fixtures/$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $run -Force | Out-Null
$expectations = @{
    'missing-sdk' = 'SDK selected by global.json is unavailable'
    'failed-command' = 'dotnet restore failed with exit 23'
    'empty-discovery' = 'Incomplete or failed discovery'
    'missing-trx' = 'The test runner produced no TRX'
    'nested-artifacts' = 'ArtifactsDirectory must be outside the selected publish destination'
    'publish-path' = $null
    'missing-coverage' = 'Expected exactly one coverage report'
    'unmapped-coverage' = 'Coverage lacks mapped production'
    'failed-test-report' = 'dotnet test failed with exit 1'
    'invalid-profile' = 'ParameterArgumentValidationError/Profile'
    'invalid-x86-profile' = 'ParameterArgumentValidationError/Profile'
    'invalid-arm64-profile' = 'ParameterArgumentValidationError/Profile'
}
$checks = @()
foreach ($case in $expectations.Keys | Sort-Object) {
    $fixture = Join-Path $run "$case checkout [with spaces]"
    New-Item -ItemType Directory -Path $fixture | Out-Null
    Copy-Item (Join-Path $root 'build.ps1'), (Join-Path $root 'global.json') $fixture
    $fixtureScripts = Join-Path $fixture '.github/scripts'
    New-Item -ItemType Directory -Path $fixtureScripts -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Assert-CoverageOutputs.ps1') -Destination $fixtureScripts
    # A stale passing file must never satisfy this invocation's fresh path.
    $stale = Join-Path $fixture 'artifacts/runs/previous/results/tests.trx'
    New-Item -ItemType Directory -Path (Split-Path $stale) -Force | Out-Null
    '<TestRun><ResultSummary outcome="Completed"><Counters total="10" executed="10" passed="10" failed="0" notExecuted="0"/></ResultSummary></TestRun>' | Set-Content -LiteralPath $stale
    $log = Join-Path $run "$case.log"
    & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -File $PSCommandPath -Scenario $case -FixtureRoot $fixture *> $log
    $code = $LASTEXITCODE
    $summaries = @(Get-ChildItem -LiteralPath (Join-Path $fixture 'artifacts/runs') -Recurse -Filter summary.json |
        Where-Object { $_.Directory.Parent.Name -eq 'runs' })
    if ($case -like 'invalid-*') {
        $errorPath = Join-Path $fixture 'invalid-profile-error.json'
        if ($code -eq 0 -or !(Test-Path -LiteralPath $errorPath) -or
            (Test-Path -LiteralPath (Join-Path $fixture 'PlanB Desktop'))) { throw "Invalid profile was not rejected before work: $log" }
        $binding = Get-Content -LiteralPath $errorPath -Raw | ConvertFrom-Json
        if ($binding.type -cne 'System.Management.Automation.ParameterBindingValidationException' -or
            $binding.parameter -cne 'Profile' -or $binding.id -cne 'ParameterArgumentValidationError,build.ps1') { throw "Invalid profile failed for a different structured reason: $log" }
        $checks += @{ scenario=$case;exit=$code;expectedFailure=$expectations[$case];structuredError=$binding;log=$log;summary=$null }
        continue
    }
    if ($case -eq 'nested-artifacts') {
        $message = Get-Content -LiteralPath $log -Raw
        if ($code -eq 0 -or $message -notlike "*$($expectations[$case])*" -or
            (Test-Path -LiteralPath (Join-Path $fixture 'PlanB Desktop'))) { throw "Nested artifacts were not rejected before work: $log" }
        $checks += @{ scenario = $case; exit = $code; expectedFailure = $expectations[$case]; log = $log; summary = $null }
        continue
    }
    if ($case -eq 'publish-path') {
        if ($code -ne 0 -or $summaries.Count -ne 1) { throw "Publish path fixture failed. See $log" }
        $published = Get-Content -LiteralPath $summaries[0].FullName -Raw | ConvertFrom-Json
        $publishes = @($published.commands | Where-Object { $_.arguments[0] -eq 'publish' })
        if ($publishes.Count -ne 2) { throw 'Expected one GUI publish and one CLI publish.' }
        foreach ($command in $publishes) {
            $arguments = $command.arguments
            if ($arguments[[Array]::IndexOf($arguments, '-c') + 1] -cne 'Release' -or
                $arguments -cnotcontains '-p:Optimize=true') {
                throw 'GUI and CLI publish must use optimized Release builds.'
            }
        }
        if (!$published.succeeded -or !(Test-Path -LiteralPath (Join-Path $published.publishDirectory 'PlanBDesktop.exe')) -or
            !(Test-Path -LiteralPath (Join-Path $published.publishDirectory '.fixture-asset'))) { throw 'Publish path fixture lost files.' }
        $checks += @{ scenario = $case; exit = $code; summary = $summaries[0].FullName; log = $log }
        continue
    }
    if ($code -eq 0 -or $summaries.Count -ne 1) { throw "Fixture $case did not fail with evidence. See $log" }
    $summary = Get-Content -LiteralPath $summaries[0].FullName -Raw | ConvertFrom-Json
    if ($summary.succeeded -or $summary.error -notlike "*$($expectations[$case])*") { throw "Fixture $case failed for an unexpected reason: $($summary.error)" }
    if ($case -eq 'failed-test-report') {
        $html = Join-Path $summaries[0].DirectoryName 'coverage/net10.0-windows/index.html'
        $trx = Join-Path $summaries[0].DirectoryName 'results/PlanBDesktop.FolderView.Tests/net10.0-windows/tests.trx'
        if (!(Test-Path -LiteralPath $html) -or !(Test-Path -LiteralPath $trx)) { throw 'Failed test lost HTML or TRX evidence.' }
    }
    $checks += @{ scenario = $case; exit = $code; expectedFailure = $summary.error; log = $log; summary = $summaries[0].FullName }
}
if ($checks.Count -ne $expectations.Count -or
    (Compare-Object @($expectations.Keys | Sort-Object) @($checks.scenario | Sort-Object))) {
    throw 'The build contract suite did not complete every expected case.'
}
$checks | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $run 'summary.json')
Write-Host "Build contracts: $($checks.Count) passed. Evidence: $run/summary.json"
# Expected failing children must not determine the aggregate CI step status.
exit 0
