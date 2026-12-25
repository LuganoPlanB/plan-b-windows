# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([string]$RepositoryRoot=(Split-Path $PSScriptRoot),
      [string]$OutputDirectory=(Join-Path ([IO.Path]::GetTempPath()) ('PlanB-recovery-tests-'+[guid]::NewGuid().ToString('N'))))
$ErrorActionPreference='Stop'
if(!$IsWindows){throw 'Windows registry regression tests require Windows.'}
Import-Module (Join-Path $RepositoryRoot scripts/ReleasedUpgradeRecovery.psm1) -Force
if(Test-Path -LiteralPath $OutputDirectory){throw 'A fresh test output directory is required.'}
New-Item -ItemType Directory -Path $OutputDirectory|Out-Null
$rows=@();$keyPath='Software\PlanB.Recovery.Tests.'+[guid]::NewGuid().ToString('N');$key=$null
function Pass($Name){$script:rows+=@{name=$Name;passed=$true}}
function Reject($Name,[scriptblock]$Action){$refused=$false;try{&$Action}catch{$refused=$true};if(!$refused){throw "Unsafe recovery state accepted: $Name"};Pass $Name}
try{
    $root=Join-Path $OutputDirectory payload;New-Item -ItemType Directory $root|Out-Null
    foreach($path in @('../outside','folder/../outside','folder\../outside','folder/..\outside','/rooted','\rooted','C:\outside','file:stream','folder//file','folder\\file','folder./file','folder /file','con.txt','x\NUL','file*.dll')){
        Reject ('relative-path/'+$path) {Resolve-UpgradeRelativePath $root $path|Out-Null}
    }
    $a=Resolve-UpgradeRelativePath $root 'safe/folder\file.dll';$b=Resolve-UpgradeRelativePath $root 'safe\folder/file.dll'
    if($a.full-cne$b.full-or$a.relative-cne'safe\folder\file.dll'){throw 'Mixed separators did not canonicalize inside the root.'};Pass contained-mixed-separators
    $file=Join-Path $root candidate.bin;[IO.File]::WriteAllText($file,'candidate');$before=Get-UpgradeFileState $file
    [IO.File]::WriteAllText($file,'later edit');Reject file-edit-before-overwrite {Assert-UpgradeFileState $file $before}
    if([IO.File]::ReadAllText($file)-cne'later edit'){throw 'A later edit was mutated.'}
    Remove-Item $file;Reject file-deletion-before-overwrite {Assert-UpgradeFileState $file $before}
    $missing=Get-UpgradeFileState $file;[IO.File]::WriteAllText($file,'foreign');Reject new-file-before-create {Assert-UpgradeFileState $file $missing}
    $original='"C:\Released\desktop.exe"';$candidate='"C:\Candidate\PlanBDesktop.exe"'
    foreach($state in @(
        [pscustomobject]@{exists=$false;kind=$null;value=$null},
        [pscustomobject]@{exists=$true;kind='String';value=''},
        [pscustomobject]@{exists=$true;kind='String';value='foreign'},
        [pscustomobject]@{exists=$true;kind='ExpandString';value=$original},
        [pscustomobject]@{exists=$true;kind='DWord';value=0})){
        Reject ('startup/'+$state.kind+'/'+$state.value) {Assert-UpgradeStartupState $state $original $candidate $true}
    }
    Assert-UpgradeStartupState ([pscustomobject]@{exists=$true;kind='String';value=$original}) $original $candidate $false;Pass exact-original-startup
    Reject unowned-candidate-startup {Assert-UpgradeStartupState ([pscustomobject]@{exists=$true;kind='String';value=$candidate}) $original $candidate $false}
    Assert-UpgradeStartupState ([pscustomobject]@{exists=$true;kind='String';value=$candidate}) $original $candidate $true;Pass positively-owned-candidate-startup
    if([Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($keyPath)){throw 'Preexisting test namespace preserved.'}
    $key=[Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($keyPath)
    $key.SetValue('Original','retained',[Microsoft.Win32.RegistryValueKind]::String)
    $state=Get-UpgradeRegistryState $keyPath
    Assert-UpgradeRegistryState $keyPath $state;Pass exact-registration-snapshot
    $key.SetValue('Binary',[byte[]](0..255),[Microsoft.Win32.RegistryValueKind]::Binary)
    $key.SetValue('Multiple',[string[]]@('first','second'),[Microsoft.Win32.RegistryValueKind]::MultiString)
    $key.SetValue('Expanded','%TEMP%',[Microsoft.Win32.RegistryValueKind]::ExpandString)
    $key.SetValue('Wide',[long]4294967296,[Microsoft.Win32.RegistryValueKind]::QWord)
    $typed=Get-UpgradeRegistryState $keyPath
    Assert-UpgradeRegistryState $keyPath $typed;Pass complete-typed-and-continuation-records
    foreach($name in @('Binary','Multiple','Expanded','Wide')){$key.DeleteValue($name)}
    $key.SetValue('OrderMarker','retained',[Microsoft.Win32.RegistryValueKind]::String)
    $ordered=Get-UpgradeRegistryState $keyPath
    $key.DeleteValue('Original');$key.SetValue('Original','retained',[Microsoft.Win32.RegistryValueKind]::String)
    Assert-UpgradeRegistryState $keyPath $ordered;Pass equivalent-value-reinsert-order
    $key.DeleteValue('OrderMarker')
    $key.SetValue('Original','edited',[Microsoft.Win32.RegistryValueKind]::String)
    Reject changed-registration-value {Assert-UpgradeRegistryState $keyPath $state}
    if($key.GetValue('Original')-cne'edited'){throw 'Registry edit was overwritten.'}
    $key.SetValue('Original','retained',[Microsoft.Win32.RegistryValueKind]::String)
    $key.SetValue('Foreign','preserve',[Microsoft.Win32.RegistryValueKind]::String)
    Reject added-unrelated-registration {Assert-UpgradeRegistryState $keyPath $state}
    $key.DeleteValue('Foreign');$key.SetValue('Original','retained',[Microsoft.Win32.RegistryValueKind]::ExpandString)
    Reject changed-registration-type {Assert-UpgradeRegistryState $keyPath $state}
    $key.DeleteValue('Original');Reject deleted-registration-value {Assert-UpgradeRegistryState $keyPath $state}
    $manifest='Installer/UpgradeInputs/v0.1.0.release-manifest.json'
    $filtered=&git -C $RepositoryRoot -c core.autocrlf=true hash-object $manifest;if($LASTEXITCODE){throw 'Git attribute check failed.'}
    $raw=&git -C $RepositoryRoot hash-object --no-filters $manifest;if($LASTEXITCODE-or$filtered-cne$raw){throw 'Published manifest bytes are subject to Git text conversion.'}
    Pass published-manifest-byte-preservation
}finally{if($key){$key.Dispose();[Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($keyPath,$false)}}
@{passed=$rows.Count;failed=0;results=$rows}|ConvertTo-Json -Depth 6|Set-Content (Join-Path $OutputDirectory results.json)
Get-Content (Join-Path $OutputDirectory results.json) -Raw
