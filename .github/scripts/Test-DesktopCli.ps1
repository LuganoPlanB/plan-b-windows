#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

param(
    [Parameter(Mandatory)][string]$Executable,
    [Parameter(Mandatory)][string]$InstanceExecutable,
    [Parameter(Mandatory)][string]$EvidenceDirectory
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Windows executable verification required' }
$cli = (Resolve-Path -LiteralPath $Executable).Path
$instanceExe = (Resolve-Path -LiteralPath $InstanceExecutable).Path
$root = [IO.Path]::GetFullPath($EvidenceDirectory)
if (Test-Path -LiteralPath $root) { throw 'Fresh evidence directory required' }
[IO.Directory]::CreateDirectory($root) | Out-Null
$config = Join-Path $root 'config 空白'
[IO.Directory]::CreateDirectory($config) | Out-Null
$desktop = Join-Path $config 'desktop.toml'
$source = "# Budget-private-2026.xlsx tab-CANARY C:\Private\Docs\`nschema=1`n[taskbar]`nlabels=false`n"
[IO.File]::WriteAllText($desktop, $source)
[IO.File]::WriteAllText((Join-Path $config 'aliases.toml'), "schema=1`n[aliases.exe]`n'idea64.exe'='開発 😀'`n")
$checks = [Collections.Generic.List[object]]::new()
$commands = [Collections.Generic.List[object]]::new()
$initialShells = @(Get-Process -Name PlanBDesktop -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
if ($initialShells.Count -ne 0) { throw 'Requires no real running shell; fixture owns instance' }
function Invoke-Cli([string[]]$Arguments, [int]$Exit = 0) {
    $start = [Diagnostics.ProcessStartInfo]::new($cli)
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    foreach ($arg in $Arguments) { $start.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(15000)) { $process.Kill($true); throw 'CLI timeout' }
        $out = $stdout.GetAwaiter().GetResult(); $err = $stderr.GetAwaiter().GetResult()
        $number = $commands.Count
        [IO.File]::WriteAllText((Join-Path $root "$number.stdout"), $out)
        [IO.File]::WriteAllText((Join-Path $root "$number.stderr"), $err)
        $commands.Add([ordered]@{ executable=$cli; arguments=$Arguments; exit=$process.ExitCode; observedAt=[DateTime]::UtcNow.ToString('o'); stdout="$number.stdout"; stderr="$number.stderr" })
        if ($process.ExitCode -ne $Exit) { throw "Unexpected CLI exit at command $number" }
        if (($out + $err) -match 'Budget-private|tab-CANARY|C:\\Private\\Docs') { throw "Privacy canary at command $number" }
        if ($Exit -eq 0 -and $err.Length -ne 0) { throw "Unexpected stderr at command $number" }
        return $out
    } finally { $process.Dispose() }
}
function Pass([string]$Name) { $checks.Add([ordered]@{ name=$Name; passed=$true; observedAt=[DateTime]::UtcNow.ToString('o') }) }
$hostProcess = $null
try {
    foreach ($phase in @('offline', 'running-configuration-instance')) {
        if ($phase -ne 'offline') {
            $start = [Diagnostics.ProcessStartInfo]::new($instanceExe)
            $start.UseShellExecute=$false; $start.RedirectStandardInput=$true; $start.RedirectStandardOutput=$true; $start.RedirectStandardError=$true
            $start.ArgumentList.Add($config)
            $hostProcess = [Diagnostics.Process]::Start($start)
            $ready = $hostProcess.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(15)).GetAwaiter().GetResult()
            if ($ready -cne 'ready: configuration applied') { throw 'Synthetic configuration instance failed to apply production candidate' }
        }
        $actions = @(Invoke-Cli @('commands','list','--json') | ConvertFrom-Json)
        if ($actions.Count -ne 11 -or @($actions | Where-Object Id -eq 'catalog.launch').Count -ne 1) { throw 'Production command catalog mismatch' }
        Pass "$phase/commands"
        $widgets = @(Invoke-Cli @('widgets','list','--json') | ConvertFrom-Json)
        if ($widgets.Count -ne 14 -or $widgets -notcontains 'windows') { throw 'Runtime widget catalog mismatch' }
        Pass "$phase/widgets"
        $missing = Join-Path $root "missing-$phase"
        $valid = Invoke-Cli @('config','validate','--config',$missing,'--json') | ConvertFrom-Json
        if (!$valid.valid -or (Test-Path -LiteralPath $missing)) { throw 'Missing profile mutated' }
        Pass "$phase/no-profile"
        $valid = Invoke-Cli @('config','validate','--config',$config,'--json') | ConvertFrom-Json
        if (!$valid.valid) { throw 'Valid configuration rejected' }
        Pass "$phase/validate"
        $export = Invoke-Cli @('config','export','--config',$config,'--file','desktop.toml')
        if ($export -notmatch 'labels.*false' -or $export -match '#') { throw 'Portable export mismatch' }
        Pass "$phase/export"
        $target = Join-Path $root "selected aliases 空白-$phase.toml"
        Invoke-Cli @('config','export','--config',$config,'--file','aliases.toml','--output',$target) | Out-Null
        if (![IO.File]::ReadAllText($target).Contains('開発 😀')) { throw 'Unicode payload did not roundtrip' }
        Pass "$phase/unicode-path"
        $before = (Get-FileHash -LiteralPath $target).Hash
        Invoke-Cli @('config','export','--config',$config,'--file','aliases.toml','--output',$target) 4 | Out-Null
        if ((Get-FileHash -LiteralPath $target).Hash -ne $before) { throw 'Existing output changed' }
        Pass "$phase/no-overwrite"
        Invoke-Cli @('config','export','--config',$config,'--file','aliases.toml','--output',($target + ':stream')) 4 | Out-Null
        if ((Get-FileHash -LiteralPath $target).Hash -ne $before) { throw 'Alternate stream changed existing output' }
        Pass "$phase/no-alternate-stream"
        Invoke-Cli @('config','export','--config',$config,'--file','aliases.toml','--output',(Join-Path $root 'NUL.toml')) 4 | Out-Null
        Pass "$phase/no-device"
        [IO.File]::WriteAllText($desktop, "schema=1`n[taskbar`nprivate='Budget-private-2026.xlsx'`n")
        $invalidTarget = Join-Path $root "invalid-$phase.toml"
        Invoke-Cli @('config','export','--config',$config,'--file','desktop.toml','--output',$invalidTarget,'--json') 3 | Out-Null
        if (Test-Path -LiteralPath $invalidTarget) { throw 'Invalid source created output' }
        [IO.File]::WriteAllText($desktop, $source)
        Pass "$phase/invalid-source"
        Invoke-Cli @('commands','list','--import-upstream-profile') 2 | Out-Null
        Pass "$phase/preserve-import-boundary"
        $image = Join-Path $root "DistinctTool-$phase.exe"
        [IO.File]::Copy((Join-Path (Split-Path $instanceExe) 'PlanBDesktop.CliFixture.dll'), $image)
        $suggestions = Invoke-Cli @('aliases','suggest','--image',$image,'--json') | ConvertFrom-Json
        if (@($suggestions.Suggestions).Count -lt 1) { throw 'Explicit metadata inventory returned no safe suggestions' }
        Pass "$phase/suggestions"
        $toml = Invoke-Cli @('aliases','suggest','--image',$image,'--select',$suggestions.Suggestions[0].Identity)
        if ($toml -notmatch '\[aliases.exe\]') { throw 'Selection is not mergeable TOML' }
        Pass "$phase/selected-suggestion"
        $widgets = Invoke-Cli @('widgets','list')
        if ($widgets -notmatch 'quicklaunch' -or $widgets -match 'show-desktop') { throw 'Text output has an invalid widget inventory' }
        if (@(Get-Process -Name PlanBDesktop -ErrorAction SilentlyContinue).Count -ne 0) { throw 'CLI started a desktop' }
        if ([IO.File]::ReadAllText($desktop) -cne $source) { throw 'CLI changed source config' }
        if ($hostProcess -and $hostProcess.HasExited) { throw 'CLI disturbed running configuration instance' }
        Pass "$phase/text-and-no-desktop"
    }
    $hostProcess.StandardInput.WriteLine('stop'); $hostProcess.StandardInput.Flush()
    if (!$hostProcess.WaitForExit(15000) -or $hostProcess.ExitCode -ne 0) { throw 'Synthetic instance shutdown failed' }
} finally {
    if ($hostProcess) { if (!$hostProcess.HasExited) { $hostProcess.Kill($true); $hostProcess.WaitForExit() }; $hostProcess.Dispose() }
    [ordered]@{ executableSha256=(Get-FileHash -LiteralPath $cli).Hash; executed=$checks.Count; failed=28-$checks.Count; skipped=0; total=28; checks=$checks; commands=$commands; scope='published CLI; synthetic process with applied production configuration and production mutex; no native desktop UI' } |
        ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $root 'summary.json')
}
if ($checks.Count -ne 28) { throw 'Incomplete executable verification' }
Write-Host 'Desktop CLI executable contracts: 28 passed'
