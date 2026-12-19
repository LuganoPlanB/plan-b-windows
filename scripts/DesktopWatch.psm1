#requires -Version 7.0
$ErrorActionPreference = 'Stop'

function Get-DesktopSourceStamp([string]$Root) {
    # Poll metadata, including filenames, so editor rename-on-save and edits
    # during a build survive. Never descend into generated or linked trees.
    $pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new((Join-Path $Root 'Cairo Desktop')))
    $files = [Collections.Generic.List[string]]::new()
    foreach ($name in 'global.json','version.json','Directory.Build.props','Directory.Build.targets','Directory.Packages.props') {
        $file = [IO.FileInfo]::new((Join-Path $Root $name))
        if ($file.Exists) { $files.Add("$name $($file.Length) $($file.LastWriteTimeUtc.Ticks)") }
    }
    while ($pending.Count) {
        $directory = $pending.Pop()
        foreach ($item in $directory.EnumerateFileSystemInfos()) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
            if ($item -is [IO.DirectoryInfo]) {
                if ($item.Name -notin 'bin','obj','.vs','Tests','Cairo Explorer') { $pending.Push($item) }
            } elseif ($item.Extension -in '.cs','.xaml','.csproj','.props','.targets','.manifest','.json','.config','.resx','.png','.ico','.jpg','.ps' -and
                      $item.Name -notlike '*_wpftmp.csproj') {
                $files.Add("$($item.FullName) $($item.Length) $($item.LastWriteTimeUtc.Ticks)")
            }
        }
    }
    $files.Sort([StringComparer]::Ordinal)
    $files -join "`n"
}

function Start-DesktopPreview([Diagnostics.ProcessStartInfo]$Info) {
    $Info.UseShellExecute = $false
    $Info.RedirectStandardInput = $true
    $Info.Environment['PLANB_DESKTOP_WATCH'] = '1'
    [Diagnostics.Process]::Start($Info)
}

function Stop-DesktopPreview([Diagnostics.Process]$Child) {
    if (!$Child) { return }
    if (!$Child.HasExited) {
        $Child.StandardInput.Close()
        if (!$Child.WaitForExit(15000)) {
            throw "Desktop PID $($Child.Id) is still running. Reload stopped without forcing an exit."
        }
    }
    if ($Child.ExitCode -notin 0,75) {
        throw "Desktop exited with code $($Child.ExitCode). Close any other copy and check the profile logs."
    }
    $Child.Dispose()
}

function Invoke-DesktopWatch([string]$Root, [string]$Session, [scriptblock]$Build, [scriptblock]$Launch) {
    $child = $null
    $current = $null
    $lastBuild = $null
    $previous = $null
    try {
        while ($true) {
            if ($child -and $child.HasExited) {
                # An explicit restart comes back through the watcher. Exit from
                # the menu ends this session, even if a save was pending.
                if ($child.ExitCode -ne 75) { break }
                $child.Dispose()
                $child = & $Launch $current $true
            }

            try { $stamp = Get-DesktopSourceStamp $Root }
            catch [IO.FileNotFoundException], [IO.DirectoryNotFoundException] {
                Start-Sleep -Milliseconds 250
                continue
            }
            if ($stamp -cne $lastBuild -and $stamp -ceq $previous) {
                $lastBuild = $stamp
                $next = Join-Path $Session ([guid]::NewGuid().ToString('N'))
                $ready = & $Build $next
                if (!$ready -or !(Test-Path -LiteralPath (Join-Path $next 'CairoDesktop.exe') -PathType Leaf)) {
                    Write-Warning 'Build failed. Save another edit to retry.'
                    if (Test-Path -LiteralPath $next) { Remove-Item -LiteralPath $next -Recurse -Force }
                } else {
                    if ($child -and $child.HasExited -and $child.ExitCode -ne 75) { break }
                    $old = $child
                    $child = $null
                    Stop-DesktopPreview $old
                    $child = & $Launch $next ($null -ne $current)
                    if ($current) { Remove-Item -LiteralPath $current -Recurse -Force }
                    $current = $next
                    Write-Host "Running PID $($child.Id). Save a source file to reload. Ctrl+C to exit."
                }
            }
            $previous = $stamp
            Start-Sleep -Milliseconds 300
        }
    } finally {
        Stop-DesktopPreview $child
    }
}

Export-ModuleMember -Function Get-DesktopSourceStamp, Start-DesktopPreview, Invoke-DesktopWatch
