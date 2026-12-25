# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Executable, [Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if (!$IsWindows) { throw 'Packaged Windows CLI required' }
$repo = Split-Path (Split-Path $PSScriptRoot)
$cli = (Resolve-Path -LiteralPath $Executable).Path
if ((Split-Path $cli -Leaf) -cne 'PlanB.Cli.exe') { throw 'Expected packaged CLI companion' }
$evidence = [IO.Path]::GetFullPath($EvidenceDirectory)
if (Test-Path -LiteralPath $evidence) { throw 'Fresh evidence directory required' }
[IO.Directory]::CreateDirectory($evidence) | Out-Null
$guide = [IO.File]::ReadAllText((Join-Path $repo 'docs/customization.md'))
$blocks = @{}
foreach ($match in [regex]::Matches($guide, '(?s)```powershell\r?\n# guide-check: ([a-z]+)\r?\n(.*?)\r?\n```')) {
    if ($blocks.ContainsKey($match.Groups[1].Value)) { throw 'Duplicate guide command' }
    $blocks[$match.Groups[1].Value] = $match.Groups[2].Value
}
$allowed = @{
    validate = '& $cli config validate --config $config --json'
    commands = '& $cli commands list --json'
    widgets = '& $cli widgets list --json'
    export = '& $cli config export --config $config --file aliases.toml --output $export'
    reload = '& $cli config reload --json'
}
if (($blocks.Keys | Sort-Object) -join ',' -cne 'commands,export,reload,validate,widgets') { throw 'Guide command inventory differs' }
foreach ($name in $allowed.Keys) {
    if ($blocks[$name] -cne $allowed[$name]) { throw 'Guide command differs from fixed allowlist' }
}
$commands = [Collections.Generic.List[object]]::new()
$checks = [Collections.Generic.List[string]]::new()
$config = $null; $export = Join-Path $evidence 'selected aliases 空白.toml'
function Invoke-Guide([string]$Name, [int]$Expected = 0) {
    $number = $commands.Count
    $out = Join-Path $evidence "$number.stdout"; $err = Join-Path $evidence "$number.stderr"
    $arguments = switch ($Name) {
        'validate' { @('config','validate','--config',$config,'--json') }
        'commands' { @('commands','list','--json') }
        'widgets' { @('widgets','list','--json') }
        'export' { @('config','export','--config',$config,'--file','aliases.toml','--output',$export) }
        'reload' { @('config','reload','--json') }
        default { throw 'Command is not allowlisted' }
    }
    & $cli @arguments 1> $out 2> $err
    $commandExit = $LASTEXITCODE
    $commandBytes = [Text.Encoding]::UTF8.GetBytes(($cli + "`n" + ($arguments -join "`n")))
    $record = [ordered]@{block=$Name;command=$blocks[$Name];executable=$cli;arguments=$arguments;commandSha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($commandBytes));cwd=(Get-Location).Path;exit=$commandExit;expected=$Expected;observedAt=[DateTime]::UtcNow.ToString('o');stdout=$out;stderr=$err;stdoutSha256=(Get-FileHash $out).Hash;stderrSha256=(Get-FileHash $err).Hash}
    $commands.Add($record)
    $record | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $evidence "$number.command.json")
    if ($null -eq $commandExit -or $commandExit -ne $Expected) { throw "Guide command $number/$Name returned unexpected exit" }
    # Keep the actual exit in the evidence. GitHub's pwsh wrapper must not
    # report an expected CLI rejection (including no running desktop) as a failed step.
    if ($commandExit -ne 0) { $global:LASTEXITCODE = 0 }
    return [IO.File]::ReadAllText($out)
}
function Pass([string]$Name) { $checks.Add($Name) }
$summary = [ordered]@{scope='packaged CLI and synthetic files only; no desktop or installation';candidate=(& git -C $repo rev-parse HEAD).Trim();executableSha256=(Get-FileHash $cli).Hash;checks=$checks;commands=$commands;completeness='partial'}
try {
    # Check local documentation paths and anchors, retaining the concise guide's context.
    foreach ($relative in @('README.md','docs/README.md','docs/customization.md','docs/ARCHITECTURE.md','docs/RECOVERY.md','docs/TESTING.md','docs/development-profile.md','docs/desktop-development.md','samples/Configuration/README.md')) {
        $path = Join-Path $repo $relative; $text = [IO.File]::ReadAllText($path)
        foreach ($link in [regex]::Matches($text, '\]\(([^)]+)\)')) {
            $target = $link.Groups[1].Value
            if ($target -match '^[a-z]+://' -or $target.StartsWith('#')) { continue }
            $parts = $target.Split('#',2); $local = [IO.Path]::GetFullPath($parts[0], (Split-Path $path))
            if (!(Test-Path -LiteralPath $local)) { throw "Broken documentation link in $relative" }
            if ($parts.Count -eq 2) {
                $headings = @([regex]::Matches([IO.File]::ReadAllText($local), '(?m)^#{1,6} (.+)\r?$') | ForEach-Object { ($_.Groups[1].Value.Trim().ToLowerInvariant() -replace '[^a-z0-9 -]','') -replace ' ','-' })
                if ($headings -notcontains $parts[1]) { throw "Broken documentation anchor in $relative" }
            }
        }
    }
    Pass 'documentation links and anchors'
    foreach ($license in @('LICENSE','LICENSES/GPL-3.0-or-later.txt','LICENSES/Apache-2.0.txt','LICENSES/Tomlyn-BSD-2-Clause.txt')) {
        if (!(Test-Path -LiteralPath (Join-Path (Split-Path $cli) $license))) { throw 'Missing packaged license notice' }
    }
    Pass 'packaged existing licenses; no new dependencies'
    # Source assertions explain the safe-mode boundary; no GUI invocation is made.
    $entry = [IO.File]::ReadAllText((Join-Path $repo 'PlanB Desktop/PlanB Desktop/Program.cs'))
    foreach ($anchor in @('"/recovery=true"','var settings = Settings.Instance;','if (!LifecycleRecovery.Current.IsRecovery)')) {
        if (!$entry.Contains($anchor)) { throw 'Recovery startup contract changed' }
    }
    $theme = [IO.File]::ReadAllText((Join-Path $repo 'PlanB Desktop/PlanB Desktop/Services/PlanBApplicationThemeService.cs'))
    if (!$theme.Contains('LifecycleRecovery.Current?.IsRecovery')) { throw 'Legacy theme recovery guard changed' }
    Pass 'recovery source contract: settings/TOML still read; optional extensions/theme bypass'
    foreach ($name in @('minimal','shipped-default','combined','multi-monitor','vertical-launcher')) {
        $sample = Join-Path $repo "samples/Configuration/$name"
        $expected = if ($name -eq 'combined') { @('aliases.toml','desktop.toml','keybindings.toml','menus.toml','rules.toml','themes/evening.toml') } else { @('desktop.toml') }
        $files = @(Get-ChildItem -LiteralPath $sample -File -Recurse)
        $actual = @($files | ForEach-Object { [IO.Path]::GetRelativePath($sample,$_.FullName).Replace('\','/') } | Sort-Object)
        if (($actual -join ',') -cne (($expected | Sort-Object) -join ',') -or @($files | Where-Object Length -eq 0).Count) { throw 'Incomplete example inventory' }
        $config = Join-Path $evidence "profiles/$name/config 空白"
        [IO.Directory]::CreateDirectory($config) | Out-Null
        foreach ($file in $expected) {
            $destination = Join-Path $config $file
            [IO.Directory]::CreateDirectory((Split-Path $destination)) | Out-Null
            [IO.File]::Copy((Join-Path $sample $file),$destination,$false)
        }
        $before = @{}; Get-ChildItem -LiteralPath $config -File -Recurse | ForEach-Object { $before[$_.FullName]=(Get-FileHash $_.FullName).Hash }
        $valid = Invoke-Guide 'validate' | ConvertFrom-Json
        if (!$valid.valid -or $valid.scope -cne 'portable-syntax-and-schema') { throw 'Wrong validation scope' }
        foreach ($file in $before.Keys) { if ((Get-FileHash $file).Hash -cne $before[$file]) { throw 'Validation changed source bytes' } }
        Pass "$name packaged validation preserves bytes"
    }
    $config = Join-Path $evidence 'profiles/combined/config 空白'
    Invoke-Guide 'export' | Out-Null
    $exported = [IO.File]::ReadAllText($export)
    if (!$exported.Contains('ExampleEditor.exe') -or $exported.Contains('SPDX')) { throw 'Portable alias export differs' }
    Pass 'documented portable export'
    Invoke-Guide 'export' 4 | Out-Null
    if ([IO.File]::ReadAllText($export) -cne $exported) { throw 'Existing export overwritten' }
    Pass 'documented no-overwrite refusal'
    $desktop = Join-Path $config 'desktop.toml'; $original = [IO.File]::ReadAllBytes($desktop)
    [IO.File]::WriteAllText($desktop,"schema=1`n[taskbar]`nlabels='invalid'`n")
    Invoke-Guide 'validate' 3 | Out-Null
    $export = Join-Path $evidence 'never-created.toml'; Invoke-Guide 'export' 3 | Out-Null
    if (Test-Path -LiteralPath $export) { throw 'Invalid configuration exported' }
    Pass 'configuration failure rejects complete set and creates no export'
    [IO.File]::WriteAllBytes($desktop,$original); Invoke-Guide 'validate' | Out-Null
    Pass 'repair validates'
    $quarantine = $config + '.retained'; [IO.Directory]::Move($config,$quarantine)
    Invoke-Guide 'validate' | Out-Null
    if ((Test-Path $config) -or [Convert]::ToHexString([IO.File]::ReadAllBytes((Join-Path $quarantine 'desktop.toml'))) -cne [Convert]::ToHexString($original)) { throw 'Quarantine lost data or defaults created directory' }
    Pass 'reversible quarantine and absent defaults'
    $actions = @(Invoke-Guide 'commands' | ConvertFrom-Json)
    if ($actions.Count -ne 11 -or $actions.Id -cnotcontains 'catalog.launch' -or $actions.Id -contains 'shell.toggle-desktop-overlay') {
        throw "Command catalog differs: $($actions.Id -join ', ')"
    }
    $widgets = @(Invoke-Guide 'widgets' | ConvertFrom-Json)
    if ($widgets.Count -ne 14 -or $widgets -cnotcontains 'windows' -or $widgets -contains 'show-desktop') {
        throw "Widget catalog differs: $($widgets -join ', ')"
    }
    Pass 'documented public catalogs'
    # Hold the production single-instance name so a desktop cannot start during
    # the no-instance request. No endpoint, host or real profile is created.
    $created = $false; $mutex = [Threading.Mutex]::new($true,'plan-b-windows',[ref]$created)
    try {
        if (!$created -or @(Get-Process -Name PlanBDesktop -ErrorAction SilentlyContinue).Count) { throw 'Reload check requires no PlanBDesktop instance' }
        Invoke-Guide 'reload' 5 | Out-Null
        if (@(Get-Process -Name PlanBDesktop -ErrorAction SilentlyContinue).Count) { throw 'Reload started a desktop' }
        Pass 'documented reload with no instance returns5 without desktop/profile startup'
    } finally { if ($created) { $mutex.ReleaseMutex() }; $mutex.Dispose() }
    if ($commands.Count -ne 14 -or $checks.Count -ne 15) { throw 'Incomplete guide checks' }
    $summary.completeness = 'complete'
} finally {
    $summary.executed=$checks.Count; $summary.failed=15-$checks.Count; $summary.skipped=0; $summary.total=15
    $summary | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $evidence 'guide-summary.json')
}
Write-Host 'Configuration guide: 15 checks passed; 14 packaged CLI invocations'
