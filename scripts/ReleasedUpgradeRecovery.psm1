# SPDX-License-Identifier: GPL-3.0-or-later
Set-StrictMode -Version Latest

function Assert-UpgradePlainPath([string]$Path) {
    $itemPath = [IO.Path]::GetFullPath($Path)
    while ($itemPath) {
        if (Test-Path -LiteralPath $itemPath) {
            if ((Get-Item -LiteralPath $itemPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point: $itemPath" }
        }
        $parent = [IO.Path]::GetDirectoryName($itemPath)
        if ($parent -eq $itemPath) { break }
        $itemPath = $parent
    }
}

function Resolve-UpgradeRelativePath([string]$Root, [string]$Path) {
    $relative = $Path.Replace('/', '\')
    if (!$relative -or $relative.Length -gt 220 -or $relative -match '^[\\/]|[:"''$;{}<>|?*\x00-\x1f]' -or
        @($relative.Split('\') | Where-Object { !$_ -or $_ -in '.', '..' -or $_ -match '[. ]$|^(?i:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)' }).Count) { throw 'Unsafe journal path.' }
    $prefix = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $full = [IO.Path]::GetFullPath((Join-Path $prefix $relative))
    if (!$full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'Journal path escapes the installation.' }
    [pscustomobject]@{ relative = $relative; full = $full }
}

function Get-UpgradeFileState([string]$Path) {
    Assert-UpgradePlainPath $Path
    if (!(Test-Path -LiteralPath $Path)) { return [pscustomobject]@{exists=$false;sha256=$null;attributes=0} }
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Expected a regular file: $Path" }
    [pscustomobject]@{exists=$true;sha256=(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash;attributes=[int](Get-Item -LiteralPath $Path -Force).Attributes}
}

function Assert-UpgradeFileState([string]$Path, $Expected) {
    $actual = Get-UpgradeFileState $Path
    if ($actual.exists -ne $Expected.exists -or $actual.sha256 -ine $Expected.sha256 -or $actual.attributes -ne $Expected.attributes) { throw "A file changed before recovery mutation: $Path" }
}

function Get-UpgradeRegistryExportDigest([string]$Path) {
    # reg.exe orders values by insertion order. Preserve every complete typed
    # record while making order irrelevant; snapshot bytes remain separately pinned.
    $records=[Collections.Generic.List[string]]::new()
    $record=$null; $headers=0; $signature=$false
    foreach($line in Get-Content -LiteralPath $Path){
        if($line -ceq 'Windows Registry Editor Version 5.00'){$signature=$true;continue}
        if($line -match '^\['){
            if($record){$records.Add($record);$record=$null}
            $headers++;$records.Add($line);continue
        }
        if($line -match '^(?:@|"(?:[^"\\]|\\.)*")='){
            if($record){$records.Add($record)}
            $record=$line;continue
        }
        if(!$line){continue}
        if(!$record -or $line -notmatch '^  [0-9a-fA-F,\\]+$'){throw 'Unrecognized registry export record.'}
        $record+="`n"+$line
    }
    if($record){$records.Add($record)}
    if(!$signature -or $headers -ne 1){throw 'Expected one complete registry export key.'}
    $array=$records.ToArray();[Array]::Sort($array,[StringComparer]::Ordinal)
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes([string]::Join("`n",$array))))
}

function Get-UpgradeRegistryState([string]$Key) {
    $item = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Key)
    if (!$item) { return [pscustomobject]@{exists=$false;sha256=$null} }
    $item.Dispose()
    # Export is read-only. Compare complete typed values, including unrelated
    # values; a later edit cannot be hidden behind DisplayVersion or a receipt.
    $temporary = Join-Path ([IO.Path]::GetTempPath()) ('PlanB-recovery-reg-' + [guid]::NewGuid().ToString('N') + '.reg')
    try {
        if (Test-Path -LiteralPath $temporary) { throw 'Recovery observation path already exists.' }
        & "$env:SystemRoot/System32/reg.exe" export "HKCU\$Key" $temporary /y *> $null
        if ($LASTEXITCODE) { throw "Could not observe registration: $Key" }
        [pscustomobject]@{exists=$true;sha256=(Get-UpgradeRegistryExportDigest $temporary)}
    } finally { if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary } }
}

function Assert-UpgradeRegistryState([string]$Key, $Expected) {
    $actual = Get-UpgradeRegistryState $Key
    if ($actual.exists -ne $Expected.exists -or $actual.sha256 -ine $Expected.sha256) { throw "A registration changed; no recovery write is authorized: $Key" }
}

function Get-UpgradeValueState([string]$Key, [string]$Name) {
    $item = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Key)
    try {
        if (!$item -or $Name -notin $item.GetValueNames()) { return [pscustomobject]@{exists=$false;kind=$null;value=$null} }
        [pscustomobject]@{exists=$true;kind=$item.GetValueKind($Name).ToString();value=$item.GetValue($Name,$null,[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)}
    } finally { if ($item) { $item.Dispose() } }
}

function Assert-UpgradeStartupState($State, [string]$Original, [string]$Candidate, [bool]$CandidateOwned) {
    if (!$State.exists -or $State.kind -cne 'String' -or
        ($State.value -cne $Original -and (!$CandidateOwned -or $State.value -cne $Candidate))) { throw 'The startup value was deleted, emptied, retyped or edited; reconcile it before recovery.' }
}

function Get-UpgradeValueDigest([string]$Value) {
    $hex=[Text.StringBuilder]::new()
    foreach($character in $Value.ToCharArray()){[void]$hex.Append(([int]$character).ToString('x4',[Globalization.CultureInfo]::InvariantCulture))}
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::ASCII.GetBytes($hex.ToString())))
}

Export-ModuleMember -Function Assert-UpgradePlainPath, Resolve-UpgradeRelativePath, Get-UpgradeFileState, Assert-UpgradeFileState, Get-UpgradeRegistryState, Get-UpgradeRegistryExportDigest, Assert-UpgradeRegistryState, Get-UpgradeValueState, Assert-UpgradeStartupState, Get-UpgradeValueDigest
