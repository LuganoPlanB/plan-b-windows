#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

$ErrorActionPreference = 'Stop'

function Get-ReleaseSource([string]$RepositoryRoot) {
    $revision = (& git -C $RepositoryRoot rev-parse HEAD | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $revision -notmatch '^[a-f0-9]{40}$') { throw 'Cannot identify package source revision.' }
    $paths = @(& git -C $RepositoryRoot -c core.quotepath=false ls-files --cached --others --exclude-standard)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot inventory package source.' }
    $inventory = @(foreach ($path in $paths | Sort-Object -Unique) {
        $file = Join-Path $RepositoryRoot $path
        if (Test-Path -LiteralPath $file -PathType Leaf) { @{ path = $path; sha256 = (Get-FileHash -LiteralPath $file).Hash } }
    })
    $status = @(& git -C $RepositoryRoot status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect source status.' }
    @{ revision = $revision; dirty = $status.Count -gt 0; files = $inventory }
}

function New-ReleaseManifest {
    param([string]$PublishDirectory, [string]$OutputDirectory, [string]$Installer,
        [array]$Inputs, [hashtable]$Source, [hashtable]$Toolchain, [string]$ReleaseVersion)
    $compiler = @{type='application';name='Inno Setup';version=$Toolchain.inno}
    $appVersion = $Source.revision
    if ($ReleaseVersion) {
        if ($Source.dirty -ne $false -or !$Toolchain.innoSha256 -or !$Toolchain.inno -or
            $ReleaseVersion -cnotmatch '^\d+\.\d+\.\d+$' -or
            (Split-Path $Installer -Leaf) -cne "plan-b-windows-$ReleaseVersion-x64.exe") { throw 'Invalid release candidate.' }
        $compiler = @{type='application';name='Inno Setup';version=$Toolchain.inno}
        $appVersion = $ReleaseVersion
    }
    if (!$Inputs.Count -or !$Source.revision -or !$Toolchain.sdk -or (!$ReleaseVersion -and !$Toolchain.innoSha256)) { throw 'Missing release provenance.' }
    $sparkleFiles = @($Inputs | Where-Object { $_.path -match '(^|[\\/])WinSparkle\.dll$' })
    if ($sparkleFiles.Count) {
        $sparkle = Import-PowerShellDataFile "$PSScriptRoot/WinSparkle.psd1"
        if ($sparkleFiles.Count -ne 1 -or $sparkleFiles[0].path -cne 'WinSparkle.dll' -or
            $sparkleFiles[0].architecture -cne 'AMD64' -or $sparkleFiles[0].sha256 -ine $sparkle.DllSha256) {
            throw 'Unexpected WinSparkle x64 release binary.'
        }
        foreach ($notice in @(
            @{path='LICENSES/WinSparkle-COPYING.txt';sha256=$sparkle.LicenseSha256},
            @{path='LICENSES/WinSparkle-COPYING.expat.txt';sha256=$sparkle.ExpatLicenseSha256}
        )) {
            if (!($Inputs | Where-Object { ($_.path -replace '\\','/') -ceq $notice.path -and $_.sha256 -ieq $notice.sha256 })) {
                throw "Missing or unexpected WinSparkle notice: $($notice.path)"
            }
        }
    }
    $depsPath = Join-Path $PublishDirectory 'PlanBDesktop.deps.json'
    $deps = Get-Content -LiteralPath $depsPath -Raw | ConvertFrom-Json -AsHashtable
    $runtime = Get-Content -LiteralPath (Join-Path $PublishDirectory 'PlanBDesktop.runtimeconfig.json') -Raw | ConvertFrom-Json -AsHashtable
    if ($runtime.runtimeOptions.tfm -ne 'net10.0') { throw 'Manifest requires .NET 10.' }
    $target = $deps.targets[$deps.runtimeTarget.name]
    if (!$target) { throw 'Missing dependency runtime target.' }
    # The companion has its own entry assembly and dependency manifest. Merge
    # provenance only; both original runtime manifests remain unchanged on disk.
    $cliDeps = Get-Content -LiteralPath (Join-Path $PublishDirectory 'PlanB.Cli.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $cliTarget = $cliDeps.targets[$cliDeps.runtimeTarget.name]
    if (!$cliTarget) { throw 'Missing CLI dependency runtime target.' }
    $aliases = @{}
    foreach ($key in $target.Keys) { $aliases[$key] = $key }
    function Runtime-Assets($entry) { @($entry.runtime.Keys | Sort-Object -CaseSensitive) }
    function Verify-ProjectAssets($entry, [bool]$reference) {
        $assets = @(Runtime-Assets $entry)
        if (!$assets.Count) { throw 'Project dependency has no runtime assets.' }
        if ($reference -and ($entry.native.Count -or $entry.resources.Count -or $entry.runtimeTargets.Count -or $entry.dependencies.Count)) { throw 'Inconsistent reference assets.' }
        foreach ($asset in $assets) {
            if ([IO.Path]::IsPathRooted($asset) -or $asset -match '(^|[\\/])\.\.([\\/]|$)') { throw 'Inconsistent reference assets.' }
            $image = Join-Path $PublishDirectory $asset
            if (!(Test-Path -LiteralPath $image -PathType Leaf)) { throw 'Missing project runtime asset.' }
            $identity = [Reflection.AssemblyName]::GetAssemblyName($image)
            $fileVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($image).FileVersion
            $metadata = $entry.runtime[$asset]
            if (($reference -and !$metadata.assemblyVersion) -or
                ($metadata.assemblyVersion -and $metadata.assemblyVersion -cne $identity.Version.ToString()) -or
                ($metadata.fileVersion -and $metadata.fileVersion -ne '0.0.0.0' -and $metadata.fileVersion -cne $fileVersion)) { throw 'Inconsistent reference assets.' }
        }
    }
    foreach ($key in $cliTarget.Keys) {
        $name = $key.Substring(0, $key.LastIndexOf('/'))
        $library = $cliDeps.libraries[$key]
        if (!$library) { throw "Missing CLI dependency provenance: $key" }
        if ($library.type -in @('project', 'reference')) {
            Verify-ProjectAssets $cliTarget[$key] ($library.type -eq 'reference')
            $assets = @(Runtime-Assets $cliTarget[$key])
            $projectAliases = @($target.Keys | Where-Object {
                $deps.libraries[$_].type -eq 'project' -and
                ($library.type -eq 'reference' -or $_.Substring(0, $_.LastIndexOf('/')) -ceq $name) -and
                !(Compare-Object $assets @(Runtime-Assets $target[$_]) -CaseSensitive)
            })
            if ($projectAliases.Count -gt 1) { throw 'Ambiguous project dependency alias.' }
            if ($projectAliases.Count -eq 1) {
                Verify-ProjectAssets $target[$projectAliases[0]] $false
                $aliases[$key] = $projectAliases[0]
                continue
            }
            if ($library.type -eq 'reference') { throw 'Unresolved project reference alias.' }
            if (@($target.Keys | Where-Object { $_.Substring(0, $_.LastIndexOf('/')) -ceq $name }).Count) { throw 'Inconsistent project dependency assets.' }
        } elseif ($library.type -notin @('package', 'runtimepack')) { throw 'Unsupported CLI dependency provenance.' }
        if ($target.ContainsKey($key)) {
            if ($deps.libraries[$key].type -cne $library.type -or $deps.libraries[$key].sha512 -cne $library.sha512) { throw "Conflicting CLI dependency provenance: $key" }
        } else {
            $target[$key] = $cliTarget[$key]
            $deps.libraries[$key] = $library
        }
        $aliases[$key] = $key
    }
    $components = @(); $origins = @{}; $dependencies = @()
    foreach ($key in $target.Keys | Sort-Object) {
        $split = $key.LastIndexOf('/')
        if ($split -lt 1) { throw "Invalid dependency identity: $key" }
        $name = $key.Substring(0, $split); $version = $key.Substring($split + 1)
        $library = $deps.libraries[$key]
        if (!$library) { throw "Missing dependency provenance: $key" }
        $isRuntime = $library.type -eq 'runtimepack' -or $name -like 'runtimepack.*'
        $packageName = $name -replace '^runtimepack\.', ''
        $component = @{ type = 'library'; name = $name; version = $version; 'bom-ref' = $key
            properties = @(@{name='planb:dependency-type';value=[string]$library.type}) }
        if ($library.type -eq 'project') {
            $component.externalReferences = @(@{ type='vcs'; url="https://github.com/LuganoPlanB/plan-b-windows/tree/$($Source.revision)" })
        } elseif ($library.type -in @('package', 'runtimepack')) {
            $component.purl = "pkg:nuget/$packageName@$version"
            $component.externalReferences = @(@{type='distribution';url="https://api.nuget.org/v3-flatcontainer/$($packageName.ToLowerInvariant())/$version/$($packageName.ToLowerInvariant()).$version.nupkg"})
            $nuspecPath = if ($Toolchain.packageRoot) { Join-Path $Toolchain.packageRoot "$($packageName.ToLowerInvariant())/$version/$($packageName.ToLowerInvariant()).nuspec" } else { $null }
            if ($nuspecPath -and (Test-Path -LiteralPath $nuspecPath)) {
                [xml]$nuspec = Get-Content -LiteralPath $nuspecPath -Raw
                $license = $nuspec.package.metadata.license
                if ($license.type -eq 'expression') { $component.licenses = @(@{expression=[string]$license.'#text'}) }
                elseif ($nuspec.package.metadata.licenseUrl) {
                    $component.licenses = @(@{license=@{name='Legacy package license reference';url=[string]$nuspec.package.metadata.licenseUrl}})
                    $component.properties += @{name='planb:license-review';value='Legacy URL retained; license terms require review before public distribution'}
                } else { $component.properties += @{name='planb:license-review';value='NOASSERTION; review package license file before public distribution'} }
                $packageDirectory = Split-Path $nuspecPath
                foreach ($licenseFile in Get-ChildItem -LiteralPath $packageDirectory -File | Where-Object { $_.Name -match 'license|copying|notice' }) {
                    $component.properties += @{name="planb:license-file:$($licenseFile.Name):sha256";value=(Get-FileHash -LiteralPath $licenseFile.FullName).Hash}
                }
                $component.properties += @{name='planb:nuspec-sha256';value=(Get-FileHash -LiteralPath $nuspecPath).Hash}
                $repository = $nuspec.package.metadata.repository
                if ($repository.url) { $component.externalReferences += @{type='vcs';url=[string]$repository.url;comment="commit $($repository.commit)"} }
            } elseif ($isRuntime) { throw "Missing runtime pack license metadata: $packageName/$version" }
            else { $component.properties += @{name='planb:license-review';value='NOASSERTION; review NuGet license before public distribution'} }
            $hasNativeAssets = $target[$key].native.Count -gt 0 -or @($target[$key].runtimeTargets.Values | Where-Object { $_.assetType -eq 'native' }).Count -gt 0
            if ($hasNativeAssets -and !$component.licenses.Count) { throw "Missing native license reference: $key" }
            if ($library.sha512) { $component.properties += @{name='planb:nuget-content-hash';value=[string]$library.sha512} }
        } else { throw "Unsupported dependency provenance: $key" }
        $components += $component
        $requires = @(foreach ($dependency in $target[$key].dependencies.Keys) {
            $required = $dependency + '/' + $target[$key].dependencies[$dependency]
            if (!$aliases.ContainsKey($required) -or !$target.ContainsKey($aliases[$required])) { throw "Unresolved SBOM dependency: $required" }
            $aliases[$required]
        })
        $requires = @($requires | Sort-Object -Unique -CaseSensitive)
        $dependencies += @{ref=$key;dependsOn=$requires}
        foreach ($kind in @('runtime', 'native', 'runtimeTargets', 'resources')) {
            if (!$target[$key][$kind]) { continue }
            foreach ($asset in $target[$key][$kind].Keys) {
                $leaf = ($asset -split '[/\\]')[-1]
                if (!$origins.ContainsKey($leaf)) { $origins[$leaf] = @() }
                $origins[$leaf] += $key
            }
        }
    }
    if ($sparkleFiles.Count) {
        $sparkleRef = "WinSparkle/$($sparkle.Version)"
        $origins['WinSparkle.dll'] = @($sparkleRef)
        $origins['WinSparkle-COPYING.txt'] = @($sparkleRef)
        $origins['WinSparkle-COPYING.expat.txt'] = @($sparkleRef)
        $components += @{type='library';name='WinSparkle';version=$sparkle.Version;'bom-ref'=$sparkleRef
            licenses=@(@{expression='MIT'});hashes=@(@{alg='SHA-256';content=$sparkle.DllSha256})
            externalReferences=@(@{type='distribution';url="https://github.com/vslavik/winsparkle/releases/download/v$($sparkle.Version)/WinSparkle-$($sparkle.Version).zip"})}
        $dependencies += @{ref=$sparkleRef;dependsOn=@()}
        $interop = $dependencies | Where-Object { $_.ref -like 'PlanBDesktop.Interop.WinSparkle/*' }
        if ($interop) { $interop.dependsOn += $sparkleRef }
    }
    $ffsswInputs = @($Inputs | Where-Object { $_.path -match '(^|[\\/])ffssw\.dll$' })
    if ($ffsswInputs.Count) {
        $ffssw = Import-PowerShellDataFile "$PSScriptRoot/Libffssw.psd1"
        if ($ffsswInputs.Count -ne 1 -or $ffsswInputs[0].path -cne 'ffssw.dll' -or
            $ffsswInputs[0].architecture -cne 'AMD64') { throw 'Unexpected libffssw x64 payload.' }
        $ffsswRef = "libffssw/$($ffssw.Version)"
        foreach ($asset in $ffssw.Files) {
            $actual = @($Inputs | Where-Object { ($_.path -replace '\\','/') -ceq $asset.Path })
            if ($actual.Count -ne 1 -or $actual[0].sha256 -ine $asset.Sha256) {
                throw "Missing or unverified libffssw release file: $($asset.Path)"
            }
            $origins[(Split-Path $asset.Path -Leaf)] = @($ffsswRef)
        }
        $components += @{type='library';name='libffssw';version=$ffssw.Version;'bom-ref'=$ffsswRef
            licenses=@(@{expression='GPL-3.0-or-later'});hashes=@(@{alg='SHA-256';content=$ffsswInputs[0].sha256})
            externalReferences=@(
                @{type='distribution';url="https://github.com/LuganoPlanB/libffssw/releases/download/v$($ffssw.Version)/libffssw-$($ffssw.Version)-windows-x64.zip"},
                @{type='vcs';url="https://github.com/LuganoPlanB/libffssw/tree/$($ffssw.Revision)"}
            )}
        $dependencies += @{ref=$ffsswRef;dependsOn=@()}
        $searchProject = $dependencies | Where-Object { $_.ref -like 'PlanBDesktop.MenuBarExtensions/*' }
        if ($searchProject) { $searchProject.dependsOn += $ffsswRef }
    }
    $files = @(foreach ($item in $Inputs) {
        $leaf = ($item.path -split '[/\\]')[-1]
        $origin = @($origins[$leaf] | Where-Object { $_ } | Sort-Object -Unique)
        if ($item.path -in @('PlanBDesktop.exe', 'PlanB.Cli.exe')) { $origin = @("dotnet-sdk-apphost/$($Toolchain.sdk)") }
        if ($item.architecture -eq 'AMD64' -and !$origin.Count) { throw "Missing native origin: $($item.path)" }
        if (!$origin.Count) { $origin = @("source/$($Source.revision)") }
        @{ path=$item.path; sha256=$item.sha256; architecture=$item.architecture; origins=$origin }
    })
    $manifest = [ordered]@{ schemaVersion=1; profile='x64'; framework='net10.0-windows'; runtime='win-x64'
        label='Unsigned development package'; publicReleaseAllowed=$false; signing=@{status='unsigned';provider='none'}
        source=$Source; toolchain=$Toolchain; runtimeConfiguration=$runtime; files=$files
        installer=@{path=(Split-Path $Installer -Leaf);sha256=(Get-FileHash -LiteralPath $Installer).Hash}
        generatedAt=[DateTime]::UtcNow.ToString('o') }
    if ($ReleaseVersion) {
        $manifest.label = 'Unsigned Inno Setup release'
        $manifest.version = $ReleaseVersion
        $manifest.publicReleaseAllowed = $true
        $manifest.toolchain = $Toolchain.Clone()
        $manifest.toolchain.Remove('packageRoot')
    }
    $manifest | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'release-manifest.json')
    foreach ($file in $files) {
        $components += @{type='file';name=$file.path;'bom-ref'="file/$($file.path)";hashes=@(@{alg='SHA-256';content=$file.sha256});properties=@(@{name='planb:origins';value=($file.origins -join ',')})}
    }
    @{ bomFormat='CycloneDX'; specVersion='1.6'; version=1; metadata=@{component=@{type='application';name='Plan B Windows';version=$appVersion
        copyright='Copyright (C) 2026-2027 Denis Roio, Plan B foundation'
        licenses=@(@{expression='Apache-2.0 AND GPL-3.0-or-later'})
    };tools=@{components=@(@{type='application';name='dotnet-sdk';version=$Toolchain.sdk},$compiler)}}; components=$components;dependencies=$dependencies } |
        ConvertTo-Json -Depth 30 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'sbom.cdx.json')
    $checksumPaths = @((Split-Path $Installer -Leaf), 'release-manifest.json', 'sbom.cdx.json')
    @($checksumPaths | ForEach-Object { "$((Get-FileHash -LiteralPath (Join-Path $OutputDirectory $_)).Hash.ToLowerInvariant())  $_" }) |
        Set-Content -LiteralPath (Join-Path $OutputDirectory 'SHA256SUMS')
    Assert-ReleaseManifest -OutputDirectory $OutputDirectory -PublishDirectory $PublishDirectory
    return @{manifest=(Join-Path $OutputDirectory 'release-manifest.json');sbom=(Join-Path $OutputDirectory 'sbom.cdx.json');checksums=(Join-Path $OutputDirectory 'SHA256SUMS')}
}

function Assert-ReleaseArtifacts([string]$OutputDirectory) {
    $manifest = Get-Content -LiteralPath (Join-Path $OutputDirectory 'release-manifest.json') -Raw | ConvertFrom-Json
    $installerName = [string]$manifest.installer.path
    if ($installerName -cnotmatch '^[A-Za-z0-9._-]+\.exe$') { throw 'Invalid installer identity.' }
    $expected = @($installerName, 'release-manifest.json', 'sbom.cdx.json') | Sort-Object
    $lines = @(Get-Content -LiteralPath (Join-Path $OutputDirectory 'SHA256SUMS'))
    if ($lines.Count -ne 3) { throw 'Incomplete release checksums.' }
    $names = @()
    foreach ($line in $lines) {
        if ($line -cnotmatch '^([a-f0-9]{64})  ([A-Za-z0-9._-]+)$') { throw 'Invalid checksum entry.' }
        $names += $Matches[2]
        if ((Get-FileHash -LiteralPath (Join-Path $OutputDirectory $Matches[2])).Hash.ToLowerInvariant() -cne $Matches[1]) { throw 'Release checksum mismatch.' }
    }
    if (@($names | Sort-Object -Unique).Count -ne 3 -or (Compare-Object $expected @($names | Sort-Object))) { throw 'Release checksum inventory mismatch.' }
    if ((Get-FileHash -LiteralPath (Join-Path $OutputDirectory $installerName)).Hash -cne $manifest.installer.sha256) { throw 'Installer manifest hash mismatch.' }
    if (!$manifest.source.revision -or !$manifest.toolchain.sdk -or !$manifest.toolchain.innoSha256 -or !$manifest.files.Count) { throw 'Missing release provenance.' }
    if ($manifest.signing.status -ne 'unsigned') { throw 'Unexpected signing status.' }
    if ($manifest.publicReleaseAllowed) { Assert-PublicRelease $manifest }
    return $manifest
}

function Assert-ReleaseManifest([string]$OutputDirectory, [string]$PublishDirectory) {
    $manifest = Assert-ReleaseArtifacts $OutputDirectory
    $recorded = @($manifest.files.path | ForEach-Object { $_.Replace('\', '/') } | Sort-Object)
    $actual = @(Get-ChildItem -LiteralPath $PublishDirectory -Recurse -File -Force | ForEach-Object { [IO.Path]::GetRelativePath($PublishDirectory, $_.FullName).Replace('\', '/') } | Sort-Object)
    if (@($recorded | Sort-Object -Unique).Count -ne $recorded.Count -or (Compare-Object $actual $recorded)) { throw 'Package input inventory mismatch.' }
    foreach ($file in $manifest.files) {
        if ([IO.Path]::IsPathRooted($file.path) -or $file.path -match '(^|[\\/])\.\.([\\/]|$)') { throw 'Unsafe manifest path.' }
        if (!$file.origins.Count -or (Get-FileHash -LiteralPath (Join-Path $PublishDirectory $file.path)).Hash -cne $file.sha256) { throw "Package input mismatch: $($file.path)" }
    }
}

function Assert-PublicRelease($Manifest) {
    if ($Manifest.publicReleaseAllowed -eq $true -and $Manifest.source.dirty -eq $false -and
        $Manifest.source.revision -cmatch '^[0-9a-f]{40}$' -and $Manifest.signing.status -eq 'unsigned' -and
        $Manifest.toolchain.innoSha256 -match '^[a-f0-9]{64}$' -and $Manifest.toolchain.inno -and
        $Manifest.version -cmatch '^\d+\.\d+\.\d+$' -and
        $Manifest.installer.path -ceq "plan-b-windows-$($Manifest.version)-x64.exe") { return }
    throw 'Public release disabled: expected a clean, versioned Inno Setup build.'
}

Export-ModuleMember -Function Get-ReleaseSource, New-ReleaseManifest, Assert-ReleaseManifest, Assert-ReleaseArtifacts, Assert-PublicRelease
