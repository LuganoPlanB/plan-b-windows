#requires -Version 7.4
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ResultsDirectory)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
if(Test-Path -LiteralPath $ResultsDirectory){throw 'Fresh index fixture output required'}
$ResultsDirectory=[IO.Path]::GetFullPath($ResultsDirectory);[IO.Directory]::CreateDirectory($ResultsDirectory)|Out-Null
$repo=Join-Path $ResultsDirectory 'synthetic-source';[IO.Directory]::CreateDirectory((Join-Path $repo 'scripts'))|Out-Null
$scriptSource=Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'scripts/New-DesktopAcceptanceIndex.ps1'
$scriptTarget=Join-Path $repo 'scripts/New-DesktopAcceptanceIndex.ps1';Copy-Item -LiteralPath $scriptSource -Destination $scriptTarget
$gitExecutable=(Get-Command git -CommandType Application|Select-Object -First 1).Source
function Git([string[]]$Arguments){$result=& $gitExecutable -C $repo @Arguments;if($LASTEXITCODE){throw 'Index synthetic Git fixture failed'};($result -join "`n").Trim()}
[void](Git @('init','--quiet'));[void](Git @('add','--all'));[void](Git @('-c','user.name=Synthetic index','-c','user.email=index@invalid','-c','commit.gpgsign=false','commit','--quiet','-m','Synthetic index fixture'))
$head=Git @('rev-parse','HEAD');$tree=Git @('rev-parse','HEAD^{tree}')
$proof=Join-Path $ResultsDirectory 'proof.json';[IO.File]::WriteAllText($proof,'{"synthetic":true}')
$proofHash=(Get-FileHash -LiteralPath $proof).Hash.ToLowerInvariant();$cases=[Collections.Generic.List[object]]::new()
function Record {
    @{schema=1;candidate=@{head=$head;tree=$tree;start=$head;originalBase=$head};checks=@(@{id='synthetic';head=$head;command=@('synthetic-check');cwd=$repo;observedAt='2026-12-23T00:00:00Z';exit=0;executed=1;failed=0;skipped=0;total=1;unknownReason=$null;limitations=@();evidence=@(@{path=$proof;sha256=$proofHash;locator='synthetic fixture'})});requirements=@(@{id='verify';checks=@('synthetic');limitations=@()});limitations=@('Synthetic index contract only; no product evidence.')}
}
function Case([string]$Name,[scriptblock]$Edit,[string]$Status,[string]$Rejection,[string]$ExpectedInstant){
    $record=Record;& $Edit $record
    $inputFile=Join-Path $ResultsDirectory ($Name+'.input.json');$output=Join-Path $ResultsDirectory ($Name+'.index.json')
    [IO.File]::WriteAllText($inputFile,($record|ConvertTo-Json -Depth 20));$failure=$null
    try{& $scriptTarget -EvidenceManifest $inputFile -OutputFile $output|Out-Null}catch{$failure=$_.Exception.Message}
    if($Rejection){if($failure -cne $Rejection){throw "Unexpected index rejection: $Name"}}
    else{if($failure){throw $failure};$index=Get-Content -LiteralPath $output -Raw|ConvertFrom-Json;if($index.completeness -ne 'partial' -or ($index.requirements|Where-Object id -eq 'verify').status -ne $Status){throw "Unexpected index status: $Name"}}
    if($ExpectedInstant){
        $document=[System.Text.Json.JsonDocument]::Parse([IO.File]::ReadAllText($output))
        try{$observed=$document.RootElement.GetProperty('checks')[0].GetProperty('observedAt').GetString()}
        finally{$document.Dispose()}
        if($observed -cne $ExpectedInstant){throw "Index changed observed date or instant: $Name"}
    }
    if($Rejection -and (Test-Path -LiteralPath $output)){throw "Rejected index was written: $Name"}
    $cases.Add(@{name=$Name;passed=$true;observedInstant=$ExpectedInstant})
}
Case 'current-pinned-proof-supports-only-mapped-requirement' {} 'supported'
Case 'historical-pass-does-not-verify-current-candidate' {param($r)$r.checks[0].head='a'*40} 'needs-evidence'
Case 'zero-execution-is-not-a-pass' {param($r)$r.checks[0].executed=0;$r.checks[0].total=0} 'needs-evidence'
Case 'failed-check-is-retained' {param($r)$r.checks[0].exit=1;$r.checks[0].failed=1} 'failed'
Case 'unknown-counts-need-reason' {param($r)$r.checks[0].executed=$null} '' 'index-unknown-count-reason'
Case 'wrong-source-is-rejected' {param($r)$r.candidate.head='a'*40} '' 'index-wrong-candidate'
Case 'changed-proof-is-rejected' {param($r)$r.checks[0].evidence[0].sha256='b'*64} '' 'index-evidence-digest'
Case 'nonzero-exit-with-zero-failed-count-is-failed' {param($r)$r.checks[0].exit=1;$r.checks[0].skipped=1;$r.checks[0].total=2} 'failed'
Case 'nonzero-exit-with-unknown-failed-count-is-failed' {param($r)$r.checks[0].exit=1;$r.checks[0].failed=$null;$r.checks[0].unknownReason='Failure count unavailable.'} 'failed'
Case 'failed-count-with-unknown-exit-is-failed' {param($r)$r.checks[0].exit=$null;$r.checks[0].failed=1;$r.checks[0].unknownReason='Process exit unavailable.'} 'failed'
Case 'unknown-execution-count-is-not-complete-support' {param($r)$r.checks[0].executed=$null;$r.checks[0].unknownReason='Executed count unavailable.'} 'needs-evidence'
Case 'unknown-failure-count-is-not-complete-support' {param($r)$r.checks[0].failed=$null;$r.checks[0].unknownReason='Failure count unavailable.'} 'needs-evidence'
Case 'unknown-exit-is-not-complete-support' {param($r)$r.checks[0].exit=$null;$r.checks[0].unknownReason='Process exit unavailable.'} 'needs-evidence'
Case 'partial-skips-are-not-complete-support' {param($r)$r.checks[0].skipped=1;$r.checks[0].total=2} 'needs-evidence'
Case 'all-skipped-is-not-complete-support' {param($r)$r.checks[0].executed=0;$r.checks[0].skipped=1} 'needs-evidence'
$cultureBefore=[Globalization.CultureInfo]::CurrentCulture
$uiCultureBefore=[Globalization.CultureInfo]::CurrentUICulture
try{
    [Globalization.CultureInfo]::CurrentCulture=[Globalization.CultureInfo]::GetCultureInfo('it-IT')
    [Globalization.CultureInfo]::CurrentUICulture=[Globalization.CultureInfo]::GetCultureInfo('it-IT')
    Case 'italian-culture-preserves-explicit-timestamp-instant' {param($r)$r.checks[0].observedAt='2026-12-23T05:45:00+05:45'} 'supported' '' '2026-12-23T00:00:00.0000000+00:00'
    Case 'italian-culture-rejects-invalid-timestamp' {param($r)$r.checks[0].observedAt='23/12/2026 00:00:00'} '' 'index-check-timestamp'
}finally{
    [Globalization.CultureInfo]::CurrentCulture=$cultureBefore
    [Globalization.CultureInfo]::CurrentUICulture=$uiCultureBefore
}
@{schema=1;checks=$cases.ToArray();executed=$cases.Count;failed=0;skipped=0;observedAt=[DateTime]::UtcNow.ToString('o');scope='Synthetic index policy only; no installed or physical app evidence';scriptSha256=(Get-FileHash -LiteralPath $scriptSource).Hash}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $ResultsDirectory 'summary.json')
Write-Host "Desktop acceptance index contracts: $($cases.Count) passed."
