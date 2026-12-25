# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

# Invoked only by HostedDesktop.ps1 after its pinned disposable-runner preflight.
Set-StrictMode -Version Latest
function Invoke-HostedDisplayTransitions {
    param([string]$AfterBin, [string]$OutputDirectory, [ValidateSet('Low','High')][string]$Scale,
        [scriptblock]$SetScale, [scriptblock]$Observe, [hashtable]$HostContext, [hashtable]$Approval)
    $ErrorActionPreference = 'Stop'
    # Repeat the host fence before any application/profile/process action.
    if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or $env:ImageOS -ne 'win22') { throw 'Disposable hosted runner required.' }
    Assert-HostedDesktopContext -Context $HostContext @Approval
    $actualHead = & git -C $env:GITHUB_WORKSPACE rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $actualHead -ne $Approval.ReviewedHeadSha) { throw 'Pinned checkout changed.' }
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $report = [ordered]@{ status='failed'; observations=@(); transitions=@(); screenshots=@(); stage='profile'; diagnostics=@() }
    $app = $null; $ownedLocal = $false; $ownedRoaming = $false
    $local = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'plan-b-windows'
    $roaming = Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'plan-b-windows'
    $initial = & $Observe
    $oldAwareness = [HostedDesktopNative]::SetThreadDpiAwarenessContext([IntPtr](-4))
    if ($oldAwareness -eq [IntPtr]::Zero) { throw 'Physical observation awareness unavailable.' }
    $dpi = if ($Scale -eq 'Low') { 96 } else { 144 }
    function Read-Bars {
        if ($app.HasExited) { throw 'Candidate exited during transition.' }
        $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty, $app.Id)
        $windows = @([Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $condition))
        $bars = @($windows | Where-Object { $_.Current.AutomationId -in @('MenuBarWindow','TaskbarWindow') })
        $report.diagnostics += @{stage=$report.stage; windowCount=$windows.Count; barCount=$bars.Count; ids=@($windows | ForEach-Object {$_.Current.AutomationId}); at=[DateTime]::UtcNow.ToString('o')}
        if (@($bars | Where-Object { $_.Current.AutomationId -eq 'MenuBarWindow' }).Count -ne 1 -or
            @($bars | Where-Object { $_.Current.AutomationId -eq 'TaskbarWindow' }).Count -ne 1) { throw 'Expected exactly one MenuBar and Taskbar.' }
        if (@($windows | Where-Object { $_.Current.AutomationId -notin @('MenuBarWindow','TaskbarWindow') -and -not $_.Current.IsOffscreen }).Count) { throw 'Unexpected visible candidate window.' }
        $mode = [HostedDesktopNative]::Current()
        $work = [HostedDesktopNative]::WorkArea()
        foreach ($bar in $bars) {
            $rect = $bar.Current.BoundingRectangle
            $handle = [IntPtr]$bar.Current.NativeWindowHandle
            $report.diagnostics += @{stage=$report.stage; id=$bar.Current.AutomationId; dpi=[HostedDesktopNative]::GetDpiForWindow($handle); rect=@($rect.Left,$rect.Top,$rect.Width,$rect.Height); offscreen=$bar.Current.IsOffscreen; enabled=$bar.Current.IsEnabled; workArea=@($work)}
            if ($bar.Current.IsOffscreen -or -not $bar.Current.IsEnabled -or $rect.Width -lt 100 -or $rect.Height -lt 10 -or
                $rect.Left -lt 0 -or $rect.Top -lt 0 -or $rect.Right -gt $mode.w + 1 -or $rect.Bottom -gt $mode.h + 1 -or
                [HostedDesktopNative]::GetDpiForWindow($handle) -ne $script:displayExpectedDpi) { throw 'Bar unavailable, misplaced, occluded or at stale DPI.' }
            $buttons = @($bar.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition) | Where-Object {
                $_.Current.ControlType -in @([Windows.Automation.ControlType]::MenuItem,[Windows.Automation.ControlType]::Button) -and $_.Current.IsEnabled -and -not $_.Current.IsOffscreen
            })
            $visibleCommands = @($buttons | Where-Object {
                $r=$_.Current.BoundingRectangle
                [HostedDesktopNative]::OwnsPoint($handle,[int]($r.Left+$r.Width/2),[int]($r.Top+$r.Height/2))
            })
            $report.diagnostics += @{stage=$report.stage; id=$bar.Current.AutomationId; dpi=[HostedDesktopNative]::GetDpiForWindow($handle); rect=@($rect.Left,$rect.Top,$rect.Width,$rect.Height); commandCount=$buttons.Count; commandIds=@($buttons | ForEach-Object {$_.Current.AutomationId}); unoccludedCommands=$visibleCommands.Count; workArea=@($work)}
            if ($bar.Current.AutomationId -eq 'MenuBarWindow' -and $work[1] -lt $rect.Bottom-1) { throw 'MenuBar excluded from work area incorrectly.' }
            if ($bar.Current.AutomationId -eq 'TaskbarWindow' -and $work[3] -gt $rect.Top+1) { throw 'Taskbar excluded from work area incorrectly.' }
            if (-not $buttons.Count -or -not $visibleCommands.Count) { throw 'No accessible enabled bar commands.' }
        }
        if ($work[2] -le $work[0] -or $work[3] -le $work[1] -or $work[1] -le 0) { throw 'Invalid appbar work area.' }
        return $bars
    }
    function Capture-Bars([string]$Scenario) {
        # Bounded settling gate also checks the same process, both live HWND DPIs and UIA.
        for ($i=0; $i -lt 30; $i++) {
            try { $bars = @(Read-Bars); break } catch { if ($i -eq 29) { throw }; Start-Sleep -Milliseconds 500 }
        }
        [HostedDesktopNative]::DwmFlush() | Out-Null
        foreach ($bar in $bars) {
            $rect = $bar.Current.BoundingRectangle
            $component = if ($bar.Current.AutomationId -eq 'MenuBarWindow') { 'MenuBar' } else { 'Taskbar' }
            $mode = [HostedDesktopNative]::Current()
            $name = "$component-$Scenario-$($mode.w)x$($mode.h)-$script:displayExpectedDpi.png"
            $bitmap = [Drawing.Bitmap]::new([int]$rect.Width,[int]$rect.Height)
            try {
                $graphics = [Drawing.Graphics]::FromImage($bitmap)
                try { $graphics.CopyFromScreen([int]$rect.Left,[int]$rect.Top,0,0,$bitmap.Size,[Drawing.CopyPixelOperation]::SourceCopy) } finally { $graphics.Dispose() }
                $bitmap.Save((Join-Path $OutputDirectory $name),[Drawing.Imaging.ImageFormat]::Png)
            } finally { $bitmap.Dispose() }
            $report.screenshots += @{ component=$component; scenario=$Scenario; path=$name; sha256=(Get-FileHash (Join-Path $OutputDirectory $name)).Hash; dpi=$script:displayExpectedDpi; bounds=@($rect.Left,$rect.Top,$rect.Width,$rect.Height) }
        }
        $work = [HostedDesktopNative]::WorkArea()
        $report.observations += @{ scenario=$Scenario; process=$app.Id; at=[DateTime]::UtcNow.ToString('o'); bars=$bars.Count; workArea=@($work) }
    }
    try {
        if ((Test-Path -LiteralPath $local) -or (Test-Path -LiteralPath $roaming)) { throw 'Fresh candidate profile required.' }
        New-Item -ItemType Directory -Path $local | Out-Null; $ownedLocal = $true
        New-Item -ItemType Directory -Path $roaming | Out-Null; $ownedRoaming = $true
        @{ IsFirstRun=$false;  EnableMenuBar=$true; EnableTaskbar=$true; EnableSysTray=$false; EnableMenuBarMultiMon=$false; EnableTaskbarMultiMon=$false; EnableMenuBarAutoHide=$false; EnableMenuBarShadow=$false; TaskbarMode=0 } |
            ConvertTo-Json | Set-Content -LiteralPath (Join-Path $local 'PlanBSettings.json')
        $capacity = [HostedDesktopNative]::DisplayCapacity()
        $report.capacity = @{source='GetDisplayConfigBufferSizes estimates, not enumerated connector inventory';activePaths=$capacity[0]; allPathBufferCapacity=$capacity[1]; monitors=[HostedDesktopNative]::GetSystemMetrics(80)}
        $report.docking = @{status='unavailable'; reason='No controllable physical docking fixture on hosted runner'; activePaths=$capacity[0]; allPathBufferCapacity=$capacity[1]}
        $report.reconnect = @{status='unavailable'; reason='No controllable physical connector on hosted runner'; activePaths=$capacity[0]; allPathBufferCapacity=$capacity[1]}
        if ($capacity[0] -ne 1) { throw 'Automatic single-screen procedure cannot claim multi-monitor results.' }
        $report.stage = 'launch'
        $app = Start-Process -FilePath (Join-Path $AfterBin 'PlanBDesktop.exe') -PassThru
        $script:displayExpectedDpi = $dpi
        Capture-Bars 'dpi-before'
        $report.stage = 'live-dpi'
        $alternate = if ($Scale -eq 'Low') { @{w=1920;h=1080;display=150;text=125;dpi=144} } else { @{w=1366;h=768;display=100;text=100;dpi=96} }
        if ($alternate.dpi -lt $dpi) { & $SetScale $alternate.display $alternate.text }
        if ([HostedDesktopNative]::Resolution($alternate.w,$alternate.h,$true) -ne 0 -or [HostedDesktopNative]::Resolution($alternate.w,$alternate.h,$false) -ne 0) { throw 'Alternate physical mode unsupported.' }
        & $SetScale $alternate.display $alternate.text
        $script:displayExpectedDpi = $alternate.dpi
        Capture-Bars 'dpi-after'
        $reading = & $Observe
        if ($reading.displayDpi -ne $alternate.dpi -or $reading.textPercent -ne $alternate.text) { throw 'Effective alternate desktop scale mismatch.' }
        $report.transitions += @{scenario='live-dpi';status='passed';before=$dpi;after=$alternate.dpi;process=$app.Id}
        $report.stage = 'dpi-return'
        if ($dpi -lt $alternate.dpi) { & $SetScale ([int]($dpi*100/96)) $initial.textPercent }
        if ([HostedDesktopNative]::Resolution($initial.width,$initial.height,$false) -ne 0) { throw 'Original physical mode restore failed.' }
        & $SetScale ([int]($dpi*100/96)) $initial.textPercent
        $script:displayExpectedDpi = $dpi
        Capture-Bars 'dpi-return'
        Capture-Bars 'explorer-before'
        $report.stage = 'explorer-restart'
        $session = [Diagnostics.Process]::GetCurrentProcess().SessionId
        $explorer = @(Get-Process explorer -ErrorAction Stop | Where-Object SessionId -eq $session)
        if ($explorer.Count -ne 1 -or $explorer[0].Path -ne (Join-Path $env:SystemRoot 'explorer.exe')) { throw 'Explorer identity ambiguous.' }
        $report.explorerBefore = $explorer[0].Id
        Stop-Process -Id $explorer[0].Id -Force
        Start-Sleep -Seconds 2
        if (-not @(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session).Count) { Start-Process (Join-Path $env:SystemRoot 'explorer.exe') | Out-Null }
        for ($i=0; $i -lt 30; $i++) {
            if ([HostedDesktopNative]::GetShellWindow() -ne [IntPtr]::Zero) { break }
            Start-Sleep -Milliseconds 500
        }
        if ([HostedDesktopNative]::GetShellWindow() -eq [IntPtr]::Zero) { throw 'Explorer shell did not recover.' }
        $report.explorerAfter = @(Get-Process explorer -ErrorAction Stop | Where-Object SessionId -eq $session | ForEach-Object Id)
        if ($report.explorerAfter -contains $report.explorerBefore) { throw 'Explorer process was not replaced.' }
        Capture-Bars 'explorer-after'
        $report.transitions += @{scenario='explorer-restart';status='passed';process=$app.Id}
        $report.status = 'passed-with-unavailable-scenarios'
    } catch { $report.failure = @{ type=$_.Exception.GetType().FullName; line=$_.InvocationInfo.ScriptLineNumber; hresult=$_.Exception.HResult } }
    finally {
        $cleanup = [Collections.Generic.List[string]]::new()
        try { if ($app -and -not $app.HasExited) { Stop-Process -Id $app.Id -Force; if (-not $app.WaitForExit(10000)) { throw 'Candidate did not exit.' } } } catch { $cleanup.Add('candidate') }
        try {
            $currentSession = [Diagnostics.Process]::GetCurrentProcess().SessionId
            if (-not @(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -eq $currentSession).Count) { Start-Process (Join-Path $env:SystemRoot 'explorer.exe') | Out-Null }
            for ($i=0; $i -lt 30 -and [HostedDesktopNative]::GetShellWindow() -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 500 }
            if ([HostedDesktopNative]::GetShellWindow() -eq [IntPtr]::Zero) { throw 'Explorer cleanup failed.' }
            [HostedDesktopNative]::ShowWindow([HostedDesktopNative]::FindWindow('Shell_TrayWnd',$null),5) | Out-Null
        } catch { $cleanup.Add('explorer') }
        try {
            if ($dpi -eq 96) { & $SetScale 100 $initial.textPercent }
            if ([HostedDesktopNative]::Resolution($initial.width,$initial.height,$false) -ne 0) { throw 'Resolution restoration failed.' }
            & $SetScale ([int]($dpi*100/96)) $initial.textPercent
        } catch { $cleanup.Add('display') }
        try { if ($ownedLocal) { Remove-Item -LiteralPath $local -Recurse -Force }; if ($ownedRoaming) { Remove-Item -LiteralPath $roaming -Recurse -Force } } catch { $cleanup.Add('profile') }
        [HostedDesktopNative]::SetThreadDpiAwarenessContext($oldAwareness) | Out-Null
        if ($cleanup.Count) { $report.status='failed'; $report.cleanupFailure=@($cleanup) }
        $report.completedAt = [DateTime]::UtcNow.ToString('o')
        $report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'display-transitions.json')
    }
    if ($report.status -eq 'failed') { throw 'Display transitions failed; inspect sanitized display-transitions.json.' }
    return $report
}
Export-ModuleMember -Function Invoke-HostedDisplayTransitions
