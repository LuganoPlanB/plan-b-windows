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
    $install = Join-Path $local 'Programs/CairoShell.Dev'
    $data = Join-Path $local 'CairoShell.Dev'
    $fork = 'HKCU:\Software\CairoShell.Dev'
    $shellKey = 'Software\Microsoft\Windows NT\CurrentVersion\Winlogon'
    $runKey = 'Software\Microsoft\Windows\CurrentVersion\Run'
    if ((Test-Path $install) -or (Test-Path $data) -or (Test-Path $fork)) { throw 'Installer scenarios require a fresh development profile and install path.' }
    $results = [Collections.Generic.List[object]]::new()
    $captures = [Collections.Generic.List[object]]::new()
    $active = $null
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
        if (!$Condition) { throw "Installer scenario failed: $Name" }
        $results.Add(@{name=$Name;passed=$true;observedAt=[DateTime]::UtcNow.ToString('o')})
    }
    function RunInstaller([string]$Arguments) {
        $process = Start-Process -FilePath $Installer -ArgumentList $Arguments -PassThru
        if (!$process.WaitForExit(90000)) { throw 'Installer timed out.' }
        return $process.ExitCode
    }
    function Uninstall {
        $process = Start-Process -FilePath (Join-Path $install 'RemoveCairo.exe') -ArgumentList '/S' -PassThru
        if (!$process.WaitForExit(90000)) { throw 'Uninstaller timed out.' }
        for ($i=0;$i -lt 100;$i++) {
            if (!(Test-Path $fork) -and !(Test-Path (Join-Path $install 'CairoDesktop.exe'))) { return }
            Start-Sleep -Milliseconds 200
        }
        throw 'Uninstaller did not remove owned registration and apphost.'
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
    $originalStartup = ReadValue $runKey 'CairoShell.Dev'
    $status = 'failed'
    try {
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
        foreach ($scenario in @('absent','explorer','custom','expanded','later-change')) {
            $prior = switch ($scenario) {
                absent { @{exists=$false;value=$null;kind=$null} }
                explorer { @{exists=$true;value='explorer.exe';kind='String'} }
                expanded { @{exists=$true;value='%SystemRoot%\explorer.exe';kind='ExpandString'} }
                default { @{exists=$true;value='custom-shell.exe --user-setting';kind='String'} }
            }
            $startup = if ($scenario -eq 'absent') { @{exists=$false;value=$null;kind=$null} } else { @{exists=$true;value='previous-startup.exe';kind='String'} }
            WriteValue $shellKey 'Shell' $prior
            WriteValue $runKey 'CairoShell.Dev' $startup
            Check "$scenario install" ((RunInstaller '/S /SHELL /STARTUP') -eq 0)
            Set-Content (Join-Path $install 'unrelated-sentinel.txt') 'retain-unrelated-file'
            $owned = ReadValue $shellKey 'Shell'
            Check "$scenario shell is quoted fork path" ($owned.value -eq ('"' + (Join-Path $install 'CairoDesktop.exe') + '"'))
            if ($scenario -eq 'later-change') {
                $prior = @{exists=$true;value='user-changed-shell.exe';kind='String'}
                $startup = @{exists=$true;value='user-changed-startup.exe';kind='String'}
                WriteValue $shellKey 'Shell' $prior
                WriteValue $runKey 'CairoShell.Dev' $startup
            }
            foreach ($upgrade in 1..2) {
                Check "$scenario upgrade $upgrade" ((RunInstaller '/S /SHELL /STARTUP') -eq 0)
                $expected = if ($scenario -eq 'later-change') { $prior.value } else { $owned.value }
                Check "$scenario upgrade $upgrade respects current ownership" ((ReadValue $shellKey 'Shell').value -eq $expected)
            }
            Uninstall
            $restored = ReadValue $shellKey 'Shell'
            Check "$scenario original shell state restored" ($restored.exists -eq $prior.exists -and $restored.value -ceq $prior.value -and $restored.kind -eq $prior.kind)
            Check "$scenario startup state restored" ((ReadValue $runKey 'CairoShell.Dev').value -ceq $startup.value)
            Check "$scenario unrelated file preserved" ((Get-Content (Join-Path $install 'unrelated-sentinel.txt') -Raw).Trim() -eq 'retain-unrelated-file')
            Remove-Item -LiteralPath (Join-Path $install 'unrelated-sentinel.txt')
            Remove-Item -LiteralPath $install
        }
        # Refuse acquisition of a directory containing files before first install.
        New-Item -ItemType Directory -Path $install | Out-Null
        Set-Content (Join-Path $install 'CairoDesktop.exe') 'pre-existing-user-file'
        Check 'pre-existing package filename rejected' ((RunInstaller '/S') -ne 0)
        Check 'pre-existing content unchanged' ((Get-Content (Join-Path $install 'CairoDesktop.exe') -Raw).Trim() -eq 'pre-existing-user-file')
        Remove-Item -LiteralPath (Join-Path $install 'CairoDesktop.exe')
        Remove-Item -LiteralPath $install
        Check 'user data retained' ((Get-Content (Join-Path $data 'installer-sentinel.txt') -Raw).Trim() -eq 'retain-user-data')
        $desktop = & $Observe
        Assert-HostedDesktopObservation -Observation $desktop -RequireClearDesktop
        Capture 'recovered-desktop'
        $status = 'passed'
    } finally {
        if ($active -and !$active.HasExited) { $active.Kill(); $active.WaitForExit() }
        if (Test-Path (Join-Path $install 'RemoveCairo.exe')) { Uninstall }
        WriteValue $shellKey 'Shell' $originalShell
        WriteValue $runKey 'CairoShell.Dev' $originalStartup
        if (Test-Path (Join-Path $data 'installer-sentinel.txt')) { Remove-Item -LiteralPath (Join-Path $data 'installer-sentinel.txt'); Remove-Item -LiteralPath $data }
        @{status=$status;checks=$results.ToArray();captures=$captures.ToArray();installerHash=(Get-FileHash $Installer).Hash;logon=@{verified=$false;reason='Job session is not terminated; no reboot or logon was performed.'};differentElevationUser=@{verified=$false;reason='Requires independent guest token fixture; not inferred from same-user elevation.'}} | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $OutputDirectory 'installer.json')
    }
    if ($status -ne 'passed') { throw 'Hosted installer scenarios failed.' }
    @{status=$status;passed=$results.Count;failed=0;skipped=0;metadata='installer.json'}
}
Export-ModuleMember -Function Invoke-HostedInstaller
