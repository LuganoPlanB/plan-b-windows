#requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Bin,[Parameter(Mandatory)][string]$Fixtures,[Parameter(Mandatory)][string]$Result,[int[]]$Sizes=@(1000,10000),[int]$Trials=3)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(![OperatingSystem]::IsWindows() -or [Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA'){throw 'Windows STA required.'}
foreach($p in $Bin,$Fixtures,$Result){
    if(![IO.Path]::GetFullPath($p).StartsWith((Get-Location).Path+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Only in-checkout inputs allowed.'}
    for($dir=$p;$dir;$dir=Split-Path -Parent $dir){
        if((Test-Path -LiteralPath $dir) -and ((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Link rejected.'}
    }
}
if(Test-Path -LiteralPath $Result){throw 'Evidence must be new.'}
$Bin=[IO.Path]::GetFullPath($Bin)
$Fixtures=[IO.Path]::GetFullPath($Fixtures)
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms
foreach ($name in 'ManagedShell.Interop.dll','ManagedShell.Common.dll','ManagedShell.ShellFolders.dll','CairoDesktop.Common.dll') {
    $f=Join-Path $Bin $name
    $a=[Reflection.Assembly]::LoadFrom($f)
    if ($a.Location -ne $f) {throw 'Assembly identity mismatch.'}
}
$expected=@{
    1000='1BD911F9B382E254BC9B026E8299927C7F90DD0391A4BDD406C7C3668B87A907'
    10000='8990B01890B9984EB2768B7742B28D6D68B86225173DCED45255D50E4E8F82C4'
}
$dispatcher=[Windows.Threading.Dispatcher]::CurrentDispatcher
$summary=[ordered]@{start=[DateTime]::UtcNow.ToString('o');psVersion=$PSVersionTable.PSVersion.ToString();runtime=[Runtime.InteropServices.RuntimeInformation]::FrameworkDescription;os=[Environment]::OSVersion.Version.ToString();arch=[Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString();common=(Get-FileHash -LiteralPath (Join-Path $Bin 'CairoDesktop.Common.dll')).Hash;managed=(Get-FileHash -LiteralPath (Join-Path $Bin 'ManagedShell.ShellFolders.dll')).Hash;loadAsync=$true;watch=$false;pollMs=16;trials=$Trials;rows=@();passed=$false}
function Invoke-FolderTrial([int]$Size,[int]$Trial) {
    $d=Join-Path $Fixtures $Size
    if ([IO.Directory]::GetFiles($d).Count -ne $Size -or ([IO.File]::GetAttributes($d) -band [IO.FileAttributes]::ReparsePoint)) {throw 'Seed directory mismatch.'}
    $frame=[Windows.Threading.DispatcherFrame]::new()
    $timer=[Windows.Threading.DispatcherTimer]::new([Windows.Threading.DispatcherPriority]::Input)
    $timer.Interval=[TimeSpan]::FromMilliseconds(16)
    $times=[Collections.Generic.List[double]]::new()
    $state=@{error='';reached=$false;at=0;count=0}
    $watch=[Diagnostics.Stopwatch]::new()
    $tick=[EventHandler]{
        try {
            $t=$watch.Elapsed.TotalMilliseconds
            $times.Add($t)
            $state.count=$view.DisplayItems.Count
            if($state.count -eq $Size -or $t -gt 300000 -or ($state.count -gt $Size)){
                $state.at=$t
                $state.reached=($state.count -eq $Size)
                $frame.Continue=$false
            }
        }catch{
            $state.error=$_.Exception.GetType().Name
            $frame.Continue=$false
        }
    }
    $timer.add_Tick($tick)
    $folder=$null
    $view=$null
    try {
        $gc0=[GC]::CollectionCount(0)
        $gc2=[GC]::CollectionCount(2)
        $bytes=[GC]::GetAllocatedBytesForCurrentThread()
        $watch.Start()
        $folder=[ManagedShell.ShellFolders.ShellFolder]::new($d,[IntPtr]::Zero,$true,$false)
        $view=[CairoDesktop.Common.FolderView]::new($folder)
        $initial=$view.DisplayItems.Count
        $opened=$watch.Elapsed.TotalMilliseconds
        $timer.Start()
        [Windows.Threading.Dispatcher]::PushFrame($frame)
        $watch.Stop()
        $timer.Stop()
        $allocated=[GC]::GetAllocatedBytesForCurrentThread()-$bytes
        $collections0=[GC]::CollectionCount(0)-$gc0
        $collections2=[GC]::CollectionCount(2)-$gc2
        if(!$state.reached -or $state.error -or $folder.Files.Count -ne $Size) {throw "Enumeration did not complete. $Size trial $Trial. Count $($state.count) $($state.error)"}
        $dispatcher.Invoke([Action]{},[Windows.Threading.DispatcherPriority]::ApplicationIdle)
        $names=[Collections.Generic.List[string]]::new()
        for($k=0;$k -lt $view.DisplayItems.Count;$k++) {
            $names.Add([IO.Path]::GetFileName($view.DisplayItems.GetItemAt($k).Path))
        }
        $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($names -join [char]10))))
        $gap=0.0
        $last=0.0
        foreach($n in $times) {$gap=[Math]::Max($gap,$n-$last);$last=$n}
        $one=[ordered]@{trial=$Trial;size=$Size;elapsedMs=$state.at;openedMs=$opened;initial=$initial;count=$names.Count;order=$hash;exact=($hash -ceq $expected[$Size]);uiBytes=$allocated;gen0=$collections0;gen2=$collections2;inputTicks=$times.Count;maxInputGapMs=$gap;ended=[DateTime]::UtcNow.ToString('o')}
        $summary.rows+=@($one)
        Write-Host ("Async load {0} trial {1} opened at {2:N2} ms (+{3}) all {4:N2} ms, UI {5:N1} MB, input gap {6:N1} ms, exact {7}" -f $Size,$Trial,$opened,$initial,$state.at,($allocated/1MB),$gap,$one.exact)
        if(!$one.exact){throw 'Incorrect incremental newest-first order.'}
    }finally{
        $timer.Stop()
        $timer.remove_Tick($tick)
        if($view -is [IDisposable]){$view.Dispose()}
        if($null -ne $folder){$folder.Dispose()}
        $dispatcher.Invoke([Action]{},[Windows.Threading.DispatcherPriority]::ApplicationIdle)
    }
}
try {
    Invoke-FolderTrial -Size 1000 -Trial 0
    foreach($size in $Sizes){
        for($i=1;$i -le $Trials;$i++){Invoke-FolderTrial -Size $size -Trial $i}
    }
    $summary.passed=$true
}finally{
    $summary.end=[DateTime]::UtcNow.ToString('o')
    $summary|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $Result -Encoding utf8
}
