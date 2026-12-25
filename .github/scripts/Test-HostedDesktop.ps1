#requires -Version 7.0
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

[CmdletBinding()]
param([string]$ResultsDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
Import-Module (Join-Path $repo 'scripts/HostedDesktop.Contract.psm1') -Force
if (-not $ResultsDirectory) { $ResultsDirectory = Join-Path $repo ('artifacts/fixtures/hosted-' + [guid]::NewGuid().ToString('N')) }
if (Test-Path -LiteralPath $ResultsDirectory) { throw 'Results directory must be fresh.' }
New-Item -ItemType Directory -Path $ResultsDirectory | Out-Null
$cases = [Collections.Generic.List[object]]::new()
function Check([string]$Name, [scriptblock]$Action, [switch]$Reject) {
    $failed = $false
    try { & $Action | Out-Null } catch { $failed = $true }
    if ($failed -ne [bool]$Reject) { throw "Unexpected contract outcome: $Name" }
    $cases.Add(@{ name = $Name; passed = $true })
}
$sha = 'a' * 40
$approved = @{ TrustedRepository='trusted/reviewed'; ReviewedHeadSha=$sha; ApprovedPullRequest=7; ApprovedHeadRef='ci/reviewed'; ApprovedBaseRef='base-reviewed'; ReviewedSystemTest=$true }
$context = @{ Windows=$true; Actions='true'; RunnerEnvironment='github-hosted'; RunnerOS='Windows'; RunnerArchitecture='X64'; ProcessArchitecture='X64'; Repository='trusted/reviewed'; HeadRepository='trusted/reviewed'; BaseRepository='trusted/reviewed'; EventName='pull_request'; Draft=$true; PullRequest=7; HeadRef='ci/reviewed'; BaseRef='base-reviewed'; HeadSha=$sha; CheckoutSha=$sha; RunId='123'; RunAttempt='1'; Job='desktop'; ImageOS='win22'; ImageVersion='20261201'; ToolsReady=$true }
Check 'reviewed hosted context' { Assert-HostedDesktopContext -Context $context @approved }
foreach ($key in @('RunnerArchitecture','ProcessArchitecture','ImageOS')) {
    Check "image contract rejects $key" { $copy=$context.Clone();$copy[$key]='unsupported';Assert-HostedDesktopContext -Context $copy @approved } -Reject
}
Check 'explicit review required' { $argsCopy=$approved.Clone();$argsCopy.ReviewedSystemTest=$false;Assert-HostedDesktopContext -Context $context @argsCopy } -Reject
foreach ($pair in @(@('Windows',$false),@('Actions','false'),@('RunnerEnvironment','self-hosted'),@('RunnerOS','Linux'),@('Repository','other/repo'),@('HeadRepository','other/repo'),@('BaseRepository','other/repo'),@('EventName','pull_request_target'),@('Draft',$false),@('PullRequest',8),@('HeadRef','other'),@('BaseRef','other'),@('HeadSha',('b'*40)),@('CheckoutSha',('b'*40)),@('RunId','bad'),@('RunAttempt','bad'),@('Job',''),@('ImageOS',''),@('ImageVersion',''),@('ToolsReady',$false))) {
    $key=$pair[0];$value=$pair[1]
    Check "context rejects $key" { $copy=$context.Clone();$copy[$key]=$value;Assert-HostedDesktopContext -Context $copy @approved } -Reject
}
$observation = @{ interactive=$true; nonzeroSession=$true; remoteSession=$false; explorer=$true; shell=$true; taskbarVisible=$true; taskbarUnoccluded=$true; desktopUnoccluded=$true; monitors=1; width=1366; height=768; displayDpi=96; textPercent=100 }
$target = @{ Width=1366; Height=768; Dpi=96; TextPercent=100; RequireClearDesktop=$true }
Check 'exact clean desktop' { Assert-HostedDesktopObservation $observation @target }
foreach ($pair in @(@('interactive',$false),@('nonzeroSession',$false),@('remoteSession',$true),@('explorer',$false),@('shell',$false),@('taskbarVisible',$false),@('taskbarUnoccluded',$false),@('desktopUnoccluded',$false),@('monitors',2),@('width',1024),@('height',720),@('displayDpi',144),@('textPercent',125))) {
    $key=$pair[0];$value=$pair[1]
    Check "observation rejects $key" { $copy=$observation.Clone();$copy[$key]=$value;Assert-HostedDesktopObservation $copy @target } -Reject
}
$workspace = Join-Path $ResultsDirectory 'workspace [fixture] with spaces'
New-Item -ItemType Directory -Path $workspace | Out-Null
$output = Join-Path $workspace 'artifacts/hosted-desktop/fresh [run]'
Check 'fresh literal output with spaces' { Assert-HostedOutputPath $workspace $output }
Check 'outside output rejected' { Assert-HostedOutputPath $workspace (Join-Path $workspace 'outside') } -Reject
Check 'traversal output rejected' { Assert-HostedOutputPath $workspace (Join-Path $workspace 'artifacts/hosted-desktop/../outside') } -Reject
New-Item -ItemType Directory -Path $output | Out-Null
Check 'existing output rejected' { Assert-HostedOutputPath $workspace $output } -Reject
$marker=Join-Path $workspace 'marker [literal].bin'
Check 'stable pair remains two scenarios' { $scenarios=@(Get-HostedComponentScenarios stable);if ($scenarios.Count -ne 2 -or $scenarios[0].variant -ne 'before' -or $scenarios[1].variant -ne 'after') { throw 'Invalid stable pair' } }
Check 'supplementary cold follows stable pair' { $scenarios=@(Get-HostedComponentScenarios stable -IncludeCandidateCold -HasComponentHost);if ($scenarios.Count -ne 3 -or $scenarios[0].mode -ne 'stable' -or $scenarios[1].mode -ne 'stable' -or $scenarios[2].variant -ne 'after' -or $scenarios[2].mode -ne 'cold') { throw 'Invalid supplementary cold' } }
Check 'cold pair remains two scenarios' { $scenarios=@(Get-HostedComponentScenarios cold);if ($scenarios.Count -ne 2 -or $scenarios[0].mode -ne 'cold' -or $scenarios[1].mode -ne 'cold') { throw 'Invalid cold pair' } }
Check 'supplementary cold rejects cold mode' { Get-HostedComponentScenarios cold -IncludeCandidateCold -HasComponentHost } -Reject
Check 'supplementary cold requires host' { Get-HostedComponentScenarios stable -IncludeCandidateCold } -Reject
Check 'marker identity stable across attempts' { $first=Get-HostedMarkerName $context.RunId;$retry=$context.Clone();$retry.RunAttempt='2';if ($first -ne (Get-HostedMarkerName $retry.RunId)) { throw 'Attempt changed marker identity' } }
Check 'distinct runs have distinct markers' { if ((Get-HostedMarkerName '123') -eq (Get-HostedMarkerName '124')) { throw 'Run identities collided' } }
Check 'invalid marker identity rejected' { Get-HostedMarkerName '../bad' } -Reject
Check 'marker created' { Write-HostedMarker Create $marker }
$digest=(Get-FileHash -LiteralPath $marker).Hash
Check 'create collision rejected' { Write-HostedMarker Create $marker } -Reject
Check 'fresh job sentinel rejects existing' { Write-HostedMarker Verify $marker } -Reject
Check 'marker never overwritten' { if ((Get-FileHash -LiteralPath $marker).Hash -ne $digest) { throw 'Changed marker' } }
Check 'fresh job sentinel absent' { Write-HostedMarker Verify (Join-Path $workspace 'absent.marker') }
$parentFile=Join-Path $workspace 'file-parent'
[IO.File]::WriteAllText($parentFile,'preserved')
Check 'inaccessible marker parent rejected' { Write-HostedMarker Create (Join-Path $parentFile 'marker') } -Reject
Check 'local entrypoint fails before system actions' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -OutputDirectory (Join-Path $workspace 'must-not-exist')
} -Reject
Check 'entrypoint made no output' { if (Test-Path -LiteralPath (Join-Path $workspace 'must-not-exist')) { throw 'Unexpected output' } }
Check 'settings entrypoint fails before system actions' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -SettingsUpdates -ComponentHost 'missing.dll' -AfterBin 'missing' -OutputDirectory (Join-Path $workspace 'must-not-exist')
} -Reject
Check 'settings entrypoint made no output' { if (Test-Path -LiteralPath (Join-Path $workspace 'must-not-exist')) { throw 'Unexpected output' } }
Check 'display entrypoint fails before system actions' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -DisplayTransitions -AfterBin 'missing' -OutputDirectory (Join-Path $workspace 'display-must-not-exist')
} -Reject
Check 'display entrypoint made no output' { if (Test-Path -LiteralPath (Join-Path $workspace 'display-must-not-exist')) { throw 'Unexpected output' } }
Check 'PowerShell parses' {
    foreach ($path in @('scripts/HostedDesktop.ps1','scripts/HostedDesktop.Contract.psm1','scripts/HostedDisplay.psm1','.github/scripts/Test-HostedDesktop.ps1')) {
        $parseErrors=$null
        [Management.Automation.Language.Parser]::ParseFile((Join-Path $repo $path),[ref]$null,[ref]$parseErrors) | Out-Null
        if ($parseErrors.Count) { throw 'Parser error' }
    }
}
Check 'native declarations compile and DEVMODE ABI is 220 bytes' {
    if (-not ('HostedDesktopNative' -as [type])) { Add-Type -Path (Join-Path $repo 'scripts/HostedDesktop.Native.cs') }
    if ([Runtime.InteropServices.Marshal]::SizeOf([type][HostedDesktopNative+Mode]) -ne 220) { throw 'DEVMODE ABI mismatch' }
}
Check 'taskbar selection ignores a ManagedShell owner before Explorer' {
    $selected = [HostedDesktopNative]::SelectExplorerTaskbar([IntPtr[]]@(101,202), [uint[]]@(11,22), [string[]]@('Shell_TrayWnd','Shell_TrayWnd'), 22, 11)
    if ($selected -ne [IntPtr]202) { throw 'The first class match is not necessarily Explorer.' }
}
Check 'taskbar selection rejects missing shell self and wrong class' {
    foreach ($pair in @(@(0,11),@(11,11))) {
        if ([HostedDesktopNative]::SelectExplorerTaskbar([IntPtr[]]@(101), [uint[]]@(11), [string[]]@('Shell_TrayWnd'), $pair[0], $pair[1]) -ne [IntPtr]::Zero) { throw 'Unverified shell accepted.' }
    }
    if ([HostedDesktopNative]::SelectExplorerTaskbar([IntPtr[]]@(202), [uint[]]@(22), [string[]]@('OtherWindow'), 22, 11) -ne [IntPtr]::Zero) { throw 'Wrong taskbar class accepted.' }
}
Check 'taskbar selection fails closed for ambiguous Explorer bars' {
    if ([HostedDesktopNative]::SelectExplorerTaskbar([IntPtr[]]@(202,303), [uint[]]@(22,22), [string[]]@('Shell_TrayWnd','Shell_TrayWnd'), 22, 11) -ne [IntPtr]::Zero) { throw 'Ambiguous taskbar accepted.' }
}
Check 'taskbar selection rejects inconsistent inventory' {
    [HostedDesktopNative]::SelectExplorerTaskbar([IntPtr[]]@(202), [uint[]]@(), [string[]]@('Shell_TrayWnd'), 22, 11)
} -Reject
Check 'recovery mode cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -RecoveryScenarios -AfterBin 'missing' -RecoveryFixture 'missing' -OutputDirectory (Join-Path $workspace 'recovery-must-not-exist')
} -Reject
Check 'recovery rejection has no output side effects' {
    if (Test-Path (Join-Path $workspace 'recovery-must-not-exist')) { throw 'Output created before preflight' }
}
Check 'recovery module parses' {
    $parseErrors=$null
    [Management.Automation.Language.Parser]::ParseFile((Join-Path $repo 'scripts/HostedRecovery.psm1'),[ref]$null,[ref]$parseErrors) | Out-Null
    if ($parseErrors.Count) { throw 'Parser error' }
}
Check 'launcher names cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -LauncherNames -OutputDirectory (Join-Path $workspace 'launcher-must-not-exist')
} -Reject
Check 'launcher rejection has no output side effects' {
    if (Test-Path (Join-Path $workspace 'launcher-must-not-exist')) { throw 'Output created before preflight' }
}
Check 'launcher scenario retains source pin and synthetic-only capture routing' {
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"LauncherNames"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$LauncherNames' -or $wrapperSource -notmatch '\$TaskbarNames,\$ProgramsRecovery,\$LauncherNames') { throw 'Missing launcher guard routing' }
}
Check 'tray settings names cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -TraySettingsNames -OutputDirectory (Join-Path $workspace 'tray-must-not-exist')
} -Reject
Check 'tray rejection has no output side effects' {
    if (Test-Path (Join-Path $workspace 'tray-must-not-exist')) { throw 'Output created before preflight' }
}
Check 'tray settings scenario retains source pin and exclusive selection' {
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"TraySettingsNames"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$TraySettingsNames' -or $wrapperSource -notmatch '\$LauncherNames,\$TraySettingsNames') { throw 'Missing tray guard routing' }
}
Check 'task interactions cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -TaskInteractions -OutputDirectory (Join-Path $workspace 'interactions-must-not-exist')
} -Reject
Check 'task interaction rejection has no output side effects' {
    if (Test-Path (Join-Path $workspace 'interactions-must-not-exist')) { throw 'Output created before preflight' }
}
Check 'task interaction routing retains source pin and exclusive selection' {
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"TaskInteractions"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$TaskInteractions' -or $wrapperSource -notmatch '\$TraySettingsNames,\$TaskInteractions') { throw 'Missing interaction guard routing' }
}
Check 'live reload cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -SettingsLiveReload -OutputDirectory (Join-Path $workspace 'reload-must-not-exist')
} -Reject
Check 'live reload rejection has no output side effects' {
    if (Test-Path (Join-Path $workspace 'reload-must-not-exist')) { throw 'Output created before preflight' }
}
Check 'live reload routing retains source pin and exclusive selection' {
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"SettingsLiveReload"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$SettingsLiveReload' -or $wrapperSource -notmatch '\$TaskInteractions,\$SettingsLiveReload') { throw 'Missing live reload guards' }
}
Check 'alias refresh cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -AliasRefresh -OutputDirectory (Join-Path $workspace 'aliases-must-not-exist')
} -Reject
Check 'alias refresh rejection has no output side effects' {
    if (Test-Path (Join-Path $workspace 'aliases-must-not-exist')) { throw 'Output created before preflight' }
}
Check 'alias refresh routing retains source pin and exclusive selection' {
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"AliasRefresh"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$AliasRefresh' -or $wrapperSource -notmatch '\$SettingsLiveReload,\$AliasRefresh') { throw 'Missing alias refresh guards' }
}
Check 'alias editor cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -AliasEditor -OutputDirectory (Join-Path $workspace 'alias-editor-must-not-exist')
} -Reject
Check 'alias editor rejection has no output side effects' {
    if (Test-Path (Join-Path $workspace 'alias-editor-must-not-exist')) { throw 'Output created before preflight' }
}
Check 'alias editor routing retains source pin and exclusive selection' {
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"AliasEditor"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$AliasEditor' -or $wrapperSource -notmatch '\$AliasRefresh,\$AliasEditor') { throw 'Missing alias editor guards' }
}
Check 'synthetic settings bootstrap supports current and historical binaries' {
    $bootstrap = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/SyntheticSettings.cs') -Raw
    if ($bootstrap -notmatch '"_startup"' -or $bootstrap -notmatch '"published"' -or $bootstrap -notmatch '"_isInitializing"' -or $bootstrap -notmatch '"instance"') { throw 'Missing bootstrap compatibility' }
    foreach ($name in 'ComponentScenario','LauncherNamesScenario','ProgramsRecoveryScenario','SettingsUpdateScenario','TaskInteractionsScenario','TaskbarNamesScenario','TraySettingsNamesScenario','MenuCompositionScenario') {
        $source = Get-Content -LiteralPath (Join-Path $repo "PlanB Desktop/Tests/PlanBDesktop.ComponentHost/$name.cs") -Raw
        if ($source -notmatch 'SyntheticSettings.Publish' -or $source -match 'GetField\("instance"|GetField\("_isInitializing"') { throw 'Stale synthetic bootstrap' }
    }
}
Check 'menu composition cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -MenuComposition -OutputDirectory (Join-Path $workspace 'menus-must-not-exist')
} -Reject
Check 'menu composition rejection has no output side effects' {
    if (Test-Path (Join-Path $workspace 'menus-must-not-exist')) { throw 'Output created before preflight' }
}
Check 'menu composition routing retains source pin and exclusive selection' {
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"MenuComposition"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$MenuComposition' -or $wrapperSource -notmatch '\$AliasEditor,\$MenuComposition') { throw 'Missing menu composition guards' }
}
Check 'menu extras host cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -MenuExtrasHost -OutputDirectory (Join-Path $workspace 'widgets-must-not-exist')
} -Reject
Check 'menu extras host rejection has no output side effects' {
    if (Test-Path (Join-Path $workspace 'widgets-must-not-exist')) { throw 'Output created before preflight' }
}
Check 'menu extras routing retains source pin and exclusive selection' {
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"MenuExtrasHost"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$MenuExtrasHost' -or $wrapperSource -notmatch '\$MenuComposition,\$MenuExtrasHost' -or
        $wrapperSource -notmatch '\$MenuExtrasHost\) \{ @\(''MenuExtrasHost''\)' ) { throw 'Missing menu extras host guards' }
    $scenario = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/MenuExtrasHostScenario.cs') -Raw
    if ($scenario -notmatch 'SyntheticSettings.Publish' -or $scenario -notmatch 'RestartExplorer' -or
        $scenario -notmatch 'menu-extras-host' -or $scenario -notmatch '\.uia.json') { throw 'Missing widget integration evidence' }
}
Check 'navigation widgets cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -NavigationWidgets -OutputDirectory (Join-Path $workspace 'navigation-must-not-exist')
} -Reject
Check 'navigation rejection preserves output and source pin guards' {
    if (Test-Path (Join-Path $workspace 'navigation-must-not-exist')) { throw 'Output created before preflight' }
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"NavigationWidgets"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$NavigationWidgets' -or $wrapperSource -notmatch '\$MenuExtrasHost,\$NavigationWidgets' -or
        $wrapperSource -notmatch '\$NavigationWidgets\) \{ @\(''NavigationWidgets''\)') { throw 'Missing navigation guards' }
}
Check 'task widgets cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -TaskWidgets -OutputDirectory (Join-Path $workspace 'task-widgets-must-not-exist')
} -Reject
Check 'task widget routing retains source pin and exclusive selection' {
    if (Test-Path (Join-Path $workspace 'task-widgets-must-not-exist')) { throw 'Output created before preflight' }
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"TaskWidgets"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$TaskWidgets' -or $wrapperSource -notmatch '\$NavigationWidgets,\$TaskWidgets' -or
        $wrapperSource -notmatch '\$TaskWidgets\) \{ @\(''TaskWidgets''\)') { throw 'Missing task widget guards' }
}
Check 'horizontal bars cannot bypass explicit hosted review' {
    & (Join-Path $repo 'scripts/HostedDesktop.ps1') -Scale Low -Phase Create -TrustedRepository trusted/reviewed -ReviewedHeadSha $sha -ApprovedPullRequest 7 -ApprovedHeadRef ci/reviewed -ApprovedBaseRef base-reviewed -HorizontalBars -OutputDirectory (Join-Path $workspace 'horizontal-bars-must-not-exist')
} -Reject
Check 'horizontal bar routing retains source pin and exclusive selection' {
    if (Test-Path (Join-Path $workspace 'horizontal-bars-must-not-exist')) { throw 'Output created before preflight' }
    $hostSource = Get-Content -LiteralPath (Join-Path $repo 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/Program.cs') -Raw
    $wrapperSource = Get-Content -LiteralPath (Join-Path $repo 'scripts/HostedDesktop.ps1') -Raw
    if ($hostSource -notmatch '"HorizontalBars"' -or $hostSource -notmatch 'if \(names\) VerifyTaskSource' -or
        $wrapperSource -notmatch '-not \$HorizontalBars' -or $wrapperSource -notmatch '\$TaskWidgets,\$HorizontalBars' -or
        $wrapperSource -notmatch '\$HorizontalBars\) \{ @\(''HorizontalBars''\)') { throw 'Missing horizontal guards' }
    if ([regex]::Matches($wrapperSource, 'if \(\$TraySettingsNames -or \$HorizontalBars\) \{').Count -ne 2 -or
        $wrapperSource -notmatch 'if \(-not \$componentReport.restart\)' -or
        $wrapperSource.IndexOf('$report.shellRenewedAfterComponent = $true') -gt $wrapperSource.IndexOf("if (`$componentExit -ne 0)")) {
        throw 'Missing Explorer restart receipt or failure-path cleanup refresh'
    }
}
@{ passed=$cases.Count; systemCalls=0; cases=@($cases) } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $ResultsDirectory 'results.json')
Write-Output "Hosted desktop contracts: $($cases.Count) passed; no desktop system calls."
exit 0
