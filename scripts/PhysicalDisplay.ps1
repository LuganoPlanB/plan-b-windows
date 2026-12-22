#requires -Version 7.4
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param(
    [ValidateSet('Probe','Prepare','Restore','VerifyRestore')][string]$Operation = 'Probe',
    [string]$ReviewFile, [string]$ReviewSha256, [switch]$Preconfigured
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'PhysicalDesktop.Common.psm1') -Force
Initialize-PhysicalTools
if ($Operation -eq 'Probe') {
    [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::Probe() | ConvertTo-Json -Depth 8
    return
}
Import-Module (Join-Path $PSScriptRoot 'PhysicalScale.Common.psm1') -Force
$review = Read-ReviewedPhysical $ReviewFile $ReviewSha256
$before = Assert-ReviewedConsole $review
$record = [ordered]@{ kind='physical-display'; operation=$Operation; runId=$review.RunId; reviewDigest=$review.Digest; head=$review.Head; tree=$review.Tree; status='failed'; before=[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::PublicObservation($before) }
$transitions=[Collections.Generic.List[object]]::new()
$record.cleanTransitions=$transitions
function Wait-DisplayClean([string]$Phase) {
    $wait=Wait-ReviewedPhysicalClean $review
    $transitions.Add(@{phase=$Phase;stable=$wait.stable;observations=$wait.observations;tooltipHovers=$wait.tooltipHovers})
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($review,$wait.state,$true,$false)
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($wait.stable -ge 3,'physical-display-clean-state-not-settled')
    $wait.state
}
Enter-PhysicalOutput $review
$resolutionTouched = $false; $scaleTouched=$false
try {
    if($Operation -eq 'Prepare' -and -not $Preconfigured){
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require([CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameDisplay($before.Display,$review.Baseline),'physical-prepare-baseline-mismatch')
    }
    $before=Wait-DisplayClean 'entry'
    if ($Operation -eq 'Prepare') {
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($review, $before, $true, $false)
        $target = [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Target($review.Scale)
        if ($Preconfigured) {
            [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require([CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameTarget($before.Display, $target), 'physical-target-not-preconfigured')
        } else {
            [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require([CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameDisplay($before.Display,$review.Baseline),'physical-prepare-baseline-mismatch')
            $needsScale=$before.Display.Dpi -ne $target.Dpi -or $before.Display.TextPercent -ne $target.TextPercent
            [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require(-not $needsScale -or $review.AllowScaleChanges,'physical-scale-not-authorized-use-preconfigured')
            if($before.Display.Width -ne $target.Width -or $before.Display.Height -ne $target.Height){
                $resolutionTouched = $true
                [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::SetSupportedResolution($review, $target, $false)
            }
            $currentState=Wait-DisplayClean 'after-resolution'
            if($currentState.Display.Dpi -ne $target.Dpi -or $currentState.Display.TextPercent -ne $target.TextPercent){
                $scaleTouched=$true;Set-ReviewedPhysicalScale $review $target.Dpi $target.TextPercent
            }
        }
    } elseif ($Operation -eq 'Restore') {
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($review.AllowScaleChanges -or ($before.Display.Dpi -eq $review.Baseline.Dpi -and $before.Display.TextPercent -eq $review.Baseline.TextPercent),'physical-scale-restoration-not-authorized')
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($review,$before,$true,$false)
        if (-not [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SamePhysicalMode($before.Display, $review.Baseline)) {
            [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::SetSupportedResolution($review, $review.Baseline, $true)
        }
        $currentState=Wait-DisplayClean 'after-resolution'
        if($currentState.Display.Dpi -ne $review.Baseline.Dpi -or $currentState.Display.TextPercent -ne $review.Baseline.TextPercent){Set-ReviewedPhysicalScale $review $review.Baseline.Dpi $review.Baseline.TextPercent}
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        $after = Assert-ReviewedConsole $review
        $good = if ($Operation -eq 'Prepare') { [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameTarget($after.Display, [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Target($review.Scale)) } else { [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameDisplay($after.Display, $review.Baseline) }
        if ($good) { break }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($good, 'physical-display-or-text-restoration-requires-reviewed-os-controls')
    $after=Wait-DisplayClean 'after-settings-closed'
    $good=if($Operation -eq 'Prepare'){[CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameTarget($after.Display,[CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Target($review.Scale))}else{[CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameDisplay($after.Display,$review.Baseline)}
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($good,'physical-display-changed-during-clean-settle')
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($review,$after,$true,$false)
    $record.after = [CairoDesktop.Testing.Physical.PhysicalDesktopNative]::PublicObservation($after)
    $record.status = 'passed'
} catch {
    $record.failure = Get-PhysicalFailureCode $_.Exception
    if ($Operation -eq 'Prepare' -and ($resolutionTouched -or $scaleTouched)) {
        try {
            if($resolutionTouched){[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::SetSupportedResolution($review,$before.Display,$true)}
            $changed=Wait-DisplayClean 'rollback-after-resolution'
            if($changed.Display.Dpi -ne $before.Display.Dpi -or $changed.Display.TextPercent -ne $before.Display.TextPercent){Set-ReviewedPhysicalScale $review $before.Display.Dpi $before.Display.TextPercent}
            $rollback = Wait-DisplayClean 'rollback-after-settings-closed'
            $record.rollback = [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameDisplay($rollback.Display,$before.Display)
        } catch { $record.rollback = $false }
    }
}
finally {
    $record.completedAt = [DateTime]::UtcNow.ToString('o')
    Write-PhysicalReceipt $review ('display-' + [guid]::NewGuid().ToString('N') + '.json') $record
}
$record | ConvertTo-Json -Depth 10
if ($record.status -ne 'passed') { throw 'physical-display-operation-failed' }
