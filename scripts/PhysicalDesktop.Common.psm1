#requires -Version 7.4
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation
Set-StrictMode -Version Latest

function Initialize-PhysicalTools {
    if (-not ('PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy' -as [type])) {
        Add-Type -Path @((Join-Path $PSScriptRoot 'PhysicalDesktop.Contract.cs'), (Join-Path $PSScriptRoot 'PhysicalDesktop.Native.cs'), (Join-Path $PSScriptRoot 'HostedDesktop.Native.cs'))
    }
}
function Read-ReviewedPhysical {
    param([string]$ReviewFile, [string]$ReviewSha256)
    Initialize-PhysicalTools
    $review = [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ReadReview($ReviewFile, $ReviewSha256)
    [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($env:GITHUB_ACTIONS -ne 'true' -and $env:RUNNER_ENVIRONMENT -ne 'github-hosted', 'physical-authorization-channel')
    [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateSourceAndFiles($review)
    $review
}
function Assert-ReviewedConsole {
    param($Review, [switch]$Clean, [switch]$Target)
    $state = [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::ReadContext()
    [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review, $state, [bool]$Clean, [bool]$Target)
    $state
}
function Enter-PhysicalOutput {
    param($Review, [switch]$Run)
    [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::RejectLinks($Review.OutputDirectory)
    if (Test-Path -LiteralPath $Review.OutputDirectory) {
        if ($Run) {
            foreach ($entry in @(Get-ChildItem -LiteralPath $Review.OutputDirectory -Force)) {
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require(-not $entry.PSIsContainer -and $entry.Name -like 'display-*.json' -and $entry.Length -lt 131072, 'physical-run-output-not-fresh')
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::RejectLinks($entry.FullName)
                $receipt = Get-Content -Raw -LiteralPath $entry.FullName | ConvertFrom-Json
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($receipt.reviewDigest -eq $Review.Digest -and $receipt.runId -eq $Review.RunId, 'physical-output-owner')
            }
        }
    } else { [IO.Directory]::CreateDirectory($Review.OutputDirectory) | Out-Null }
}
function Write-PhysicalReceipt {
    param($Review, [string]$Name, $Data)
    [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require([PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::IsReceiptName($Review.Scenario,$Name), 'physical-receipt-name')
    $path = Join-Path $Review.OutputDirectory $Name
    [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::RejectLinks($path)
    $text = $Data | ConvertTo-Json -Depth 15
    if($Name.StartsWith('live-theme-', [StringComparison]::Ordinal)) {
        [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateReview($Review,[DateTimeOffset]::UtcNow)
        $temporary=Join-Path $Review.OutputDirectory ('.live-receipt-'+[guid]::NewGuid().ToString('N')+'.tmp')
        try {
            $stream=[IO.File]::Open($temporary,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
            try{$bytes=[Text.UTF8Encoding]::new($false).GetBytes($text);$stream.Write($bytes)}finally{$stream.Dispose()}
            # Atomic publication prevents the live child seeing partial JSON.
            [IO.File]::Move($temporary,$path)
        } finally { if([IO.File]::Exists($temporary)){[IO.File]::Delete($temporary)} }
        return
    }
    $stream = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $bytes = [Text.UTF8Encoding]::new($false).GetBytes($text); $stream.Write($bytes) } finally { $stream.Dispose() }
}
function Get-PhysicalFailureCode {
    param([Exception]$Exception)
    for ($i=0; $Exception -and $i -lt 8; $i++) {
        if ($Exception.GetType().FullName -eq 'PlanBDesktop.Testing.Physical.PhysicalGuardException') { return $Exception.Message }
        $Exception = $Exception.InnerException
    }
    'physical-operation-failed'
}
function Test-PhysicalTooltipBackground {
    param([Collections.IDictionary]$Checks)
    $required=@('sameProcess','sameNativeWindow','exactClass','pane','notFocusable','noPatterns','containsPoint')
    if(-not $Checks -or $Checks.Count -ne $required.Count){return $false}
    foreach($key in $required){if(-not $Checks.Contains($key) -or $Checks[$key] -isnot [bool] -or -not $Checks[$key]){return $false}}
    $true
}
function Invoke-ReviewedTaskbarTooltipHover {
    param($Review,[DateTime]$Deadline=[DateTime]::MaxValue)
    if($Deadline -eq [DateTime]::MaxValue){$Deadline=[DateTime]::UtcNow.AddSeconds(20)}
    $dpiPrevious=[HostedDesktopNative]::SetThreadDpiAwarenessContext([IntPtr](-4))
    [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($dpiPrevious -ne [IntPtr]::Zero,'physical-tooltip-dpi-context')
    try {
        $plan=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::PlanTaskbarTooltipHover($Review)
        if(-not $plan){return @{candidateMatched=$false;attempted=$false;status='not-matched'}}
        $attempts=[Collections.Generic.List[object]]::new()
        $stable=1;$settleDeadline=[DateTime]::UtcNow.AddSeconds(5)
        if($Deadline -lt $settleDeadline){$settleDeadline=$Deadline}
        do {
            Start-Sleep -Milliseconds 150
            $next=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::PlanTaskbarTooltipHover($Review)
            if(-not $next){return @{candidateMatched=$true;attempted=$false;cleared=(-not [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::TooltipStillVisible($plan));status='tooltip-state-changed-before-gesture'}}
            if(-not [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::SameTooltipIdentity($plan,$next)){return @{candidateMatched=$true;attempted=$false;status='tooltip-identity-changed'}}
            $stable=if([PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::SameTaskbarTooltip($plan,$next)){$stable+1}else{1}
            $plan=$next
            if($stable -ge 2){break}
        }while([DateTime]::UtcNow -lt $settleDeadline)
        if($stable -lt 2){return @{candidateMatched=$true;attempted=$false;tooltipStable=$false;status='tooltip-not-stable'}}
        Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
        function Read-TooltipBackground($Plan) {
            $point=[Windows.Point]::new($Plan.Point.X,$Plan.Point.Y)
            $element=[Windows.Automation.AutomationElement]::FromPoint($point);$current=$element.Current
            # Only boolean proof, never Name, title, inventory or private IDs.
            @{
                sameProcess=[bool]($current.ProcessId -eq $Plan.ExplorerProcess)
                sameNativeWindow=[bool]($current.NativeWindowHandle -eq $Plan.Taskbar.ToInt64())
                exactClass=[bool]($current.ClassName -ceq 'Shell_TrayWnd')
                pane=[bool]($current.ControlType -eq [Windows.Automation.ControlType]::Pane)
                notFocusable=[bool](-not $current.IsKeyboardFocusable)
                noPatterns=[bool](@($element.GetSupportedPatterns()).Count -eq 0)
                containsPoint=[bool]($current.BoundingRectangle.Contains($point))
            }
        }
        $cursor=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::Cursor()
        if(-not [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::CursorOutsideTaskbar($plan,$cursor)){
            return @{candidateMatched=$true;attempted=$false;priorOutsideTaskbar=$false;status='prior-cursor-not-outside-taskbar'}
        }
        $checks=$null
        for($attempt=0;$attempt -lt 3 -and ($Deadline-[DateTime]::UtcNow).TotalSeconds -ge 3;$attempt++){
            if(-not [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::TooltipStillVisible($plan)){break}
            $currentPlan=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::PlanTaskbarTooltipHover($Review)
            if(-not [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::SameTaskbarTooltip($plan,$currentPlan)){
                return @{candidateMatched=$true;attempted=($attempts.Count -gt 0);status='tooltip-changed-before-repeat';attempts=$attempts.ToArray()}
            }
            $checks=Read-TooltipBackground $currentPlan
            if(-not (Test-PhysicalTooltipBackground $checks)){
                return @{candidateMatched=$true;attempted=($attempts.Count -gt 0);status='empty-background-not-verified';backgroundChecks=$checks;attempts=$attempts.ToArray()}
            }
            $prior=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::Cursor()
            [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($prior.X -eq $cursor.X -and $prior.Y -eq $cursor.Y,'physical-tooltip-prior-cursor-changed')
            $reached=$false;$stayed=$false
            try {
                [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::HoverTaskbarTooltip($Review,$currentPlan,$Deadline)
                $reached=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::CursorAtTooltipTarget($currentPlan)
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($reached,'physical-tooltip-target-not-reached')
                # Deliberate bounded input dwell, not an acceptance delay.
                Start-Sleep -Milliseconds 750
                $stayed=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::CursorAtTooltipTarget($currentPlan)
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($stayed,'physical-tooltip-pointer-left-during-hover')
            } finally {
                [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::RestoreCursor($Review,$cursor)
                $returned=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::Cursor()
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($returned.X -eq $cursor.X -and $returned.Y -eq $cursor.Y,'physical-tooltip-cursor-not-restored')
            }
            $left=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::CursorOutsideTaskbar($currentPlan,$returned) -and
                -not [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::CursorAtTooltipTarget($currentPlan)
            [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($left,'physical-tooltip-target-not-left')
            $hideDeadline=[DateTime]::UtcNow.AddSeconds(2);if($Deadline -lt $hideDeadline){$hideDeadline=$Deadline}
            do {
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::ReadIdentity(),$false,$false)
                if(-not [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::TooltipStillVisible($plan)){break}
                Start-Sleep -Milliseconds 50
            }while([DateTime]::UtcNow -lt $hideDeadline)
            $cleared=-not [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::TooltipStillVisible($plan)
            $attempts.Add(@{reachedTarget=$reached;stayedOnTarget=$stayed;leftTarget=$left;cursorRestored=$true;cleared=$cleared;backgroundChecks=$checks})
            if($cleared){break}
        }
        @{candidateMatched=$true;attempted=($attempts.Count -gt 0);tooltipStable=$true;cursorRestored=$true;
            cleared=(-not [PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::TooltipStillVisible($plan));status='bounded-hover-return-completed';
            backgroundChecks=$checks;attempts=$attempts.ToArray()}
    } finally { [void][HostedDesktopNative]::SetThreadDpiAwarenessContext($dpiPrevious) }
}
function Wait-ReviewedPhysicalClean {
    param($Review,[switch]$Target)
    $observations=[Collections.Generic.List[object]]::new();$hovers=[Collections.Generic.List[object]]::new()
    $deadline=[DateTime]::UtcNow.AddSeconds(25);$stable=0;$handled=$false
    do {
        $state=Assert-ReviewedConsole $Review
        $clean=$true
        try{[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,$state,$true,[bool]$Target)}
        catch{
            if((Get-PhysicalFailureCode $_.Exception) -notin @('physical-clean-state','physical-target-display')){throw}
            $clean=$false
        }
        if(-not $clean -and -not $handled -and $state.UnrelatedWindows){
            $hover=Invoke-ReviewedTaskbarTooltipHover -Review $Review -Deadline $deadline.AddSeconds(-3)
            if($hover.candidateMatched){$handled=$true;$hovers.Add($hover)}
        }
        $stable=if($clean){$stable+1}else{0}
        if($observations.Count -lt 64){$observations.Add(@{at=[DateTime]::UtcNow.ToString('o');stable=$stable;state=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::PublicObservation($state)})}
        if($stable -ge 3){break}
        Start-Sleep -Milliseconds 250
    }while([DateTime]::UtcNow -lt $deadline)
    # Return failure observations too, so the caller can persist them before
    # enforcing the unchanged complete guard and compensating any transition.
    @{state=$state;stable=$stable;observations=$observations.ToArray();tooltipHovers=$hovers.ToArray()}
}
Export-ModuleMember -Function Initialize-PhysicalTools, Read-ReviewedPhysical, Assert-ReviewedConsole, Enter-PhysicalOutput, Write-PhysicalReceipt, Get-PhysicalFailureCode, Test-PhysicalTooltipBackground, Invoke-ReviewedTaskbarTooltipHover, Wait-ReviewedPhysicalClean
