# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([string]$InstallationDirectory = "$env:LOCALAPPDATA/Programs/PlanB.Windows",
      [string]$ReleasedManifest = "$PSScriptRoot/../Installer/UpgradeInputs/v0.1.0.release-manifest.json",
      [switch]$Apply)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Run this recovery tool as the installation owner on Windows.' }
Import-Module (Join-Path $PSScriptRoot ReleasedUpgradeRecovery.psm1) -Force
$root = [IO.Path]::GetFullPath($InstallationDirectory).TrimEnd('\', '/')
$expectedRoot = [IO.Path]::GetFullPath("$env:LOCALAPPDATA/Programs/PlanB.Windows").TrimEnd('\', '/')
if ($root -ine $expectedRoot) { throw 'Recovery is limited to the default per-user installation directory.' }
$backup = Join-Path $root '.planb-upgrade'
function Hash([string]$Path) { (Get-UpgradeFileState $Path).sha256 }
function Relative([string]$Path) { (Resolve-UpgradeRelativePath $root $Path).relative }
function Same($A,$B) { ($A|ConvertTo-Json -Compress) -ceq ($B|ConvertTo-Json -Compress) }
function Check-RegExport([string]$File,[string]$Key,[string]$Digest) {
    if ($Digest -cnotmatch '^[0-9a-fA-F]{64}$' -or (Hash $File) -ine $Digest) { throw 'Registry snapshot identity mismatch.' }
    $headers=@(Get-Content -LiteralPath $File | Where-Object { $_ -match '^\[' })
    if ($headers.Count -ne 1 -or $headers[0] -ine ('[HKEY_CURRENT_USER\'+$Key+']')) { throw 'Unexpected registry snapshot scope.' }
}
function Read-RegistryProof([string]$Prefix,[string]$Key,[string]$Pattern) {
    $exists=$ini.Upgrade[$Prefix+'Exists']
    if ($exists -notin '0','1') { throw 'Missing transaction registration evidence. Retain all originals and reconcile manually.' }
    if ($exists -eq '0') { return [pscustomobject]@{exists=$false;sha256=$null;file=$null} }
    $name=$ini.Upgrade[$Prefix+'File']
    if ($name -cnotmatch $Pattern) { throw 'Unsafe registration snapshot name.' }
    $file=(Resolve-UpgradeRelativePath $backup $name).full
    $hash=$ini.Upgrade[$Prefix+'SHA256'];Check-RegExport $file $Key $hash
    [pscustomobject]@{exists=$true;sha256=(Get-UpgradeRegistryExportDigest $file);file=$file;fileSha256=$hash}
}
function Registry-Matches($A,$B) { $A.exists -eq $B.exists -and $A.sha256 -ieq $B.sha256 }
Assert-UpgradePlainPath $backup
$catalogHash = '78501107d27a2bcc983c0a509ea962936de95ff715853ee191876b0f48bad96c'
if ((Hash $ReleasedManifest) -ine $catalogHash) { throw 'The genuine released manifest is required.' }
$release = Get-Content -LiteralPath $ReleasedManifest -Raw | ConvertFrom-Json
$journalBefore=Get-UpgradeFileState (Join-Path $backup journal.ini)
$ini = @{}; $section = ''
foreach ($line in Get-Content -LiteralPath (Join-Path $backup 'journal.ini')) {
    if ($line -match '^\[([^\]]+)\]$') { $section = $Matches[1]; if ($ini.ContainsKey($section)) { throw 'Duplicate journal section.' }; $ini[$section] = @{} }
    elseif ($line -match '^([^=]+)=(.*)$') {
        if (!$section -or $ini[$section].ContainsKey($Matches[1])) { throw 'Invalid journal entry.' }
        $ini[$section][$Matches[1]] = $Matches[2]
    } elseif ($line.Trim()) { throw 'Invalid journal line.' }
}
if ($ini.Upgrade.ReleasedManifestSHA256 -ine $catalogHash -or $ini.Upgrade.Phase -notin 'OriginalsVerified','RecoveryRequired') { throw 'Recovery requires a complete, uncommitted original snapshot.' }
Assert-UpgradeFileState (Join-Path $backup journal.ini) $journalBefore

$registrationKey='Software\Microsoft\Windows\CurrentVersion\Uninstall\PlanB.Windows_is1'
$ownershipKey='Software\PlanB.Windows\InstallerOwnership'
$runKey='Software\Microsoft\Windows\CurrentVersion\Run'
$receiptNames=@('PlanBInstallerOwnershipSchema','PlanBShortcutSHA256','PlanBStartupCommand','PlanBUpgradeBackupPath')
$regFile=Join-Path $backup registration.reg
Check-RegExport $regFile $registrationKey $ini.Upgrade.RegistrationSHA256
$originalRegistration=[pscustomobject]@{exists=$true;sha256=(Get-UpgradeRegistryExportDigest $regFile)}
$originalOwnership=Read-RegistryProof OriginalOwnership $ownershipKey '^ownership-original\.reg$'
if ($ini.Upgrade.OriginalOwnershipParentExists -notin '0','1' -or $ini.Upgrade.OriginalShortcutExists -notin '0','1') { throw 'Incomplete original ownership snapshot.' }
if ($originalOwnership.exists) {
    foreach($name in $receiptNames) { if (@(Get-Content $originalOwnership.file|Where-Object {$_ -match ('^"'+[regex]::Escape($name)+'"=')}).Count) { throw 'Original registration contains an ambiguous installer receipt.' } }
}
$registrationBefore=Get-UpgradeRegistryState $registrationKey
$ownershipBefore=Get-UpgradeRegistryState $ownershipKey
$expectedRegistration=$originalRegistration
$expectedOwnership=$originalOwnership
if ($ini.Upgrade.ContainsKey('ExpectedRegistrationExists')) { $expectedRegistration=Read-RegistryProof ExpectedRegistration $registrationKey '^registration-expected\.reg$' }
if ($ini.Upgrade.ContainsKey('ExpectedOwnershipExists')) { $expectedOwnership=Read-RegistryProof ExpectedOwnership $ownershipKey '^ownership-expected-[1-9][0-9]{0,5}\.reg$' }
if (!(Registry-Matches $registrationBefore $originalRegistration) -and !(Registry-Matches $registrationBefore $expectedRegistration)) { throw 'The install registration was edited or replaced. No recovery mutation is authorized.' }
if (!(Registry-Matches $ownershipBefore $expectedOwnership)) { throw 'Installer ownership receipts changed. No recovery mutation is authorized.' }
# Only this controlled transaction's value names may be restored. Unexpected
# engine/key layouts require reconciliation instead of deleting unknown values.
$nameCount=0
if (![int]::TryParse($ini.Upgrade.OriginalRegistrationNameCount,[ref]$nameCount) -or $nameCount -lt 1 -or $nameCount -gt 10000) { throw 'Invalid original registration field inventory.' }
$originalNames=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
for($i=0;$i -lt $nameCount;$i++){
    $hex=$ini.OriginalRegistrationNamesHex["$i"]
    if(!$ini.OriginalRegistrationNamesHex.ContainsKey("$i") -or $hex.Length -gt 65532 -or $hex.Length%4 -or $hex -cnotmatch '^(?:[0-9a-f]{4})*$'){throw 'Invalid original registration field inventory.'}
    $name=[Text.StringBuilder]::new();for($offset=0;$offset -lt $hex.Length;$offset+=4){[void]$name.Append([char][Convert]::ToInt32($hex.Substring($offset,4),16))}
    if(!$originalNames.Add($name.ToString())){throw 'Duplicate original registration field.'}
}
$key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($registrationKey)
try { if (!$key -or $key.SubKeyCount -or $key.ValueCount -ne $originalNames.Count -or @($key.GetValueNames()|Where-Object{!$originalNames.Contains($_)}).Count) { throw 'Unexpected install registration layout; retain the snapshots for manual reconciliation.' } }
finally {if($key){$key.Dispose()}}
$current=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
$count=0
if (![int]::TryParse($ini.Upgrade.CurrentCount,[ref]$count) -or $count -lt 1 -or $count -gt 10000) { throw 'Invalid candidate inventory.' }
for($i=0;$i -lt $count;$i++){
    $name=Relative $ini.CurrentPaths["$i"]; $digest=$ini.CurrentHashes["$i"]
    if ($name -ieq '.planb-upgrade' -or $name.StartsWith('.planb-upgrade\',[StringComparison]::OrdinalIgnoreCase) -or $name -ieq '.fork-shortcut.lnk' -or $name -in 'unins000.exe','unins000.dat' -or $digest -cnotmatch '^[0-9a-fA-F]{64}$' -or !$current.TryAdd($name,$digest)){throw 'Invalid candidate inventory entry.'}
}
$old=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach($file in $release.files){$old.Add((Relative $file.path),$file.sha256)}
foreach($name in 'unins000.exe','unins000.dat'){$hash=$ini.Uninstaller[$name];if($hash -cnotmatch '^[0-9a-fA-F]{64}$'){throw 'Incomplete original uninstall snapshot.'};$old.Add($name,$hash)}
$restore=@();$remove=@()
foreach($entry in $old.GetEnumerator()){
    $saved=(Resolve-UpgradeRelativePath (Join-Path $backup payload) $entry.Key).full
    if((Hash $saved) -ine $entry.Value){throw "Original snapshot mismatch: $($entry.Key)"}
    $dest=(Resolve-UpgradeRelativePath $root $entry.Key).full;$state=Get-UpgradeFileState $dest
    if($entry.Key -in 'unins000.exe','unins000.dat'){
        $candidateOpaque=$null;if($ini.ContainsKey('RecoveryUninstallerHashes')){$candidateOpaque=$ini.RecoveryUninstallerHashes[$entry.Key]}
        if(!$state.exists -or ($state.sha256 -ine $entry.Value -and ($candidateOpaque -cnotmatch '^[0-9a-fA-F]{64}$' -or $state.sha256 -ine $candidateOpaque))){throw 'Uninstall bytes changed after the transaction; retain them and reconcile manually.'}
    }
    if($state.exists -and $entry.Key -notin 'unins000.exe','unins000.dat' -and $state.sha256 -ine $entry.Value -and (!$current.ContainsKey($entry.Key) -or $state.sha256 -ine $current[$entry.Key])){throw "A later edit needs reconciliation: $($entry.Key)"}
    $write=!$state.exists -or $state.sha256 -ine $entry.Value
    if($write -and ($state.attributes -band [IO.FileAttributes]::ReadOnly)){throw 'A recovery destination became read-only; preserve this edit.'}
    $restore+=@{source=$saved;destination=$dest;path=$entry.Key;sha256=$entry.Value;before=$state;write=$write}
}
foreach($entry in $current.GetEnumerator()){
    $dest=(Resolve-UpgradeRelativePath $root $entry.Key).full;$state=Get-UpgradeFileState $dest
    if($ini.Upgrade.ExpectedPayloadComplete -eq '1' -and !$state.exists){throw "A completed candidate file was deleted: $($entry.Key)"}
    if(!$old.ContainsKey($entry.Key) -and $state.exists){if($state.sha256 -ine $entry.Value -or ($state.attributes -band [IO.FileAttributes]::ReadOnly)){throw "A candidate destination was edited: $($entry.Key)"};$remove+=@{path=$dest;before=$state}}
}
$link=Join-Path ([Environment]::GetFolderPath('Programs')) 'Plan-B Windows.lnk'
$reference=Join-Path $root '.fork-shortcut.lnk';$savedLink=Join-Path $backup shortcut.lnk
$receiptBefore=@{}
foreach($name in $receiptNames){$receiptBefore[$name]=Get-UpgradeValueState $ownershipKey $name}
$linkBefore=Get-UpgradeFileState $link;$referenceBefore=Get-UpgradeFileState $reference
$createdHash=$ini.Upgrade.CreatedShortcutSHA256;$originalLinkHash=$ini.Upgrade.ShortcutSHA256
if($createdHash){
    $receipt=Get-UpgradeValueState $ownershipKey PlanBShortcutSHA256
    if($createdHash -cnotmatch '^[0-9a-fA-F]{64}$' -or !$referenceBefore.exists -or $referenceBefore.sha256 -ine $createdHash -or !$receipt.exists -or $receipt.kind -cne 'String' -or $receipt.value -ine $createdHash){throw 'The newly created shortcut has no intact transaction ownership proof.'}
    if(($referenceBefore.attributes -band [IO.FileAttributes]::ReadOnly) -or ($linkBefore.attributes -band [IO.FileAttributes]::ReadOnly)){throw 'Shortcut ownership files became read-only; preserve this edit.'}
}else{if($referenceBefore.exists){throw 'Unproven shortcut reference; retain it for manual recovery.'}}
if($originalLinkHash){
    if((Hash $savedLink) -ine $originalLinkHash){throw 'Original shortcut snapshot mismatch.'}
    if($linkBefore.exists -and $linkBefore.sha256 -ine $originalLinkHash -and (!$createdHash -or $linkBefore.sha256 -ine $createdHash)){throw 'Shortcut edited; no recovery mutation authorized.'}
    if(!$linkBefore.exists -and $createdHash){throw 'The replacement shortcut was deleted; reconcile this later edit.'}
}elseif($ini.Upgrade.OriginalShortcutExists -eq '0' -and $linkBefore.exists -and (!$createdHash -or $linkBefore.sha256 -ine $createdHash)){
    throw 'A foreign or modified shortcut replaced the originally absent link. Preserve it and reconcile before recovery.'
}
$runBefore=Get-UpgradeValueState $runKey PlanB.Windows
$newRun='"'+(Join-Path $root PlanBDesktop.exe)+'"'
if($ini.Upgrade.OriginalStartupOwned -notin '0','1' -or $ini.Upgrade.OriginalStartupExists -notin '0','1' -or
    ($ini.Upgrade.OriginalStartupOwned -eq '1' -and (!$ini.Upgrade.StartupCommand -or $ini.Upgrade.OriginalStartupExists -ne '1')) -or
    ($ini.Upgrade.OriginalStartupOwned -eq '0' -and $ini.Upgrade.ContainsKey('StartupCommand'))){throw 'Incomplete original startup evidence.'}
if($ini.Upgrade.OriginalStartupExists -eq '1' -and $ini.Upgrade.OriginalStartupValueDigest -cnotmatch '^[0-9a-fA-F]{64}$'){throw 'Incomplete original startup digest.'}
if($ini.Upgrade.StartupCommand){
    $gui=@($release.files|Where-Object{$_.path -notmatch '[\\/]' -and $_.path -match '\.exe$' -and $_.path -ine 'PlanB.Cli.exe' -and $old.ContainsKey([IO.Path]::ChangeExtension($_.path,'.dll')) -and $old.ContainsKey([IO.Path]::ChangeExtension($_.path,'.runtimeconfig.json'))})
    if($gui.Count -ne 1 -or $ini.Upgrade.StartupCommand -cne ('"'+(Join-Path $root $gui[0].path)+'"')){throw 'The original startup command is not the released GUI.'}
    $runReceipt=Get-UpgradeValueState $ownershipKey PlanBStartupCommand
    $candidateOwned=$ini.Upgrade.ContainsKey('ExpectedOwnershipExists') -and $runReceipt.exists -and $runReceipt.kind -ceq 'String' -and $runReceipt.value -ceq $newRun
    Assert-UpgradeStartupState $runBefore $ini.Upgrade.StartupCommand $newRun $candidateOwned
}elseif($ini.Upgrade.OriginalStartupExists -eq '0'){
    if($runBefore.exists){throw 'A startup value was created after the transaction; preserve this edit.'}
}elseif(!$runBefore.exists -or $runBefore.kind -cne 'String' -or (Get-UpgradeValueDigest $runBefore.value) -ine $ini.Upgrade.OriginalStartupValueDigest){
    throw 'The preexisting unrelated startup value changed; preserve this edit.'
}
function Recheck-Registrations {
    Assert-UpgradeFileState (Join-Path $backup journal.ini) $journalBefore
    Check-RegExport $regFile $registrationKey $ini.Upgrade.RegistrationSHA256
    foreach($proof in @($originalOwnership,$expectedRegistration,$expectedOwnership)){
        if($proof.exists -and $proof.PSObject.Properties.Name -contains 'file'){
            if((Hash $proof.file) -ine $proof.fileSha256){throw 'Transaction snapshot changed before applying recovery.'}
        }
    }
    Assert-UpgradeRegistryState $registrationKey $registrationBefore
    Assert-UpgradeRegistryState $ownershipKey $ownershipBefore
    if(!(Same (Get-UpgradeValueState $runKey PlanB.Windows) $runBefore)){throw 'The startup value changed before applying recovery.'}
}
@{mode=$(if($Apply){'apply'}else{'preview'});restoreFiles=$restore.Count;removeCandidateFiles=$remove.Count;backup=$backup;registration=$regFile;preserveProfiles=$true}|ConvertTo-Json
if(!$Apply){return}
$mutex=$null
try{$mutex=[Threading.Mutex]::OpenExisting('PlanB.Windows')}catch [Threading.WaitHandleCannotBeOpenedException] {}
if($mutex){$mutex.Dispose();throw 'Close Plan-B before recovery.'}
# Repeat the complete preflight immediately before the first installation write.
Recheck-Registrations
foreach($file in $restore){if((Hash $file.source) -ine $file.sha256){throw 'Original snapshot changed.'};Assert-UpgradeFileState $file.destination $file.before}
foreach($file in $remove){Assert-UpgradeFileState $file.path $file.before}
Assert-UpgradeFileState $link $linkBefore;Assert-UpgradeFileState $reference $referenceBefore
$archive=Join-Path $backup ('failed-candidate-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ'))
Assert-UpgradePlainPath $archive
if(Test-Path $archive){throw 'Fresh recovery archive required.'}
New-Item -ItemType Directory -Path $archive|Out-Null
foreach($file in $restore|Where-Object{$_.path -in 'unins000.exe','unins000.dat'}){
    if($file.before.exists){Assert-UpgradeFileState $file.destination $file.before;$to=Join-Path $archive $file.path;Copy-Item -LiteralPath $file.destination -Destination $to;if((Hash $to) -ine $file.before.sha256){throw 'Candidate uninstall archive verification failed.'}}
}
foreach($file in $restore){
    if((Hash $file.source) -ine $file.sha256){throw 'Original snapshot changed during recovery.'}
    Assert-UpgradeFileState $file.destination $file.before
    if(!$file.write){continue}
    Assert-UpgradePlainPath (Split-Path $file.destination)
    New-Item -ItemType Directory -Path (Split-Path $file.destination) -Force|Out-Null
    Copy-Item -LiteralPath $file.source -Destination $file.destination -Force
    if((Hash $file.destination) -ine $file.sha256){throw "Restore verification failed: $($file.path)"}
}
foreach($file in $remove){Assert-UpgradeFileState $file.path $file.before;Remove-Item -LiteralPath $file.path}
Assert-UpgradeFileState $link $linkBefore
if($originalLinkHash){if((Hash $savedLink) -ine $originalLinkHash){throw 'Original shortcut changed.'};Copy-Item -LiteralPath $savedLink -Destination $link -Force}
elseif($ini.Upgrade.OriginalShortcutExists -eq '0' -and $createdHash -and $linkBefore.exists){Remove-Item -LiteralPath $link}
if($createdHash){
    Assert-UpgradeFileState $reference $referenceBefore
    $to=Join-Path $archive shortcut-reference.lnk;Copy-Item -LiteralPath $reference -Destination $to
    if((Hash $to) -ine $createdHash){throw 'Shortcut reference archive mismatch.'}
    Assert-UpgradeFileState $reference $referenceBefore;Remove-Item -LiteralPath $reference
}
Recheck-Registrations
if($ini.Upgrade.StartupCommand){
    if(!(Same (Get-UpgradeValueState $runKey PlanB.Windows) $runBefore)){throw 'Startup changed before restore.'}
    $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($runKey,$true)
    try{$key.SetValue('PlanB.Windows',$ini.Upgrade.StartupCommand,[Microsoft.Win32.RegistryValueKind]::String)}finally{$key.Dispose()}
}
Assert-UpgradeRegistryState $ownershipKey $ownershipBefore
$key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($ownershipKey,$true)
try{
    if($key){foreach($name in $receiptNames){
        $value=Get-UpgradeValueState $ownershipKey $name
        if(!(Same $value $receiptBefore[$name])){throw 'An ownership receipt changed before removal.'}
        if($value.exists){$key.DeleteValue($name,$false)}
    }}
}finally{if($key){$key.Dispose()}}
# Original unrelated ownership values are never imported over current values.
# Only the positively bound transaction's four created receipt fields are removed.
if(!$originalOwnership.exists){
    $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($ownershipKey)
    try{$empty=$key -and $key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0}finally{if($key){$key.Dispose()}}
    if($empty){[Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($ownershipKey,$false)}
    if($ini.Upgrade.OriginalOwnershipParentExists -eq '0'){
        $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\PlanB.Windows')
        try{$empty=$key -and $key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0}finally{if($key){$key.Dispose()}}
        if($empty){[Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey('Software\PlanB.Windows',$false)}
    }
}
Assert-UpgradeRegistryState $registrationKey $registrationBefore
Check-RegExport $regFile $registrationKey $ini.Upgrade.RegistrationSHA256
if(!(Registry-Matches $registrationBefore $originalRegistration)){
    & "$env:SystemRoot/System32/reg.exe" import $regFile
    if($LASTEXITCODE){throw 'Registration restore failed; retain every snapshot.'}
}
Assert-UpgradeRegistryState $registrationKey $originalRegistration
Write-Output "Original installation restored. Retain and move '$backup' outside the installation before retrying."
