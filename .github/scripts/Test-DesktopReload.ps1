#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

param([Parameter(Mandatory)][string]$Executable, [Parameter(Mandatory)][string]$InstanceExecutable, [Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
if (!$IsWindows) { throw 'Windows subprocess verification required' }
$cli=(Resolve-Path -LiteralPath $Executable).Path
$fixture=(Resolve-Path -LiteralPath $InstanceExecutable).Path
$root=[IO.Path]::GetFullPath($EvidenceDirectory)
if(Test-Path -LiteralPath $root){throw 'Fresh evidence directory required'}
[IO.Directory]::CreateDirectory($root)|Out-Null
$config=Join-Path $root 'config 空白';[IO.Directory]::CreateDirectory($config)|Out-Null
$desktop=Join-Path $config 'desktop.toml'
$falseText="schema=1`n[taskbar]`nlabels=false`n";$trueText="schema=1`n[taskbar]`nlabels=true`n"
[IO.File]::WriteAllText($desktop,$falseText)
$checks=[Collections.Generic.List[object]]::new();$commands=[Collections.Generic.List[object]]::new();$hostProcess=$null
if(@(Get-Process -Name PlanBDesktop -ErrorAction SilentlyContinue).Count){throw 'No real shell may be running'}
function Pass([string]$Name){$checks.Add(@{name=$Name;passed=$true;observedAt=[DateTime]::UtcNow.ToString('o')})}
function Start-Child([string]$File,[string[]]$Arguments){
    $start=[Diagnostics.ProcessStartInfo]::new($File);$start.UseShellExecute=$false
    $start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    foreach($arg in $Arguments){$start.ArgumentList.Add($arg)}
    return [Diagnostics.Process]::Start($start)
}
function Finish-Request($Process,[int]$Exit){
    try{
        $stdout=$Process.StandardOutput.ReadToEndAsync();$stderr=$Process.StandardError.ReadToEndAsync()
        if(!$Process.WaitForExit(12000)){$Process.Kill($true);throw 'CLI request exceeded deadline'}
        $out=$stdout.GetAwaiter().GetResult();$err=$stderr.GetAwaiter().GetResult();$number=$commands.Count
        [IO.File]::WriteAllText((Join-Path $root "$number.stdout"),$out);[IO.File]::WriteAllText((Join-Path $root "$number.stderr"),$err)
        $commands.Add(@{exit=$Process.ExitCode;stdout="$number.stdout";stderr="$number.stderr";observedAt=[DateTime]::UtcNow.ToString('o')})
        if($Process.ExitCode -ne $Exit){throw "Unexpected CLI exit at $number"}
        if(($out+$err)-match 'Budget-private|CANARY|C:\\Private'){throw 'Private diagnostic value escaped'}
        if($Exit -eq 0 -and $err.Length){throw 'Successful reload wrote stderr'}
        return $(if($Exit -eq 0){$out}else{$err})
    }finally{$Process.Dispose()}
}
function Reload([int]$Exit=0){
    $process=Start-Child $cli @('config','reload','--json')
    $value=Finish-Request $process $Exit|ConvertFrom-Json
    if($Exit -eq 0 -and ($value.Status -ne 0 -or $value.Revision -cnotmatch '^[A-F0-9]{64}$')){throw 'Success lacked an applied revision'}
    if($Exit -ne 0 -and $value.Revision){throw 'Failure claimed an applied revision'}
    return $value
}
function Start-Instance([string]$Mode){
    $script:hostProcess=Start-Child $fixture @($config,$Mode)
    $ready=$hostProcess.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(15)).GetAwaiter().GetResult()
    if($ready -cne 'ready: reload coordinator endpoint'){throw 'Production coordinator fixture failed to initialize'}
}
function Host-Command([string]$Command){
    if(!$hostProcess -or $hostProcess.HasExited){throw 'Synthetic coordinator exited unexpectedly'}
    $hostProcess.StandardInput.WriteLine($Command);$hostProcess.StandardInput.Flush()
    return $hostProcess.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(5)).GetAwaiter().GetResult()
}
function Stop-Instance{
    if(!$hostProcess){return}
    try{$hostProcess.StandardInput.WriteLine('stop');$hostProcess.StandardInput.Flush()
        if(!$hostProcess.WaitForExit(12000)-or $hostProcess.ExitCode -ne 0){throw 'Coordinator endpoint failed orderly shutdown'}
    }finally{if(!$hostProcess.HasExited){$hostProcess.Kill($true);$hostProcess.WaitForExit()};$hostProcess.Dispose();$script:hostProcess=$null}
}
function Malformed([string]$Mode){
    $name='plan-b-windows.reload.'+[Diagnostics.Process]::GetCurrentProcess().SessionId
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.',$name,[IO.Pipes.PipeDirection]::InOut,[IO.Pipes.PipeOptions]::Asynchronous,[Security.Principal.TokenImpersonationLevel]::Anonymous)
    try{
        $pipe.Connect(3000)
        $identity=[Security.Principal.WindowsIdentity]::GetCurrent()
        try {
            $owner=[IO.Pipes.PipesAclExtensions]::GetAccessControl($pipe).GetOwner([Security.Principal.SecurityIdentifier])
            if (!$identity.User -or !$identity.User.Equals($owner)) { throw 'Unexpected reload pipe owner' }
        } finally { $identity.Dispose() }
        $pipe.ReadMode=[IO.Pipes.PipeTransmissionMode]::Message
        $request=[byte[]]@(80,66,82,1,1)
        if($Mode -eq 'oversized'){$invalid=[byte[]]::new(1024);$pipe.Write($invalid,0,$invalid.Length)}
        elseif($Mode -eq 'split'){$pipe.Write($request,0,2);$pipe.Write($request,2,3)}
        elseif($Mode -eq 'short'){$pipe.Write($request,0,2)}
        elseif($Mode -eq 'disconnected'){return}
        else{$request[4]=2;$pipe.Write($request,0,$request.Length)}
        $buffer=[byte[]]::new(136)
        try{$count=$pipe.ReadAsync($buffer,0,$buffer.Length).WaitAsync([TimeSpan]::FromSeconds(5)).GetAwaiter().GetResult()
            if($count -gt 0){if($count -ne 7 -or $buffer[4] -ne 11){throw 'Malformed request obtained an unexpected reply'};$ack=[byte[]]@(172);$pipe.Write($ack,0,1)}
        }catch [IO.IOException]{ }
    }catch [IO.IOException]{ }finally{$pipe.Dispose()}
}
try{
    Reload 5|Out-Null;Pass 'NoInstance'
    Finish-Request (Start-Child $cli @('config','reload','--config',$config)) 2|Out-Null;Pass 'RejectProfile'
    Start-Instance 'reload'
    $first=Reload;Pass 'Applied'
    if((Reload).Revision -cne $first.Revision){throw 'Unchanged published revision changed'};Pass 'Deduplicated'
    [IO.File]::WriteAllText($desktop,$trueText);$changed=Reload
    if($changed.Revision -ceq $first.Revision -or (Host-Command 'state') -cne 'labels=true'){throw 'Reply did not correspond to current application'};Pass 'ChangedRevision'
    [IO.File]::WriteAllText($desktop,"schema=999`nprivate='Budget-private-CANARY'`n");Reload 3|Out-Null
    if((Host-Command 'state') -cne 'labels=true'){throw 'Rejected file changed visible state'};Pass 'InvalidKeepsState'
    [IO.File]::WriteAllText($desktop,$falseText);if((Reload).Revision -cne $first.Revision){throw 'Restored bytes lost their published identity'};Pass 'Repair'
    $requests=@(1..4|ForEach-Object{Start-Child $cli @('config','reload','--json')})
    foreach($request in $requests){$reply=Finish-Request $request 0|ConvertFrom-Json;if($reply.Revision -cne $first.Revision){throw 'Concurrent revision mismatch'}};Pass 'Concurrent'
    foreach($mode in @('unknown','short','split','disconnected')){Malformed $mode}
    Reload|Out-Null;Pass 'Malformed'
    Malformed 'oversized';Reload|Out-Null;Pass 'OversizedAndRecovery'
    $anonymous=Finish-Request (Start-Child $fixture @($config,'anonymous-client')) 0
    if($anonymous.Trim() -cne 'anonymous-principal-denied'){throw 'Anonymous principal did not exercise DACL denial'};Pass 'PrincipalDenied'
    Stop-Instance
    Start-Instance 'wrong-session';Reload 6|Out-Null;Pass 'SessionDenied';Stop-Instance
    Start-Instance 'slow';Reload 7|Out-Null;Pass 'Timeout';Stop-Instance
    Start-Instance 'fail-apply';[IO.File]::WriteAllText($desktop,$trueText);$failed=Reload 8
    if($failed.Code -ne 'configuration-apply-failed' -or (Host-Command 'state') -cne 'labels=false'){throw 'Apply failure did not preserve state'};Pass 'ApplyFailed'
    if((Host-Command 'clear-fault') -cne 'fault-cleared'){throw 'Fixture failed to clear owned fault'}
    Reload|Out-Null;if((Host-Command 'state') -cne 'labels=true'){throw 'Repaired request was not applied'};Pass 'RepairAfterFailure';Stop-Instance
    Reload 5|Out-Null;Pass 'StoppedEndpoint'
    Start-Instance 'reload';Reload|Out-Null;Pass 'RestartedEndpoint';Stop-Instance
    if(@(Get-Process -Name PlanBDesktop -ErrorAction SilentlyContinue).Count){throw 'CLI started a desktop'}
}finally{
    if($hostProcess){Stop-Instance}
    [ordered]@{executableSha256=(Get-FileHash -LiteralPath $cli).Hash;executed=$checks.Count;failed=17-$checks.Count;skipped=0;total=17;checks=$checks;commands=$commands;scope='actual packaged CLI; real dispatcher configuration coordinator and native local-only endpoint; synthetic configuration; anonymous-principal DACL denial and kernel session expectation mismatch; no other account/session creation or native shell windows'}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath (Join-Path $root 'summary.json')
}
if($checks.Count -ne 17){throw 'Incomplete reload subprocess coverage'}
Write-Host 'Desktop reload subprocess contracts: 17 passed'
