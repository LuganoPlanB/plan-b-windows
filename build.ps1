#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Restore', 'Build', 'Test', 'Verify', 'Publish', 'Package')]
    [string]$Target = 'Verify',
    [ValidateSet('x64')]
    [string]$Profile,
    [string]$ArtifactsDirectory = 'artifacts',
    [string]$NsisPath,
    [string]$ReleaseVersion
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = $PSScriptRoot
if ($PSBoundParameters.ContainsKey('ReleaseVersion')) {
    if ($Target -notin @('Publish','Verify') -or
        $ReleaseVersion -cnotmatch '\A(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}\z' -or
        @($ReleaseVersion.Split('.') | Where-Object { [int]$_ -gt 65534 }).Count) {
        throw 'ReleaseVersion requires Publish or Verify and a stable X.Y.Z with components <= 65534.'
    }
}
$artifacts = [IO.Path]::GetFullPath($ArtifactsDirectory, $root)
$run = Join-Path $artifacts "runs/$([Guid]::NewGuid().ToString('N'))"
$summary = [ordered]@{
    target = $Target; profile = $Profile; startedAt = [DateTime]::UtcNow.ToString('o')
    succeeded = $false; sdk = $null; commands = @(); tests = @(); coverage = @(); publishDirectory = $null
}
$app = 'Cairo Desktop/Cairo Desktop/Cairo Desktop.csproj'
$cli = 'Cairo Desktop/PlanB.Cli/PlanB.Cli.csproj'
$matrix = @(
    @{ profile = 'x64'; platform = 'x64'; framework = 'net10.0-windows'; directory = 'publish-x64' }
)
$suites = @(
    @{ name = 'CairoDesktop.FolderView.Tests'; minimum = 10 },
    @{ name = 'Cairo Desktop.Tests'; minimum = 2 }
)

if ($Profile -and $Target -notin @('Restore', 'Build', 'Publish', 'Package')) { throw '-Profile applies to Restore, Build, Publish and Package only.' }
if ($Target -in @('Publish', 'Package') -and !$Profile) { throw "$Target requires -Profile." }
$rows = @($matrix | Where-Object { !$Profile -or $_.profile -eq $Profile })
if ($Target -in @('Publish', 'Package')) {
    $destination = [IO.Path]::GetFullPath((Join-Path $root "Cairo Desktop/Cairo Desktop/bin/Release/$($rows[0].framework)/$($rows[0].directory)"))
    if ($artifacts -eq $destination -or $artifacts.StartsWith($destination + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'ArtifactsDirectory must be outside the selected publish destination.'
    }
    $artifactParent = [IO.DirectoryInfo]::new($artifacts)
    while ($null -ne $artifactParent) {
        if ($artifactParent.Exists -and ($artifactParent.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Artifacts path contains a reparse point: $($artifactParent.FullName)" }
        $artifactParent = $artifactParent.Parent
    }
}
New-Item -ItemType Directory -Path $run -Force | Out-Null

function Invoke-DotNet([string[]]$Arguments) {
    if ($ReleaseVersion -and $Arguments[0] -in @('restore','build','test','publish')) {
        $Arguments += @("-p:AssemblyVersion=$ReleaseVersion.0", "-p:AssemblyFileVersion=$ReleaseVersion.0",
            "-p:AssemblyInformationalVersion=$ReleaseVersion", "-p:FileVersion=$ReleaseVersion.0",
            "-p:InformationalVersion=$ReleaseVersion", '-p:IncludeSourceRevisionInInformationalVersion=false')
        $summary.releaseVersion = $ReleaseVersion
    }
    $log = Join-Path $run "command-$($summary.commands.Count).log"
    & dotnet @Arguments 2>&1 | Tee-Object -LiteralPath $log | Out-Host
    $code = $LASTEXITCODE
    $summary.commands += @{ arguments = $Arguments; cwd = $root; exit = $code; log = $log; observedAt = [DateTime]::UtcNow.ToString('o') }
    if ($code -ne 0) { throw "dotnet $($Arguments[0]) failed with exit $code. See $log" }
}

function Restore-App($row) {
    Invoke-DotNet @('restore', $app, '--locked-mode', "-p:Platform=$($row.platform)",
        "-p:PublishProfile=$($row.profile)", '--artifacts-path', (Join-Path $artifacts "build/$($row.profile)"))
    Invoke-DotNet @('restore', $cli, '--locked-mode', '-p:SelfContained=true', '-p:PublishReadyToRun=true',
        '--artifacts-path', (Join-Path $artifacts "build/$($row.profile)"))
}

function Build-App($row) {
    # Rebuild makes analyzers and compilation execute even when prior outputs exist.
    Invoke-DotNet @('build', $app, '-c', 'Release', '-f', $row.framework, '--no-restore',
        '-t:Rebuild', '-p:RestoreLockedMode=true', '-p:EnableNETAnalyzers=true', '-p:RunAnalyzers=true', '-p:RunAnalyzersDuringBuild=true',
        "-p:Platform=$($row.platform)", '--artifacts-path', (Join-Path $artifacts "build/$($row.profile)"))
    Invoke-DotNet @('build', $cli, '-c', 'Release', '-f', $row.framework, '--no-restore',
        '-p:RestoreLockedMode=true', '-p:EnableNETAnalyzers=true', '-p:RunAnalyzers=true',
        '--artifacts-path', (Join-Path $artifacts "build/$($row.profile)"))
}

function Get-CoverageReports([string]$Directory) {
    if (!(Test-Path -LiteralPath $Directory)) { return }
    $reports = @(Get-ChildItem -LiteralPath $Directory -Filter coverage.cobertura.xml -File -Recurse)
    # VSTest can mirror a collector attachment beneath the TRX In directory.
    $unique = @($reports | Group-Object { (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash })
    if ($unique.Count -gt 1) { throw "Divergent coverage attachments: $Directory" }
    if ($unique.Count -eq 1) { $unique[0].Group[0] }
}

function Test-All {
    $toolArguments = @('tool', 'restore', '--tool-manifest', (Join-Path $root '.config/dotnet-tools.json'))
    # Tool restore has separate NuGet configuration from MSBuild RestoreSources.
    if ($env:CAIRO_TOOL_NUGET_CONFIG) { $toolArguments += @('--configfile', $env:CAIRO_TOOL_NUGET_CONFIG) }
    Invoke-DotNet $toolArguments
    $testError = $null
    try {
        foreach ($suite in $suites) {
            $project = "Cairo Desktop/Tests/$($suite.name)/$($suite.name).csproj"
            $output = Join-Path $artifacts "tests/$($suite.name)"
            Invoke-DotNet @('restore', $project, '--locked-mode', '--artifacts-path', $output)
            foreach ($framework in @('net10.0-windows')) {
                $results = Join-Path $run "results/$($suite.name)/$framework"
                # Each invocation owns a new TRX path. Compile tests against current source.
                Invoke-DotNet @('test', $project, '-c', 'Release', '-f', $framework, '--no-restore',
                    '-p:RestoreLockedMode=true', '-p:EnableNETAnalyzers=true', '-p:RunAnalyzers=true', '-p:RunAnalyzersDuringBuild=true',
                    '--artifacts-path', $output, '--logger', 'trx;LogFileName=tests.trx', '--results-directory', $results,
                    '--collect', 'XPlat Code Coverage', '--settings', (Join-Path $root 'coverage.runsettings'))
                $resultPath = Join-Path $results 'tests.trx'
                if (!(Test-Path -LiteralPath $resultPath -PathType Leaf)) { throw "The test runner produced no TRX: $resultPath" }
                [xml]$result = Get-Content -LiteralPath $resultPath -Raw
                $counters = $result.TestRun.ResultSummary.Counters
                $tests = @($result.TestRun.Results.UnitTestResult)
                if (!$counters -or [int]$counters.executed -lt $suite.minimum -or
                    [int]$counters.failed -ne 0 -or [int]$counters.notExecuted -ne 0 -or
                    [int]$counters.passed -ne [int]$counters.executed -or
                    [int]$counters.total -ne [int]$counters.executed -or
                    $tests.Count -ne [int]$counters.executed -or
                    @($tests | Where-Object { $_.outcome -ne 'Passed' }).Count -ne 0 -or
                    $result.TestRun.ResultSummary.outcome -ne 'Completed') {
                    throw "Incomplete or failed discovery for $project ($framework); expected at least $($suite.minimum) passing cases. See $resultPath"
                }
                $summary.tests += @{ project = $project; framework = $framework; executed = [int]$counters.executed
                    passed = [int]$counters.passed; failed = 0; skipped = 0; trx = $resultPath
                    identities = @($tests.testName | Sort-Object); observedAt = $result.TestRun.Times.finish }
                $reports = @(Get-CoverageReports $results)
                if ($reports.Count -ne 1) { throw "Expected exactly one coverage report for $project ($framework), found $($reports.Count)." }
                [xml]$coverage = Get-Content -LiteralPath $reports[0].FullName -Raw
                $common = @($coverage.coverage.packages.package | Where-Object { $_.name -eq 'CairoDesktop.Common' })
                $mapped = @($common.classes.class | Where-Object { $_.filename -like '*FolderView.cs' -and @($_.lines.line).Count -gt 0 })
                if ($common.Count -ne 1 -or $mapped.Count -eq 0) { throw "Coverage lacks mapped production CairoDesktop.Common/FolderView.cs: $($reports[0].FullName)" }
                $folderSource = Join-Path $root 'Cairo Desktop/CairoDesktop.Common/FolderView.cs'
                foreach ($class in $mapped) {
                    $paths = @([string]$class.filename) + @($coverage.coverage.sources.source | ForEach-Object { Join-Path $_ $class.filename })
                    if (!@($paths | Where-Object { [IO.Path]::GetFullPath($_) -eq $folderSource }).Count) { throw 'FolderView coverage points outside the production source.' }
                }
                if ($suite.name -eq 'CairoDesktop.FolderView.Tests' -and !@($mapped.lines.line | Where-Object { [int]$_.hits -gt 0 }).Count) { throw 'FolderView regression tests recorded no production line hits.' }
                foreach ($class in $common.classes.class) {
                    $source = [string]$class.filename
                    $paths = @($source) + @($coverage.coverage.sources.source | ForEach-Object { Join-Path $_ $source })
                    if (!@($paths | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }).Count) { throw "Coverage source does not exist: $source" }
                }
                $summary.coverage += @{ project = $project; framework = $framework; report = $reports[0].FullName }
                Write-Host "$($suite.name) ($framework): $($counters.executed) passed, 0 failed/skipped. TRX: $resultPath"
            }
        }
        & (Join-Path $root '.github/scripts/Test-CoveragePolicy.ps1') -Reports $summary.coverage -RepositoryRoot $root -OutputPath (Join-Path $run 'coverage-policy.json')
    } catch { $testError = $_; throw } finally {
        try {
            # Merge suites within each target by source; never add line counts across frameworks.
            foreach ($framework in @('net10.0-windows')) {
                $reports = @(foreach ($suite in $suites) {
                    $directory = Join-Path $run "results/$($suite.name)/$framework"
                    Get-CoverageReports $directory
                })
                if ($reports.Count -gt 0) {
                    $html = Join-Path $run "coverage/$framework"
                    Invoke-DotNet @('tool', 'run', 'reportgenerator', '--', "-reports:$($reports.FullName -join ';')", "-targetdir:$html", '-reporttypes:Html;Cobertura;JsonSummary', "-sourcedirs:$root")
                    & (Join-Path $root '.github/scripts/Assert-CoverageOutputs.ps1') -Directory $html
                }
            }
        } catch {
            if (!$testError) { throw }
            $summary.coverageError = $_.Exception.Message
            Write-Warning "Coverage generation also failed: $($_.Exception.Message)"
        }
    }
}

function Publish-App($row) {
    Restore-App $row
    # Stage a fresh publish tree before replacing the fixed NSIS input directory.
    $staging = Join-Path $run "publish/$($row.profile)"
    Invoke-DotNet @('publish', $app, '-c', 'Release', '-f', $row.framework, '--no-restore',
        '-p:RestoreLockedMode=true', '-p:EnableNETAnalyzers=true', '-p:RunAnalyzers=true', '-p:RunAnalyzersDuringBuild=true',
        "-p:PublishProfile=$($row.profile)", "-p:Platform=$($row.platform)",
        "-p:PublishDir=$staging/", '--artifacts-path', (Join-Path $artifacts "build/$($row.profile)"))
    # Publish independently. The GUI already owns the shared dependency set;
    # copy only the companion entry files, never a second set of GUI files.
    $cliStaging = Join-Path $run "cli-publish/$($row.profile)"
    Invoke-DotNet @('publish', $cli, '-c', 'Release', '-f', $row.framework, '--no-restore',
        '--self-contained', 'true', '-p:PublishReadyToRun=true', "-p:PublishDir=$cliStaging/",
        '--artifacts-path', (Join-Path $artifacts "build/$($row.profile)"))
    $guiDeps = Get-Content -LiteralPath (Join-Path $staging 'CairoDesktop.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $cliDeps = Get-Content -LiteralPath (Join-Path $cliStaging 'PlanB.Cli.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    foreach ($key in $cliDeps.libraries.Keys | Where-Object { $_ -notlike 'PlanB.Cli/*' }) {
        if ($cliDeps.libraries[$key].type -in @('project', 'reference')) {
            # Restore project labels and stamped assembly versions differ for
            # executable references. Verify the actual shared runtime images.
            $assets = $cliDeps.targets[$cliDeps.runtimeTarget.name][$key].runtime
            foreach ($asset in $assets.Keys) {
                $relative = $asset.Replace('/', [IO.Path]::DirectorySeparatorChar)
                $guiImage = Join-Path $staging $relative
                $cliImage = Join-Path $cliStaging $relative
                if ([Reflection.AssemblyName]::GetAssemblyName($guiImage).FullName -cne [Reflection.AssemblyName]::GetAssemblyName($cliImage).FullName -or
                    [Diagnostics.FileVersionInfo]::GetVersionInfo($guiImage).FileVersion -cne [Diagnostics.FileVersionInfo]::GetVersionInfo($cliImage).FileVersion) { throw 'CLI and GUI project images differ.' }
            }
            continue
        }
        if (!$guiDeps.libraries.ContainsKey($key) -or $guiDeps.libraries[$key].type -ne $cliDeps.libraries[$key].type -or
            $guiDeps.libraries[$key].sha512 -ne $cliDeps.libraries[$key].sha512) { throw 'CLI and GUI dependency sets differ.' }
    }
    foreach ($leaf in @('PlanB.Cli.exe', 'PlanB.Cli.dll', 'PlanB.Cli.pdb', 'PlanB.Cli.deps.json', 'PlanB.Cli.runtimeconfig.json')) {
        Copy-Item -LiteralPath (Join-Path $cliStaging $leaf) -Destination (Join-Path $staging $leaf)
    }
    if (!(Test-Path -LiteralPath (Join-Path $staging 'PlanB.Cli.exe') -PathType Leaf)) { throw 'Publish produced no PlanB.Cli.exe.' }
    if (!(Test-Path -LiteralPath (Join-Path $staging 'CairoDesktop.exe') -PathType Leaf)) { throw 'Publish produced no CairoDesktop.exe.' }
    $destination = Join-Path $root "Cairo Desktop/Cairo Desktop/bin/Release/$($row.framework)/$($row.directory)"
    # Only an allowlisted profile directory below this checkout may be removed.
    $parent = [IO.DirectoryInfo]::new($destination)
    while ($null -ne $parent) {
        if ($parent.Exists -and ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Publish path contains a reparse point: $($parent.FullName)" }
        $parent = $parent.Parent
    }
    if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Get-ChildItem -LiteralPath $staging -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $destination -Recurse -Force
    }
    foreach ($file in Get-ChildItem -LiteralPath $staging -Recurse -Force -File) {
        $relative = [IO.Path]::GetRelativePath($staging, $file.FullName)
        $copied = Join-Path $destination $relative
        if (!(Test-Path -LiteralPath $copied -PathType Leaf) -or
            (Get-FileHash -LiteralPath $copied).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
            throw "Published file verification failed: $copied"
        }
    }
    $summary.publishDirectory = $destination
    Write-Host "Published $($row.profile): $destination"
}

Push-Location -LiteralPath $root
try {
    $sdkOutput = & dotnet --version 2>&1
    $sdkExit = $LASTEXITCODE
    if ($sdkExit -ne 0) { throw "The SDK selected by global.json is unavailable (dotnet --version exit $sdkExit): $sdkOutput" }
    $sdk = [version](($sdkOutput | Out-String).Trim())
    $required = [version]((Get-Content -LiteralPath (Join-Path $root 'global.json') -Raw | ConvertFrom-Json).sdk.version)
    if ($sdk.Major -ne $required.Major -or $sdk.Minor -ne $required.Minor -or
        [Math]::Floor($sdk.Build / 100) -ne [Math]::Floor($required.Build / 100) -or $sdk -lt $required) {
        throw "Expected SDK $required or a later patch in its feature band; found $sdk."
    }
    $summary.sdk = "$sdk"
    switch ($Target) {
        Restore {
            foreach ($row in $rows) { Restore-App $row }
            if (!$Profile) {
                foreach ($suite in $suites) { Invoke-DotNet @('restore', "Cairo Desktop/Tests/$($suite.name)/$($suite.name).csproj", '--locked-mode', '--artifacts-path', (Join-Path $artifacts "tests/$($suite.name)")) }
            }
        }
        Build { foreach ($row in $rows) { Restore-App $row; Build-App $row } }
        Test { Test-All }
        Verify {
            foreach ($row in $rows) { Restore-App $row; Build-App $row }
            Test-All
        }
        Publish { Publish-App $rows[0] }
        Package {
            Import-Module (Join-Path $root 'scripts/Packaging.psm1') -Force
            $compiler = Resolve-Nsis $NsisPath
            Publish-App $rows[0]
            $summary.package = New-CairoPackage -PublishDirectory (Join-Path $run "publish/$Profile") -OutputDirectory (Join-Path $run 'packages') -Compiler $compiler -RepositoryRoot $root
        }
    }
    $summary.succeeded = $true
} catch {
    $summary.error = $_.Exception.Message
    throw
} finally {
    $summary.finishedAt = [DateTime]::UtcNow.ToString('o')
    $summary | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $run 'summary.json') -Encoding utf8
    Write-Host "Build evidence: $run/summary.json"
    Pop-Location
}
