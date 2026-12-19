#requires -Version 7.0
# A PowerShell child exercises the watcher pipe without launching WPF or changing Explorer.
$ErrorActionPreference = 'Stop'
$repository = Split-Path (Split-Path $PSScriptRoot)
Import-Module (Join-Path $repository 'scripts/DesktopWatch.psm1') -Force
$fixture = Join-Path $repository "artifacts/watch-fixtures/$([guid]::NewGuid().ToString('N'))"
$source = Join-Path $fixture 'Cairo Desktop/Bar'
$session = Join-Path $fixture 'output with spaces'
$state = @{ builds = 0; launches = 0; checks = 0 }
function Check($condition, $name) {
    if (!$condition) { throw "Failed: $name" }
    $state.checks++
    Write-Host "PASS $name"
}

$null = New-Item -ItemType Directory -Path "$source/obj","$source/bin",$session -Force
Set-Content "$source/Menu.xaml" 'before'
$stamp = Get-DesktopSourceStamp $fixture
Set-Content "$source/obj/generated.cs" 'ignore'
Set-Content "$source/bin/compiled.xaml" 'ignore'
Check ($stamp -ceq (Get-DesktopSourceStamp $fixture)) 'build output cannot retrigger the watcher'
Rename-Item -LiteralPath "$source/Menu.xaml" -NewName 'MenuBar.xaml'
Check ($stamp -cne (Get-DesktopSourceStamp $fixture)) 'XAML rename triggers a rebuild'
$stamp = Get-DesktopSourceStamp $fixture
Set-Content "$fixture/Directory.Build.props" 'changed'
Check ($stamp -cne (Get-DesktopSourceStamp $fixture)) 'shared project inputs trigger a rebuild'

$worker = Join-Path $fixture 'dummy.ps1'
@'
param($step)
if ($env:PLANB_DESKTOP_WATCH -ne '1' -or ![Console]::IsInputRedirected) { exit 3 }
if ($step -eq 1) {
    $stream = [Console]::OpenStandardInput()
    $read = $stream.ReadAsync([byte[]]::new(1),0,1)
    if (!$read.Wait(15000) -or $read.Result -ne 0) { exit 4 }
    Set-Content (Join-Path $PSScriptRoot 'closed') 'flushed'
}
if ($step -eq 2) { exit 75 }
exit 0
'@ | Set-Content -LiteralPath $worker

$build = {
    param($destination)
    $state.builds++
    if ($state.builds -eq 2) {
        # The correction arrives during the failed build.
        Set-Content "$source/Taskbar.cs" 'corrected during compilation'
        return $false
    }
    if ($state.builds -eq 3) {
        Check (!$state.first.HasExited) 'a broken edit leaves the previous desktop running'
    }
    if ($state.builds -gt 3) { throw 'Unexpected extra build' }
    $null = New-Item -ItemType Directory -Path $destination
    Set-Content (Join-Path $destination 'CairoDesktop.exe') 'placeholder only'
    return $true
}
$launch = {
    param($directory, $restart)
    $state.launches++
    Check ($restart -eq ($state.launches -gt 1)) "restart flag on launch $($state.launches)"
    if ($state.launches -eq 2) {
        Check (Test-Path "$fixture/closed") 'old child finished cleanup before replacement'
        Check ($directory -ne $state.directory) 'replacement gets a fresh output directory'
    }
    if ($state.launches -eq 3) {
        Check ($directory -eq $state.directory) 'application restart reuses the successful build'
    }
    $state.directory = $directory
    $info = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    foreach ($arg in '-NoProfile','-File',$worker,"$($state.launches)") { $info.ArgumentList.Add($arg) }
    $process = Start-DesktopPreview $info
    if ($state.launches -eq 1) {
        $state.first = $process
        Set-Content "$source/Taskbar.cs" 'broken'
        Set-Content "$source/MenuBar.xaml" 'another edit in the same save'
    }
    return $process
}

Invoke-DesktopWatch -Root $fixture -Session $session -Build $build -Launch $launch
Check ($state.builds -eq 3 -and $state.launches -eq 3) 'save burst coalesced, correction picked up and normal exit stops watching'
Write-Host "Desktop watcher checks passed $($state.checks)"
