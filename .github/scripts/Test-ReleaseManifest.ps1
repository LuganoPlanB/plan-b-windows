#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

param([string]$ArtifactsDirectory = 'artifacts/release-manifest-checks')
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
Import-Module (Join-Path $root 'scripts/ReleaseManifest.psm1') -Force
$run = Join-Path ([IO.Path]::GetFullPath($ArtifactsDirectory, $root)) ([Guid]::NewGuid().ToString('N'))
$publish = Join-Path $run 'publish'; $output = Join-Path $run 'packages'
New-Item -ItemType Directory -Force $publish, $output | Out-Null
$checks = @()
function Check([string]$Name, [scriptblock]$Action) {
    & $Action
    $script:checks += @{name=$Name;passed=$true;observedAt=[DateTime]::UtcNow.ToString('o')}
}
function Reject([string]$Name, [scriptblock]$Action, [string]$Expected) {
    $caught = $null
    try { & $Action } catch { $caught = $_ }
    if (!$caught -or $caught.Exception.Message -notlike $Expected) { throw "Expected rejection $Name ($Expected), got $caught" }
    $script:checks += @{name=$Name;passed=$true;expectedRejection=$true;observedAt=[DateTime]::UtcNow.ToString('o')}
}
try {
    Set-Content (Join-Path $publish 'PlanBDesktop.exe') 'fixture apphost'
    Set-Content (Join-Path $publish 'coreclr.dll') 'fixture runtime native'
    Set-Content (Join-Path $publish 'sni.dll') 'fixture legacy native'
    $assembly = [System.Management.Automation.PSObject].Assembly.Location
    Copy-Item -LiteralPath $assembly -Destination (Join-Path $publish 'PlanBDesktop.dll')
    $assemblyVersion = [Reflection.AssemblyName]::GetAssemblyName($assembly).Version.ToString()
    $assemblyFileVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly).FileVersion
    Set-Content (Join-Path $publish 'PlanBDesktop.runtimeconfig.json') '{"runtimeOptions":{"tfm":"net10.0","includedFrameworks":[{"name":"Microsoft.NETCore.App","version":"10.0.5"}]}}'
    $deps = @{runtimeTarget=@{name='net10.0/win-x64'};targets=@{'net10.0/win-x64'=@{'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.5'=@{native=@{'runtimes/win-x64/native/coreclr.dll'=@{}}}}};libraries=@{'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.5'=@{type='runtimepack';sha512='fixture-package-hash'}}}
    $deps.targets['net10.0/win-x64']['runtime.win-x64.runtime.native.System.Data.SqlClient.sni/4.4.0'] = @{native=@{'runtimes/win-x64/native/sni.dll'=@{}}}
    $deps.libraries['runtime.win-x64.runtime.native.System.Data.SqlClient.sni/4.4.0'] = @{type='package'}
    $deps.targets['net10.0/win-x64']['PlanBDesktop/1.0.25'] = @{runtime=@{'PlanBDesktop.dll'=@{}}}
    $deps.libraries['PlanBDesktop/1.0.25'] = @{type='project'}
    $deps | ConvertTo-Json -Depth 20 | Set-Content (Join-Path $publish 'PlanBDesktop.deps.json')
    Set-Content (Join-Path $publish 'PlanB.Cli.exe') 'fixture console apphost'
    Copy-Item -LiteralPath $assembly -Destination (Join-Path $publish 'PlanB.Cli.dll')
    $cliDeps = @{runtimeTarget=@{name='net10.0/win-x64'};targets=@{'net10.0/win-x64'=@{'PlanB.Cli/1.0.0'=@{runtime=@{'PlanB.Cli.dll'=@{}}}}};libraries=@{'PlanB.Cli/1.0.0'=@{type='project'}}}
    $cliDeps.targets['net10.0/win-x64']['PlanB.Cli/1.0.0'].dependencies = @{PlanBDesktop='1.0.0'}
    $cliDeps.targets['net10.0/win-x64']['PlanBDesktop/1.0.0'] = @{runtime=@{'PlanBDesktop.dll'=@{fileVersion='0.0.0.0'}}}
    $cliDeps.libraries['PlanBDesktop/1.0.0'] = @{type='project'}
    $reference = 'PlanBDesktop.Reference/' + $assemblyVersion
    $cliDeps.targets['net10.0/win-x64']['PlanB.Cli/1.0.0'].dependencies['PlanBDesktop.Reference'] = $assemblyVersion
    $cliDeps.targets['net10.0/win-x64'][$reference] = @{runtime=@{'PlanBDesktop.dll'=@{assemblyVersion=$assemblyVersion;fileVersion=$assemblyFileVersion}}}
    $cliDeps.libraries[$reference] = @{type='reference'}
    $cliDeps.targets['net10.0/win-x64']['PlanB.Cli/1.0.0'].dependencies['Package.Reference'] = '2.0.0'
    $cliDeps.targets['net10.0/win-x64']['Package.Reference/2.0.0'] = @{}
    $cliDeps.libraries['Package.Reference/2.0.0'] = @{type='package';sha512='exact-nuget-hash'}
    $cliDeps | ConvertTo-Json -Depth 20 | Set-Content (Join-Path $publish 'PlanB.Cli.deps.json')
    $installer = Join-Path $output 'fixture.exe'; Set-Content $installer 'fixture installer, never signed'
    $inputs = @(Get-ChildItem $publish -File | ForEach-Object { @{path=$_.Name;sha256=(Get-FileHash $_.FullName).Hash;architecture=$(if ($_.Extension -in @('.dll','.exe')) {'AMD64'} else {$null})} })
    $source = @{revision=('a' * 40);dirty=$false;files=@(@{path='fixture';sha256=('b'*64)})}
    $packageRoot = Join-Path $run 'nuget'
    $pack = Join-Path $packageRoot 'microsoft.netcore.app.runtime.win-x64/10.0.5'
    New-Item -ItemType Directory -Force $pack | Out-Null
    Set-Content (Join-Path $pack 'microsoft.netcore.app.runtime.win-x64.nuspec') '<package><metadata><license type="expression">MIT</license><repository url="https://github.com/dotnet/dotnet" commit="fixture" /></metadata></package>'
    $tools = @{sdk='10.0.401';inno='6.4.3';innoSha256=('c'*64);packageRoot=$packageRoot}
    $legacy = Join-Path $packageRoot 'runtime.win-x64.runtime.native.system.data.sqlclient.sni/4.4.0'
    New-Item -ItemType Directory -Force $legacy | Out-Null
    $legacyNuspec = Join-Path $legacy 'runtime.win-x64.runtime.native.system.data.sqlclient.sni.nuspec'
    Set-Content $legacyNuspec '<package><metadata><licenseUrl>http://go.microsoft.com/fwlink/?LinkId=329770</licenseUrl></metadata></package>'
    Set-Content (Join-Path $legacy 'dotnet_library_license.txt') 'fixture license terms'
    Check 'generate clean fixture and verify all checksums' { $null = New-ReleaseManifest $publish $output $installer $inputs $source $tools }
    Check 'console apphost and entry assembly retain separate provenance' {
        $manifest = Get-Content (Join-Path $output 'release-manifest.json') -Raw | ConvertFrom-Json
        if (@($manifest.files | Where-Object { $_.path -eq 'PlanB.Cli.exe' -and $_.origins -contains 'dotnet-sdk-apphost/10.0.401' }).Count -ne 1 -or
            @($manifest.files | Where-Object { $_.path -eq 'PlanB.Cli.dll' -and $_.origins -contains 'PlanB.Cli/1.0.0' }).Count -ne 1) { throw 'CLI provenance missing' }
    }
    Check 'verified compiler reference collapses to one project edge without NuGet provenance' {
        $sbom = Get-Content (Join-Path $output 'sbom.cdx.json') -Raw | ConvertFrom-Json
        if (@($sbom.components | Where-Object name -eq 'PlanBDesktop.Reference').Count -ne 0) { throw 'Phantom compiler reference retained' }
        $edge = @($sbom.dependencies | Where-Object ref -eq 'PlanB.Cli/1.0.0')
        if ($edge.Count -ne 1 -or @($edge[0].dependsOn | Where-Object { $_ -eq 'PlanBDesktop/1.0.25' }).Count -ne 1 -or
            @($edge[0].dependsOn | Sort-Object -Unique).Count -ne @($edge[0].dependsOn).Count) { throw 'Compiler alias edge was not canonicalized and deduplicated' }
        $package = @($sbom.components | Where-Object name -eq 'Package.Reference')
        if ($package.Count -ne 1 -or $package[0].purl -cne 'pkg:nuget/Package.Reference@2.0.0' -or $edge[0].dependsOn -notcontains 'Package.Reference/2.0.0') { throw 'Exact NuGet identity changed' }
    }
    $guiDepsPath = Join-Path $publish 'PlanBDesktop.deps.json'
    $cliDepsPath = Join-Path $publish 'PlanB.Cli.deps.json'
    $guiDepsBytes = [IO.File]::ReadAllBytes($guiDepsPath)
    $cliDepsBytes = [IO.File]::ReadAllBytes($cliDepsPath)
    try {
        $cliDeps.targets['net10.0/win-x64'][$reference].runtime['PlanBDesktop.dll'].assemblyVersion = '0.0.0.1'
        $cliDeps | ConvertTo-Json -Depth 20 | Set-Content $cliDepsPath
        Reject 'inconsistent compiler reference metadata rejected' { New-ReleaseManifest $publish $output $installer $inputs $source $tools } '*Inconsistent reference assets*'
        $cliDeps.targets['net10.0/win-x64'][$reference].runtime['PlanBDesktop.dll'].assemblyVersion = $assemblyVersion
        $cliDeps.targets['net10.0/win-x64'][$reference].runtime = @{'missing.dll'=@{assemblyVersion=$assemblyVersion}}
        $cliDeps | ConvertTo-Json -Depth 20 | Set-Content $cliDepsPath
        Reject 'missing compiler reference runtime asset rejected' { New-ReleaseManifest $publish $output $installer $inputs $source $tools } '*Missing project runtime asset*'
        $cliDeps.targets['net10.0/win-x64'][$reference].runtime = @{'PlanBDesktop.dll'=@{assemblyVersion=$assemblyVersion;fileVersion=$assemblyFileVersion}}
        $cliDeps.targets['net10.0/win-x64']['PlanB.Cli/1.0.0'].dependencies['Package.Reference'] = '2.0.1'
        $cliDeps | ConvertTo-Json -Depth 20 | Set-Content $cliDepsPath
        Reject 'NuGet dependency versions require exact resolution' { New-ReleaseManifest $publish $output $installer $inputs $source $tools } '*Unresolved SBOM dependency: Package.Reference/2.0.1*'
        $cliDeps.targets['net10.0/win-x64']['PlanB.Cli/1.0.0'].dependencies['Package.Reference'] = '2.0.0'
        [IO.File]::WriteAllBytes($cliDepsPath, $cliDepsBytes)
        $deps.targets['net10.0/win-x64']['DuplicateProject/1.0.25'] = @{runtime=@{'PlanBDesktop.dll'=@{}}}
        $deps.libraries['DuplicateProject/1.0.25'] = @{type='project'}
        $deps | ConvertTo-Json -Depth 20 | Set-Content $guiDepsPath
        Reject 'ambiguous project asset match rejected' { New-ReleaseManifest $publish $output $installer $inputs $source $tools } '*Ambiguous project dependency alias*'
    } finally {
        [IO.File]::WriteAllBytes($guiDepsPath, $guiDepsBytes)
        [IO.File]::WriteAllBytes($cliDepsPath, $cliDepsBytes)
    }
    Check 'published dependency documents stay byte identical during generation' {
        $null = New-ReleaseManifest $publish $output $installer $inputs $source $tools
        if ((Compare-Object $guiDepsBytes ([IO.File]::ReadAllBytes($guiDepsPath))) -or
            (Compare-Object $cliDepsBytes ([IO.File]::ReadAllBytes($cliDepsPath)))) { throw 'Runtime dependency manifest rewritten' }
    }
    Check 'project source points to the organization at the packaged revision' {
        $sbom = Get-Content (Join-Path $output 'sbom.cdx.json') -Raw | ConvertFrom-Json
        $project = @($sbom.components | Where-Object name -eq 'PlanBDesktop')
        if ($project.Count -ne 1 -or $project[0].externalReferences[0].url -cne "https://github.com/LuganoPlanB/plan-b-windows/tree/$($source.revision)") {
            throw 'Unexpected source repository or revision.'
        }
    }
    Check 'verifier survives nested packaging reimports' {
        Import-Module (Join-Path $root 'scripts/Packaging.psm1') -Force
        Import-Module (Join-Path $root 'scripts/ReleaseManifest.psm1') -Force
        foreach ($iteration in 1..2) {
            & { Import-Module (Join-Path $root 'scripts/Packaging.psm1') -Force }
            Assert-ReleaseManifest $output $publish
        }
    }
    Check 'runtime native maps to versioned MIT package and digest' {
        $manifest = Get-Content (Join-Path $output 'release-manifest.json') -Raw | ConvertFrom-Json
        $native = @($manifest.files | Where-Object path -eq 'coreclr.dll')[0]
        if ($native.origins[0] -ne 'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.5' -or !$native.sha256) { throw 'Missing runtime origin' }
        $sbom = Get-Content (Join-Path $output 'sbom.cdx.json') -Raw | ConvertFrom-Json
        $runtimePack = @($sbom.components | Where-Object name -eq 'runtimepack.Microsoft.NETCore.App.Runtime.win-x64')[0]
        if ($runtimePack.licenses[0].expression -ne 'MIT') { throw 'Missing runtime license' }
    }
    Check 'legacy native license URL and bundled license digest retained' {
        $sbom = Get-Content (Join-Path $output 'sbom.cdx.json') -Raw | ConvertFrom-Json
        $sni = @($sbom.components | Where-Object name -eq 'runtime.win-x64.runtime.native.System.Data.SqlClient.sni')[0]
        if ($sni.licenses[0].license.url -ne 'http://go.microsoft.com/fwlink/?LinkId=329770') { throw 'Legacy license reference lost' }
        $digest = @($sni.properties | Where-Object name -eq 'planb:license-file:dotnet_library_license.txt:sha256')[0].value
        if ($digest -ne (Get-FileHash (Join-Path $legacy 'dotnet_library_license.txt')).Hash) { throw 'License file digest lost' }
    }
    $legacyBytes = [IO.File]::ReadAllBytes($legacyNuspec)
    Set-Content $legacyNuspec '<package><metadata /></package>'
    Reject 'missing native license reference rejected' { New-ReleaseManifest $publish $output $installer $inputs $source $tools } '*Missing native license reference*'
    [IO.File]::WriteAllBytes($legacyNuspec, $legacyBytes)
    Check 'fixture accurately unsigned' {
        $manifest = Get-Content (Join-Path $output 'release-manifest.json') -Raw | ConvertFrom-Json
        if ($manifest.signing.status -ne 'unsigned' -or $manifest.publicReleaseAllowed) { throw 'Incorrect release label' }
    }
    $original = [IO.File]::ReadAllBytes($installer)
    Set-Content $installer 'changed'
    Reject 'changed installer rejected' { Assert-ReleaseManifest $output $publish } '*checksum mismatch*'
    [IO.File]::WriteAllBytes($installer, $original)
    $file = Join-Path $publish 'coreclr.dll'; $original = [IO.File]::ReadAllBytes($file)
    Set-Content $file 'changed native'
    Reject 'changed native rejected' { Assert-ReleaseManifest $output $publish } '*input mismatch*'
    [IO.File]::WriteAllBytes($file, $original)
    $sumsPath = Join-Path $output 'SHA256SUMS'
    $savedSums = [IO.File]::ReadAllBytes($sumsPath)
    $lines = @(Get-Content $sumsPath)
    @($lines[0], $lines[0], $lines[0]) | Set-Content $sumsPath
    Reject 'duplicate checksum entries rejected' { Assert-ReleaseManifest $output $publish } '*checksum inventory mismatch*'
    [IO.File]::WriteAllBytes($sumsPath, $savedSums)
    $extra = Join-Path $publish 'unrecorded.txt'; Set-Content $extra 'unrecorded'
    Reject 'extra staged input rejected' { Assert-ReleaseManifest $output $publish } '*input inventory mismatch*'
    Remove-Item -LiteralPath $extra
    $native = Join-Path $publish 'coreclr.dll'; $savedNative = [IO.File]::ReadAllBytes($native)
    Remove-Item -LiteralPath $native
    Reject 'missing staged input rejected' { Assert-ReleaseManifest $output $publish } '*input inventory mismatch*'
    [IO.File]::WriteAllBytes($native, $savedNative)
    $manifestPath = Join-Path $output 'release-manifest.json'
    $savedManifest = [IO.File]::ReadAllBytes($manifestPath)
    foreach ($scenario in @('duplicate-input', 'installer-hash')) {
        $changed = Get-Content $manifestPath -Raw | ConvertFrom-Json
        if ($scenario -eq 'duplicate-input') { $changed.files += $changed.files[0] }
        else { $changed.installer.sha256 = '0' * 64 }
        $changed | ConvertTo-Json -Depth 30 | Set-Content $manifestPath
        @(Get-Content $sumsPath | ForEach-Object { if ($_ -match '  release-manifest.json$') { "$((Get-FileHash $manifestPath).Hash.ToLowerInvariant())  release-manifest.json" } else { $_ } }) | Set-Content $sumsPath
        $expected = if ($scenario -eq 'duplicate-input') {'*input inventory mismatch*'} else {'*Installer manifest hash mismatch*'}
        Reject "$scenario rejected" { Assert-ReleaseManifest $output $publish } $expected
        [IO.File]::WriteAllBytes($manifestPath, $savedManifest)
        [IO.File]::WriteAllBytes($sumsPath, $savedSums)
    }
    $file = Join-Path $output 'sbom.cdx.json'; $original = [IO.File]::ReadAllBytes($file)
    Set-Content $file '{}'
    Reject 'changed SBOM rejected' { Assert-ReleaseManifest $output $publish } '*checksum mismatch*'
    [IO.File]::WriteAllBytes($file, $original)
    Reject 'missing tool provenance rejected' { New-ReleaseManifest $publish $output $installer $inputs $source @{} } '*Missing release provenance*'
    $runtimeNuspec = Join-Path $pack 'microsoft.netcore.app.runtime.win-x64.nuspec'
    $runtimeBytes = [IO.File]::ReadAllBytes($runtimeNuspec)
    Remove-Item -LiteralPath $runtimeNuspec
    try { Reject 'missing runtime license metadata rejected' { New-ReleaseManifest $publish $output $installer $inputs $source $tools } '*Missing runtime pack license metadata*' }
    finally { [IO.File]::WriteAllBytes($runtimeNuspec, $runtimeBytes) }
    $unknown = @($inputs) + @(@{path='unknown.dll';sha256=('d'*64);architecture='AMD64'})
    Reject 'unknown native origin rejected' { New-ReleaseManifest $publish $output $installer $unknown $source $tools } '*Missing native origin*'
    Reject 'unverified WinSparkle rejected' { New-ReleaseManifest $publish $output $installer @(@{path='WinSparkle.dll';architecture='AMD64';sha256='wrong'}) $source $tools } '*Unexpected WinSparkle x64 release binary*'
    Reject 'public release blocked even with dummy signature' { Assert-PublicRelease } '*Public release disabled*'
    & {
        $releaseOutput = Join-Path $run 'public-fixture'
        New-Item -ItemType Directory -Path $releaseOutput | Out-Null
        $publicInstaller = Join-Path $releaseOutput 'plan-b-windows-1.0.0-x64.exe'
        Copy-Item -LiteralPath $installer -Destination $publicInstaller
        $null = New-ReleaseManifest $publish $releaseOutput $publicInstaller $inputs $source $tools -ReleaseVersion '1.0.0'

        $publisher = Join-Path $root 'scripts/Publish-Release.ps1'
        $environment = @{
            GITHUB_ACTIONS='true'; GITHUB_EVENT_NAME='push'; GITHUB_REPOSITORY='LuganoPlanB/windows'
            GITHUB_REF='refs/heads/master'; GITHUB_SHA=$source.revision
        }
        $savedEnvironment = @{}
        foreach ($name in $environment.Keys) {
            $savedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
            [Environment]::SetEnvironmentVariable($name, $environment[$name])
        }
        # The local function shadows the GitHub CLI. These tests never publish.
        $requests = [Collections.Generic.List[object]]::new()
        $lookup = 'missing'
        function gh {
            $requests.Add(@($args))
            if ($args[0] -eq 'api' -and $lookup -eq 'missing') {
                $global:LASTEXITCODE = 1
                'gh: Not Found (HTTP 404)'
            } else {
                $global:LASTEXITCODE = 0
            }
        }
        try {
            $env:GITHUB_EVENT_NAME = 'pull_request'
            Reject 'pull request cannot publish' { & $publisher -Tag v1.0.0 -Directory $releaseOutput } '*master push*'
            $env:GITHUB_EVENT_NAME = 'push'
            $env:GITHUB_SHA = 'b' * 40
            Reject 'another commit cannot publish the candidate' { & $publisher -Tag v1.0.0 -Directory $releaseOutput } '*version and commit*'
            $env:GITHUB_SHA = $source.revision
            Check 'publisher accepts only the tested installer and its metadata' {
                if ($requests.Count) { throw 'Rejected publication invoked GitHub' }
                & $publisher -Tag v1.0.0 -Directory $releaseOutput
                if ($requests.Count -ne 2 -or $requests[1][0] -cne 'release' -or
                    $requests[1][1] -cne 'create' -or $requests[1][2] -cne 'v1.0.0' -or
                    $requests[1][8] -cne 'LuganoPlanB/windows' -or $requests[1][10] -cne $source.revision) {
                    throw 'Unexpected publication command'
                }
                $assets = @($requests[1][3..6] | ForEach-Object { Split-Path -Leaf $_ })
                if (Compare-Object @('plan-b-windows-1.0.0-x64.exe','release-manifest.json','sbom.cdx.json','SHA256SUMS') $assets) {
                    throw 'Unexpected publication assets'
                }
            }
            $requests.Clear()
            $lookup = 'existing'
            Reject 'publisher refuses an existing tag' { & $publisher -Tag v1.0.0 -Directory $releaseOutput } '*already exists*'
            if ($requests.Count -ne 1) { throw 'Publisher attempted to replace an existing release' }
        } finally {
            foreach ($name in $environment.Keys) { [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name]) }
            $global:LASTEXITCODE = 0
        }
    }
    # Test-only ephemeral dummy provider. It signs fixture bytes, never packages.
    $dummy = [Security.Cryptography.HMACSHA256]::new([byte[]](1..32))
    try {
        $fixture = [Text.Encoding]::UTF8.GetBytes('dummy signing fixture')
        $signature = $dummy.ComputeHash($fixture)
        Check 'dummy signing provider round trip' { if (![Linq.Enumerable]::SequenceEqual([byte[]]$signature, [byte[]]$dummy.ComputeHash($fixture))) { throw 'Dummy verification failed' } }
        Check 'dummy provider rejects changed fixture' { if ([Linq.Enumerable]::SequenceEqual([byte[]]$signature, [byte[]]$dummy.ComputeHash([byte[]](1,2,3)))) { throw 'Dummy tamper accepted' } }
    } finally { $dummy.Dispose() }
} finally {
    @{checks=$checks;passed=$checks.Count;observedAt=[DateTime]::UtcNow.ToString('o')} | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $run 'checks.json')
}
Write-Host "Release manifest contracts: $($checks.Count) passed. Evidence: $run/checks.json"
