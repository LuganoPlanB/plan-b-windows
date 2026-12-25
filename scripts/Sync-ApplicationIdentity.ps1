# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

param([switch]$Check)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$source = Get-Content -Raw (Join-Path $root 'PlanB Desktop/PlanBDesktop.Common/ApplicationIdentity.cs')
$id = [regex]::Match($source, 'public const string Id = "([^"]+)";').Groups[1].Value
$name = [regex]::Match($source, 'public const string DisplayName = "([^"]+)";').Groups[1].Value
if (!$id -or !$name) { throw 'Identity constants not found' }
$installer = Get-Content -Raw (Join-Path $root 'Installer/PlanBWindows.iss')
foreach ($line in @("AppId=$id", "AppName=$name", "AppMutex=$id", "DefaultDirName={localappdata}\Programs\$id")) {
    if ($line -cnotin ($installer -split '\r?\n')) { throw "Installer identity differs: $line" }
}
