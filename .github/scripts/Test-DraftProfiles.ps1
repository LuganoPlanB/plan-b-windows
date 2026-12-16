#requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('x64')][string]$Profile)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:GITHUB_REPOSITORY -ne 'jaromil/cairoshell' -or $env:GITHUB_EVENT_NAME -ne 'pull_request' -or
    $env:GITHUB_HEAD_REF -ne 'ci/readiness-windows-20261216' -or $env:GITHUB_BASE_REF -ne 'feat/sort-newest-first' -or
    $env:REVIEWED_HEAD -notmatch '^[a-f0-9]{40}$' -or (git rev-parse HEAD) -cne $env:REVIEWED_HEAD) {
    throw 'Use the reviewed draft on a clean hosted runner.'
}
$machine='Amd64'
$rid="win-$Profile"
$folder='x64'
$root=Join-Path $env:GITHUB_WORKSPACE 'Cairo Desktop/Cairo Desktop'
$publish=Join-Path $root "bin/Release/net10.0-windows/publish-$folder"
$out=Join-Path $env:GITHUB_WORKSPACE 'artifacts/profile-check'
if((Test-Path -LiteralPath $publish) -or (Test-Path -LiteralPath $out)){throw 'Expected a new build tree.'}
$profileRoot=Join-Path $root 'Properties/PublishProfiles'
$profiles=@(Get-ChildItem -LiteralPath $profileRoot -File -Filter '*.pubxml'|ForEach-Object { $_.BaseName })
if (Compare-Object $profiles @('x64')){throw 'Unexpected publish profile list.'}
$wrappers=@(Get-ChildItem -LiteralPath Installer -File -Filter 'CairoShell_*.nsi'|ForEach-Object { $_.BaseName })
if (Compare-Object $wrappers @('CairoShell_x64')){throw 'Unexpected launcher matrix.'}
[xml]$profileXml=Get-Content -LiteralPath (Join-Path $profileRoot "$Profile.pubxml") -Raw
$props=$profileXml.Project.PropertyGroup
if ($props.RuntimeIdentifier -ne $rid -or $props.SelfContained -ne 'True' -or
    $props.TargetFramework -cne 'net10.0-windows' -or $props.PublishReadyToRun -ne 'True' -or
    $props.DefineConstants.Split(';') -notcontains 'ENABLEFIRSTRUN') {throw 'Unsupported deployment properties.'}
$wrapper=Get-Content -LiteralPath "Installer/CairoShell_$Profile.nsi" -Raw
if(!$wrapper.Contains(('!define ARCNAME "' + $folder + '"')) -or !$wrapper.Contains('!define NETTARGET "net10.0-windows"')){throw 'Wrong NSIS input selection.'}
New-Item -ItemType Directory -Path $out | Out-Null
function Get-StagedInventory([string]$Pass){
    $work=Join-Path $env:GITHUB_WORKSPACE "artifacts/profile-$Pass"
    if(Test-Path -LiteralPath $work){throw 'Fresh intermediates required.'}
    & pwsh -NoProfile -NonInteractive -File ./build.ps1 -Target Publish -Profile $Profile -ArtifactsDirectory $work | Out-Host
    if($LASTEXITCODE){throw "Publish failed for $Profile $Pass"}
    $rows=@(Get-ChildItem -LiteralPath (Join-Path $work 'runs') -Recurse -File -Filter summary.json)
    if($rows.Count -ne 1){throw 'Missing or duplicate publish receipt.'}
    $receipt=Get-Content -LiteralPath $rows[0].FullName -Raw|ConvertFrom-Json
    if(!$receipt.succeeded -or $receipt.target -ne 'Publish' -or $receipt.profile -ne $Profile -or
        [IO.Path]::GetFullPath($receipt.publishDirectory) -ne [IO.Path]::GetFullPath($publish) -or
        @($receipt.commands|Where-Object exit -ne 0).Count -or
        @($receipt.commands|Where-Object {$_.arguments[0] -eq 'restore' -and $_.arguments -contains '--locked-mode'}).Count -ne 1 -or
        @($receipt.commands|Where-Object {$_.arguments[0] -eq 'publish' -and $_.arguments -contains 'net10.0-windows' -and $_.arguments -contains 'Release' -and $_.arguments -contains '-p:RestoreLockedMode=true'}).Count -ne 1) {throw 'Unexpected publish command or result.'}
    $runtime=Get-Content -Raw -LiteralPath (Join-Path $publish 'CairoDesktop.runtimeconfig.json')|ConvertFrom-Json
    $deps=Get-Content -Raw -LiteralPath (Join-Path $publish 'CairoDesktop.deps.json')|ConvertFrom-Json -AsHashtable
    $frameworks=@($runtime.runtimeOptions.includedFrameworks)
    if ($runtime.runtimeOptions.tfm -cne 'net10.0' -or $deps.runtimeTarget.name -cne ".NETCoreApp,Version=v10.0/$rid" -or
        (Compare-Object $frameworks.name @('Microsoft.NETCore.App','Microsoft.WindowsDesktop.App')) -or
        @($frameworks | Where-Object { $_.version -notmatch '^10[.]0[.][0-9]+$' }).Count -or
        @($frameworks.version|Select-Object -Unique).Count -ne 1) {throw 'Unexpected included runtime, version or RID.'}
    $binary=@()
    foreach($name in 'CairoDesktop.exe','CairoDesktop.dll','CairoDesktop.Common.dll','ManagedShell.ShellFolders.dll','coreclr.dll','hostfxr.dll','hostpolicy.dll','WinSparkle.dll'){
        $path=Join-Path $publish $name
        $pe=[Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($path))
        try {
            $headers=$pe.PEHeaders
            $actual=$headers.CoffHeader.Machine.ToString()
            if($actual -cne $machine){throw "Incorrect architecture for $name."}
            $ready=$null
            if($name -in 'CairoDesktop.dll','CairoDesktop.Common.dll','ManagedShell.ShellFolders.dll'){
                $ready=$headers.CorHeader.ManagedNativeHeaderDirectory.Size
                if ($ready -le 0){throw "Missing ReadyToRun metadata for $name."}
            }
            $binary+=@(@{file=$name;machine=$actual;nativeHeader=$ready})
        }finally{$pe.Dispose()}
    }
    $digest=[ordered]@{}
    foreach($file in Get-ChildItem -LiteralPath $publish -File -Recurse -Force|Sort-Object FullName){
        $fn=[IO.Path]::GetRelativePath($publish,$file.FullName).Replace('\','/')
        if ($fn.Contains('..') -or $file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected path in publish tree.'}
        $digest[$fn]=(Get-FileHash -LiteralPath $file.FullName).Hash
    }
    Copy-Item -LiteralPath $rows[0].FullName -Destination (Join-Path $out "$Pass-build.json")
    [pscustomobject]@{pass=$Pass; sdk=$receipt.sdk; runtime=$frameworks; rid=$rid; pe=$binary;files=$digest}
}
$a=Get-StagedInventory first
$b=Get-StagedInventory second
if($a -is [array] -or $b -is [array] -or $a.pass -ne 'first' -or $b.pass -ne 'second'){throw 'Expected exactly one receipt per publish.'}
if((Compare-Object @($a.files.Keys) @($b.files.Keys)) -or $a.sdk -ne $b.sdk){throw 'Repeated builds changed inventory or SDK.'}
$changed=@($a.files.Keys|Where-Object {$a.files[$_] -cne $b.files[$_]})
$clean=git status --porcelain --untracked-files=all
if($LASTEXITCODE -or $clean){throw 'Publish modified source inputs.'}
@{head=$env:REVIEWED_HEAD;profile=$Profile;fileCount=$a.files.Count;different=$changed;passes=@($a,$b)} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $out 'runtime.json')
Write-Output "Runtime inventory $Profile $($a.files.Count) files, $($changed.Count) hashes differ with independent build roots."
