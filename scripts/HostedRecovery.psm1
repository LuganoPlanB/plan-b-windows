# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

# Test-only faults are loaded through normal MEF discovery in an isolated binary copy.
Set-StrictMode -Version Latest
function Invoke-HostedRecovery {
    param([string]$AfterBin,[string]$Fixture,[string]$OutputDirectory,[string]$Scale,
        [scriptblock]$Observe,[hashtable]$HostContext,[hashtable]$Approval)
    $ErrorActionPreference='Stop'
    if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or $env:ImageOS -ne 'win22') { throw 'Disposable hosted Windows runner required.' }
    Assert-HostedDesktopContext -Context $HostContext @Approval
    $head = & git -C $env:GITHUB_WORKSPACE rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $head -ne $Approval.ReviewedHeadSha) { throw 'Pinned checkout changed.' }
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $local=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'plan-b-windows'
    $roaming=Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'plan-b-windows'
    if ((Test-Path $local) -or (Test-Path $roaming)) { throw 'Recovery tests require a fresh development profile.' }
    $copy=Join-Path $env:RUNNER_TEMP ('planB-recovery-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $copy | Out-Null
    Copy-Item -Path (Join-Path $AfterBin '*') -Destination $copy -Recurse
    New-Item -ItemType Directory -Path (Join-Path $copy 'Extensions') -Force | Out-Null
    Copy-Item -LiteralPath $Fixture -Destination (Join-Path $copy 'Extensions/PlanBDesktop.RecoveryFixture.dll')
    $report=[ordered]@{status='failed';stage='prepare';scenarios=@();transientUiARetries=0;renderEvidence='controlled real dispatcher exceptions; GPU hardware failure not reproduced'}
    $owned=$false
    function Processes {
        @(Get-Process PlanBDesktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $copy 'PlanBDesktop.exe') })
    }
    function Controls([string]$Id) {
        $result=@()
        foreach ($candidate in @(Processes)) {
            $roots=@([Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children,
                [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty,[int]$candidate.Id)))
            foreach ($root in $roots) {
                if ($root.Current.AutomationId -ne 'RecoveryWindow') { continue }
                if ($Id -eq 'RecoveryWindow') { $result+=$root }
                else { $result+=@($root.FindAll([Windows.Automation.TreeScope]::Descendants,
                    [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$Id))) }
            }
        }
        $result
    }
    function Capture([string]$Scenario) {
        $mode=[HostedDesktopNative]::Current()
        $name="Recovery-$Scenario-$($mode.w)x$($mode.h)-$Scale.png"
        $awareness=[HostedDesktopNative]::SetThreadDpiAwarenessContext([IntPtr](-4))
        if ($awareness -eq [IntPtr]::Zero) { throw 'Capture awareness unavailable.' }
        try {
            $bitmap=[Drawing.Bitmap]::new([int]$mode.w,[int]$mode.h)
            try {
                $graphics=[Drawing.Graphics]::FromImage($bitmap)
                try { $graphics.CopyFromScreen(0,0,0,0,$bitmap.Size,[Drawing.CopyPixelOperation]::SourceCopy) } finally { $graphics.Dispose() }
                $bitmap.Save((Join-Path $OutputDirectory $name),[Drawing.Imaging.ImageFormat]::Png)
            } finally { $bitmap.Dispose() }
        } finally { [HostedDesktopNative]::SetThreadDpiAwarenessContext($awareness) | Out-Null }
        @{path=$name;sha256=(Get-FileHash (Join-Path $OutputDirectory $name)).Hash}
    }
    try {
        foreach ($scenario in @('launch','render','theme','extension')) {
            if (@(Processes).Count) { throw 'Candidate still running before scenario.' }
            New-Item -ItemType Directory -Path $local,$roaming | Out-Null
            $owned=$true
            $settings=@{IsFirstRun=$false;EnableMenuBar=$true;EnableTaskbar=$true;EnableSysTray=$false;EnableMenuBarMultiMon=$false;EnableTaskbarMultiMon=$false;EnableMenuBarAutoHide=$false;EnableMenuBarShadow=$false;TaskbarMode=0;Theme='Default'}
            if ($scenario -eq 'theme') {
                $settings.Theme='HostedBroken'
                New-Item -ItemType Directory -Path (Join-Path $local 'Themes') | Out-Null
                '<ResourceDictionary this is malformed' | Set-Content (Join-Path $local 'Themes/HostedBroken.xaml')
            }
            $settings | ConvertTo-Json | Set-Content (Join-Path $local 'PlanBSettings.json')
            'retained user data' | Set-Content (Join-Path $roaming 'retained-data.txt')
            $retained=(Get-FileHash (Join-Path $roaming 'retained-data.txt')).Hash
            $report.stage="$scenario-launch"
            $scenario | Set-Content (Join-Path $copy 'recovery-fixture-mode.txt')
            Remove-Item (Join-Path $copy 'fixture-starts.txt') -ErrorAction SilentlyContinue
            $initial=Start-Process (Join-Path $copy 'PlanBDesktop.exe') -PassThru
            $report.stage="$scenario-wait-window"
            for ($attempt=0;$attempt -lt 100;$attempt++) {
                try { $windows=@(Controls 'RecoveryWindow') }
                catch [Windows.Automation.ElementNotAvailableException] { $windows=@(); $report.transientUiARetries++ }
                if ($windows.Count -eq 1) { break }
                Start-Sleep -Milliseconds 500
            }
            if ($windows.Count -ne 1) { throw "Recovery window missing: $scenario" }
            Start-Sleep -Seconds 5
            $windows=@(Controls 'RecoveryWindow')
            if ($windows.Count -ne 1) { throw 'Recovery window disappeared before inspection.' }
            $processes=@(Processes)
            if ($processes.Count -ne 1 -or $windows[0].Current.ProcessId -ne $processes[0].Id) { throw 'Duplicate or stale recovery process.' }
            $mode=[HostedDesktopNative]::Current()
            $report.stage="$scenario-controls"
            foreach ($id in @('RecoveryDiagnostics','RecoveryExit')) {
                $control=@(Controls $id)
                if ($control.Count -ne 1 -or $control[0].Current.IsOffscreen -or -not $control[0].Current.IsEnabled) { throw "Recovery control unavailable: $id" }
                $rect=$control[0].Current.BoundingRectangle
                if ($rect.Left -lt 0 -or $rect.Top -lt 0 -or $rect.Right -gt $mode.w -or $rect.Bottom -gt $mode.h -or $rect.Height -lt 20) { throw 'Recovery control clipped.' }
            }
            $report.stage="$scenario-journal"
            $journal=@(Get-Content (Join-Path $local 'lifecycle.jsonl') | ForEach-Object { $_ | ConvertFrom-Json })
            $launches=@($journal | Where-Object phase -eq 'launch')
            if ($scenario -eq 'render') {
                if ($launches.Count -ne 3 -or @($launches | Where-Object detail -eq 'recovery started').Count -ne 1 -or
                    @(Get-Content (Join-Path $copy 'fixture-starts.txt')).Count -ne 3) { throw 'Real restart budget or optional bypass mismatch.' }
            }
            if ($scenario -eq 'launch' -and (@($journal | Where-Object { $_.phase -eq 'recovery' -and $_.detail -like 'launch failed*' }).Count -lt 1 -or $initial.Id -ne $processes[0].Id)) { throw 'Failed relaunch did not preserve current process.' }
            if ($scenario -eq 'extension' -and @($journal | Where-Object detail -like 'extension initialization failed*').Count -lt 1) { throw 'Extension fault not observed.' }
            if ($scenario -eq 'theme' -and @($journal | Where-Object detail -like 'theme load failed*').Count -lt 1) { throw 'Theme fault not observed.' }
            if ((Get-Content (Join-Path $local 'PlanBSettings.json') -Raw | ConvertFrom-Json).Theme -ne $settings.Theme -or
                (Get-FileHash (Join-Path $roaming 'retained-data.txt')).Hash -ne $retained) { throw 'User data changed.' }
            $report.stage="$scenario-capture"
            $capture=Capture $scenario
            Copy-Item (Join-Path $local 'lifecycle.jsonl') (Join-Path $OutputDirectory "lifecycle-$scenario.jsonl")
            $report.stage="$scenario-exit"
            $button=@(Controls 'RecoveryExit')[0]
            ([Windows.Automation.InvokePattern]$button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)).Invoke()
            for ($i=0;$i -lt 30 -and @(Processes).Count;$i++) { Start-Sleep -Milliseconds 500 }
            if (@(Processes).Count) { throw 'Recovery exit failed.' }
            $desktop=& $Observe
            if (-not $desktop.explorer -or -not $desktop.shell -or -not $desktop.taskbarVisible) { throw 'Explorer not restored.' }
            if ((Get-Content (Join-Path $local 'PlanBSettings.json') -Raw | ConvertFrom-Json).Theme -ne $settings.Theme -or
                (Get-FileHash (Join-Path $roaming 'retained-data.txt')).Hash -ne $retained) { throw 'User data changed during final flush.' }
            # Deliberate user repair: change the bad extension fixture to its non-failing
            # behavior, select Default, and remove only the recovery marker. Retain data.
            $report.stage="$scenario-normal-retry"
            'normal' | Set-Content (Join-Path $copy 'recovery-fixture-mode.txt')
            $repaired=Get-Content (Join-Path $local 'PlanBSettings.json') -Raw | ConvertFrom-Json
            $repaired.Theme='Default'
            $repaired | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $local 'PlanBSettings.json')
            Remove-Item (Join-Path $local 'recovery-state.json')
            $retry=Start-Process (Join-Path $copy 'PlanBDesktop.exe') -PassThru
            if (-not $retry.WaitForExit(20000) -or $retry.ExitCode -ne 0) { throw 'Repaired normal startup or clean exit failed.' }
            $repairJournal=@(Get-Content (Join-Path $local 'lifecycle.jsonl') | ForEach-Object { $_ | ConvertFrom-Json } | Where-Object process -eq $retry.Id)
            if (@($repairJournal | Where-Object { $_.phase -eq 'startup' -and $_.detail -eq 'normal' }).Count -ne 1 -or
                @($repairJournal | Where-Object { $_.phase -eq 'windows' -and $_.detail -eq 'ready' }).Count -ne 1 -or
                @(Controls 'RecoveryWindow').Count -ne 0 -or (Get-FileHash (Join-Path $roaming 'retained-data.txt')).Hash -ne $retained) { throw 'Normal retry did not retain data or bypass latch correctly.' }
            Copy-Item (Join-Path $local 'lifecycle.jsonl') (Join-Path $OutputDirectory "lifecycle-$scenario.jsonl")
            $desktop=& $Observe
            if (-not $desktop.explorer -or -not $desktop.shell -or -not $desktop.taskbarVisible -or @(Processes).Count) { throw 'Desktop unavailable after normal retry.' }
            $report.scenarios+=@{scenario=$scenario;status='passed';process=$processes[0].Id;launchCount=$launches.Count;dataRetained=$true;normalRetry=$true;controlsAccessible=$true;desktop=$desktop;capture=$capture;restoredCapture=(Capture "$scenario-explorer")}
            Remove-Item -LiteralPath $local,$roaming -Recurse -Force
            $owned=$false
        }
        $report.status='passed'
    } catch {
        $exception=$_.Exception
        $details=@()
        for($depth=0;$depth -lt 3 -and $exception;$depth++) {
            $message=($exception.Message -replace '[\r\n]+',' ') -replace [regex]::Escape($copy),'<owned-bin>'
            $message=$message -replace [regex]::Escape($local),'<profile>'
            if ($env:USERPROFILE) { $message=$message -replace [regex]::Escape($env:USERPROFILE),'<user-profile>' }
            if($message.Length -gt 300){$message=$message.Substring(0,300)}
            $details+=@{type=$exception.GetType().FullName;hresult=$exception.HResult;message=$message}
            $exception=$exception.InnerException
        }
        $report.failure=@{stage=$report.stage;line=$_.InvocationInfo.ScriptLineNumber;details=$details}
        throw
    } finally {
        if ($owned -and (Test-Path (Join-Path $local 'lifecycle.jsonl'))) {
            Copy-Item (Join-Path $local 'lifecycle.jsonl') (Join-Path $OutputDirectory 'lifecycle-incomplete.jsonl')
            $report.incompleteJournalRecords=@(Get-Content (Join-Path $local 'lifecycle.jsonl')).Count
        }
        foreach ($process in @(Processes)) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue }
        if ($owned) { Remove-Item -LiteralPath $local,$roaming -Recurse -Force -ErrorAction SilentlyContinue }
        Remove-Item -LiteralPath $copy -Recurse -Force -ErrorAction SilentlyContinue
        $report | ConvertTo-Json -Depth 12 | Set-Content (Join-Path $OutputDirectory 'recovery.json')
    }
    return $report
}
Export-ModuleMember -Function Invoke-HostedRecovery
