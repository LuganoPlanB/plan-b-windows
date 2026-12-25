# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation
function Set-ReviewedPhysicalScale {
    param($Review,[int]$Dpi,[int]$TextPercent,[Diagnostics.Process]$LiveProcess,[Collections.Generic.List[object]]$AdmissionObservations)
    [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($Review.AllowScaleChanges,'physical-scale-not-authorized')
    $percent=[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::DisplayPercent($Dpi)
    $choiceName=[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ReviewedScaleName($Review,$percent)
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
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($handle -ne 0,'physical-settings-window-handle')
                $owned[$handle]=$element
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($element.Current.Name -ceq $Review.SettingsWindowName,'physical-settings-window-identity')
                $found.Add($element)
            }catch [System.Windows.Automation.ElementNotAvailableException]{}
        }
        [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($found.Count -le 1,'physical-settings-window-ambiguous')
        if($found.Count -eq 1){$found[0]}
    }
    function Open-SettingsControl([string]$Page,[string]$Id) {
        [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::ReadIdentity(),$false,$false)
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
        throw [PlanBDesktop.Testing.Physical.PhysicalGuardException]::new('physical-settings-control-identity')
    }
    # Admission proves there is no visible preexisting Settings/app surface.
    # Only a subsequently opened, exact protected OS panel becomes ours.
    if ($LiveProcess -or $null -ne $AdmissionObservations) {
        $cleanDeadline=[DateTime]::UtcNow.AddSeconds(15);$cleanStable=0
        do {
            $liveState=if($LiveProcess){[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::ReadLiveThemeObservation($Review,$LiveProcess.Id,$LiveProcess.StartTime.ToUniversalTime().Ticks)}else{[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::ReadContext()}
            $clean=$true
            try {
                if($LiveProcess){[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateLiveConsole($Review,$liveState)}
                else{[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,$liveState,$true,$false)}
            }
            catch { if((Get-PhysicalFailureCode $_.Exception) -notin @('physical-clean-state','physical-owned-live-clean-state')){throw};$clean=$false }
            if($null -ne $AdmissionObservations -and $AdmissionObservations.Count -lt 32) {
                $AdmissionObservations.Add(@{at=[DateTime]::UtcNow.ToString('o');clean=$clean;state=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::PublicObservation($liveState)})
            }
            $cleanStable=if($clean){$cleanStable+1}else{0}
            if($cleanStable -ge 2){break}
            if([DateTime]::UtcNow -ge $cleanDeadline){throw [PlanBDesktop.Testing.Physical.PhysicalGuardException]::new('physical-clean-state')}
            Start-Sleep -Milliseconds 250
        } while($true)
    } else {
        [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::ReadContext(),$true,$false)
    }
    try{
        $display=Open-SettingsControl 'display' 'SystemSettings_Display_Scaling_ItemSizeOverride_ComboBox'
        $display.control.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        $deadline=[DateTime]::UtcNow.AddSeconds(10);$choices=@()
        do{
            $choices=@($display.window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)|Where-Object{$_.Current.ControlType -eq [Windows.Automation.ControlType]::ListItem -and $_.Current.Name -ceq $choiceName})
            if($choices.Count -eq 1){break};Start-Sleep -Milliseconds 250
        }while([DateTime]::UtcNow -lt $deadline)
        if($choices.Count -ne 1 -and $null -ne $AdmissionObservations -and $AdmissionObservations.Count -lt 32) {
            $available=[Collections.Generic.List[object]]::new();$unknown=0;$omitted=0;$complete=$false
            try {
                [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require((Test-SettingsOwner $display.window) -and
                    $display.control.Current.AutomationId -ceq 'SystemSettings_Display_Scaling_ItemSizeOverride_ComboBox','physical-settings-scale-diagnostic-owner')
                $kind=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::ListItem)
                # Only this verified combo's descendants; no other Settings
                # section, arbitrary UIA label or private context is retained.
                $options=$display.control.FindAll([Windows.Automation.TreeScope]::Descendants,$kind)
                $omitted=[Math]::Max(0,$options.Count-16)
                foreach($option in $options) {
                    if($available.Count+$unknown -ge 16){break}
                    $label=$option.Current.Name
                    $number=[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::PublicScaleChoice($label)
                    if($null -eq $number){$unknown++}else{$available.Add(@{percent=$number;recommended=$label.EndsWith(')')})}
                }
                $complete=$omitted -eq 0
            } catch { $complete=$false }
            $AdmissionObservations.Add(@{kind='scale-choice';at=[DateTime]::UtcNow.ToString('o');requestedPercent=$percent;
                scope='verified-combo-descendants';available=$available.ToArray();unknownCount=$unknown;omittedCount=$omitted;enumerationComplete=$complete})
        }
        [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($choices.Count -eq 1,'physical-settings-scale-choice')
        [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::ReadIdentity(),$false,$false)
        $choices[0].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $text=Open-SettingsControl 'easeofaccess-display' 'SystemSettings_EaseOfAccess_Experience_TextScalingDesktop_Slider'
        $range=$text.control.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
        [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($TextPercent -ge $range.Current.Minimum -and $TextPercent -le $range.Current.Maximum,'physical-settings-text-range')
        if($range.Current.Value -ne $TextPercent){
            $range.SetValue($TextPercent)
            $key=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'SystemSettings_EaseOfAccess_Experience_TextScalingDesktop_ButtonRemove')
            $deadline=[DateTime]::UtcNow.AddSeconds(10)
            do{
                $apply=$text.window.FindAll([Windows.Automation.TreeScope]::Descendants,$key)
                if($apply.Count -eq 1 -and $apply[0].Current.IsEnabled){break}
                Start-Sleep -Milliseconds 250
            }while([DateTime]::UtcNow -lt $deadline)
            [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require($apply.Count -eq 1 -and $apply[0].Current.IsEnabled -and $apply[0].Current.Name -ceq $Review.SettingsApplyName,'physical-settings-text-apply-identity')
            [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateConsole($Review,[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::ReadIdentity(),$false,$false)
            $apply[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        }
        $deadline=[DateTime]::UtcNow.AddSeconds(30)
        do{
            $measured=[PlanBDesktop.Testing.Physical.PhysicalDesktopNative]::ReadContext()
            if($measured.Display.Dpi -eq $Dpi -and $measured.Display.TextPercent -eq $TextPercent){return}
            Start-Sleep -Milliseconds 250
        }while([DateTime]::UtcNow -lt $deadline)
        throw [PlanBDesktop.Testing.Physical.PhysicalGuardException]::new('physical-settings-effective-scale')
    }finally{
        $closeFailed=$false
        foreach($window in $owned.Values){
            try{
                if(Test-SettingsOwner $window){$window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()}
            }catch [System.Windows.Automation.ElementNotAvailableException]{}catch{$closeFailed=$true}
        }
        [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Require(-not $closeFailed,'physical-settings-owned-ui-close')
    }
}

Export-ModuleMember -Function Set-ReviewedPhysicalScale
