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
$seam=$type.GetMethod('ReadDateModified',[Reflection.BindingFlags]'Static,NonPublic')
if($null -eq $seam){throw 'Date reader seam missing'}
$reader=$seam.CreateDelegate([Func[string,datetime]])
$normal=[IO.Path]::Combine($fixture,'測試 - Å 📝.txt')
$deep=$fixture
while($deep.Length -lt 320){$deep=[IO.Path]::Combine($deep,'deliberately-long-chunk-0123456789')}
$long=[IO.Path]::Combine($deep,'deep timestamp.txt')
$edge=[IO.Path]::Combine($fixture,'first NTFS tick.txt')
$source=[DateTime]::new(2024,10,27,1,30,0,[DateTimeKind]::Utc).AddTicks(1234567)
[void][IO.Directory]::CreateDirectory($deep)
foreach($f in $normal,$long,$edge){
    [IO.File]::WriteAllBytes($f,[byte[]]@(1))
    [IO.File]::SetLastWriteTimeUtc($f,$source)
    if([IO.File]::GetLastWriteTimeUtc($f) -ne $source){throw 'Timestamp setup failed.'}
}
[IO.Directory]::SetLastWriteTimeUtc($deep,$source.AddSeconds(1))
[IO.File]::SetLastWriteTimeUtc($edge,[DateTime]::FromFileTimeUtc(1))
$cases=[Collections.Generic.List[object]]::new()
function Confirm-Reader([string]$label,[string]$p,[DateTime]$expected) {
    $actual=$reader.Invoke($p)
    $pass=$actual.Ticks -eq $expected.Ticks -and $actual.Kind -eq $expected.Kind
    $cases.Add([ordered]@{name=$label;passed=$pass;pathLength=$p.Length;expected=$expected.ToString('o');actual=$actual.ToString('o')})
}
Confirm-Reader 'multilingual-file' $normal $source
Confirm-Reader 'deep-file' $long $source
Confirm-Reader 'deep-directory' $deep $source.AddSeconds(1)
Confirm-Reader 'empty-path' '' ([DateTime]::MinValue)
Confirm-Reader 'invalid-with-real-prefix' ($normal+[char]0+'bad') ([DateTime]::MinValue)
Confirm-Reader 'ntfs-tick-1' $edge ([IO.File]::GetLastWriteTimeUtc($edge))
[IO.File]::SetLastWriteTimeUtc($edge,[DateTime]::FromFileTimeUtc(0))
$epoch=[IO.File]::GetLastWriteTimeUtc($edge)
Confirm-Reader 'ntfs-epoch-roundtrip' $edge $epoch
[IO.File]::SetLastWriteTimeUtc($normal,$source.AddHours(-1))
Confirm-Reader 'dst-overlap' $normal $source.AddHours(-1)
[IO.File]::Delete($normal)
Confirm-Reader 'deleted' $normal ([DateTime]::MinValue)
[IO.File]::WriteAllBytes($normal,[byte[]]@(2))
[IO.File]::SetLastWriteTimeUtc($normal,$source.AddHours(1))
Confirm-Reader 'recreated' $normal $source.AddHours(1)
$bad=@($cases|Where-Object {!$_.passed})
$report=[ordered]@{start=$start.ToString('o');finish=[DateTime]::UtcNow.ToString('o');runtime=[Environment]::Version.ToString();arch=[Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString();common=(Get-FileHash -LiteralPath (Join-Path $Bin 'CairoDesktop.Common.dll')).Hash;epochSet=($epoch.ToFileTimeUtc() -eq 0);cases=$cases;passed=$bad.Count -eq 0}
$report|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $Out 'timestamps.json')
"Timestamp cases $($cases.Count), failures $($bad.Count), exact NTFS epoch set = $($report.epochSet)."
if ($bad.Count){$bad|ConvertTo-Json -Depth 4;throw 'Timestamp edge case regression'}
