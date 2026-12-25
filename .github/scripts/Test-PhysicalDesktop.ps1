#requires -Version 7.4
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation
[CmdletBinding()]
param([string]$ResultsDirectory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
Import-Module (Join-Path $repo 'scripts/PhysicalDesktop.Common.psm1') -Force
Initialize-PhysicalTools
if(-not $ResultsDirectory){$ResultsDirectory=Join-Path $repo ('artifacts/fixtures/physical-'+[guid]::NewGuid().ToString('N'))}
if(Test-Path -LiteralPath $ResultsDirectory){throw 'Results directory must be fresh.'}
[IO.Directory]::CreateDirectory($ResultsDirectory)|Out-Null
$cases=[Collections.Generic.List[object]]::new()
function Check([string]$Name,[scriptblock]$Action,[string]$RejectCode){
    $failure=$null
    try{& $Action|Out-Null}catch{$failure=$_}
    if($RejectCode){
        if(-not $failure -or (Get-PhysicalFailureCode $failure.Exception) -cne $RejectCode){throw "Unexpected physical contract outcome: $Name"}
    }elseif($failure){throw $failure}
    $cases.Add(@{name=$Name;passed=$true})
}
$ResultsDirectory=[IO.Path]::GetFullPath($ResultsDirectory)
$gitExecutable=(Get-Command git -CommandType Application|Select-Object -First 1).Source
$workspace=Join-Path $ResultsDirectory 'clean synthetic checkout with spaces'
[IO.Directory]::CreateDirectory($workspace)|Out-Null
function Git([string[]]$Arguments){
    $result=& $gitExecutable -C $workspace @Arguments 2>&1
    if($LASTEXITCODE -ne 0){throw 'Synthetic Git fixture failed.'}
    ($result -join "`n").Trim()
}
Git @('init','--quiet')|Out-Null
[IO.File]::WriteAllText((Join-Path $workspace '.gitignore'),"artifacts/`nhost/`nbin/`n")
[IO.Directory]::CreateDirectory((Join-Path $workspace 'scripts'))|Out-Null
foreach($name in @('PhysicalDesktop.ps1','PhysicalDisplay.ps1','PhysicalDesktop.Common.psm1','PhysicalScale.Common.psm1','PhysicalDesktop.Contract.cs','PhysicalDesktop.Native.cs','HostedDesktop.Native.cs')){
    Copy-Item -LiteralPath (Join-Path $repo "scripts/$name") -Destination (Join-Path $workspace "scripts/$name")
}
Git @('add','--all')|Out-Null
Git @('-c','user.name=Synthetic contract','-c','user.email=contract@invalid','-c','commit.gpgsign=false','commit','--quiet','-m','Synthetic physical contract fixture')|Out-Null
foreach($name in @('host/PlanBDesktop.ComponentHost.dll','host/PlanBDesktop.ComponentHost.runtimeconfig.json','bin/PlanBDesktop.dll')){
    $path=Join-Path $workspace $name;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))|Out-Null
    [IO.File]::WriteAllText($path,'synthetic non-executable fixture')
}
$runId=[guid]::NewGuid().ToString('N')
$dotnet=(Get-Command dotnet -CommandType Application|Select-Object -First 1).Source
# Resolve a Unix launcher link only in this fixture; production reviews reject links.
$target=[IO.FileInfo]::new($dotnet).ResolveLinkTarget($true)
if($target){$dotnet=$target.FullName}
$version=(& $dotnet --version).Trim();if($LASTEXITCODE -ne 0){throw 'Fixture SDK unavailable.'}
$files=@(Get-ChildItem -LiteralPath $workspace -Recurse -File|Where-Object{$_.FullName -notlike '*'+[IO.Path]::DirectorySeparatorChar+'.git'+[IO.Path]::DirectorySeparatorChar+'*'}|ForEach-Object{
    if($_.Name -ne '.gitignore'){@{path=[IO.Path]::GetRelativePath($workspace,$_.FullName);sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}}
})
$data=@{schema=1;runId=$runId;expiresUtc=[DateTimeOffset]::UtcNow.AddHours(1).ToString('o');machineName='synthetic-machine';userSid='synthetic-principal';sessionId=7;
    workspace=$workspace;head=(Git @('rev-parse','HEAD'));tree=(Git @('rev-parse','HEAD^{tree}'));baseCommit=(Git @('rev-parse','HEAD'));
    host='host/PlanBDesktop.ComponentHost.dll';binaries='bin';dotnetPath=$dotnet;dotnetSha256=(Get-FileHash -LiteralPath $dotnet).Hash;sdkVersion=$version;
    outputDirectory=(Join-Path $workspace "artifacts/physical-desktop/$runId");profileLocalDirectory=(Join-Path $workspace 'local/plan-b-windows');profileRoamingDirectory=(Join-Path $workspace 'roaming/plan-b-windows');
    scenario='HorizontalBars';scale='Low';timeoutSeconds=60;allowResolutionChanges=$false;baseline=@{width=1920;height=1200;dpi=120;textPercent=100;frequency=60;bitsPerPixel=32;orientation=0};files=$files}
$reviewFile=Join-Path $ResultsDirectory 'synthetic-review.json'
[IO.File]::WriteAllText($reviewFile,($data|ConvertTo-Json -Depth 10))
$digest=(Get-FileHash -LiteralPath $reviewFile).Hash
$review=[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ReadReview($reviewFile,$digest)
Check 'reviewed binding scenario uses the same physical guard' {
    $priorScenario=$review.Scenario
    try { $review.Scenario='KeybindingFeedback';[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateReview($review,[DateTimeOffset]::UtcNow) }
    finally { $review.Scenario=$priorScenario }
}
Check 'reviewed clean source and complete binaries' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateSourceAndFiles($review)}
Check 'live theme uses unchanged admission gates' {
    $priorScenario=$review.Scenario
    try { $review.Scenario='LiveTheme';[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateReview($review,[DateTimeOffset]::UtcNow) }
    finally { $review.Scenario=$priorScenario }
}
function Remove-SharedScaleHelper([object[]]$PinnedFiles){
    $PinnedFiles|Where-Object{$_.Path.Replace('\','/') -ne 'scripts/PhysicalScale.Common.psm1'}
}
Check 'shared scale helper removal accepts either separator' {
    foreach($path in @('scripts/PhysicalScale.Common.psm1','scripts\PhysicalScale.Common.psm1')){
        $probe=@(@{Path=$path},@{Path='scripts/Other.psm1'})
        $remaining=@(Remove-SharedScaleHelper $probe)
        if($remaining.Count -ne 1 -or $remaining[0].Path -ne 'scripts/Other.psm1'){throw 'Shared helper removal selected the wrong files.'}
    }
}
$allFiles=$review.Files
try{
    $review.Files=@(Remove-SharedScaleHelper $allFiles)
    Check 'shared scale helper fixture removes exactly one file' {if($allFiles.Count-$review.Files.Count -ne 1){throw 'Shared helper fixture did not remove exactly one file.'}}
    Check 'shared scale helper must be pinned' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateSourceAndFiles($review)} 'physical-required-file'
}finally{$review.Files=$allFiles}
Check 'missing digest' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ReadReview($reviewFile,'')} 'review-digest-required'
Check 'changed digest' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ReadReview($reviewFile,('0'*64))} 'review-digest-mismatch'
$otherFile=Join-Path $ResultsDirectory 'negative-review.json'
foreach($case in @(@('unknown member','unexpected',$true,'review-schema'),@('expired review','expiresUtc',[DateTimeOffset]::UtcNow.AddMinutes(-1).ToString('o'),'review-expiry'),@('unreviewed scenario','scenario','Other','physical-scenario'))){
    $copy=$data.Clone();$copy[$case[1]]=$case[2];[IO.File]::WriteAllText($otherFile,($copy|ConvertTo-Json -Depth 10))
    Check $case[0] {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ReadReview($otherFile,(Get-FileHash -LiteralPath $otherFile).Hash)} $case[3]
}
$originalHead=$review.Head;$review.Head='0'*40
Check 'different source head' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateSourceAndFiles($review)} 'physical-source-identity'
$review.Head=$originalHead
$source=Join-Path $workspace 'scripts/PhysicalDesktop.ps1';$original=[IO.File]::ReadAllBytes($source)
[IO.File]::AppendAllText($source,"`n# changed")
Check 'dirty reviewed source' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateSourceAndFiles($review)} 'physical-dirty-source'
[IO.File]::WriteAllBytes($source,$original)
$binary=Join-Path $workspace 'bin/PlanBDesktop.dll';$original=[IO.File]::ReadAllBytes($binary)
[IO.File]::AppendAllText($binary,'changed')
Check 'altered binary digest' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateSourceAndFiles($review)} 'physical-file-digest'
[IO.File]::WriteAllBytes($binary,$original)
$extra=Join-Path $workspace 'bin/unreviewed.dll';[IO.File]::WriteAllText($extra,'extra')
Check 'unreviewed binary' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateSourceAndFiles($review)} 'physical-unreviewed-binary'
Remove-Item -LiteralPath $extra
$linked=Join-Path $workspace 'bin/linked-directory'
$linkTarget=Join-Path $ResultsDirectory 'unreviewed-directory'
[IO.Directory]::CreateDirectory($linkTarget)|Out-Null
if($IsWindows){New-Item -ItemType Junction -Path $linked -Target $linkTarget|Out-Null}
else{[IO.Directory]::CreateSymbolicLink($linked,$linkTarget)|Out-Null}
try{Check 'linked directory rejected before traversal' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateSourceAndFiles($review)} 'physical-linked-path'}
finally{[IO.Directory]::Delete($linked)}
$originalDotnet=$review.DotnetSha256;$review.DotnetSha256='0'*64
Check 'altered toolchain digest' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::ValidateSourceAndFiles($review)} 'physical-toolchain-digest'
$review.DotnetSha256=$originalDotnet
Check 'relative escape' {[PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::Within($workspace,'../outside')} 'review-path-escape'
Check 'fresh output' {Enter-PhysicalOutput $review -Run}
Check 'new display receipt' {Write-PhysicalReceipt $review ('display-'+[guid]::NewGuid().ToString('N')+'.json') @{runId=$review.RunId;reviewDigest=$review.Digest}}
Check 'own display receipt accepted before run' {Enter-PhysicalOutput $review -Run}
Check 'new run receipt' {Write-PhysicalReceipt $review 'run-start.json' @{runId=$review.RunId;reviewDigest=$review.Digest}}
Check 'completed or started output cannot replay' {Enter-PhysicalOutput $review -Run} 'physical-run-output-not-fresh'
$receipt=Join-Path $review.OutputDirectory 'run-start.json';$receiptHash=(Get-FileHash -LiteralPath $receipt).Hash
$overwriteRejected=$false;try{Write-PhysicalReceipt $review 'run-start.json' @{wrong=$true}}catch{$overwriteRejected=$true}
Check 'create-new receipt preserves original' {if(-not $overwriteRejected -or (Get-FileHash -LiteralPath $receipt).Hash -ne $receiptHash){throw 'Receipt overwritten.'}}
Check 'receipt path escape' {Write-PhysicalReceipt $review '../escape.json' @{}} 'physical-receipt-name'
foreach($liveReceiptName in @('live-theme-away.json','live-theme-restored.json','live-theme-abort.json')){
    Check ('live receipt denied to other scenario '+$liveReceiptName) {Write-PhysicalReceipt $review $liveReceiptName @{}} 'physical-receipt-name'
    $priorScenario=$review.Scenario
    try{
        $review.Scenario='LiveTheme'
        Check ('live receipt published '+$liveReceiptName) {Write-PhysicalReceipt $review $liveReceiptName @{reviewDigest=$review.Digest;pid=123;startTicksUtc=456}}
        $path=Join-Path $review.OutputDirectory $liveReceiptName;$hash=(Get-FileHash -LiteralPath $path).Hash
        $rejected=$false;try{Write-PhysicalReceipt $review $liveReceiptName @{wrong=$true}}catch{$rejected=$true}
        Check ('live receipt preserves original '+$liveReceiptName) {if(-not $rejected -or (Get-FileHash -LiteralPath $path).Hash -ne $hash){throw 'Live receipt overwritten.'}}
    } finally {$review.Scenario=$priorScenario}
}
Check 'entrypoint without digest refuses before native action' {& (Join-Path $repo 'scripts/PhysicalDesktop.ps1') -Operation Run -ReviewFile $reviewFile} 'review-digest-required'
Check 'baseline physical mode ignores only DPI and text' {
    $a=[PlanBDesktop.Testing.Physical.DisplayState]::new();$b=[PlanBDesktop.Testing.Physical.DisplayState]::new()
    foreach($item in @($a,$b)){$item.Width=1920;$item.Height=1200;$item.Frequency=60;$item.BitsPerPixel=32}
    $a.Dpi=120;$b.Dpi=144;$a.TextPercent=100;$b.TextPercent=125
    if(-not [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::SamePhysicalMode($a,$b) -or [PlanBDesktop.Testing.Physical.PhysicalDesktopPolicy]::SameDisplay($a,$b)){throw 'Baseline comparison lost scale.'}
}
$background=@{sameProcess=$true;sameNativeWindow=$true;exactClass=$true;pane=$true;notFocusable=$true;noPatterns=$true;containsPoint=$true}
Check 'exact proven empty background is eligible' {if(-not (Test-PhysicalTooltipBackground $background)){throw 'Rejected proven background.'}}
foreach($key in @($background.Keys)){
    Check "unproven empty background rejects $key" {$copy=$background.Clone();$copy[$key]=$false;if(Test-PhysicalTooltipBackground $copy){throw 'Accepted unproven background.'}}
}
Check 'missing empty-background proof rejected' {$copy=$background.Clone();$copy.Remove('noPatterns');if(Test-PhysicalTooltipBackground $copy){throw 'Accepted missing proof.'}}
Check 'string boolean cannot prove empty background' {$copy=$background.Clone();$copy.noPatterns='true';if(Test-PhysicalTooltipBackground $copy){throw 'Accepted coerced proof.'}}
@{passed=$cases.Count;failed=0;skipped=0;cases=$cases;scope='synthetic source/file/receipt contracts; no console, native mutation or GUI execution'}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $ResultsDirectory 'results.json') -Encoding utf8
Write-Host "Physical desktop contracts: $($cases.Count) passed; 0 skipped."
