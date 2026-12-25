#requires -Version 7.4
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation
[CmdletBinding()]
param([Parameter(Mandatory)][string]$EvidenceManifest,[Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$repo=Split-Path $PSScriptRoot
$gitExecutable=(Get-Command git -CommandType Application|Select-Object -First 1).Source
function Require($Condition,[string]$Code){if(-not $Condition){throw $Code}}
function Reject-Links([string]$Path){for($p=[IO.Path]::GetFullPath($Path);$p;$p=[IO.Path]::GetDirectoryName($p)){if(Test-Path -LiteralPath $p){Require (((Get-Item -Force -LiteralPath $p).Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) 'index-linked-path'}}}
# ConvertFrom-Json may already materialize ISO timestamps as DateTime on 7.4.
# Passing that value to Parse would implicitly format it using PowerShell's
# string conversion and then reparse under the current culture. Preserve the
# typed instant; require an explicit zone for timestamps that remain strings.
function Convert-ObservedAt($Value){
    $instant=[DateTimeOffset]::MinValue
    if($Value -is [DateTimeOffset]){$instant=$Value}
    elseif($Value -is [DateTime]){
        Require ($Value.Kind -ne [DateTimeKind]::Unspecified) 'index-check-timestamp'
        $instant=[DateTimeOffset]::new($Value)
    }else{
        Require ($Value -is [string] -and $Value -cmatch '\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z' -and
            [DateTimeOffset]::TryParse($Value,[Globalization.CultureInfo]::InvariantCulture,[Globalization.DateTimeStyles]::None,[ref]$instant)) 'index-check-timestamp'
    }
    $instant.ToUniversalTime().ToString('o',[Globalization.CultureInfo]::InvariantCulture)
}
Reject-Links $EvidenceManifest;Reject-Links $OutputFile
Require (-not(Test-Path -LiteralPath $OutputFile)) 'index-output-not-fresh'
Require ((Get-Item -LiteralPath $EvidenceManifest).Length -le 1048576) 'index-input-size'
$inputRecord=Get-Content -LiteralPath $EvidenceManifest -Raw | ConvertFrom-Json -AsHashtable
Require ($inputRecord.schema -eq 1) 'index-schema'
$head=(& $gitExecutable -C $repo rev-parse HEAD).Trim();Require ($LASTEXITCODE -eq 0) 'index-git-head'
$tree=(& $gitExecutable -C $repo rev-parse 'HEAD^{tree}').Trim();Require ($LASTEXITCODE -eq 0) 'index-git-tree'
Require (@(& $gitExecutable -C $repo status --porcelain --untracked-files=all).Count -eq 0 -and $LASTEXITCODE -eq 0) 'index-dirty-candidate'
Require ($inputRecord.candidate.head -ceq $head -and $inputRecord.candidate.tree -ceq $tree) 'index-wrong-candidate'
foreach($field in @('head','tree','start','originalBase')){Require ($inputRecord.candidate[$field] -cmatch '^[a-f0-9]{40}$') 'index-candidate-identity'}
$checkMap=@{};$checks=@()
Require (@($inputRecord.checks).Count -le 1024) 'index-check-cap'
foreach($check in $inputRecord.checks){
    Require ($check.id -cmatch '^[a-z0-9][a-z0-9.-]{0,95}$' -and -not $checkMap.ContainsKey($check.id)) 'index-check-id'
    Require ($check.head -cmatch '^[a-f0-9]{40}$' -and @($check.command).Count -gt 0 -and $check.cwd -and $check.observedAt) 'index-check-provenance'
    $observedAt=Convert-ObservedAt $check.observedAt
    $proof=@();Require (@($check.evidence).Count -gt 0 -and @($check.evidence).Count -le 512) 'index-check-evidence'
    foreach($reference in $check.evidence){
        Require ($reference.sha256 -match '^[a-f0-9]{64}$') 'index-evidence-pin'
        $path=[IO.Path]::GetFullPath($reference.path,(Split-Path ([IO.Path]::GetFullPath($EvidenceManifest))))
        Reject-Links $path;Require (Test-Path -LiteralPath $path -PathType Leaf) 'index-evidence-file'
        $digest=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        Require ($digest -ceq $reference.sha256.ToLowerInvariant()) 'index-evidence-digest'
        $proof+=@{path=$path;bytes=(Get-Item -LiteralPath $path).Length;sha256=$digest;locator=$reference['locator']}
    }
    $known=$null -ne $check.exit -and $null -ne $check.executed -and $null -ne $check.failed -and $null -ne $check.skipped -and $null -ne $check.total
    if($known){Require ($check.executed -ge 0 -and $check.failed -ge 0 -and $check.failed -le $check.executed -and $check.skipped -ge 0 -and $check.total -eq ($check.executed+$check.skipped)) 'index-check-counts'}
    else{Require ([bool]$check['unknownReason']) 'index-unknown-count-reason'}
    $status=if(($null -ne $check.exit -and $check.exit -ne 0) -or ($null -ne $check.failed -and $check.failed -gt 0)){'failed'}elseif($known -and $check.executed -gt 0 -and $check.skipped -eq 0){'passed'}else{'needs-evidence'}
    $current=$check.head -ceq $head
    $entry=@{id=$check.id;candidate=$check.head;current=$current;status=$status;command=$check.command;cwd=$check.cwd;observedAt=$observedAt;exit=$check.exit;executed=$check.executed;failed=$check.failed;skipped=$check.skipped;total=$check.total;unknownReason=$check['unknownReason'];evidence=$proof;limitations=@($check['limitations'])}
    $checks+=,$entry;$checkMap.Add($check.id,$entry)
}
$requirements=@();$mapping=@{}
foreach($item in $inputRecord.requirements){Require (-not $mapping.ContainsKey($item.id)) 'index-duplicate-requirement';$mapping.Add($item.id,$item)}
$required=@('verify','workflow-contracts','package-x64-twice','package-clean-provenance','package-notices-sbom-cli','package-no-test-hooks-scripting','installed-Low','installed-High','recovery-Low','recovery-High','alias-edit','damaged-config','missing-widget','exit-uninstall-retention')
foreach($id in $required){
    $item=$mapping[$id];$selected=@()
    if($item){foreach($key in $item.checks){Require ($checkMap.ContainsKey($key)) 'index-unknown-check-reference';$selected+=,$checkMap[$key]}}
    $current=@($selected | Where-Object current)
    $status=if(@($current | Where-Object status -eq 'failed').Count){'failed'}elseif($current.Count -gt 0 -and @($current | Where-Object status -ne 'passed').Count -eq 0){'supported'}else{'needs-evidence'}
    $requirements+=@{id=$id;status=$status;checks=@($selected | ForEach-Object {$_.id});limitations=if($item){@($item.limitations)}else{@('No current evidence mapping supplied.')}}
    [void]$mapping.Remove($id)
}
Require ($mapping.Count -eq 0) 'index-unknown-requirement'
$index=[ordered]@{schema=1;milestone='L23.3 desktop-acceptance-delivery';candidate=$inputRecord.candidate;createdAt=[DateTime]::UtcNow.ToString('o');input=@{path=[IO.Path]::GetFullPath($EvidenceManifest);sha256=(Get-FileHash -LiteralPath $EvidenceManifest).Hash.ToLowerInvariant()};requirements=$requirements;checks=$checks;limitations=@($inputRecord['limitations']);completeness=if(@($requirements | Where-Object status -ne 'supported').Count){'partial'}else{'complete'};authority='Evidence navigation only; no installation permission, visual inspection or acceptance is granted by this index.'}
$parent=Split-Path ([IO.Path]::GetFullPath($OutputFile));Require (Test-Path -LiteralPath $parent -PathType Container) 'index-output-parent'
[IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputFile),($index | ConvertTo-Json -Depth 30)+[Environment]::NewLine)
[pscustomobject]@{path=[IO.Path]::GetFullPath($OutputFile);sha256=(Get-FileHash -LiteralPath $OutputFile).Hash;completeness=$index.completeness;requirements=$requirements.Count}
