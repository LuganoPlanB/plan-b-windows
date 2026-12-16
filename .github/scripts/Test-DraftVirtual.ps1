#requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:GITHUB_REPOSITORY -ne 'jaromil/cairoshell' -or $env:GITHUB_EVENT_NAME -ne 'pull_request' -or
    $env:GITHUB_HEAD_REF -ne 'ci/readiness-windows-20261216' -or $env:GITHUB_BASE_REF -ne 'feat/sort-newest-first' -or
    $env:REVIEWED_HEAD -notmatch '^[a-f0-9]{40}$' -or (git rev-parse HEAD) -cne $env:REVIEWED_HEAD) {
    throw 'Use the reviewed draft on a clean hosted runner.'
}
if ($env:RUNNER_ARCH -ne 'X64' -or [Environment]::Version.Major -ne 10 -or
    [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64' -or
    [Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {throw 'Requires AMD64 Windows, .NET 10 and STA.'}
$stamp=Get-Content -Raw -LiteralPath $env:GITHUB_EVENT_PATH | ConvertFrom-Json
if ($stamp.number -ne 1 -or !$stamp.pull_request.draft -or $stamp.pull_request.head.repo.full_name -cne 'jaromil/cairoshell' -or
    $stamp.pull_request.base.repo.full_name -cne 'jaromil/cairoshell' -or $stamp.pull_request.head.sha -cne $env:REVIEWED_HEAD) {throw 'Expected the reviewed test-only draft.'}
$bin=Join-Path $env:GITHUB_WORKSPACE 'artifacts/build/x64/bin/Cairo Desktop/release_net10.0-windows_win-x64'
$out=Join-Path $env:GITHUB_WORKSPACE 'artifacts/draft-wpf/virtual.json'
if (Test-Path -LiteralPath $out){throw 'Refusing stale evidence.'}
$state=[ordered]@{started=[datetime]::UtcNow.ToString('o');head=$env:REVIEWED_HEAD;reportedNames=0;runtime=[Environment]::Version.ToString();passed=$false;stage='assembly'}
$folder=$null
$live=$null
try {
    Add-Type -AssemblyName PresentationFramework,WindowsBase,System.Windows.Forms
    foreach($lib in 'ManagedShell.Interop.dll','ManagedShell.Common.dll','ManagedShell.ShellFolders.dll','CairoDesktop.Common.dll'){
        $path=Join-Path $bin $lib
        $a=[Reflection.Assembly]::LoadFrom($path)
        if ($a.Location -ne $path) {throw 'Unexpected assembly.'}
    }
    $state.common=(Get-FileHash -LiteralPath (Join-Path $bin 'CairoDesktop.Common.dll')).Hash
    $state.managed=(Get-FileHash -LiteralPath (Join-Path $bin 'ManagedShell.ShellFolders.dll')).Hash
    $state.stage='guard'
    Add-Type -TypeDefinition @'
using System;
public sealed class RejectVirtualMetadata
{
    public int Queries;
    public Func<string,DateTime> Guard()
    {
        return path => { System.Threading.Interlocked.Increment(ref Queries); throw new InvalidOperationException("Virtual keys must be names."); };
    }
}
'@
    $probe=[RejectVirtualMetadata]::new()
    $state.stage='open'
    $virtual=[ManagedShell.Common.Enums.ShellFolderPath]::ControlPanelFolder.Value
    if ($virtual -cne '::{21EC2020-3AEA-1069-A2DD-08002B30309D}'){throw 'Unexpected Control Panel namespace.'}
    $folder=[ManagedShell.ShellFolders.ShellFolder]::new($virtual,[IntPtr]::Zero,$false,$false)
    if ($folder.IsFileSystem -or $folder.IsDesktop -or $folder.Files.Count -lt 2) {throw 'Virtual items unavailable.'}
    $state.count=$folder.Files.Count
    $state.stage='reference'
    $expected=[Collections.Generic.List[object]]::new()
    foreach($entry in $folder.Files){
        if($entry.Path -ne '::{21EC2020-3AEA-1069-A2DD-08002B30309D}\::{98F2AB62-0E29-4E4C-8EE7-B542E66740B1}'){ $expected.Add($entry) }
    }
    if($expected.Count -lt 2){throw 'No comparable items.'}
    $state.filtered=$state.count-$expected.Count
    $state.stage='view'
    $ctor=[CairoDesktop.Common.FolderView].GetConstructor([Reflection.BindingFlags]'Instance,NonPublic',$null,[type[]]@([ManagedShell.ShellFolders.ShellFolder],[Func[string,DateTime]]),$null)
    $live=$ctor.Invoke([object[]]@($folder,$probe.Guard()))
    $q=$live.DisplayItems
    $state.stage='ordering'
    $state.passes=@()
    foreach($step in 'created','refreshed'){
        if ($step -eq 'refreshed'){ $q.Refresh() }
        if ($q.SortDescriptions.Count -ne 1 -or $q.SortDescriptions[0].PropertyName -cne 'DisplayName' -or
            $q.SortDescriptions[0].Direction.ToString() -cne 'Ascending' -or $q.Count -ne $expected.Count) {throw 'Changed virtual sort or filter.'}
        $prior=$null
        $strict=0
        $checked=0
        $remaining=[Collections.Generic.List[object]]::new($expected)
        $culture=$q.Culture ?? [Globalization.CultureInfo]::CurrentCulture
        $state.usesCurrentCulture=$null -eq $q.Culture
        $comparer=[Collections.Comparer]::new($culture)
        for($i=0;$i -lt $q.Count;$i++){
            $item=$q.GetItemAt($i)
            $match=-1
            for($j=0;$j -lt $remaining.Count;$j++){
                if ([object]::ReferenceEquals($item,$remaining[$j])){$match=$j;break}
            }
            if($match -lt 0){throw 'Missing, extra or repeated item.'}
            $remaining.RemoveAt($match)
            $name=$item.DisplayName
            if($i -gt 0){
                $cmp=$comparer.Compare($prior,$name)
                if($cmp -gt 0){throw 'Incorrect order.'}
                if($cmp -lt 0){$strict++}
                $checked++
            }
            $prior=$name
        }
        if ($remaining.Count -or $strict -eq 0 -or $checked -ne $q.Count-1 -or $probe.Queries -ne 0){throw 'Incomplete virtual checks.'}
        $state.passes+=@(@{phase=$step;items=$q.Count;compared=$checked;increasing=$strict;queries=$probe.Queries})
    }
    $state.stage='complete'
    $state.passed=$true
    Write-Host "Virtual folder checked on creation and refresh, $($q.Count) items, $($probe.Queries) date reads."
}catch{
    $state.failureType=$_.Exception.GetType().Name
    $state.failureCause=$_.Exception.GetBaseException().GetType().Name
    $state.line=$_.InvocationInfo.ScriptLineNumber
    throw "Control Panel check failed at $($state.stage), line $($state.line), exception $($state.failureType)"
}finally{
    if ($live -is [IDisposable]) { $live.Dispose() }
    if ($null -ne $folder) { $folder.Dispose() }
    $state.finished=[datetime]::UtcNow.ToString('o')
    $state|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $out -Encoding utf8
}
