#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$NsisPath,
    [switch]$Disposable
)
$ErrorActionPreference = 'Stop'
if (!$Disposable -or ![OperatingSystem]::IsWindows()) { throw 'Use an explicitly disposable native Windows account with -Disposable.' }
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run with a standard-user token.' }
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class CompanionLoginFixture {
 [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
 [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] public static extern uint GetShortPathName(string path, System.Text.StringBuilder result, uint length);
}
'@
if ([Diagnostics.Process]::GetCurrentProcess().SessionId -ne [CompanionLoginFixture]::WTSGetActiveConsoleSessionId()) { throw 'Run in the disposable account active console, not SSH/session zero.' }
$root = Split-Path (Split-Path $PSScriptRoot)
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Use a new empty evidence directory.' }
New-Item -ItemType Directory -Path $output | Out-Null
$id = 'PlanB.CompanionLogin.Tests.' + [Guid]::NewGuid().ToString('N')
$install = Join-Path $output 'fixture installation, semi;colon'
New-Item -ItemType Directory -Path $install | Out-Null
Set-Content -LiteralPath (Join-Path $install 'PlanBDesktop.exe') -Value 'Never executed: guard target fixture.'
$shellKey = 'Software\Microsoft\Windows NT\CurrentVersion\Winlogon'
$runKey = 'Software\Microsoft\Windows\CurrentVersion\Run'
$ownership = "Software\$id\Ownership"
$results = [Collections.Generic.List[object]]::new()
$failure = $null
function ReadValue([string]$Key,[string]$Name) {
    $k = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Key)
    try {
        if (!$k -or $Name -notin $k.GetValueNames()) { return @{exists=$false} }
        @{exists=$true;kind=$k.GetValueKind($Name).ToString();value=$k.GetValue($Name,$null,[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)}
    } finally { if ($k) { $k.Dispose() } }
}
function WriteValue([string]$Key,[string]$Name,$State) {
    $k = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($Key)
    try {
        if ($State.exists) { $k.SetValue($Name,$State.value,[Microsoft.Win32.RegistryValueKind]$State.kind) }
        else { $k.DeleteValue($Name,$false) }
    } finally { $k.Dispose() }
}
function Same($A,$B) { ($A | ConvertTo-Json -Compress) -ceq ($B | ConvertTo-Json -Compress) }
function Check([string]$Name,[bool]$Condition) {
    $results.Add(@{name=$Name;passed=$Condition;observedAt=[DateTime]::UtcNow.ToString('o')})
    if (!$Condition) { throw "Companion login fixture failed: $Name" }
}
function Run([string]$Flavor) {
    $p = Start-Process -FilePath (Join-Path $output "$Flavor.exe") -ArgumentList '/S' -PassThru
    if (!$p.WaitForExit(15000)) { $p.Kill(); throw "Owned fixture $Flavor timed out." }
    $p.ExitCode
}
function RemoveNewEmptyKey([string]$Key,[bool]$Existed) {
    if ($Existed) { return }
    $k = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Key)
    try { $empty = $k -and $k.GetValueNames().Count -eq 0 -and $k.GetSubKeyNames().Count -eq 0 }
    finally { if ($k) { $k.Dispose() } }
    if ($empty) { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($Key,$false) }
}
$shellObject = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($shellKey)
$shellKeyExisted = $null -ne $shellObject
if ($shellObject) { $shellObject.Dispose() }
$runObject = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($runKey)
$runKeyExisted = $null -ne $runObject
if ($runObject) { $runObject.Dispose() }
$originalShell = ReadValue $shellKey 'Shell'
$originalRun = ReadValue $runKey $id
$originalEnv = $env:PLANB_LOGIN_FIXTURE_TARGET
@{shell=$originalShell;run=$originalRun;shellKeyExisted=$shellKeyExisted;runKeyExisted=$runKeyExisted} | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $output 'registry-before.json')
try {
    foreach ($flavor in 'guard','acquire','restore') {
        $operation = switch ($flavor) {
            acquire { '!insertmacro AcquireValue "Startup" "Software\Microsoft\Windows\CurrentVersion\Run" "${FORK_ID}"' }
            restore { '!insertmacro RestoreValue "Startup" "Software\Microsoft\Windows\CurrentVersion\Run" "${FORK_ID}"' }
            default { '' }
        }
        $source = @"
Unicode True
Name "Companion login regression fixture"
OutFile "$output\$flavor.exe"
InstallDir "$install"
RequestExecutionLevel user
!define FORK_ID "$id"
!define FORK_DISPLAY_NAME "Companion login fixture"
!include "LogicLib.nsh"
!include "$root\Installer\Ownership.nsh"
Function .onInit
  SetRegView 64
  !insertmacro RequireCompanionLogin
FunctionEnd
Section
  !insertmacro RequireCompanionLogin
  $operation
SectionEnd
"@
        $file = Join-Path $output "$flavor.nsi"
        $source | Set-Content -LiteralPath $file -Encoding utf8
        & $NsisPath /V2 $file *> (Join-Path $output "$flavor-compile.log")
        Check "$flavor compiles" ($LASTEXITCODE -eq 0)
    }
    $env:PLANB_LOGIN_FIXTURE_TARGET = $install
    $short = [Text.StringBuilder]::new(2048)
    if (![CompanionLoginFixture]::GetShortPathName((Join-Path $install 'PlanBDesktop.exe'),$short,2048)) { throw 'Short path query failed.' }
    $cases = @(
        @{name='absent';state=@{exists=$false};exit=0},
        @{name='Explorer';state=@{exists=$true;kind='String';value='explorer.exe'};exit=0},
        @{name='third party';state=@{exists=$true;kind='String';value='"C:\Other, Shell; foreign\shell.exe" --user'};exit=0},
        @{name='owned target';state=@{exists=$true;kind='String';value=(Join-Path $install 'PlanBDesktop.exe')};exit=5},
        @{name='quoted arguments';state=@{exists=$true;kind='String';value=('"' + $install + '\PlanBDesktop.exe" /shell=true')};exit=5},
        @{name='compound';state=@{exists=$true;kind='String';value=('explorer.exe, "' + $install + '\PlanBDesktop.exe"')};exit=5},
        @{name='slash and case';state=@{exists=$true;kind='String';value=($install + '\PlanBDesktop.exe').Replace('\','/').ToUpperInvariant()};exit=5},
        @{name='expanded';state=@{exists=$true;kind='ExpandString';value='"%PLANB_LOGIN_FIXTURE_TARGET%\PlanBDesktop.exe"'};exit=5},
        @{name='short path';state=@{exists=$true;kind='String';value=$short.ToString()};exit=5},
        @{name='dot segment';state=@{exists=$true;kind='String';value=('"' + (Split-Path $install) + '\.\' + (Split-Path $install -Leaf) + '\PlanBDesktop.exe"')};exit=5},
        @{name='parent segment';state=@{exists=$true;kind='String';value=('"' + (Split-Path $install) + '\unused\..\' + (Split-Path $install -Leaf) + '\PlanBDesktop.exe"')};exit=5},
        @{name='repeated separators';state=@{exists=$true;kind='String';value=('"' + $install.Replace('\','\\') + '\\PlanBDesktop.exe"')};exit=5},
        @{name='compound normalized';state=@{exists=$true;kind='String';value=('explorer.exe, "' + (Split-Path $install) + '\unused\..\.\' + (Split-Path $install -Leaf) + '\PlanBDesktop.exe" /argument')};exit=5},
        @{name='expanded normalized';state=@{exists=$true;kind='ExpandString';value='"%PLANB_LOGIN_FIXTURE_TARGET%\..\fixture installation, semi;colon\PlanBDesktop.exe"'};exit=5},
        @{name='unrelated dot segment';state=@{exists=$true;kind='String';value='"C:\Other, Shell; foreign\.\shell.exe" --user'};exit=0},
        @{name='unrelated parent segment';state=@{exists=$true;kind='String';value='"C:\Other, Shell; foreign\child\..\shell.exe" --user'};exit=0},
        @{name='unrelated repeated separators';state=@{exists=$true;kind='String';value='"C:\\Other, Shell; foreign\\shell.exe" --user'};exit=0},
        @{name='unsupported';state=@{exists=$true;kind='Binary';value=[byte[]](1,2,3)};exit=5},
        @{name='oversized';state=@{exists=$true;kind='String';value=('x' * 2048)};exit=5}
    )
    foreach ($case in $cases) {
        WriteValue $shellKey 'Shell' $case.state
        Check "$($case.name) exit" ((Run guard) -eq $case.exit)
        Check "$($case.name) shell unchanged" (Same (ReadValue $shellKey 'Shell') $case.state)
        Check "$($case.name) startup unchanged" (Same (ReadValue $runKey $id) $originalRun)
    }
    Remove-Item -LiteralPath (Join-Path $install 'PlanBDesktop.exe')
    $stale = @{exists=$true;kind='String';value=('"' + $install + '\PlanBDesktop.exe"')}
    WriteValue $shellKey 'Shell' $stale
    Check 'stale missing target blocked' ((Run guard) -eq 5)
    Check 'stale shell unchanged' (Same (ReadValue $shellKey 'Shell') $stale)
    WriteValue $shellKey 'Shell' @{exists=$true;kind='String';value=$short.ToString()}
    Check 'stale short target blocked' ((Run guard) -eq 5)
    $explorer = @{exists=$true;kind='String';value='explorer.exe'}
    WriteValue $shellKey 'Shell' $explorer
    foreach ($name in 'ShellOwned','ShellType','ShellPrevious') {
        WriteValue $ownership $name @{exists=$true;kind='DWord';value=42}
        Check "$name legacy metadata blocks" ((Run guard) -eq 5)
        Check "$name metadata preserved" ((ReadValue $ownership $name).value -eq 42)
        WriteValue $ownership $name @{exists=$false}
    }
    foreach ($prior in @(@{exists=$false},@{exists=$true;kind='String';value='other.exe'},@{exists=$true;kind='ExpandString';value='%TEMP%\other.exe'})) {
        WriteValue $runKey $id $prior
        Check 'startup acquire' ((Run acquire) -eq 0)
        Check 'startup points to installed app' ((ReadValue $runKey $id).value -ceq ('"' + $install + '\PlanBDesktop.exe"'))
        Check 'startup restore' ((Run restore) -eq 0)
        Check 'startup original restored' (Same (ReadValue $runKey $id) $prior)
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree("Software\$id",$false)
    }
    WriteValue $runKey $id @{exists=$false}
    Check 'changed startup initial acquire' ((Run acquire) -eq 0)
    $changed = @{exists=$true;kind='String';value='user-changed.exe'}
    WriteValue $runKey $id $changed
    Check 'changed startup repeated acquire' ((Run acquire) -eq 0)
    Check 'changed startup restore' ((Run restore) -eq 0)
    Check 'changed startup preserved' (Same (ReadValue $runKey $id) $changed)
    Check 'startup leaves Explorer unchanged' (Same (ReadValue $shellKey 'Shell') $explorer)
} catch { $failure = $_; throw }
finally {
    $cleanup = [Collections.Generic.List[string]]::new()
    try { WriteValue $shellKey 'Shell' $originalShell; if (!(Same (ReadValue $shellKey 'Shell') $originalShell)) { throw 'Shell restore mismatch' }; RemoveNewEmptyKey $shellKey $shellKeyExisted } catch { $cleanup.Add($_.Exception.Message) }
    try { WriteValue $runKey $id $originalRun; if (!(Same (ReadValue $runKey $id) $originalRun)) { throw 'Run restore mismatch' }; RemoveNewEmptyKey $runKey $runKeyExisted } catch { $cleanup.Add($_.Exception.Message) }
    try { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree("Software\$id",$false) } catch { $cleanup.Add($_.Exception.Message) }
    $env:PLANB_LOGIN_FIXTURE_TARGET = $originalEnv
    @{checks=$results;passed=@($results | Where-Object passed).Count;failed=@($results | Where-Object { !$_.passed }).Count;failure=if($failure){$failure.Exception.Message}else{$null};cleanupFailures=$cleanup.ToArray();observedAt=[DateTime]::UtcNow.ToString('o')} | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $output 'checks.json')
    if ($cleanup.Count) { throw ('Registry cleanup failed: ' + ($cleanup -join '; ')) }
}
Write-Host "Companion login: $($results.Count) checks passed; original registry restored."
