#requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Bin,[Parameter(Mandatory)][string]$Out)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ([Environment]::Version.Major -ne 10 -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {throw 'Requires .NET 10 AMD64.'}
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
$type=$assembly.GetType('CairoDesktop.Common.FolderView',$true)
$folderType=[ManagedShell.ShellFolders.ShellFolder]
$canDispose=[IDisposable].IsAssignableFrom($type)
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Collections;
using System.Reflection;
using System.Threading;
using System.Runtime.CompilerServices;

public sealed class ViewLifetimeTrial
{
    public sealed class Reader
    {
        public bool Fail;
        public int ThreadId=Environment.CurrentManagedThreadId;
        public static int Calls;
        public DateTime Get(string path)
        {
            Interlocked.Increment(ref Calls);
            if (Fail) throw new InvalidOperationException("Reader fixture exactly once");
            return File.GetLastWriteTimeUtc(path);
        }
    }
    public static WeakReference ControlAlive;
    private static object retained;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void HoldControl()
    {
        retained = new Reader();
        ControlAlive = new WeakReference(retained);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ReleaseControl() {retained = null;}
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static WeakReference Probe(Type type, Type folderType, string dir, string scenario)
    {
        var reader = new Reader {Fail = scenario == "throw"};
        var sentinel = new WeakReference(reader);
        using (var folder = (IDisposable)Activator.CreateInstance(folderType, dir, IntPtr.Zero, false, false))
        {
            var items = (IList)folderType.GetProperty("Files").GetValue(folder);
            if (items.Count != 3) throw new InvalidOperationException("Fixture size");
            var ctor = type.GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null,
                new Type[] {folderType, typeof(Func<string, DateTime>)}, null);
            object view = null;
            try {view=ctor.Invoke(new object[] {folder, new Func<string, DateTime>(reader.Get)});}
            catch(TargetInvocationException ex) when(reader.Fail && ex.GetBaseException().Message=="Reader fixture exactly once") {return sentinel;}
            if (reader.Fail) throw new InvalidOperationException("Expected caller fault");
            if (scenario=="queue" || scenario=="worker")
            {
                var item=items[1];
                item.GetType().GetMethod("Refresh",new[]{typeof(bool)}).Invoke(item,new object[]{false});
            }
            if(scenario!="abandon" && view is IDisposable cleanup)
            {
                if(scenario=="worker")
                {
                    Exception problem=null;
                    var t=new Thread(() => {try {cleanup.Dispose();}catch(Exception e){problem=e;}});
                    t.IsBackground=true;
                    t.Start();
                    if(!t.Join(3000)) throw new TimeoutException("Dispose worker blocked");
                    if(problem!=null) throw new ApplicationException("Worker cleanup",problem);
                }
                else {cleanup.Dispose();cleanup.Dispose();}
            }
            return sentinel;
        }
    }
}
'@
Add-Type -AssemblyName WindowsBase
$ui=[System.Windows.Threading.Dispatcher]::CurrentDispatcher
function Invoke-CollectionCheck {
    for($i=1;$i -le 5;$i++){
        $ui.Invoke([Action]{},[Windows.Threading.DispatcherPriority]::ApplicationIdle)
        [GC]::Collect()
        [GC]::WaitForPendingFinalizers()
        [GC]::Collect()
    }
}
foreach($i in 1..3){[IO.File]::WriteAllText((Join-Path $fixture "t-$i.txt"),'synthetic')}
[ViewLifetimeTrial]::HoldControl()
Invoke-CollectionCheck
if(![ViewLifetimeTrial]::ControlAlive.IsAlive){throw 'Positive GC control lost.'}
[ViewLifetimeTrial]::ReleaseControl()
Invoke-CollectionCheck
if([ViewLifetimeTrial]::ControlAlive.IsAlive){throw 'Negative GC control retained.'}
$items=@()
$modes=if($canDispose){@('abandon','dispose','queue','worker','throw')}else{@('abandon','throw')}
foreach($mode in $modes){
    $prev=[ViewLifetimeTrial+Reader]::Calls
    $probe=[ViewLifetimeTrial]::Probe($type,$folderType,$fixture,$mode)
    $loaded=[ViewLifetimeTrial+Reader]::Calls
    Invoke-CollectionCheck
    $alive=$probe.IsAlive
    $after=[ViewLifetimeTrial+Reader]::Calls
    $items+=[pscustomobject]@{mode=$mode;retained=$alive;reads=$loaded-$prev;lateReads=$after-$loaded;success=(!$alive -and $loaded -gt $prev -and $after -eq $loaded)}
}
$batch=for($i=0;$i -lt 16;$i++){[ViewLifetimeTrial]::Probe($type,$folderType,$fixture,'abandon')}
if($batch.Count -ne 16){throw 'Missing lifetime probes.'}
Invoke-CollectionCheck
$held=@($batch | Where-Object IsAlive).Count
$ui.InvokeShutdown()
for($j=0;$j -lt 5;$j++){[GC]::Collect();[GC]::WaitForPendingFinalizers();[GC]::Collect()}
$afterShutdown=@($batch|Where-Object IsAlive).Count
Write-Host "Private STA, $held/16 retained before shutdown, $afterShutdown after shutdown."
$items+=[pscustomobject]@{mode='abandon16';retained=$held;shutdownRetained=$afterShutdown;success=($held -eq 0 -and $afterShutdown -eq 0)}
$bad=@($items |Where-Object {!$_.success})
$report=[ordered]@{start=$start.ToString('o');finish=[DateTime]::UtcNow.ToString('o');runtime=[Environment]::Version.ToString();arch=[Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString();common=(Get-FileHash -LiteralPath (Join-Path $Bin 'CairoDesktop.Common.dll')).Hash;cases=$items;passed=($bad.Count -eq 0);disposable=$canDispose}
$report|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $Out 'lifetime.json')
$items | Format-Table -AutoSize
if($bad.Count){throw "Lifetime checks failed: $($bad.Count)"}
