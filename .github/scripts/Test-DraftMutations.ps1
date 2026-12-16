#requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Bin,[Parameter(Mandatory)][string]$Out,[int]$Seed=530379,[ValidateRange(72,1000)][int]$Steps=240,[switch]$DifferentObject)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (![System.OperatingSystem]::IsWindows() -or [Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') { throw 'Needs Windows in STA.' }
$root=[IO.Path]::GetFullPath((Get-Location).Path) + [IO.Path]::DirectorySeparatorChar
$Bin=[IO.Path]::GetFullPath($Bin)
$Out=[IO.Path]::GetFullPath($Out)
foreach ($p in @($Bin,$Out)) {
    if (!$p.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)) {throw 'Use a dedicated path under this checkout.'}
    for ($cur=$p; $cur; $cur=Split-Path $cur -Parent) {
        if ((Test-Path -LiteralPath $cur) -and ((Get-Item -LiteralPath $cur).Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Linked path.'}
    }
}
if(Test-Path -LiteralPath $Out){throw 'Evidence directory already exists.'}
$start=[DateTime]::UtcNow
Add-Type -AssemblyName PresentationFramework, System.Windows.Forms
foreach($lib in 'ManagedShell.Interop.dll','ManagedShell.Common.dll','ManagedShell.ShellFolders.dll','CairoDesktop.Common.dll') {
    $assembly=[Reflection.Assembly]::LoadFrom((Join-Path $Bin $lib))
    if($assembly.Location -ne (Join-Path $Bin $lib)) {throw 'Assembly mismatch.'}
}
$fixture=Join-Path $Out 'fixture'
New-Item -ItemType Directory -Path $fixture | Out-Null
$origin=[DateTime]::new(2025,11,3,7,0,0,[DateTimeKind]::Utc)
$random=[Random]::new($Seed)
$paths=[Collections.Generic.List[string]]::new()
$values=@{}
for($i=0;$i -lt 62;$i++) {
    $name='sample{0:D4}.txt' -f $i
    $path=Join-Path $fixture $name
    [IO.File]::WriteAllBytes($path,[byte[]]@(55))
    $values[$name]=$random.Next(0,10)
    [IO.File]::SetLastWriteTimeUtc($path,$origin.AddMinutes($values[$name]))
    $paths.Add($path)
}
$folder=[ManagedShell.ShellFolders.ShellFolder]::new($fixture,[IntPtr]::Zero,$false,$false)
$files=$folder.Files
if($files.Count -ne 62){throw 'Bad enumeration.'}
$pool=[Collections.Generic.List[object]]::new()
foreach($item in $files){$pool.Add($item)}
$views=@()
$checks=0
$observed=0
$events=[ordered]@{insert=0;remove=0;replace=0;move=0;reset=0;refresh=0;burst=0;alias=0;removeAlias=0}
$report=[ordered]@{distinctWrapper=$DifferentObject.IsPresent;started=$start.ToString('o');seed=$Seed;steps=$Steps;os=[Environment]::OSVersion.Version.ToString();arch=[Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString();common=(Get-FileHash -LiteralPath (Join-Path $Bin 'CairoDesktop.Common.dll')).Hash;managed=(Get-FileHash -LiteralPath (Join-Path $Bin 'ManagedShell.ShellFolders.dll')).Hash;passed=$false}
$ui=[Windows.Threading.Dispatcher]::CurrentDispatcher
function Get-ObservedNames([object]$v) {
    $items=$v.DisplayItems
    $names=[Collections.Generic.List[string]]::new()
    for($idx=0;$idx -lt $items.Count;$idx++) { $names.Add([IO.Path]::GetFileName($items.GetItemAt($idx).Path)) }
    return ($names -join '|')
}
function Assert-SortedState([string]$At,[switch]$Pump) {
    $oracle=[Collections.Generic.List[string]]::new()
    foreach($f in $files){
        $key=[IO.Path]::GetFileName($f.Path)
        if(!$values.ContainsKey($key)){throw 'Unknown model key.'}
        $oracle.Add(('{0:D3}/{1}' -f (100 - $values[$key]),$key))
    }
    $oracle.Sort([StringComparer]::Ordinal)
    $expected=($oracle -replace '^[0-9]{3}/','') -join '|'
    $sw=[Diagnostics.Stopwatch]::StartNew()
    do {
        $matchesAll=$true
        foreach($v in $views){
            $actual=Get-ObservedNames $v
            if($actual -cne $expected){$matchesAll=$false;break}
        }
        if($matchesAll){break}
        if(!$Pump -or $sw.ElapsedMilliseconds -gt 3500){
            $report.mismatch=@{at=$At;expected=$expected;observed=$actual}
            throw "Incorrect order at $At"
        }
        $ui.Invoke([Action]{},[Windows.Threading.DispatcherPriority]::ApplicationIdle)
        [Threading.Thread]::Sleep(4)
    }while($true)
    $script:checks+=$views.Count
    $script:observed+=$oracle.Count*$views.Count
}
try {
    $views=@([CairoDesktop.Common.FolderView]::new($folder),[CairoDesktop.Common.FolderView]::new($folder))
    Assert-SortedState 'initial'
    for($step=0;$step -lt $Steps;$step++){
        $choice=$random.Next(0,13)
        if($files.Count -lt 12){$choice=0}
        if($files.Count -gt 72){$choice=1}
        $a=$random.Next(0,$files.Count)
        $b=$random.Next(0,$files.Count)
        $j=$random.Next(0,$paths.Count)
        if($choice -in 0,2,3){
            $fresh=[ManagedShell.ShellFolders.ShellFile]::new($folder,$paths[$j])
            $pool.Add($fresh)
            if($choice -eq 0 -or $choice -eq 2){$files.Insert($a,$fresh);$events.insert++}
            else{$files[$a]=$fresh;$events.replace++}
        }elseif($choice -in 1,4){
            $files.RemoveAt($a)
            $events.remove++
        }elseif($choice -in 5,6,7){
            $files.Move($a,$b)
            $events.move++
        }elseif($choice -eq 8){
            $alias=$files[$a]
            if($DifferentObject){
                $alias=[ManagedShell.ShellFolders.ShellFile]::new($folder,$files[$a].Path)
                $pool.Add($alias)
            }
            $files.Insert($b,$alias)
            $events.alias++
            Assert-SortedState "alias-$step"
            $files.RemoveAt($b)
            $events.removeAlias++
        }elseif($choice -eq 9 -and $events.reset -lt 3){
            $files.Clear()
            $events.reset++
            Assert-SortedState "empty-$step"
            for($t=0;$t -lt 24;$t++){$files.Add($pool[$t]);$events.insert++}
        }elseif($choice -in 9,10){
            $key=[IO.Path]::GetFileName($files[$a].Path)
            $values[$key]=$random.Next(0,70)
            [IO.File]::SetLastWriteTimeUtc($files[$a].Path,$origin.AddMinutes($values[$key]))
            foreach($v in $views){$v.DisplayItems.Refresh()}
            $events.refresh++
        }else{
            $f=$files[$a]
            $key=[IO.Path]::GetFileName($f.Path)
            $values[$key]=$random.Next(0,70)
            [IO.File]::SetLastWriteTimeUtc($f.Path,$origin.AddMinutes($values[$key]))
            for($k=0;$k -lt 9;$k++){$f.Refresh()}
            $events.burst++
        }
        Assert-SortedState "step-$step-choice-$choice" -Pump:($choice -in 11,12)
    }
    if($events.Values -contains 0){throw 'Mutation distribution missed a required operation.'}
    $ui.Invoke([Action]{},[Windows.Threading.DispatcherPriority]::ApplicationIdle)
    Assert-SortedState 'complete'
    $report.passed=$true
}finally{
    $report.ended=[DateTime]::UtcNow.ToString('o')
    $report.checks=$checks
    $report.observed=$observed
    $report.events=$events
    $report|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $Out 'stress.json')
    foreach($view in $views){ if($view -is [IDisposable]){$view.Dispose()} }
    $files.Clear()
    foreach($f in $pool){$f.Dispose()}
    $folder.Dispose()
}
"Sorted snapshots $checks, file positions $observed"
