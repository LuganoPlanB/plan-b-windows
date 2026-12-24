Set-StrictMode -Version Latest
function Invoke-HostedInstaller {
    param([string]$Installer,[string]$OutputDirectory,[string]$Scale,[scriptblock]$Observe,[hashtable]$HostContext,[hashtable]$Approval)
    $ErrorActionPreference = 'Stop'
    Assert-HostedDesktopContext -Context $HostContext @Approval
    if ($env:GITHUB_REPOSITORY -ne 'jaromil/cairoshell' -or $HostContext.PullRequest -ne 1) { throw 'Only the approved fork draft PR is authorized.' }
    $head = & git -C $env:GITHUB_WORKSPACE rev-parse HEAD
    if ($LASTEXITCODE -or $head -ne $Approval.ReviewedHeadSha) { throw 'Installer checkout changed.' }
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $local = [Environment]::GetFolderPath('LocalApplicationData')
    $install = Join-Path $local 'Programs/PlanB.Windows'
    $data = Join-Path $local 'PlanB.Windows'
    $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Plan-B Windows.lnk'
    $fork = 'HKCU:\Software\PlanB.Windows'
    $shellKey = 'Software\Microsoft\Windows NT\CurrentVersion\Winlogon'
    $runKey = 'Software\Microsoft\Windows\CurrentVersion\Run'
    if ((Test-Path $install) -or (Test-Path $data) -or (Test-Path $fork) -or (Test-Path $shortcut)) { throw 'Installer scenarios require a fresh development profile, shortcut and install path.' }
    $results = [Collections.Generic.List[object]]::new()
    $captures = [Collections.Generic.List[object]]::new()
    $active = $null
    $failure = $null
    $cleanupFailures = [Collections.Generic.List[object]]::new()
    $phase = 'prepare'
    $script:installerLastCheck = $null
    $alternate = @{verified=$false;reason='Not executed.'}
    function ReadValue([string]$Key,[string]$Name) {
        $keyObject = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Key)
        try {
            if (!$keyObject -or $Name -notin $keyObject.GetValueNames()) { return @{exists=$false;value=$null;kind=$null} }
            return @{exists=$true;value=$keyObject.GetValue($Name,$null,[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames);kind=$keyObject.GetValueKind($Name).ToString()}
        } finally { if ($keyObject) { $keyObject.Dispose() } }
    }
    function WriteValue([string]$Key,[string]$Name,$State) {
        $keyObject = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($Key)
        try {
            if ($State.exists) { $keyObject.SetValue($Name,$State.value,[Microsoft.Win32.RegistryValueKind]$State.kind) }
            else { $keyObject.DeleteValue($Name,$false) }
        } finally { $keyObject.Dispose() }
    }
    function Check([string]$Name,[bool]$Condition) {
        $script:installerLastCheck = $Name
        if (!$Condition) { throw "Installer scenario failed: $Name" }
        $results.Add(@{name=$Name;passed=$true;observedAt=[DateTime]::UtcNow.ToString('o')})
    }
    function RunInstaller([string]$Arguments) {
        $process = Start-Process -FilePath $Installer -ArgumentList $Arguments -PassThru
        if (!$process.WaitForExit(90000)) { throw 'Installer timed out.' }
        return $process.ExitCode
    }
    function Uninstall {
        $process = Start-Process -FilePath (Join-Path $install 'RemovePlanBWindows.exe') -ArgumentList '/S' -PassThru
        if (!$process.WaitForExit(90000)) { throw 'Uninstaller timed out.' }
        for ($i=0;$i -lt 100;$i++) {
            if (!(ReadValue 'Software\PlanB.Windows' 'Install_Dir').exists -and !(Test-Path (Join-Path $install 'CairoDesktop.exe')) -and !(Test-Path (Join-Path $install '.planb-owned.ini')) -and !(Test-Path (Join-Path $install 'RemovePlanBWindows.exe'))) { Start-Sleep -Milliseconds 200; return }
            Start-Sleep -Milliseconds 200
        }
        throw 'Uninstaller did not remove owned registration and apphost.'
    }
    function RunUninstallerInPlace {
        # _?= runs the actual worker in place, retaining its exact failure exit.
        # Used only for refused operations; successful removal uses the normal copy.
        $process = Start-Process -FilePath (Join-Path $install 'RemovePlanBWindows.exe') -ArgumentList ('/S _?=' + $install) -PassThru
        if (!$process.WaitForExit(15000)) { $process.Kill(); throw 'Refused uninstaller blocked.' }
        return $process.ExitCode
    }
    function Capture([string]$Scenario) {
        $mode = [HostedDesktopNative]::Current()
        $name = "Installer-$Scenario-$($mode.w)x$($mode.h)-$Scale.png"
        $old = [HostedDesktopNative]::SetThreadDpiAwarenessContext([IntPtr](-4))
        try {
            $bitmap = [Drawing.Bitmap]::new([int]$mode.w,[int]$mode.h)
            try {
                $graphics = [Drawing.Graphics]::FromImage($bitmap)
                try { $graphics.CopyFromScreen(0,0,0,0,$bitmap.Size,[Drawing.CopyPixelOperation]::SourceCopy) } finally { $graphics.Dispose() }
                $bitmap.Save((Join-Path $OutputDirectory $name),[Drawing.Imaging.ImageFormat]::Png)
            } finally { $bitmap.Dispose() }
        } finally { [HostedDesktopNative]::SetThreadDpiAwarenessContext($old) | Out-Null }
        $captures.Add(@{path=$name;sha256=(Get-FileHash (Join-Path $OutputDirectory $name)).Hash})
    }
    function Button([int]$PidValue,[string]$Name) {
        $windows = [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty,$PidValue))
        foreach ($window in $windows) {
            $buttons = $window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$Name))
            foreach ($button in $buttons) { if ($button.Current.IsEnabled -and !$button.Current.IsOffscreen) { return $button } }
        }
    }
    $originalShell = ReadValue $shellKey 'Shell'
    $originalStartup = ReadValue $runKey 'PlanB.Windows'
    $status = 'failed'
    try {
        $phase = 'cancel'
        New-Item -ItemType Directory -Path $data -Force | Out-Null
        Set-Content (Join-Path $data 'installer-sentinel.txt') 'retain-user-data'
        # A visible, real installer is cancelled before any installation writes.
        $active = Start-Process -FilePath $Installer -PassThru
        $cancel = $null
        for ($i=0;$i -lt 50;$i++) { $cancel = Button $active.Id 'Cancel'; if ($cancel) { break }; Start-Sleep -Milliseconds 200 }
        if (!$cancel) { throw 'Installer cancellation control unavailable.' }
        Capture 'welcome'
        $cancel.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        for ($i=0;$i -lt 30 -and !$active.HasExited;$i++) {
            $yes = Button $active.Id 'Yes'
            if ($yes) { $yes.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); break }
            Start-Sleep -Milliseconds 200
        }
        Check 'cancelled installer exits' ($active.WaitForExit(15000))
        Check 'cancelled install leaves no ownership or files' (!(Test-Path $fork) -and !(Test-Path $install))
        foreach ($scenario in @('absent','explorer','custom','expanded','later-change','case-change')) {
            $phase = $scenario
            $prior = switch ($scenario) {
                absent { @{exists=$false;value=$null;kind=$null} }
                explorer { @{exists=$true;value='explorer.exe';kind='String'} }
                expanded { @{exists=$true;value='%SystemRoot%\explorer.exe';kind='ExpandString'} }
                default { @{exists=$true;value='custom-shell.exe --user-setting';kind='String'} }
            }
            $startup = if ($scenario -eq 'absent') { @{exists=$false;value=$null;kind=$null} } else { @{exists=$true;value='previous-startup.exe';kind='String'} }
            WriteValue $shellKey 'Shell' $prior
            WriteValue $runKey 'PlanB.Windows' $startup
            Check "$scenario install" ((RunInstaller '/S /STARTUP') -eq 0)
            Set-Content (Join-Path $install 'unrelated-sentinel.txt') 'retain-unrelated-file'
            if ($scenario -eq 'custom') {
                WriteValue 'Software\PlanB.Windows' 'UserSentinel' @{exists=$true;value='retain-unrelated-registry';kind='String'}
                WriteValue 'Software\PlanB.Windows\Ownership' 'UserSentinel' @{exists=$true;value='retain-unrelated-ownership-value';kind='String'}
            }
            $ownedStartup = '"' + (Join-Path $install 'CairoDesktop.exe') + '"'
            $currentShell = ReadValue $shellKey 'Shell'
            Check "$scenario shell unchanged" ($currentShell.exists -eq $prior.exists -and $currentShell.value -ceq $prior.value -and $currentShell.kind -eq $prior.kind)
            Check "$scenario startup opt-in" ((ReadValue $runKey 'PlanB.Windows').value -ceq $ownedStartup)
            if ($scenario -in @('later-change','case-change')) {
                $changedShell = if ($scenario -eq 'case-change') { $prior.value.ToUpperInvariant() } else { 'user-changed-shell.exe' }
                $prior = @{exists=$true;value=$changedShell;kind='String'}
                $startup = @{exists=$true;value='user-changed-startup.exe';kind='String'}
                WriteValue $shellKey 'Shell' $prior
                WriteValue $runKey 'PlanB.Windows' $startup
            }
            foreach ($upgrade in 1..2) {
                Check "$scenario upgrade $upgrade" ((RunInstaller '/S /STARTUP') -eq 0)
                Check "$scenario upgrade $upgrade preserves shell" ((ReadValue $shellKey 'Shell').value -ceq $prior.value)
            }
            Uninstall
            if ($scenario -eq 'custom') {
                Check 'unrelated registry root value preserved' ((ReadValue 'Software\PlanB.Windows' 'UserSentinel').value -ceq 'retain-unrelated-registry')
                Check 'unrelated ownership registry value preserved' ((ReadValue 'Software\PlanB.Windows\Ownership' 'UserSentinel').value -ceq 'retain-unrelated-ownership-value')
                WriteValue 'Software\PlanB.Windows' 'UserSentinel' @{exists=$false}
                WriteValue 'Software\PlanB.Windows\Ownership' 'UserSentinel' @{exists=$false}
                [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey('Software\PlanB.Windows\Ownership',$false)
                [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey('Software\PlanB.Windows',$false)
            }
            $restored = ReadValue $shellKey 'Shell'
            Check "$scenario original shell state restored" ($restored.exists -eq $prior.exists -and $restored.value -ceq $prior.value -and $restored.kind -eq $prior.kind)
            Check "$scenario startup state restored" ((ReadValue $runKey 'PlanB.Windows').value -ceq $startup.value)
            Check "$scenario unrelated file preserved" ((Get-Content (Join-Path $install 'unrelated-sentinel.txt') -Raw).Trim() -eq 'retain-unrelated-file')
            Remove-Item -LiteralPath (Join-Path $install 'unrelated-sentinel.txt')
            Remove-Item -LiteralPath $install
        }
        foreach ($invalidSwitch in @('/SHELL','/SHELL=0','/SHELLish','/STARTUP=0','/STARTUPish')) {
            $phase = "invalid-switch:$invalidSwitch"
            WriteValue $shellKey 'Shell' @{exists=$true;value='explorer.exe';kind='String'}
            WriteValue $runKey 'PlanB.Windows' @{exists=$false}
            Check "$phase install" ((RunInstaller "/S $invalidSwitch") -eq 0)
            Check "$phase shell unchanged" ((ReadValue $shellKey 'Shell').value -ceq 'explorer.exe')
            Check "$phase no startup opt-in" (!(ReadValue $runKey 'PlanB.Windows').exists)
            Uninstall
        }
        foreach ($corruption in @('type','missing-previous','owned-kind','missing-owned')) {
            $phase = "metadata-$corruption"
            WriteValue $shellKey 'Shell' @{exists=$true;value='before-corruption.exe';kind='String'}
            WriteValue $runKey 'PlanB.Windows' @{exists=$true;value='before-corruption.exe';kind='String'}
            Check "$phase install" ((RunInstaller '/S /STARTUP') -eq 0)
            $ownedState = ReadValue 'Software\PlanB.Windows\Ownership' 'StartupOwned'
            switch ($corruption) {
                type { WriteValue 'Software\PlanB.Windows\Ownership' 'StartupType' @{exists=$true;value=3;kind='DWord'} }
                missing-previous { WriteValue 'Software\PlanB.Windows\Ownership' 'StartupPrevious' @{exists=$false} }
                owned-kind { WriteValue 'Software\PlanB.Windows\Ownership' 'StartupOwned' @{exists=$true;value=42;kind='DWord'} }
                missing-owned { WriteValue 'Software\PlanB.Windows\Ownership' 'StartupOwned' @{exists=$false} }
            }
            Check "$phase refuses uninstall" ((RunUninstallerInPlace) -eq 5)
            Check "$phase retains app and recovery key" ((Test-Path (Join-Path $install 'CairoDesktop.exe')) -and (ReadValue 'Software\PlanB.Windows' 'Install_Dir').exists)
            WriteValue 'Software\PlanB.Windows\Ownership' 'StartupOwned' $ownedState
            WriteValue 'Software\PlanB.Windows\Ownership' 'StartupType' @{exists=$true;value=1;kind='DWord'}
            WriteValue 'Software\PlanB.Windows\Ownership' 'StartupPrevious' @{exists=$true;value='before-corruption.exe';kind='String'}
            Uninstall
            Check "$phase retry restores startup" ((ReadValue $runKey 'PlanB.Windows').value -ceq 'before-corruption.exe')
            Check "$phase shell unchanged" ((ReadValue $shellKey 'Shell').value -ceq 'before-corruption.exe')
        }
        foreach ($denial in @('current-read','saved-read','restore-write')) {
            $phase = "registry-$denial"
            WriteValue $shellKey 'Shell' @{exists=$true;value='before-denial.exe';kind='String'}
            WriteValue $runKey 'PlanB.Windows' @{exists=$true;value='before-denial.exe';kind='String'}
            Check "$phase install" ((RunInstaller '/S /STARTUP') -eq 0)
            $target = if ($denial -eq 'saved-read') { 'Software\PlanB.Windows\Ownership' } else { $runKey }
            # Keep WRITE_DAC/READ_CONTROL on a pre-opened handle: reopening a
            # provider key after denying QueryValues can itself be denied.
            $aclHandle = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($target,[Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,([Security.AccessControl.RegistryRights]::ChangePermissions -bor [Security.AccessControl.RegistryRights]::ReadPermissions))
            if (!$aclHandle) { throw 'Registry ACL handle unavailable.' }
            $savedSddl = $aclHandle.GetAccessControl([Security.AccessControl.AccessControlSections]::Access).GetSecurityDescriptorSddlForm([Security.AccessControl.AccessControlSections]::Access)
            $deniedAcl = $aclHandle.GetAccessControl([Security.AccessControl.AccessControlSections]::Access)
            $right = if ($denial -eq 'restore-write') { [Security.AccessControl.RegistryRights]::SetValue } else { [Security.AccessControl.RegistryRights]::QueryValues }
            $deniedAcl.AddAccessRule([Security.AccessControl.RegistryAccessRule]::new([Security.Principal.WindowsIdentity]::GetCurrent().User,$right,[Security.AccessControl.AccessControlType]::Deny))
            try {
                $aclHandle.SetAccessControl($deniedAcl)
                Check "$phase refuses uninstall" ((RunUninstallerInPlace) -eq 5)
                Check "$phase retains app" (Test-Path (Join-Path $install 'CairoDesktop.exe'))
            } finally {
                try {
                    $restoreAcl = [Security.AccessControl.RegistrySecurity]::new()
                    $restoreAcl.SetSecurityDescriptorSddlForm($savedSddl,[Security.AccessControl.AccessControlSections]::Access)
                    $aclHandle.SetAccessControl($restoreAcl)
                } finally { $aclHandle.Dispose() }
            }
            Check "$phase retains recovery after ACL restored" ((ReadValue 'Software\PlanB.Windows\Ownership' 'StartupType').value -eq 1)
            Uninstall
            Check "$phase retry restores startup" ((ReadValue $runKey 'PlanB.Windows').value -ceq 'before-denial.exe')
            Check "$phase shell unchanged" ((ReadValue $shellKey 'Shell').value -ceq 'before-denial.exe')
        }
        $phase = 'running-refusal'
        $mutex = [Threading.Mutex]::new($false,'PlanB.Windows')
        try { Check 'running silent install refuses' ((RunInstaller '/S') -eq 1618); Check 'running install leaves no app' (!(Test-Path $install)) } finally { $mutex.Dispose() }
        Check 'running fixture install' ((RunInstaller '/S') -eq 0)
        $mutex = [Threading.Mutex]::new($false,'PlanB.Windows')
        try { Check 'running silent uninstall refuses' ((RunUninstallerInPlace) -eq 1618); Check 'running uninstall retains app' (Test-Path (Join-Path $install 'CairoDesktop.exe')) } finally { $mutex.Dispose() }
        Uninstall
        foreach ($unsupported in @(@{name='unsupported-kind';exists=$true;value=42;kind='DWord'},@{name='overlong';exists=$true;value=('x' * 2048);kind='String'})) {
            $phase = $unsupported.name
            WriteValue $shellKey 'Shell' @{exists=$true;value='explorer.exe';kind='String'}
            WriteValue $runKey 'PlanB.Windows' $unsupported
            Check "$phase install" ((RunInstaller '/S /STARTUP') -eq 0)
            Check "$phase shell preserved" ((ReadValue $shellKey 'Shell').value -ceq 'explorer.exe')
            Check "$phase startup preserved" ((ReadValue $runKey 'PlanB.Windows').value -ceq $unsupported.value)
            Uninstall
            Check "$phase uninstall preserves startup" ((ReadValue $runKey 'PlanB.Windows').value -ceq $unsupported.value -and (ReadValue $runKey 'PlanB.Windows').kind -eq $unsupported.kind)
        }
        foreach ($startupScenario in @('absent','existing','changed')) {
            $phase = "startup-$startupScenario"
            $startupPrior = if ($startupScenario -eq 'absent') { @{exists=$false;value=$null;kind=$null} } else { @{exists=$true;value='previous-startup.exe';kind='String'} }
            WriteValue $shellKey 'Shell' @{exists=$true;value='explorer.exe';kind='String'}
            WriteValue $runKey 'PlanB.Windows' $startupPrior
            Check "$phase install" ((RunInstaller '/S /STARTUP') -eq 0)
            $expectedStartup = '"' + (Join-Path $install 'CairoDesktop.exe') + '"'
            Check "$phase opt-in applied" ((ReadValue $runKey 'PlanB.Windows').value -ceq $expectedStartup)
            Check "$phase leaves shell unchanged" ((ReadValue $shellKey 'Shell').value -ceq 'explorer.exe')
            if ($startupScenario -eq 'changed') {
                $startupPrior = @{exists=$true;value='later-startup.exe';kind='String'}
                WriteValue $runKey 'PlanB.Windows' $startupPrior
                $expectedStartup = $startupPrior.value
            }
            foreach ($upgrade in 1..2) {
                Check "$phase upgrade $upgrade" ((RunInstaller '/S /STARTUP') -eq 0)
                Check "$phase upgrade $upgrade preserves ownership" ((ReadValue $runKey 'PlanB.Windows').value -ceq $expectedStartup)
            }
            Uninstall
            $restoredStartup = ReadValue $runKey 'PlanB.Windows'
            Check "$phase restore" ($restoredStartup.exists -eq $startupPrior.exists -and $restoredStartup.value -ceq $startupPrior.value -and $restoredStartup.kind -eq $startupPrior.kind)
        }
        $phase = 'no-opt-ins'
        WriteValue $shellKey 'Shell' @{exists=$true;value='leave-shell.exe';kind='String'}
        WriteValue $runKey 'PlanB.Windows' @{exists=$true;value='leave-startup.exe';kind='String'}
        Set-Content -LiteralPath $shortcut 'pre-existing-user-shortcut'
        Check 'no-opt-in install' ((RunInstaller '/S') -eq 0)
        Check 'no-opt-in shell unchanged' ((ReadValue $shellKey 'Shell').value -ceq 'leave-shell.exe')
        Check 'no-opt-in startup unchanged' ((ReadValue $runKey 'PlanB.Windows').value -ceq 'leave-startup.exe')
        Uninstall
        Check 'pre-existing shortcut preserved' ((Get-Content -LiteralPath $shortcut -Raw).Trim() -ceq 'pre-existing-user-shortcut')
        Remove-Item -LiteralPath $shortcut
        $phase = 'pre-existing-file'
        # Refuse acquisition of a directory containing files before first install.
        New-Item -ItemType Directory -Path $install | Out-Null
        Set-Content (Join-Path $install 'CairoDesktop.exe') 'pre-existing-user-file'
        Check 'pre-existing package filename rejected' ((RunInstaller '/S') -ne 0)
        Check 'pre-existing content unchanged' ((Get-Content (Join-Path $install 'CairoDesktop.exe') -Raw).Trim() -eq 'pre-existing-user-file')
        Remove-Item -LiteralPath (Join-Path $install 'CairoDesktop.exe')
        Remove-Item -LiteralPath $install
        Check 'user data retained' ((Get-Content (Join-Path $data 'installer-sentinel.txt') -Raw).Trim() -eq 'retain-user-data')
        $phase = 'alternate-user'
        $account = 'CairoTest' + [guid]::NewGuid().ToString('N').Substring(0,8)
        $created = $false
        $secure = $null
        try {
            $secure = ConvertTo-SecureString ('G!7a' + [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))) -AsPlainText -Force
            New-LocalUser -Name $account -Password $secure -AccountNeverExpires -PasswordNeverExpires | Out-Null
            $created = $true
            $administrators = ([Security.Principal.SecurityIdentifier]'S-1-5-32-544').Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
            Add-LocalGroupMember -Group $administrators -Member $account
            $credential = [PSCredential]::new("$env:COMPUTERNAME\$account",$secure)
            $receiptDirectory = Join-Path $OutputDirectory 'alternate'
            New-Item -ItemType Directory -Path $receiptDirectory | Out-Null
            & icacls.exe $receiptDirectory /grant "${account}:(OI)(CI)M" *> $null
            if ($LASTEXITCODE) { throw 'Alternate receipt permissions failed.' }
            $receipt = Join-Path $receiptDirectory 'receipt.json'
            $arguments = '-NoProfile -File "' + (Join-Path $PSScriptRoot 'HostedInstaller.Alternate.ps1') + '" -Installer "' + $Installer + '" -Receipt "' + $receipt + '" -OriginalSid "' + [Security.Principal.WindowsIdentity]::GetCurrent().User.Value + '"'
            $child = Start-Process -FilePath (Join-Path $PSHOME 'pwsh.exe') -Credential $credential -LoadUserProfile -ArgumentList $arguments -PassThru
            if (!$child.WaitForExit(45000)) { $child.Kill(); throw 'Alternate fixture timed out.' }
            if ($child.ExitCode -ne 0 -or !(Test-Path $receipt)) { throw 'Alternate fixture did not produce evidence.' }
            $observation = Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json
            Check 'alternate token differs' $observation.differentToken
            Check 'different user installer refused before writes' ($observation.exit -eq 5 -and !$observation.ownedDirectoryCreated)
            Check 'different user preserves current shell' ((ReadValue $shellKey 'Shell').value -ceq 'leave-shell.exe')
            Check 'different user preserves data' ((Get-Content (Join-Path $data 'installer-sentinel.txt') -Raw).Trim() -eq 'retain-user-data')
            $alternate = @{verified=$true;receipt='alternate/receipt.json';method='Start-Process -Credential with a temporary local administrator; token differs from interactive user; no elevation prompt or session change'}
        } catch {
            $nativeError = $null
            $exception = $_.Exception
            while ($exception) {
                if ($exception -is [ComponentModel.Win32Exception]) { $nativeError = $exception.NativeErrorCode; break }
                $exception = $exception.InnerException
            }
            $alternate = @{verified=$false;reason='Windows alternate-user fixture unavailable or failed';errorType=$_.Exception.GetType().Name;hresult=$_.Exception.HResult;nativeError=$nativeError;line=$_.InvocationInfo.ScriptLineNumber}
            throw
        } finally {
            if ($created) { Remove-LocalUser -Name $account }
            if ($secure) { $secure.Dispose() }
        }
        $desktop = & $Observe
        Assert-HostedDesktopObservation -Observation $desktop -RequireClearDesktop
        Capture 'recovered-desktop'
        $status = 'passed'
    } catch {
        $failure = @{phase=$phase;check=$script:installerLastCheck;line=$_.InvocationInfo.ScriptLineNumber;errorType=$_.Exception.GetType().Name}
        throw
    } finally {
        foreach ($cleanup in @(
            @{name='process';action={if ($active -and !$active.HasExited) { $active.Kill(); $active.WaitForExit() }}},
            @{name='shell';action={WriteValue $shellKey 'Shell' $originalShell}},
            @{name='uninstall';action={if (Test-Path (Join-Path $install 'RemovePlanBWindows.exe')) { Uninstall }}},
            @{name='startup';action={WriteValue $runKey 'PlanB.Windows' $originalStartup}},
            @{name='registry-sentinels';action={
                foreach ($entry in @(@('Software\PlanB.Windows\Ownership','retain-unrelated-ownership-value'),@('Software\PlanB.Windows','retain-unrelated-registry'))) {
                    $keyObject = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($entry[0],$true)
                    if (!$keyObject) { continue }
                    $empty = $false
                    try {
                        if ($keyObject.GetValue('UserSentinel') -ceq $entry[1]) { $keyObject.DeleteValue('UserSentinel') }
                        $empty = $keyObject.ValueCount -eq 0 -and $keyObject.SubKeyCount -eq 0
                    } finally { $keyObject.Dispose() }
                    if ($empty) { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($entry[0],$false) }
                }
            }},
            @{name='data';action={if (Test-Path (Join-Path $data 'installer-sentinel.txt')) { Remove-Item -LiteralPath (Join-Path $data 'installer-sentinel.txt'); Remove-Item -LiteralPath $data }}}
        )) {
            try { & $cleanup.action } catch { $cleanupFailures.Add(@{phase=$cleanup.name;line=$_.InvocationInfo.ScriptLineNumber;errorType=$_.Exception.GetType().Name});$status='failed' }
        }
        @{status=$status;failure=$failure;cleanupFailures=$cleanupFailures.ToArray();checks=$results.ToArray();captures=$captures.ToArray();installerHash=(Get-FileHash $Installer).Hash;logon=@{verified=$false;reason='Job session is not terminated; no reboot or logon was performed.'};differentElevationUser=$alternate} | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $OutputDirectory 'installer.json')
    }
    if ($status -ne 'passed') { throw 'Hosted installer scenarios failed.' }
    @{status=$status;passed=$results.Count;failed=0;skipped=0;metadata='installer.json'}
}
Export-ModuleMember -Function Invoke-HostedInstaller
