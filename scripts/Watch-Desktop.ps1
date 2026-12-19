#requires -Version 7.0
[CmdletBinding()]
param([switch]$BuildOnly)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if (!$BuildOnly -and (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64' -or
    [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64')) {
    throw 'Use PowerShell 7 x64 on Windows AMD64 to run the desktop.'
}

$root = Split-Path $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'DesktopWatch.psm1') -Force
$session = Join-Path $root "artifacts/watch/$([guid]::NewGuid().ToString('N'))"
$buildPreview = {
    param($destination)
    Write-Host 'Building the desktop...'
    # Keep compiler intermediates warm. Each successful build gets a separate
    # output folder so that Windows never has to replace a loaded assembly.
    dotnet publish 'Cairo Desktop/Cairo Desktop/Cairo Desktop.csproj' -c Debug -f net10.0-windows `
        -p:Platform=x64 -p:RestoreLockedMode=true -p:EnableWindowsTargeting=true --no-self-contained `
        --artifacts-path (Join-Path $session 'build') -o $destination --verbosity quiet | Out-Host
    return $LASTEXITCODE -eq 0
}
$launchPreview = {
    param($directory, $restart)
    $info = [Diagnostics.ProcessStartInfo]::new((Join-Path $directory 'CairoDesktop.exe'))
    $info.WorkingDirectory = $directory
    $info.ArgumentList.Add('/noshell=true')
    if ($restart) { $info.ArgumentList.Add('/restart=true') }
    Start-DesktopPreview $info
}

Push-Location -LiteralPath $root
try {
    if ($BuildOnly) {
        $output = Join-Path $session 'preview'
        if (!(& $buildPreview $output) -or !(Test-Path -LiteralPath (Join-Path $output 'CairoDesktop.exe'))) {
            throw 'Desktop build failed.'
        }
        Write-Host "Built $output"
    } else {
        Invoke-DesktopWatch -Root $root -Session $session -Build $buildPreview -Launch $launchPreview
    }
} finally {
    Pop-Location
}
