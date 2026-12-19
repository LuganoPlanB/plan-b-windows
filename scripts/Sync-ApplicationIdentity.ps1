param([switch]$Check)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$source = Get-Content -Raw (Join-Path $root 'Cairo Desktop/CairoDesktop.Common/ApplicationIdentity.cs')
$id = [regex]::Match($source, 'public const string Id = "([^"]+)";').Groups[1].Value
$name = [regex]::Match($source, 'public const string DisplayName = "([^"]+)";').Groups[1].Value
if (!$id -or !$name) { throw 'Identity constants not found' }
$expected = "; Generated from ApplicationIdentity.cs. Verify with scripts/Sync-ApplicationIdentity.ps1 -Check.`n!define FORK_ID `"$id`"`n!define FORK_DISPLAY_NAME `"$name`"`n"
$path = Join-Path $root 'Installer/ApplicationIdentity.nsh'
if ($Check) {
    if ((Get-Content -Raw $path).Replace("`r`n", "`n") -cne $expected) { throw 'Installer identity is stale' }
    $installer = Get-Content -Raw (Join-Path $root 'Installer/PlanBWindows.nsi')
    foreach ($line in $installer -split '\r?\n') {
        if ($line -match '^\s*(?:DeleteRegKey|WriteRegStr|InstallDirRegKey)\s' -and
            $line -notmatch ' HKCU "Software\\(?:Microsoft\\Windows\\CurrentVersion\\Uninstall\\)?\$\{FORK_ID\}(?:\\Ownership)?"') {
            throw "Installer registration outside the product key: $line"
        }
    }
    if ([regex]::Matches($installer, 'OpenMutex\(i 0x100000, i 0, t "\$\{FORK_ID\}"\)').Count -ne 2) { throw 'Both installer mutex checks must use fork identity' }
    if ($installer -notmatch 'DeleteRegKey /ifempty HKCU "SOFTWARE\\\$\{FORK_ID\}"') { throw 'Fork per-user uninstall registration cleanup missing' }
} else { [IO.File]::WriteAllText($path, $expected) }
