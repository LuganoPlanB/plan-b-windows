#requires -Version 7.4
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([ValidateSet('Probe','Run')][string]$Operation = 'Probe', [string]$ReviewFile, [string]$ReviewSha256)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'PhysicalDesktop.Common.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'PhysicalScale.Common.psm1') -Force
Initialize-PhysicalTools
if ($Operation -eq 'Probe') {
    [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::Probe() | ConvertTo-Json -Depth 8
    return
}
$review = Read-ReviewedPhysical $ReviewFile $ReviewSha256
[CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($review.Scenario -ne 'InstalledRecovery' -or $review.AllowPerUserInstallation, 'physical-installation-not-authorized')
$before = Assert-ReviewedConsole $review -Clean -Target
$mutex = [Threading.Mutex]::new($false, 'Local\PlanB.PhysicalDesktopTest')
$locked = $false; $child = $null; $ownedOutput = $false
$area = $null; $cursor = $null; $prepared = $false
$liveStage = 0; $liveAway = $false
$originalContrast = $null
$liveAdmission = [Collections.Generic.List[object]]::new()
$record = [ordered]@{ kind='physical-desktop'; status='failed'; scenario=$review.Scenario; scale=$review.Scale; runId=$review.RunId; reviewDigest=$review.Digest; head=$review.Head; tree=$review.Tree; sdk=$review.SdkVersion; before=[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::PublicObservation($before); captureScope='verified owned synthetic surfaces only'; isolation='fresh application state on approved physical console; not a fresh guest' }
if($review.Scenario -in @('LiveTheme','DesktopTransitions')){$record.liveAdmission=$liveAdmission}
try {
    try { $locked = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $locked = $true }
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($locked, 'physical-run-already-active')
    Enter-PhysicalOutput $review -Run; $ownedOutput = $true
    $current = [Diagnostics.Process]::GetCurrentProcess()
    Write-PhysicalReceipt $review 'run-start.json' @{runId=$review.RunId;reviewDigest=$review.Digest;head=$review.Head;wrapperPid=$PID;wrapperStartTicksUtc=$current.StartTime.ToUniversalTime().Ticks}
    $area = [HostedDesktopNative]::WorkArea(); $cursor = [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::Cursor()
    $prepared = $true
    if ($review.Scenario -eq 'LiveTheme') { $originalContrast = [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadHighContrastFlags() }
    $target = [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Target($review.Scale)
    $start = [Diagnostics.ProcessStartInfo]::new($review.DotnetPath)
    $start.UseShellExecute = $false; $start.CreateNoWindow = $true; $start.WorkingDirectory = $review.Workspace
    $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    foreach ($arg in @([CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Within($review.Workspace,$review.Host),'--physical-review',[IO.Path]::GetFullPath($ReviewFile),'--physical-review-sha256',$review.Digest,'--component',$review.Scenario,'--variant','after','--binary-directory',[CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Within($review.Workspace,$review.Binaries),'--output-directory',(Join-Path $review.OutputDirectory 'component'),'--expected-dpi',"$($target.Dpi)",'--resolution',"$($target.Width)x$($target.Height)",'--load-mode','cold')) { $start.ArgumentList.Add($arg) }
    $child = [Diagnostics.Process]::Start($start)
    $stdout = $child.StandardOutput.ReadToEndAsync(); $stderr = $child.StandardError.ReadToEndAsync()
    $deadline = [DateTime]::UtcNow.AddSeconds($review.TimeoutSeconds)
    while (-not $child.WaitForExit(250)) {
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($review, [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadIdentity(), $false, $false)
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require([DateTime]::UtcNow -lt $deadline, 'physical-child-timeout')
        if ($review.Scenario -in @('LiveTheme','DesktopTransitions')) {
            $prefix=if($review.Scenario -eq 'LiveTheme'){'live-theme'}else{'desktop-transitions-'+@('default','combined','recovered')[[Math]::Min(2,[int][Math]::Floor($liveStage/2))]}
            $stageLimit=if($review.Scenario -eq 'LiveTheme'){2}else{6}
            $marker = Join-Path $review.OutputDirectory ($prefix+'-' + $(if ($liveStage % 2 -eq 0) { 'ready' } else { 'return-ready' }) + '.json')
            if ($liveStage -lt $stageLimit -and (Test-Path -LiteralPath $marker)) {
                [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::RejectLinks($marker)
                [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require((Get-Item -LiteralPath $marker).Length -lt 2048, 'physical-live-marker-size')
                $request = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
                [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($request.reviewDigest -eq $review.Digest -and $request.pid -eq $child.Id -and $request.startTicksUtc -eq $child.StartTime.ToUniversalTime().Ticks, 'physical-live-marker-identity')
                if ($liveStage % 2 -eq 0) {
                    $awayDpi = if ($target.Dpi -eq 96) { 120 } else { 96 }
                    $awayText = if ($target.TextPercent -eq 100) { 125 } else { 100 }
                    try { Set-ReviewedPhysicalScale -Review $review -Dpi $awayDpi -TextPercent $awayText -LiveProcess $child -AdmissionObservations $liveAdmission }
                    finally { $measured=[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadContext();$liveAway=-not [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameTarget($measured.Display,$target) }
                    Write-PhysicalReceipt $review ($prefix+'-away.json') @{dpi=$awayDpi;textPercent=$awayText;pid=$child.Id}
                } else {
                    try { Set-ReviewedPhysicalScale -Review $review -Dpi $target.Dpi -TextPercent $target.TextPercent -LiveProcess $child -AdmissionObservations $liveAdmission }
                    finally { $measured=[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadContext();$liveAway=-not [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameTarget($measured.Display,$target) }
                    Write-PhysicalReceipt $review ($prefix+'-restored.json') @{dpi=$target.Dpi;textPercent=$target.TextPercent;pid=$child.Id}
                }
                $liveStage++
            }
        }
    }
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require([Threading.Tasks.Task]::WhenAll([Threading.Tasks.Task[]]@($stdout,$stderr)).Wait(5000), 'physical-child-output-timeout')
    $record.childExit = $child.ExitCode
    $diagnostic = $stderr.GetAwaiter().GetResult().Split("`n") | Where-Object { $_.Trim() -cmatch '^Physical host refused: [a-z0-9-]+$' } | Select-Object -Last 1
    if ($diagnostic) { $record.childGuard = $diagnostic.Trim() }
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($child.ExitCode -eq 0, 'physical-component-failed')
    $metadata = Join-Path $review.OutputDirectory "component/$($review.Scenario)-after-cold-$($target.Width)x$($target.Height).json"
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::RejectLinks($metadata)
    $result = Get-Content -Raw -LiteralPath $metadata | ConvertFrom-Json
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($result.status -eq 'passed' -and @($result.cleanupFailures).Count -eq 0, 'physical-component-cleanup-failed')
    if ($review.Scenario -in @('HorizontalBars','WidgetSdkSample','DesktopTransitions')) { [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require([bool]$result.restart, 'physical-explorer-restart-receipt') }
    $record.component = @{path=[IO.Path]::GetRelativePath($review.OutputDirectory,$metadata);sha256=(Get-FileHash -LiteralPath $metadata).Hash;assertions=@($result.checks).Count}
    $record.status = 'passed'
} catch { $record.failure = Get-PhysicalFailureCode $_.Exception }
finally {
    $cleanup = [Collections.Generic.List[string]]::new()
    if ($review.Scenario -in @('LiveTheme','DesktopTransitions','InstalledRecovery') -and $child -and -not $child.HasExited -and $ownedOutput) {
        try {
            $abortName=if($review.Scenario -eq 'LiveTheme'){'live-theme-abort.json'}elseif($review.Scenario -eq 'InstalledRecovery'){'installed-recovery-abort.json'}else{'desktop-transitions-abort.json'}
            Write-PhysicalReceipt $review $abortName @{reviewDigest=$review.Digest;pid=$child.Id;startTicksUtc=$child.StartTime.ToUniversalTime().Ticks}
            $abortWait=if($review.Scenario -eq 'InstalledRecovery'){115000}else{10000}
            $record.abortAcknowledged=$child.WaitForExit($abortWait)
            if($child.HasExited){$record.childExit=$child.ExitCode}
        } catch { $cleanup.Add('live-child-abort-signal') }
    }
    if ($child -and -not $child.HasExited) { try { $child.Kill(); if (-not $child.WaitForExit(5000)) { $cleanup.Add('owned-child-not-exited') } } catch { $cleanup.Add('owned-child-stop') } }
    if ($ownedOutput -and $prepared) {
        try {
            if ($null -ne $originalContrast) {
                [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::RestoreHighContrast($review,$originalContrast)
                $record.highContrastRestored = [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadHighContrastFlags() -eq $originalContrast
            }
            if ($liveAway) {
                Set-ReviewedPhysicalScale -Review $review -Dpi $target.Dpi -TextPercent $target.TextPercent -AdmissionObservations $liveAdmission
                $liveAway = $false
            }
            # Explorer may have been replaced even when the child failed.
            # Never keep a stale Shell.Application object across that operation.
            [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::RestoreExplorerVisibility($review)
            $deadline = [DateTime]::UtcNow.AddSeconds(15)
            do {
                $after = Assert-ReviewedConsole $review
                if ($after.Explorer -and $after.TaskbarVisible -and $after.TaskbarUnoccluded) { break }
                Start-Sleep -Milliseconds 250
            } while ([DateTime]::UtcNow -lt $deadline)
            $freshShell = New-Object -ComObject Shell.Application
            [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($freshShell)
            [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::RestoreCursor($review,$cursor)
            # Shell/tooltips can settle after their owner becomes visible. The
            # complete cleanup contract must hold after cursor restoration too.
            $deadline=[DateTime]::UtcNow.AddSeconds(25);$stable=0
            $recovery=[Collections.Generic.List[object]]::new()
            $tooltipHandled=$false;$tooltipHovers=[Collections.Generic.List[object]]::new()
            $record.tooltipHovers=$tooltipHovers
            do {
                $after=Assert-ReviewedConsole $review
                $clean=$true
                try {[CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($review,$after,$true,$true)}
                catch {
                    if((Get-PhysicalFailureCode $_.Exception) -notin @('physical-clean-state','physical-target-display')){throw}
                    $clean=$false
                }
                if(-not $clean -and -not $tooltipHandled -and $after.UnrelatedWindows){
                    $hover=Invoke-ReviewedTaskbarTooltipHover -Review $review -Deadline $deadline.AddSeconds(-3)
                    if($hover.candidateMatched){$tooltipHandled=$true;$tooltipHovers.Add($hover)}
                }
                $clean=$clean -and [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameDisplay($after.Display,$before.Display) -and
                    ($area -join ',') -eq ([HostedDesktopNative]::WorkArea() -join ',')
                $stable=if($clean){$stable+1}else{0}
                if($recovery.Count -lt 64){$recovery.Add(@{at=[DateTime]::UtcNow.ToString('o');stable=$stable;state=[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::PublicObservation($after)})}
                if($stable -ge 3){break}
                Start-Sleep -Milliseconds 250
            }while([DateTime]::UtcNow -lt $deadline)
            $record.recoveryObservations=$recovery.ToArray()
            [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($review,$after,$true,$true)
            [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require([CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameDisplay($after.Display,$before.Display), 'physical-entry-display-not-restored')
            [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require(($area -join ',') -eq ([HostedDesktopNative]::WorkArea() -join ','), 'physical-entry-work-area-not-restored')
            [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($stable -ge 3, 'physical-cleanup-not-settled')
            $record.after = [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::PublicObservation($after)
            $record.restoration = @{ entryTargetVerified=$true; approvedBaselineVerified=[CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameDisplay($after.Display,$review.Baseline); finalBaselineReceiptRequired=$true }
        } catch { $cleanup.Add((Get-PhysicalFailureCode $_.Exception)) }
    }
    if ($ownedOutput) {
        $record.cleanupFailures = @($cleanup)
        if ($cleanup.Count) { $record.status = 'failed' }
        $record.completedAt = [DateTime]::UtcNow.ToString('o')
        Write-PhysicalReceipt $review 'metadata.json' $record
    }
    if ($child) { $child.Dispose() }
    if ($locked) { $mutex.ReleaseMutex() }; $mutex.Dispose()
}
$record | ConvertTo-Json -Depth 12
if ($record.status -ne 'passed') { throw 'physical-desktop-scenario-failed' }
