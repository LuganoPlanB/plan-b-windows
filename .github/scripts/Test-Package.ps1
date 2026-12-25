#requires -Version 7.0
param([string]$ArtifactsDirectory = 'artifacts/package-checks', [string]$NsisPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$output = Join-Path ([IO.Path]::GetFullPath($ArtifactsDirectory, $root)) ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $output -Force | Out-Null
$checks = @()
function Assert($Condition, [string]$Name) {
    if (!$Condition) { throw "Package check failed: $Name" }
    $script:checks += $Name
}
function Get-SourceState {
    $status = @(& git -C $root status --porcelain --untracked-files=all)
    if ($LASTEXITCODE) { throw 'git status failed' }
    $trackedOutput = & git -C $root ls-files -z
    if ($LASTEXITCODE) { throw 'git ls-files failed' }
    $tracked = ($trackedOutput -join "`n").Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)
    @($status) + @(foreach ($path in $tracked) {
        $file = Join-Path $root $path
        if (Test-Path -LiteralPath $file -PathType Leaf) { "$path $((Get-FileHash -LiteralPath $file).Hash)" }
    })
}
$before = Get-SourceState
try {
    Import-Module (Join-Path $root 'scripts/Packaging.psm1') -Force
    Import-Module (Join-Path $root 'scripts/ReleaseManifest.psm1') -Force
    $missing = Join-Path $output 'nonexistent-nsis/makensis.exe'
    try { Resolve-Nsis $missing; throw 'Missing NSIS accepted' }
    catch { Assert ($_.Exception.Message -like 'NSIS 3.10 or newer is required*') 'missing NSIS fails clearly' }
    $compiler = Resolve-Nsis $NsisPath
    $expectedNsis = (& $compiler /VERSION | Out-String).Trim().TrimStart('v')
    $packages = @()
    foreach ($iteration in 1..2) {
        $destination = Join-Path $root 'PlanB Desktop/PlanB Desktop/bin/Release/net10.0-windows/publish-x64'
        New-Item -ItemType Directory -Path $destination -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $destination 'STALE-SENTINEL.txt') -Value 'must not ship'
        & (Join-Path $root 'build.ps1') -Target Package -Profile x64 -NsisPath $NsisPath -ArtifactsDirectory (Join-Path $output "pass-$iteration")
        $summaries = @(Get-ChildItem (Join-Path $output "pass-$iteration/runs") -Filter summary.json -Recurse)
        Assert ($summaries.Count -eq 1) "pass $iteration summary"
        $summary = Get-Content -LiteralPath $summaries[0].FullName -Raw | ConvertFrom-Json
        Assert $summary.succeeded "pass $iteration succeeds"
        Assert (Test-Path -LiteralPath (Join-Path $summary.publishDirectory 'PlanB.Cli.exe')) "pass $iteration console companion"
        $package = $summary.package
        Assert-ReleaseManifest -OutputDirectory (Split-Path $package.installer) -PublishDirectory $summary.publishDirectory
        Assert (Test-Path -LiteralPath $package.release.sbom) "pass $iteration SBOM exists"
        Assert (Test-Path -LiteralPath $package.release.checksums) "pass $iteration checksums verified"
        $release = Get-Content -LiteralPath $package.release.manifest -Raw | ConvertFrom-Json
        Assert (!$release.publicReleaseAllowed -and $release.signing.status -eq 'unsigned') "pass $iteration accurately unsigned"
        Assert (@($release.files | Where-Object { $_.path -match 'WinSparkle' }).Count -eq 0) "pass $iteration disabled WinSparkle excluded"
        Assert (@($release.files | Where-Object { $_.architecture -eq 'AMD64' -and !$_.origins.Count }).Count -eq 0) "pass $iteration native provenance complete"
        $sbom = Get-Content -LiteralPath $package.release.sbom -Raw | ConvertFrom-Json
        $cliEntry = @($release.files | Where-Object path -eq 'PlanB.Cli.exe')
        $cliHash = (Get-FileHash -LiteralPath (Join-Path $summary.publishDirectory 'PlanB.Cli.exe')).Hash
        Assert ($cliEntry.Count -eq 1 -and $cliEntry[0].architecture -eq 'AMD64' -and $cliEntry[0].sha256 -ceq $cliHash -and
            $cliEntry[0].origins -contains "dotnet-sdk-apphost/$($release.toolchain.sdk)") "pass $iteration published CLI hash and apphost provenance"
        $cliProject = @($sbom.components | Where-Object { $_.type -eq 'library' -and $_.name -eq 'PlanB.Cli' })
        $guiProject = @($sbom.components | Where-Object { $_.type -eq 'library' -and $_.name -eq 'PlanBDesktop' })
        Assert ($cliProject.Count -eq 1 -and $guiProject.Count -eq 1 -and !$cliProject[0].purl -and !$guiProject[0].purl -and
            @($cliProject[0].externalReferences | Where-Object { $_.type -eq 'vcs' -and $_.url -eq "https://github.com/LuganoPlanB/plan-b-windows/tree/$($release.source.revision)" }).Count -eq 1) "pass $iteration CLI and GUI project provenance"
        Assert (@($sbom.components | Where-Object { $_.name -eq 'PlanBDesktop.Reference' -or $_.purl -like 'pkg:nuget/PlanBDesktop.Reference@*' }).Count -eq 0) "pass $iteration no compiler alias package"
        $cliEdge = @($sbom.dependencies | Where-Object ref -eq $cliProject[0].'bom-ref')
        Assert ($cliEdge.Count -eq 1 -and @($cliEdge[0].dependsOn).Count -eq 3 -and
            @($cliEdge[0].dependsOn | Where-Object { $_ -eq $guiProject[0].'bom-ref' }).Count -eq 1 -and
            @($cliEdge[0].dependsOn | Sort-Object -Unique).Count -eq @($cliEdge[0].dependsOn).Count -and
            @($cliEdge[0].dependsOn | Where-Object { $_ -like 'runtimepack.Microsoft.*.App.Runtime.win-x64/*' }).Count -eq 2) "pass $iteration CLI relationship contains one project and exact runtime packs"
        $nsis = @($sbom.metadata.tools.components | Where-Object name -eq 'NSIS')
        Assert ($package.nsis -ceq $expectedNsis -and $release.toolchain.nsis -ceq $expectedNsis -and
            $nsis.Count -eq 1 -and $nsis[0].version -ceq $expectedNsis) "pass $iteration records actual NSIS version"
        $tomlyn = @($sbom.components | Where-Object name -eq 'Tomlyn')
        Assert ($tomlyn.Count -eq 1 -and $tomlyn[0].version -eq '2.11.6' -and $tomlyn[0].licenses[0].expression -eq 'BSD-2-Clause') "pass $iteration Tomlyn pinned SBOM and license"
        Assert (@($package.inputs | Where-Object path -eq 'Tomlyn.dll').Count -eq 1) "pass $iteration ships Tomlyn parser"
        Assert (@($release.files | Where-Object path -eq 'Tomlyn.dll').Count -eq 1) "pass $iteration Tomlyn release inventory"
        $sni = @($sbom.components | Where-Object name -eq 'runtime.win-x64.runtime.native.System.Data.SqlClient.sni')
        Assert ($sni.Count -eq 1 -and $sni[0].licenses[0].license.url -eq 'http://go.microsoft.com/fwlink/?LinkId=329770') "pass $iteration native SNI legacy license retained"
        $sniLicense = @($sni[0].properties | Where-Object name -eq 'planb:license-file:dotnet_library_license.txt:sha256')
        Assert ($sniLicense.Count -eq 1 -and $sniLicense[0].value -eq 'F1DB688D8481C91A452FABCEA5060A23DA9EA5088329B58C478A040E2E426297') "pass $iteration native SNI license file verified"
        Assert (!(Test-Path (Join-Path $destination 'STALE-SENTINEL.txt'))) "pass $iteration removes stale publish file"
        Assert (@($package.inputs | Where-Object { $_.path -like '*STALE*' }).Count -eq 0) "pass $iteration excludes stale package input"
        Assert ((Split-Path $package.installer -Leaf) -eq "Plan-B-Windows-$($package.version)-net10.0-win-x64.exe") "pass $iteration filename"
        $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($package.installer)
        Assert ($info.FileVersion -eq $package.version) "pass $iteration installer version"
        Assert ($info.ProductVersion -eq $package.version) "pass $iteration installer product version"
        Assert ($info.FileDescription -eq 'Plan-B Windows installer') "pass $iteration installer description"
        $credit = 'Copyright (C) 2026-2027 by Denis Roio, Plan-B foundation'
        Assert ($info.LegalCopyright.Contains('Copyright (c) 2022 Cairo Development Team') -and $info.LegalCopyright.Contains($credit)) "pass $iteration installer attribution"
        $app = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $summary.publishDirectory 'PlanBDesktop.dll'))
        Assert ($app.ProductName -eq 'Plan-B Windows' -and $app.LegalCopyright.Contains($credit)) "pass $iteration product and attribution"
        Assert ($sbom.metadata.component.name -eq 'Plan-B Windows' -and $sbom.metadata.component.licenses[0].expression -eq 'Apache-2.0 AND GPL-3.0-or-later') "pass $iteration application licenses"
        foreach ($notice in 'LICENSE', 'LICENSES/Apache-2.0.txt', 'LICENSES/GPL-3.0.txt', 'LICENSES/Tomlyn-BSD-2-Clause.txt') {
            $shipped = Get-FileHash -LiteralPath (Join-Path $summary.publishDirectory $notice)
            Assert ($shipped.Hash -eq (Get-FileHash -LiteralPath (Join-Path $root $notice)).Hash) "pass $iteration ships $notice"
        }
        Assert ((Get-FileHash (Join-Path $root 'LICENSE')).Hash -eq (Get-FileHash (Join-Path $root 'Installer/License.txt')).Hash) "pass $iteration installer license matches"
        $compilerLog = Join-Path (Split-Path $package.installer) 'nsis.log'
        Assert (!(Select-String -LiteralPath $compilerLog -Pattern '^\s*warning\s+\d+:' -Quiet)) "pass $iteration zero compiler warnings"
        Assert (@($package.inputs | Where-Object { $_.path -eq 'PlanBDesktop.pdb' }).Count -eq 1) "pass $iteration Development symbols retained"
        Assert (@($package.inputs | Where-Object { $_.architecture -eq 'AMD64' }).Count -gt 0) "pass $iteration native AMD64 inputs"
        Assert (@($package.inputs | Where-Object { $_.architecture -and $_.architecture -notin @('AMD64', 'AnyCPU-IL') }).Count -eq 0) "pass $iteration PE architecture inventory"
        $packages += $package
    }
    Assert ($packages[0].version -eq $packages[1].version) 'repeat version'
    Assert (($packages[0].inputs.path -join "`n") -ceq ($packages[1].inputs.path -join "`n")) 'repeat input names'
    Assert (!(Compare-Object $before (Get-SourceState))) 'source unchanged'
} finally {
    @{ checks = $checks; passed = $checks.Count; observedAt = [DateTime]::UtcNow.ToString('o') } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $output 'checks.json')
}
Write-Host "Package checks: $($checks.Count) passed."
