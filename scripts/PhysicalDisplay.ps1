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
function Set-ReviewedPhysicalScale {
    param($Review,[int]$Dpi,[int]$TextPercent)
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($Review.AllowScaleChanges,'physical-scale-not-authorized')
    $percent=[CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::DisplayPercent($Dpi)
    $choiceName=[CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ReviewedScaleName($Review,$percent)
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $owned=[Collections.Generic.Dictionary[int,object]]::new()
    function Test-SettingsOwner($Element) {
        $process=$null
        try {
            $process=[Diagnostics.Process]::GetProcessById($Element.Current.ProcessId)
            if($process.SessionId -ne $Review.SessionId){return $false}
            $windows=[Environment]::GetFolderPath('Windows')
            $settingsPath=Join-Path $windows 'ImmersiveControlPanel/SystemSettings.exe'
            if($process.MainModule.FileName -ieq $settingsPath){return $true}
            if($process.MainModule.FileName -ine (Join-Path $windows 'System32/ApplicationFrameHost.exe')){return $false}
            $seen=[Collections.Generic.HashSet[int]]::new()
            foreach($childElement in $Element.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)){
                $childPid=$childElement.Current.ProcessId
                if(-not $seen.Add($childPid)){continue}
                $childProcess=$null
                try{
                    $childProcess=[Diagnostics.Process]::GetProcessById($childPid)
                    if($childProcess.SessionId -eq $Review.SessionId -and $childProcess.MainModule.FileName -ieq $settingsPath){return $true}
                }catch{}finally{if($childProcess){$childProcess.Dispose()}}
            }
        }catch{}finally{if($process){$process.Dispose()}}
        $false
    }
    function Find-SettingsPanel {
        $found=[Collections.Generic.List[object]]::new()
        foreach($element in [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition)){
            try{
                # Read no title until exact OS process/session ownership is proved.
                if(-not (Test-SettingsOwner $element) -or $element.Current.IsOffscreen){continue}
                $handle=$element.Current.NativeWindowHandle
                [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($handle -ne 0,'physical-settings-window-handle')
                $owned[$handle]=$element
                [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($element.Current.Name -ceq $Review.SettingsWindowName,'physical-settings-window-identity')
                $found.Add($element)
            }catch [System.Windows.Automation.ElementNotAvailableException]{}
        }
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($found.Count -le 1,'physical-settings-window-ambiguous')
        if($found.Count -eq 1){$found[0]}
    }
    function Open-SettingsControl([string]$Page,[string]$Id) {
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadIdentity(),$false,$false)
        Start-Process ('ms-settings:'+$Page)
        $deadline=[DateTime]::UtcNow.AddSeconds(15)
        do{
            $window=Find-SettingsPanel
            if($window){
                $key=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$Id)
                $controls=$window.FindAll([Windows.Automation.TreeScope]::Descendants,$key)
                if($controls.Count -eq 1 -and $controls[0].Current.IsEnabled){return @{window=$window;control=$controls[0]}}
            }
            Start-Sleep -Milliseconds 250
        }while([DateTime]::UtcNow -lt $deadline)
        throw [CairoDesktop.Testing.Physical.PhysicalGuardException]::new('physical-settings-control-identity')
    }
    # Admission proves there is no visible preexisting Settings/app surface.
    # Only a subsequently opened, exact protected OS panel becomes ours.
    [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadContext(),$true,$false)
    try{
        $display=Open-SettingsControl 'display' 'SystemSettings_Display_Scaling_ItemSizeOverride_ComboBox'
        $display.control.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        $deadline=[DateTime]::UtcNow.AddSeconds(10);$choices=@()
        do{
            $choices=@($display.window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)|Where-Object{$_.Current.ControlType -eq [Windows.Automation.ControlType]::ListItem -and $_.Current.Name -ceq $choiceName})
            if($choices.Count -eq 1){break};Start-Sleep -Milliseconds 250
        }while([DateTime]::UtcNow -lt $deadline)
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($choices.Count -eq 1,'physical-settings-scale-choice')
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadIdentity(),$false,$false)
        $choices[0].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $text=Open-SettingsControl 'easeofaccess-display' 'SystemSettings_EaseOfAccess_Experience_TextScalingDesktop_Slider'
        $range=$text.control.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($TextPercent -ge $range.Current.Minimum -and $TextPercent -le $range.Current.Maximum,'physical-settings-text-range')
        if($range.Current.Value -ne $TextPercent){
            $range.SetValue($TextPercent)
            $key=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'SystemSettings_EaseOfAccess_Experience_TextScalingDesktop_ButtonRemove')
            $deadline=[DateTime]::UtcNow.AddSeconds(10)
            do{
                $apply=$text.window.FindAll([Windows.Automation.TreeScope]::Descendants,$key)
                if($apply.Count -eq 1 -and $apply[0].Current.IsEnabled){break}
                Start-Sleep -Milliseconds 250
            }while([DateTime]::UtcNow -lt $deadline)
            [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($apply.Count -eq 1 -and $apply[0].Current.IsEnabled -and $apply[0].Current.Name -ceq $Review.SettingsApplyName,'physical-settings-text-apply-identity')
            [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadIdentity(),$false,$false)
            $apply[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        }
        $deadline=[DateTime]::UtcNow.AddSeconds(30)
        do{
            $measured=[CairoDesktop.Testing.Physical.PhysicalDesktopNative]::ReadContext()
            if($measured.Display.Dpi -eq $Dpi -and $measured.Display.TextPercent -eq $TextPercent){return}
            Start-Sleep -Milliseconds 250
        }while([DateTime]::UtcNow -lt $deadline)
        throw [CairoDesktop.Testing.Physical.PhysicalGuardException]::new('physical-settings-effective-scale')
    }finally{
        $closeFailed=$false
        foreach($window in $owned.Values){
            try{
                if(Test-SettingsOwner $window){$window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()}
            }catch [System.Windows.Automation.ElementNotAvailableException]{}catch{$closeFailed=$true}
        }
        [CairoDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require(-not $closeFailed,'physical-settings-owned-ui-close')
    }
}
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
