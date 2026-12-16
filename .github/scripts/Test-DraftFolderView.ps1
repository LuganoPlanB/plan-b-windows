#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$ArtifactsDirectory = 'artifacts',
    [ValidateSet('x64')][string]$Profile = 'x64'
)
$ErrorActionPreference = 'Stop'
if ([Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') { throw 'Run this WPF check in a Windows STA.' }
$artifacts = [IO.Path]::GetFullPath($ArtifactsDirectory)
$arch = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
$osArch = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
if ($arch -ne $Profile -or $osArch -ne $Profile) { throw "Expected native $Profile. OS $osArch, PowerShell $arch." }
$bin = Join-Path $artifacts "build/$Profile/bin/Cairo Desktop/release_net10.0-windows_win-$Profile"
$machine = 'Amd64'
foreach ($file in 'CairoDesktop.exe','CairoDesktop.Common.dll') {
    $stream = [IO.File]::OpenRead((Join-Path $bin $file))
    try {
        $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $actual = $pe.PEHeaders.CoffHeader.Machine.ToString()
            if ($actual -ne $machine) { throw "$file is $actual, expected $machine." }
        } finally { $pe.Dispose() }
    } finally { $stream.Dispose() }
}
Add-Type -AssemblyName PresentationFramework, System.Windows.Forms
foreach ($lib in 'ManagedShell.Interop.dll','ManagedShell.Common.dll','ManagedShell.ShellFolders.dll','CairoDesktop.Common.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $bin $lib))
}
if ([CairoDesktop.Common.FolderView].Assembly.Location -ne (Join-Path $bin 'CairoDesktop.Common.dll')) {
    throw 'Production folder assembly did not load from the requested profile.'
}
$fixture = Join-Path $artifacts ('draft-fixture-' + [guid]::NewGuid().ToString('N'))
$out = Join-Path $artifacts 'draft-wpf'
New-Item -ItemType Directory -Path $fixture, $out -Force | Out-Null
$origin = [DateTime]::new(2025,1,1,9,0,0,[DateTimeKind]::Utc)
$names = @(foreach ($i in 0..79) {
    $name = 'Fixture-{0:D3}.txt' -f $i
    $path = Join-Path $fixture $name
    [IO.File]::WriteAllText($path, 'Draft test fixture')
    [IO.File]::SetLastWriteTimeUtc($path, $origin.AddMinutes($i))
    $name
})
[array]::Reverse($names)
$folder = [ManagedShell.ShellFolders.ShellFolder]::new($fixture, [IntPtr]::Zero, $false, $false)
try {
    if ($folder.Files.Count -ne $names.Count) { throw 'Shell folder enumeration failed.' }
    $view = [CairoDesktop.Common.FolderView]::new($folder)
    $list = [Windows.Controls.ListBox]::new()
    $list.DisplayMemberPath = 'DisplayName'
    $list.ItemsSource = $view.DisplayItems
    $list.Width = 420
    $list.Height = 300
    $list.FontSize = 16
    $root = [Windows.Controls.Grid]::new()
    [void]$root.Children.Add($list)
    [void]$list.ApplyTemplate()
    [Windows.Controls.VirtualizingPanel]::SetIsVirtualizing($list, $false)
    $root.Measure([Windows.Size]::new($list.Width,$list.Height))
    $root.Arrange([Windows.Rect]::new(0,0,$list.Width,$list.Height))
    $root.UpdateLayout()
    $root.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::ApplicationIdle)
    $root.UpdateLayout()
    if ($list.Items.Count -ne $names.Count) { throw 'Bound item count differs.' }
    for ($i=0; $i -lt $list.Items.Count; $i++) {
        if ([IO.Path]::GetFileName($list.Items[$i].Path) -cne $names[$i]) { throw "Incorrect newest-first order at index $i." }
    }
    $first = $list.ItemContainerGenerator.ContainerFromIndex(0)
    if ($null -eq $first -or $first.ActualHeight -le 0) { throw 'WPF did not lay out the first row.' }
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new(420,300,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($root)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.File]::Create((Join-Path $out 'folder-list.png'))
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
    $details = [ordered]@{
        common=(Get-FileHash -LiteralPath (Join-Path $bin 'CairoDesktop.Common.dll')).Hash
        managed=(Get-FileHash -LiteralPath (Join-Path $bin 'ManagedShell.ShellFolders.dll')).Hash
        head=(git rev-parse HEAD)
        processArchitecture=$arch; osArchitecture=$osArch; productionMachine=$machine
        target='net10.0-windows'; surface='Off-screen WPF ListBox bound to production FolderView'
        orderChecks=$names.Count; first=$names[0]; last=$names[-1]
        managedShell=[ManagedShell.ShellFolders.ShellFolder].Assembly.GetName().Version.ToString()
        os=[Environment]::OSVersion.Version.ToString()
        desktopSession=[Environment]::UserInteractive
        realGuestTest=$false
    }
    $details | ConvertTo-Json | Tee-Object -FilePath (Join-Path $out 'results.json')
} finally {
    if ($view -is [IDisposable]) { $view.Dispose() }
    $folder.Dispose()
}
