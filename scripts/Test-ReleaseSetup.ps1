# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
$Directory = (Resolve-Path -LiteralPath $Directory).Path
$installer = Join-Path $Directory "plan-b-windows-$Version-x64.exe"
$target = "$env:LOCALAPPDATA\Programs\plan-b-windows"
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Plan B Windows.lnk'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\plan-b-windows_is1'
foreach ($path in $target,$link,$key) {
    if (Test-Path -LiteralPath $path) { throw "Requires a clean test account. Found $path" }
}
function Invoke-Setup($Path) {
    $result = Start-Process -FilePath $Path -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    if ($result.ExitCode) { throw "$Path exited $($result.ExitCode)" }
}
function Assert-Version($Path) {
    $info = (Get-Item -LiteralPath $Path).VersionInfo
    # Inno pads the text fields in the setup loader with spaces. Check fixed fields as well.
    if ($info.ProductVersion.TrimEnd() -cne $Version -or $info.FileVersion.TrimEnd() -notin $Version,"$Version.0" -or
        "$($info.ProductMajorPart).$($info.ProductMinorPart).$($info.ProductBuildPart).$($info.ProductPrivatePart)" -cne "$Version.0" -or
        "$($info.FileMajorPart).$($info.FileMinorPart).$($info.FileBuildPart).$($info.FilePrivatePart)" -cne "$Version.0") {
        throw "$Path has incorrect metadata $($info.ProductVersion) / $($info.FileVersion)"
    }
}
Assert-Version $installer
$manifest = Get-Content "$Directory/release-manifest.json" -Raw | ConvertFrom-Json
if ($manifest.version -cne $Version -or (Get-FileHash $installer).Hash -cne $manifest.installer.sha256) { throw 'Incorrect release asset.' }
try {
    foreach ($pass in 1,2) {
        Invoke-Setup $installer
        $registration = Get-ItemProperty $key
        if ($registration.DisplayVersion -cne $Version -or $registration.DisplayName -cne 'Plan B Windows' -or
            $registration.InstallLocation.TrimEnd('\') -ine $target) { throw 'Installed Apps identity or location mismatch.' }
        $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
        if ($shortcut.TargetPath -ne "$target\PlanBDesktop.exe") { throw 'Start menu shortcut mismatch.' }
        foreach ($file in 'PlanBDesktop.exe','PlanB.Cli.exe','PlanBDesktop.dll','PlanB.Cli.dll') {
            Assert-Version "$target\$file"
        }
        foreach ($file in $manifest.files) {
            if ((Get-FileHash -LiteralPath (Join-Path $target $file.path)).Hash -cne $file.sha256) { throw "Installed file mismatch $($file.path)" }
        }
        & "$target\PlanB.Cli.exe" commands list --json | ConvertFrom-Json | Out-Null
        if ($LASTEXITCODE) { throw 'Installed CLI failed.' }
        Write-Host "Verified installed files and version $Version on pass $pass"
    }
} finally {
    if (Test-Path "$target\unins000.exe") { Invoke-Setup "$target\unins000.exe" }
}
foreach ($path in $target,$link,$key) {
    if (Test-Path -LiteralPath $path) { throw "Uninstall left $path" }
}
Write-Host 'Uninstall verified.'
