# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Compiler)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot/ReleaseManifest.psm1"
Import-Module "$PSScriptRoot/Packaging.psm1"
$root = Split-Path $PSScriptRoot
$stage = Join-Path $root 'PlanB Desktop/PlanB Desktop/bin/Release/net10.0-windows/publish-x64'
$out = Join-Path $root 'artifacts/release'
$Compiler = (Resolve-Path -LiteralPath $Compiler).Path
Set-Location $root
if (Test-Path $out) { throw 'A fresh artifacts/release directory is required.' }
$source = Get-ReleaseSource $root
if ($source.dirty) { throw 'Clean checkout required.' }
if ($env:PLANB_UPDATE_PUBLIC_KEY -and $env:PLANB_UPDATE_PUBLIC_KEY -cnotmatch '^[A-Za-z0-9+/]{43}=$') {
    throw 'PLANB_UPDATE_PUBLIC_KEY must contain a Base64 Ed25519 public key.'
}
& pwsh -NoProfile -File ./build.ps1 -Target Publish -Profile x64 -ReleaseVersion $Version
if ($LASTEXITCODE) { throw 'Versioned publish failed.' }

# Ship dependency notices from the exact restored packages used by the self-contained app.
$packageRoot = (& dotnet nuget locals global-packages --list --force-english-output | Out-String).Trim() -replace '^global-packages:\s*', ''
if ($LASTEXITCODE -or !(Test-Path $packageRoot)) { throw 'Missing package metadata.' }
$deps = Get-Content "$stage/PlanBDesktop.deps.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($id in $deps.libraries.Keys) {
    if ($deps.libraries[$id].type -notin 'package','runtimepack') { continue }
    $package = $id -replace '^runtimepack\.', ''
    if ($package -cnotmatch '^[A-Za-z0-9][A-Za-z0-9_.-]*/[0-9][0-9A-Za-z.+-]*$') { throw "Invalid package $id" }
    $directory = Join-Path $packageRoot $package
    $notices = @(Get-ChildItem -LiteralPath $directory -File | Where-Object Name -Match 'license|copying|notice')
    if ($id -like 'runtimepack.*' -and !$notices.Count) { throw "No license found for $id" }
    if ($notices.Count) {
        $dest = New-Item -ItemType Directory -Path "$stage/LICENSES/$package"
        $notices | Copy-Item -Destination $dest.FullName
    }
}
# Debug symbols stay in the build output and are not needed to install or update.
Get-ChildItem -LiteralPath $stage -Recurse -File -Filter '*.pdb' | Remove-Item
$inputs = @(Get-PackageInputs $stage)
if ('ffssw.dll' -cnotin $inputs.path) { throw 'Missing libffssw in the installer payload.' }
foreach ($required in 'PlanBDesktop.exe','PlanBDesktop.dll','PlanB.Cli.exe','PlanB.Cli.dll','LICENSE','LICENSES\GPL-3.0-or-later.txt','LICENSES\Apache-2.0.txt','LICENSES\Tomlyn-BSD-2-Clause.txt','WinSparkle.dll','LICENSES\WinSparkle-COPYING.txt','LICENSES\WinSparkle-COPYING.expat.txt') {
    if ($required -notin $inputs.path) { throw "Missing $required" }
}
foreach ($file in $inputs.path -match '^(PlanBDesktop|PlanB\.Cli).*\.(dll|exe)$') {
    $pe = (Get-Item -LiteralPath (Join-Path $stage $file)).VersionInfo
    if ($pe.ProductVersion -cne $Version -or $pe.FileVersion -cne "$Version.0") { throw "Incorrect version on $file" }
}

New-Item $out -ItemType Directory | Out-Null
$log = Join-Path $root 'artifacts/inno.log'
& $Compiler "/O$out" "/DStageDir=$stage" "/DReleaseVersion=$Version" ./Installer/PlanBWindows.iss 2>&1 | Tee-Object -FilePath $log
if ($LASTEXITCODE -or (Select-String -Path $log -Pattern '^Warning:')) { throw 'Inno Setup compilation failed or emitted warnings.' }
if ((Get-Content $log -Raw) -notmatch 'Compiler engine version: Inno Setup ([0-9.]+)') { throw 'Missing compiler version.' }
$tools = @{packageRoot=$packageRoot;inno=$Matches[1];innoSha256=(Get-FileHash $Compiler).Hash}
$tools.updatePublicKey = [string]$env:PLANB_UPDATE_PUBLIC_KEY
$tools.sdk = (& dotnet --version | Out-String).Trim()
if ($LASTEXITCODE) { throw 'Cannot record SDK.' }
$after = Get-ReleaseSource $root
if ($after.dirty -or $after.revision -ne $source.revision) { throw 'Source changed during build.' }
New-ReleaseManifest -PublishDirectory $stage -OutputDirectory $out -Installer "$out/plan-b-windows-$Version-x64.exe" `
    -Inputs $inputs -Source $source -Toolchain $tools -ReleaseVersion $Version
