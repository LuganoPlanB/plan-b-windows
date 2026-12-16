#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Low','High')][string]$Scale,
    [Parameter(Mandatory)][ValidateSet('Create','Verify')][string]$Phase,
    [Parameter(Mandatory)][string]$TrustedRepository,
    [Parameter(Mandatory)][string]$ReviewedHeadSha,
    [Parameter(Mandatory)][int]$ApprovedPullRequest,
    [Parameter(Mandatory)][string]$ApprovedHeadRef,
    [Parameter(Mandatory)][string]$ApprovedBaseRef,
    [switch]$ReviewedSystemTest,
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $env:GITHUB_WORKSPACE 'scripts/HostedDesktop.Contract.psm1') -Force
# This check precedes native calls, Settings, markers, captures and profile changes.
if (-not $ReviewedSystemTest -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'System actions require explicit review and an ephemeral GitHub-hosted Windows job.'
}
if (-not (Get-Command git -ErrorAction SilentlyContinue) -or -not (Test-Path -LiteralPath $env:GITHUB_EVENT_PATH -PathType Leaf)) { throw 'Hosted job tools or event payload missing.' }
try { $event = Get-Content -LiteralPath $env:GITHUB_EVENT_PATH -Raw | ConvertFrom-Json } catch { throw 'Invalid hosted event payload.' }
$head = & git -C $env:GITHUB_WORKSPACE rev-parse HEAD
if ($LASTEXITCODE) { throw 'Cannot verify checked-out head.' }
$context = @{
    Windows = ([Environment]::OSVersion.Platform -eq 'Win32NT'); Actions = $env:GITHUB_ACTIONS
    RunnerEnvironment = $env:RUNNER_ENVIRONMENT; RunnerOS = $env:RUNNER_OS; Repository = $env:GITHUB_REPOSITORY
    HeadRepository = $event.pull_request.head.repo.full_name; BaseRepository = $event.pull_request.base.repo.full_name
    PullRequest = $event.pull_request.number; HeadRef = $event.pull_request.head.ref; BaseRef = $event.pull_request.base.ref
    EventName = $env:GITHUB_EVENT_NAME; Draft = $event.pull_request.draft; HeadSha = $event.pull_request.head.sha
    CheckoutSha = $head; RunId = $env:GITHUB_RUN_ID; RunAttempt = $env:GITHUB_RUN_ATTEMPT; Job = $env:GITHUB_JOB
    ImageOS = $env:ImageOS; ImageVersion = $env:ImageVersion
    RunnerArchitecture=$env:RUNNER_ARCH; ProcessArchitecture=[Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
    ToolsReady = $true
}
Assert-HostedDesktopContext -Context $context -TrustedRepository $TrustedRepository -ReviewedHeadSha $ReviewedHeadSha -ApprovedPullRequest $ApprovedPullRequest -ApprovedHeadRef $ApprovedHeadRef -ApprovedBaseRef $ApprovedBaseRef -ReviewedSystemTest:$ReviewedSystemTest
$winPs = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
if (-not (Test-Path -LiteralPath $winPs -PathType Leaf)) { throw 'Windows PowerShell is required for effective WinRT text measurement.' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $env:GITHUB_WORKSPACE "artifacts/hosted-desktop/$Scale-$Phase" }
$OutputDirectory = Assert-HostedOutputPath -Workspace $env:GITHUB_WORKSPACE -OutputDirectory $OutputDirectory
if (-not ('HostedDesktopNative' -as [type])) { Add-Type -Path (Join-Path $env:GITHUB_WORKSPACE 'scripts/HostedDesktop.Native.cs') }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms

function Get-DesktopObservation {
    $session = [Diagnostics.Process]::GetCurrentProcess().SessionId
    $bar = [HostedDesktopNative]::FindWindow('Shell_TrayWnd', $null)
    $mode = [HostedDesktopNative]::Current()
    $text = & $winPs -NoProfile -NonInteractive -Command '$ErrorActionPreference="Stop";$ProgressPreference="SilentlyContinue";$ui=[Windows.UI.ViewManagement.UISettings,Windows.UI.ViewManagement,ContentType=WindowsRuntime]::new();[int]($ui.TextScaleFactor*100)'
    if ($LASTEXITCODE -ne 0 -or ($text -join '') -notmatch '^\d+$') { throw 'Effective Windows text scale unavailable.' }
    [pscustomobject]@{
        at = [DateTime]::UtcNow.ToString('o'); width = $mode.w; height = $mode.h
        displayDpi = [HostedDesktopNative]::GetDpiForWindow($bar); textPercent = [int]($text -join '')
        interactive = [Environment]::UserInteractive; nonzeroSession = ($session -gt 0)
        remoteSession = ([HostedDesktopNative]::GetSystemMetrics(0x1000) -ne 0)
        explorer = (@(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session).Count -gt 0)
        shell = ([HostedDesktopNative]::GetShellWindow() -ne [IntPtr]::Zero)
        taskbarVisible = [HostedDesktopNative]::IsWindowVisible($bar); taskbarUnoccluded = [HostedDesktopNative]::TaskbarUnoccluded(); desktopUnoccluded = [HostedDesktopNative]::DesktopUnoccluded(); monitors = [HostedDesktopNative]::GetSystemMetrics(80)
    }
}
$before=Get-DesktopObservation
Assert-HostedDesktopObservation $before
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class DraftTop {
    [StructLayout(LayoutKind.Sequential)] public struct Pt { public int x, y; }
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Pt point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    public static IntPtr At(int x,int y) { return GetAncestor(WindowFromPoint(new Pt { x=x,y=y }),2); }
    public static string Class(IntPtr hit) {
        StringBuilder c=new StringBuilder(80);
        if(GetClassName(hit,c,c.Capacity)==0) return "none";
        return c.ToString();
    }
}
'@
$expected='Windows created a temporary paging file on your computer because of a problem that occurred with your paging file configuration when you started your computer. The total paging file size for all disk drives may be somewhat larger than the size you specified.'
function Measure-Surface {
    $data = @{}
    foreach ($x in 1,4,7) { foreach ($y in 1,4,7) {
        $hwnd=[DraftTop]::At([int]($before.width*$x/8),[int]($before.height*$y/8))
        if (-not $data.ContainsKey($hwnd)) {
            $cls=[DraftTop]::Class($hwnd)
            $row=[ordered]@{class=if($cls -match '^([A-Za-z0-9_.#-]{1,48})$'){$cls}else{'other'}; locations=@()}
            if ($cls -eq '#32770') {
                $target=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
                if ($target.Current.Name -eq 'System Properties') {
                    $p=Get-Process -Id $target.Current.ProcessId
                    $row.systemProperties=$true
                    $row.process=if ($p.ProcessName -match '^[A-Za-z0-9_.-]{1,40}$') { $p.ProcessName } else { 'other' }
                    $row.system32=[IO.Path]::GetDirectoryName($p.Path) -eq (Join-Path $env:SystemRoot 'System32')
                    $row.captionId=$target.Current.AutomationId -match '^\d{1,6}$'
                    $children=$target.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
                    $row.items=@(foreach ($item in $children) {
                        $kind=$item.Current.ControlType.ProgrammaticName.Split('.')[-1]
                        $label=($item.Current.Name -replace '\s+',' ').Trim()
                        $aid=$item.Current.AutomationId
                        $match=if ($label -ceq $expected) {'exactMessage'} elseif ($label -ceq 'OK') {'OK'} elseif ($label -eq 'System Properties') {'caption'} elseif ($label -match '^Windows created a temporary paging file on your computer' -and $label -match '^[A-Za-z0-9 ,.]{100,340}$') {'pagingNotice'} else {'other'}
                        [pscustomobject]@{kind=$kind;id=if($aid -match '^[a-zA-Z0-9_-]{1,24}$'){$aid}else{'other'};match=$match;enabled=$item.Current.IsEnabled;invoke=[bool]($item.GetSupportedPatterns() -contains [Windows.Automation.InvokePattern]::Pattern)}
                    })
                }
            }
            $data[$hwnd]=$row
        }
        $data[$hwnd].locations+=("$x,$y")
    } }
    Write-Output ('SurfaceInspection '+(ConvertTo-Json -InputObject @($data.Values) -Compress -Depth 6))
}
$shell=New-Object -ComObject Shell.Application
try {
    $shell.MinimizeAll()
    Start-Sleep -Seconds 2
    Measure-Surface
    Start-Sleep -Seconds 6
    Measure-Surface
    $current = Get-DesktopObservation
    Assert-HostedDesktopObservation $current -RequireClearDesktop
    if ($current.displayDpi -ne 96 -or $current.textPercent -ne 100) { throw 'Fresh desktop at 96 DPI and 100 percent text required.' }
    Write-Host 'Clean desktop at the start of the job. The main test will verify the desktop again before any changes.'
} finally { $shell.UndoMinimizeAll() }
