# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([string]$RepositoryRoot = (Split-Path $PSScriptRoot),
      [string]$OutputDirectory = (Join-Path ([IO.Path]::GetTempPath()) ('PlanB-upgrade-catalog-' + [guid]::NewGuid().ToString('N'))))
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $RepositoryRoot scripts/Packaging.psm1)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Fresh evidence directory required.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$inputs = @(@{path='PlanBDesktop.exe';sha256=('a'*64)},@{path='PlanBDesktop.dll';sha256=('b'*64)})
$results = @()
function Reject([string]$Name,[object[]]$Files,[string]$Root=$RepositoryRoot) {
    $path = Join-Path $OutputDirectory ($Name + '.iss')
    $rejected=$false
    try { New-InnoUpgradeCatalog -RepositoryRoot $Root -CurrentInputs $Files -OutputPath $path }
    catch { $rejected=$true }
    if (!$rejected -or (Test-Path -LiteralPath $path)) { throw "Unsafe inventory accepted or wrote output: $Name" }
    $script:results += @{name=$Name;passed=$true}
}
foreach ($case in @(
    @{name='parent';path='..\foreign.dll'}, @{name='rooted';path='\foreign.dll'},
    @{name='drive';path='C:\foreign.dll'}, @{name='stream';path='file:stream'},
    @{name='quote';path="file'.dll"}, @{name='control';path="file`t.dll"},
    @{name='device';path='con.txt'}, @{name='trailing-space';path='folder \file.dll'},
    @{name='trailing-dot';path='folder.\file.dll'}, @{name='wildcard';path='file*.dll'},
    @{name='empty-segment';path='folder\\file.dll'})) {
    Reject $case.name ($inputs + @{path=$case.path;sha256=('c'*64)})
}
Reject duplicate-case ($inputs + @{path='PLANBDESKTOP.EXE';sha256=('c'*64)})
Reject invalid-hash ($inputs + @{path='file.dll';sha256='invalid'})
Reject missing-current-gui @(@{path='PlanBDesktop.dll';sha256=('b'*64)})
$fakeRoot=Join-Path $OutputDirectory changed-original
New-Item -ItemType Directory -Path (Join-Path $fakeRoot Installer/UpgradeInputs) -Force|Out-Null
$source=Join-Path $RepositoryRoot Installer/UpgradeInputs/v0.1.0.release-manifest.json
$filtered=& git -C $RepositoryRoot -c core.autocrlf=true hash-object Installer/UpgradeInputs/v0.1.0.release-manifest.json
if($LASTEXITCODE){throw 'Published manifest Git attribute check failed.'}
$raw=& git -C $RepositoryRoot hash-object --no-filters Installer/UpgradeInputs/v0.1.0.release-manifest.json
if($LASTEXITCODE-or$filtered-cne$raw){throw 'Published manifest bytes are subject to Git text conversion.'}
$results+=@{name='published-manifest-byte-preservation';passed=$true;gitBlob=$raw}
$changed=Join-Path $fakeRoot Installer/UpgradeInputs/v0.1.0.release-manifest.json
[IO.File]::WriteAllBytes($changed, [IO.File]::ReadAllBytes($source)+[byte[]](32))
Reject changed-published-input $inputs $fakeRoot
$positive=Join-Path $OutputDirectory genuine.iss
New-InnoUpgradeCatalog -RepositoryRoot $RepositoryRoot -CurrentInputs $inputs -OutputPath $positive
$text=Get-Content -LiteralPath $positive -Raw
if ($text -notmatch 'SetArrayLength\(ReleasedFiles, 695\)' -or $text -notmatch 'SetArrayLength\(CurrentFiles, 2\)') { throw 'Published/current inventory missing.' }
$before=(Get-FileHash $positive).Hash;$refused=$false
try { New-InnoUpgradeCatalog -RepositoryRoot $RepositoryRoot -CurrentInputs $inputs -OutputPath $positive } catch { $refused=$true }
if (!$refused -or (Get-FileHash $positive).Hash-cne$before) { throw 'Existing output was replaced.' }
$results+=@{name='genuine-inventory-and-no-overwrite';passed=$true;sha256=$before}
@{passed=$results.Count;failed=0;results=$results}|ConvertTo-Json -Depth 6|Set-Content (Join-Path $OutputDirectory results.json)
Get-Content (Join-Path $OutputDirectory results.json) -Raw
