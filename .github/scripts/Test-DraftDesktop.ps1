#requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('Create','Verify')][string]$Phase)
$ErrorActionPreference='Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
    $env:GITHUB_REPOSITORY -ne 'jaromil/cairoshell' -or $env:GITHUB_EVENT_NAME -ne 'pull_request' -or
    $env:GITHUB_HEAD_REF -ne 'ci/readiness-windows-20261216' -or $env:GITHUB_RUN_ID -notmatch '^\d+$') {
    throw 'This diagnostic only runs on the hosted fork draft.'
}
$pr = Get-Content -LiteralPath $env:GITHUB_EVENT_PATH -Raw | ConvertFrom-Json
if (!$pr.pull_request.draft -or $pr.pull_request.number -ne 1 -or $pr.pull_request.head.repo.full_name -ne $env:GITHUB_REPOSITORY) {
    throw 'Unexpected PR context.'
}
$marker=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) "CairoDraft-$env:GITHUB_RUN_ID.marker"
if(Test-Path -LiteralPath $marker){throw 'A marker was already present on a fresh machine.'}
if ($Phase -eq 'Create') {
    $s=[IO.File]::Open($marker,[IO.FileMode]::CreateNew)
    try { $s.WriteByte(1) } finally { $s.Dispose() }
    if ((Get-Item -LiteralPath $marker).Length -ne 1) { throw 'Missing marker.' }
    'Created a one-byte marker in the disposable profile.'
} else {
    'Verified that a second hosted job has no marker from its predecessor.'
}
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class DraftDisplay {
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  public struct Mode {
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string name;
    public ushort spec, driver, size, pad;
    public uint fields;
    public int x, y;
    public uint orientation, fixedOutput;
    public short color, duplex, yResolution, tt, collate;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string form;
    public ushort logPixels;
    public uint bpp, w, h, flags, hz, method, intent, media, dither, reserved1, reserved2, panningW, panningH;
  }
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplaySettings(string dev,int i,ref Mode mode);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int ChangeDisplaySettings(ref Mode mode,uint flags);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls,string title);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
  [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
  [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int what);
  public static Mode Get(int i) {
    Mode m=new Mode(); m.size=(ushort)Marshal.SizeOf(typeof(Mode));
    if (!EnumDisplaySettings(null,i,ref m)) throw new InvalidOperationException("Cannot read current physical display");
    return m;
  }
  public static string[] Sizes() {
    var sizes=new HashSet<string>();
    Mode m=new Mode(); m.size=(ushort)Marshal.SizeOf(typeof(Mode));
    for(int i=0;i<10000&&EnumDisplaySettings(null,i,ref m);i++) sizes.Add(m.w+"x"+m.h);
    return new List<string>(sizes).ToArray();
  }
  public static int Check(uint w,uint h) {
    Mode m=Get(-1);
    m.w=w; m.h=h; m.fields=0x180000;
    return ChangeDisplaySettings(ref m,2); // CDS_TEST only
  }
}
'@
$session=[Diagnostics.Process]::GetCurrentProcess().SessionId
$bar=[DraftDisplay]::FindWindow('Shell_TrayWnd',$null)
$physical=[DraftDisplay]::Get(-1)
$scaleKey=Get-Item -LiteralPath 'HKCU:\Software\Microsoft\Accessibility' -ErrorAction SilentlyContinue
$scale=if ($null -ne $scaleKey) { $scaleKey.GetValue('TextScaleFactor') }
$effectiveText = & powershell.exe -NoProfile -NonInteractive -Command '$ErrorActionPreference="Stop"; $ui=[Windows.UI.ViewManagement.UISettings,Windows.UI.ViewManagement,ContentType=WindowsRuntime]::new(); [int]($ui.TextScaleFactor * 100)'
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine effective Windows text scale.' }
$result=[ordered]@{
    phase=$Phase; os=[Environment]::OSVersion.Version.ToString()
    arch=[Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
    interactive=[Environment]::UserInteractive; nonzeroSession=($session -gt 0)
    remoteSession=([DraftDisplay]::GetSystemMetrics(0x1000) -ne 0)
    explorerInSession=(@(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session).Count -gt 0)
    desktopShell=([DraftDisplay]::GetShellWindow() -ne [IntPtr]::Zero)
    taskbarVisible=[DraftDisplay]::IsWindowVisible($bar)
    taskbarDpi=[DraftDisplay]::GetDpiForWindow($bar); systemDpi=[DraftDisplay]::GetDpiForSystem()
    effectiveTextScale=[int]$effectiveText; textScaleSetting=$scale; monitors=[Windows.Forms.Screen]::AllScreens.Count
    current="$($physical.w)x$($physical.h)"; modes=[DraftDisplay]::Sizes()
    test1366=[DraftDisplay]::Check(1366,768); test1920=[DraftDisplay]::Check(1920,1080)
}
Write-Output ('DesktopEvidence ' + ($result | ConvertTo-Json -Compress))
if (!$result.interactive -or !$result.nonzeroSession -or !$result.explorerInSession -or !$result.desktopShell -or !$result.taskbarVisible) {
    throw 'No active Explorer desktop with a visible taskbar.'
}

if ($Phase -eq 'Create') {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    function Get-SettingsSurface {
        $top=[Windows.Automation.AutomationElement]::RootElement
        $windows=$top.FindAll([Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition)
        foreach($w in $windows) {
            try {
                if ($w.Current.Name -ne 'Settings') { continue }
                $process=(Get-Process -Id $w.Current.ProcessId -ErrorAction Stop).ProcessName
                if ($process -in @('SystemSettings','ApplicationFrameHost')) { return $w }
            } catch { continue }
        }
    }
    function Get-SafeChoice([Windows.Automation.AutomationElement]$Item) {
        $name=$Item.Current.Name
        if ($name -match '^\s*\d{2,3}\s*%(?:\s*\(Recommended\))?\s*$') { return $name }
        if ($name -match '^\s*(Apply|Save|Scale|Change the size of text, apps, and other items|Text size|Make text bigger|Display resolution|Make everything bigger)\s*$') { return $name }
        return ''
    }
    function Read-SettingsInventory([string]$Page,$Window) {
        $entries=@()
        foreach($e in $Window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)) {
            try {
                $type=$e.Current.ControlType.ProgrammaticName.Replace('ControlType.','')
                $id=$e.Current.AutomationId
                $label=Get-SafeChoice $e
                if ($type -notin 'ComboBox','Slider','Button','Hyperlink','ListItem','Thumb','Custom','Edit','Text') { continue }
                if ($id -notmatch 'Scale|TextSize|TextScale|Dpi|Apply|Save|Resolution|Magnification|FontSize|MakeTextBigger' -and
                    $type -notin 'ComboBox','Slider' -and !$label) { continue }
                if ($id -notmatch '^[A-Za-z0-9_.:-]{0,145}$') { continue }
                $pats=@($e.GetSupportedPatterns() | ForEach-Object { $_.ProgrammaticName.Replace('PatternIdentifiers.Pattern','').Replace('Pattern','') })
                $entry=[ordered]@{id=$id;type=$type;label=$label;enabled=$e.Current.IsEnabled;offscreen=$e.Current.IsOffscreen;patterns=$pats}
                if ($pats -contains 'RangeValue') {
                    $range=$e.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).Current
                    $entry.range=@($range.Minimum,$range.Maximum,$range.Value,$range.SmallChange)
                }
                if ($pats -contains 'Selection') {
                    $sel=$e.GetCurrentPattern([Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                    $entry.selection=@($sel | ForEach-Object { Get-SafeChoice $_ } | Where-Object { $_ })
                }
                if ($type -eq 'ComboBox' -and ($id -match 'Scale|Dpi|Magnification|MakeEverything' -or ($entry.selection -join '') -match '%') -and
                    $entry.enabled -and $pats -contains 'ExpandCollapse') {
                    $expand=$e.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
                    try {
                        $expand.Expand()
                        Start-Sleep -Milliseconds 400
                        $items=$Window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
                        $entry.percentChoices=@($items | ForEach-Object { Get-SafeChoice $_ } | Where-Object {$_ -match '%'} | Sort-Object -Unique)
                    } finally { $expand.Collapse() }
                }
                $entries+=[pscustomobject]$entry
            } catch {
                if ($id -match '^[A-Za-z0-9_.:-]{1,145}$' -and $id -match 'Scale|Dpi|Apply|Resolution|TextSize') {
                    $entries+=[pscustomobject]@{id=$id;error=$_.Exception.GetType().Name}
                }
            }
        }
        return $entries
    }
    foreach ($page in 'display','easeofaccess-display') {
        Start-Process -FilePath ("ms-settings:"+$page) -WindowStyle Hidden
        $found=@()
        for($i=0;$i -lt 8;$i++) {
            Start-Sleep -Seconds 2
            $window=Get-SettingsSurface
            if (!$window) {continue}
            $found=@(Read-SettingsInventory $page $window)
            if (($page -eq 'display' -and $found.type -contains 'ComboBox') -or
                ($page -ne 'display' -and $found.type -contains 'Slider')) {break}
        }
        Write-Output "SettingsPage $page count=$($found.Count)"
        foreach ($row in ($found | Select-Object -First 38)) {
            Write-Output ('Setting ' + $page + ' ' + ($row | ConvertTo-Json -Compress -Depth 5))
        }
    }
    $window=Get-SettingsSurface
    if ($window) {
        $p=$window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern)
        $p.Close()
    }
}
