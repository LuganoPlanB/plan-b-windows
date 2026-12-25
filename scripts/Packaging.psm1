#requires -Version 7.0
$ErrorActionPreference = 'Stop'
# Reuse the dependency instance: forcing its reload would remove commands
# imported by callers when Packaging is reimported in a child scope.
Import-Module (Join-Path $PSScriptRoot 'ReleaseManifest.psm1')

function Resolve-Nsis([string]$Path) {
    if (!$Path) {
        $command = Get-Command makensis.exe -ErrorAction SilentlyContinue
        if ($command) { $Path = $command.Source }
        elseif (${env:ProgramFiles(x86)}) { $Path = Join-Path ${env:ProgramFiles(x86)} 'NSIS/makensis.exe' }
    }
    if (!$Path -or !(Test-Path -LiteralPath $Path -PathType Leaf)) { throw 'NSIS 3.10 or newer is required. Supply -NsisPath pointing to makensis.exe.' }
    $null = Get-NsisVersion $Path
    return [IO.Path]::GetFullPath($Path)
}

function Get-NsisVersion([string]$Path) {
    $output = (& $Path /VERSION | Out-String).Trim()
    $version = $null
    if ($LASTEXITCODE -ne 0 -or $output -cnotmatch '^v([0-9]+(?:\.[0-9]+){1,3})$' -or
        ![version]::TryParse($Matches[1], [ref]$version) -or $version -lt [version]'3.10') {
        throw "Expected NSIS 3.10 or newer, found '$output' (exit $LASTEXITCODE)."
    }
    return $Matches[1]
}

function Get-PackageInputs([string]$Directory) {
    $files = @(Get-ChildItem -LiteralPath $Directory -Recurse -Force)
    if (@($files | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Package inputs contain a reparse point.' }
    $manifest = @(foreach ($file in $files | Where-Object { !$_.PSIsContainer } | Sort-Object FullName) {
        $architecture = $null
        if ($file.Extension -in @('.exe', '.dll')) {
            $stream = [IO.File]::OpenRead($file.FullName)
            try {
                $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
                try {
                    $headers = $pe.PEHeaders
                    $machine = [int]$headers.CoffHeader.Machine
                    $managed = $null -ne $headers.CorHeader
                    $flags = if ($managed) { [int]$headers.CorHeader.Flags } else { 0 }
                    # I386 is valid only for architecture-neutral managed IL, never native x86.
                    if ($machine -ne 0x8664 -and !($machine -eq 0x14c -and $managed -and ($flags -band 1) -and !($flags -band 0x20002))) {
                        throw "Unsupported PE architecture: $($file.FullName) machine=$machine flags=$flags"
                    }
                    $architecture = if ($machine -eq 0x8664) { 'AMD64' } else { 'AnyCPU-IL' }
                } finally { $pe.Dispose() }
            } finally { $stream.Dispose() }
        }
        @{ path = [IO.Path]::GetRelativePath($Directory, $file.FullName); sha256 = (Get-FileHash -LiteralPath $file.FullName).Hash; architecture = $architecture }
    })
    if (!$manifest.Count) { throw 'Package input is empty.' }
    return $manifest
}

function Assert-NsisLog([string]$Path) {
    if (Select-String -LiteralPath $Path -Pattern '^\s*warning\s+\d+:' -Quiet) { throw "NSIS compiler warnings are not permitted. See $Path" }
}

function New-PlanBPackage([string]$PublishDirectory, [string]$OutputDirectory, [string]$Compiler, [string]$RepositoryRoot) {
    $nsisVersion = Get-NsisVersion $Compiler
    $manifest = @(Get-PackageInputs $PublishDirectory)
    $app = Join-Path $PublishDirectory 'PlanBDesktop.exe'
    $assembly = Join-Path $PublishDirectory 'PlanBDesktop.dll'
    if (!(Test-Path -LiteralPath $app) -or !(Test-Path -LiteralPath $assembly)) { throw 'Package requires PlanBDesktop.exe and PlanBDesktop.dll.' }
    if (@($manifest | Where-Object { $_.path -eq 'PlanBDesktop.exe' -and $_.architecture -eq 'AMD64' }).Count -ne 1) { throw 'Package apphost must be AMD64.' }
    if (@($manifest | Where-Object { $_.path -eq 'PlanB.Cli.exe' -and $_.architecture -eq 'AMD64' }).Count -ne 1 -or
        !(Test-Path -LiteralPath (Join-Path $PublishDirectory 'PlanB.Cli.dll')) -or
        !(Test-Path -LiteralPath (Join-Path $PublishDirectory 'PlanB.Cli.deps.json'))) { throw 'Package requires AMD64 PlanB.Cli companion.' }
    $cliRuntime = Get-Content -LiteralPath (Join-Path $PublishDirectory 'PlanB.Cli.runtimeconfig.json') -Raw | ConvertFrom-Json
    if ($cliRuntime.runtimeOptions.tfm -ne 'net10.0') { throw 'CLI requires .NET 10 publish output.' }
    $runtime = Get-Content -LiteralPath (Join-Path $PublishDirectory 'PlanBDesktop.runtimeconfig.json') -Raw | ConvertFrom-Json
    if ($runtime.runtimeOptions.tfm -ne 'net10.0') { throw 'Package requires .NET 10 publish output.' }
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly).FileVersion
    if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$' -or @($version.Split('.') | Where-Object { [int]$_ -gt 65535 }).Count) { throw "Invalid package file version: $version" }
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $output = Join-Path $OutputDirectory "Plan-B-Windows-$version-net10.0-win-x64.exe"
    $log = Join-Path $OutputDirectory 'nsis.log'
    # Generate only fixed relative paths from this publish inventory. No recursive
    # uninstall is permitted, and new-version paths cannot acquire user files.
    $filesInclude = Join-Path $OutputDirectory 'PackageFiles.nsh'
    $paths = @($manifest.path | ForEach-Object {
        if ($_ -match '["$\r\n;\[\]]' -or $_ -match '(^|[\\/])\.\.([\\/]|$)') { throw "Unsafe installer input path: $_" }
        $_.Replace('/', '\')
    })
    $directories = @($paths | ForEach-Object {
        $parent = [IO.Path]::GetDirectoryName($_.Replace('\', [IO.Path]::DirectorySeparatorChar))
        while ($parent) { $parent.Replace([IO.Path]::DirectorySeparatorChar, '\'); $parent = [IO.Path]::GetDirectoryName($parent) }
    } | Sort-Object -Unique | Sort-Object Length -Descending)
    $lines = @('!macro CheckPackageCollisions', 'ReadRegStr $0 HKCU "Software\${FORK_ID}" "Install_Dir"', '${If} $0 != $INSTDIR', '${If} ${FileExists} "$INSTDIR\*.*"', 'SetErrorLevel 5', 'Abort "Installation directory already exists without fork ownership."', '${EndIf}', '${EndIf}')
    # Preview builds have a different ownership cohort. Never overwrite their
    # recovery information or leave their retired payload under a new receipt.
    $cohortChecks = @('${If} ${FileExists} "$INSTDIR\*.*"',
        'ReadINIStr $0 "$INSTDIR\.planb-owned.ini" "Package" "Schema"',
        'ReadINIStr $1 "$INSTDIR\.planb-owned.ini" "Package" "AppHost"',
        '${If} $0 != "1"', '${OrIf} $1 != "PlanBDesktop.exe"',
        'SetErrorLevel 5',
        'Abort "An earlier development installation needs removal using its existing uninstaller after login recovery. Keep its folder and recovery data. No files or registrations were changed. See RECOVERY.md."',
        '${EndIf}', '${EndIf}')
    $pathChecks = @('!macro CheckPackagePaths')
    foreach ($directory in @('$LOCALAPPDATA', '$LOCALAPPDATA\Programs', '$INSTDIR', '$INSTDIR\.planb-owned.ini', '$INSTDIR\.fork-shortcut.lnk', '$INSTDIR\RemovePlanBWindows.exe') + @(@($directories) + @($paths) | ForEach-Object { '$INSTDIR\' + $_ })) {
        $pathChecks += @("System::Call 'kernel32::GetFileAttributesW(w `"$directory`")i.r0'", '${If} $0 != -1', 'IntOp $0 $0 & 0x400', '${If} $0 != 0', 'SetErrorLevel 5', 'Abort "Installation path contains a reparse point."', '${EndIf}', '${EndIf}')
    }
    $pathChecks += '!macroend'
    $lines += '!insertmacro CheckPackagePaths'
    $lines += $cohortChecks
    foreach ($path in $paths) {
        $lines += @("`${If} `${FileExists} `"`$INSTDIR\$path`"", "ReadINIStr `$0 `"`$INSTDIR\.planb-owned.ini`" `"Files`" `"$path`"", '${If} $0 != "1"', 'SetErrorLevel 5', 'Abort "Package file conflicts with an unowned file."', '${EndIf}', '${EndIf}')
    }
    $lines += @('!macroend', '!macro RecordPackageFiles')
    foreach ($path in $paths) { $lines += "WriteINIStr `"`$INSTDIR\.planb-owned.ini`" `"Files`" `"$path`" `"1`"" }
    $lines += @('WriteINIStr "$INSTDIR\.planb-owned.ini" "Package" "Schema" "1"',
        'WriteINIStr "$INSTDIR\.planb-owned.ini" "Package" "AppHost" "PlanBDesktop.exe"')
    $lines += @('!macroend', '!macro DeletePackageFiles')
    foreach ($path in $paths) { $lines += "Delete `"`$INSTDIR\$path`"" }
    foreach ($directory in $directories) { $lines += "RMDir `"`$INSTDIR\$directory`"" }
    $lines += '!macroend'
    @($pathChecks) + @($lines) | Set-Content -LiteralPath $filesInclude
    Push-Location (Join-Path $RepositoryRoot 'Installer')
    try {
        & $Compiler /V3 "/DPACKAGE_INPUT=$PublishDirectory" "/DPACKAGE_OUTPUT=$output" "/DPACKAGE_FILES=$filesInclude" "/DBUILD_VERSION=$version" PlanBWindows_x64.nsi *> $log
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $output)) { throw "NSIS packaging failed. See $log" }
        Assert-NsisLog $log
    } finally { Pop-Location }
    $result = @{ version = $version; profile = 'x64'; framework = 'net10.0-windows'; inputs = $manifest; installer = $output; sha256 = (Get-FileHash -LiteralPath $output).Hash; nsis = $nsisVersion }
    $sdk = (& dotnet --version | Out-String).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Cannot record SDK provenance.' }
    $info = (& dotnet --info | Out-String)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot record toolchain provenance.' }
    $packageRoot = (& dotnet nuget locals global-packages --list --force-english-output | Out-String).Trim() -replace '^global-packages:\s*', ''
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $packageRoot)) { throw 'Cannot locate package license metadata.' }
    $result.release = New-ReleaseManifest -PublishDirectory $PublishDirectory -OutputDirectory $OutputDirectory -Installer $output -Inputs $manifest `
        -Source (Get-ReleaseSource $RepositoryRoot) -Toolchain @{sdk=$sdk;dotnetInfo=$info;packageRoot=$packageRoot;nsis=$nsisVersion;nsisSha256=(Get-FileHash -LiteralPath $Compiler).Hash;os=[Runtime.InteropServices.RuntimeInformation]::OSDescription}
    $result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'package.json')
    return $result
}
function New-InnoUpgradeCatalog {
    param([Parameter(Mandatory)][string]$RepositoryRoot,
          [Parameter(Mandatory)][object[]]$CurrentInputs,
          [Parameter(Mandatory)][string]$OutputPath)
    # This is the unchanged published artifact, not a reconstructed list of old
    # names. Only its authenticated payload digests establish prior ownership.
    $previous = Join-Path $RepositoryRoot 'Installer/UpgradeInputs/v0.1.0.release-manifest.json'
    $digest = '78501107d27a2bcc983c0a509ea962936de95ff715853ee191876b0f48bad96c'
    if ((Get-FileHash -LiteralPath $previous).Hash -ine $digest) { throw 'Published upgrade input identity changed.' }
    $release = Get-Content -LiteralPath $previous -Raw | ConvertFrom-Json
    if ($release.schemaVersion -ne 1 -or $release.source.dirty -or
        $release.source.revision -cne 'b28a218709da28333153d73c2a01e0a216faf66f') { throw 'Unsupported upgrade input provenance.' }
    $new = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $old = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    function CheckedRelativePath($Value) {
        $path = ([string]$Value).Replace('/', '\')
        if (!$path -or $path.Length -gt 220 -or $path -match '^[\\/]|[:"''$;{}<>|?*\x00-\x1f]' -or
            @($path.Split('\') | Where-Object { !$_ -or $_ -in '.', '..' -or $_ -match '[. ]$|^(?i:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)' }).Count) {
            throw 'Unsafe upgrade payload path.'
        }
        return $path
    }
    foreach ($file in $CurrentInputs) {
        $path = CheckedRelativePath $file.path
        if (!$new.Add($path) -or $file.sha256 -cnotmatch '^[0-9A-Fa-f]{64}$') { throw 'Invalid current upgrade inventory.' }
    }
    foreach ($file in $release.files) {
        $path = CheckedRelativePath $file.path
        if (!$old.Add($path) -or $file.sha256 -cnotmatch '^[0-9A-Fa-f]{64}$') { throw 'Invalid published upgrade inventory.' }
    }
    $gui = @($release.files | Where-Object {
        $_.path -notmatch '[\\/]' -and $_.path -match '\.exe$' -and $_.path -ine 'PlanB.Cli.exe' -and
        $old.Contains(([IO.Path]::ChangeExtension($_.path, '.dll'))) -and
        $old.Contains(([IO.Path]::ChangeExtension($_.path, '.runtimeconfig.json')))
    })
    if ($gui.Count -ne 1 -or !$new.Contains('PlanBDesktop.exe') -or !$new.Contains('PlanBDesktop.dll')) { throw 'Unique old/current GUI apphosts required.' }
    if (Test-Path -LiteralPath $OutputPath) { throw 'A fresh upgrade catalog output is required.' }
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('{ Generated from the authenticated published inventory and current package inputs. }')
    $lines.Add('procedure InitializeUpgradeInventory;')
    $lines.Add('begin')
    $lines.Add('  if UpgradeInventoryLoaded then exit;')
    $lines.Add("  ReleasedManifestDigest := '$digest';")
    $lines.Add("  ReleasedGui := '$($gui[0].path)';")
    $lines.Add("  SetArrayLength(ReleasedFiles, $($release.files.Count));")
    $i = 0
    foreach ($file in $release.files) {
        $path = CheckedRelativePath $file.path
        $stale = if ($new.Contains($path)) { 'False' } else { 'True' }
        $lines.Add("  ReleasedFiles[$i].RelativeName := '$path';")
        $lines.Add("  ReleasedFiles[$i].Digest := '$($file.sha256)';")
        $lines.Add("  ReleasedFiles[$i].Stale := $stale;")
        $i++
    }
    $lines.Add("  SetArrayLength(CurrentFiles, $($CurrentInputs.Count));")
    $i = 0
    foreach ($file in $CurrentInputs) {
        $path = CheckedRelativePath $file.path
        $lines.Add("  CurrentFiles[$i].RelativeName := '$path';")
        $lines.Add("  CurrentFiles[$i].Digest := '$($file.sha256)';")
        $i++
    }
    $lines.Add('  UpgradeInventoryLoaded := True;')
    $lines.Add('end;')
    [IO.File]::WriteAllLines([IO.Path]::GetFullPath($OutputPath), $lines, [Text.UTF8Encoding]::new($false))
}

Export-ModuleMember -Function Resolve-Nsis, Get-PackageInputs, Assert-NsisLog, New-PlanBPackage, New-InnoUpgradeCatalog
