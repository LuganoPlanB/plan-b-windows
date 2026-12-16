[CmdletBinding()]
param(
    [ValidateSet('Preflight', 'Create', 'Start', 'Inspect', 'Snapshot', 'Restore', 'Screenshot', 'Stop', 'PowerOff', 'SaveState')]
    [string]$Action = 'Preflight',
    [string]$VBoxManage = 'C:/Program Files/Oracle/VirtualBox/VBoxManage.exe',
    [string]$Root = 'D:/VMs/CairoShell',
    [string]$Name = 'Cairo-W11',
    [string]$Iso = 'D:/VMs/CairoShell/ISO/Windows11.iso',
    [string]$IsoSha256 = 'BC3F24086EBADC94489066B5AD78089E2CF5C3491E90E790BB81A2B199C10E38',
    [string]$Snapshot = 'Clean-test-ready',
    [string]$ScreenshotPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Name -notmatch '^[A-Za-z0-9][A-Za-z0-9_-]*$') { throw 'VM name must be a single safe path component.' }
if (-not (Test-Path -LiteralPath $VBoxManage -PathType Leaf)) { throw "Missing VBoxManage: $VBoxManage" }
$Root = [IO.Path]::GetFullPath($Root)
if (-not (Test-Path -LiteralPath $Root -PathType Container)) { throw "Inaccessible guest root: $Root" }
if ((Get-Item -LiteralPath $Root).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Guest root cannot be a link.' }
$machines = Join-Path $Root 'Machines'
$machine = Join-Path $machines $Name
foreach ($directory in @($machines, $machine)) {
    if (Test-Path -LiteralPath $directory) {
        $ancestor = Get-Item -LiteralPath $directory
        while ($null -ne $ancestor) {
            if ($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Guest directories cannot be links.' }
            $ancestor = $ancestor.Parent
        }
    }
}
function Invoke-VBox([string[]]$Arguments) {
    $result = & $VBoxManage @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) { throw "VBoxManage $($Arguments[0]) failed ($LASTEXITCODE): $result" }
    $result
}
$registered = @(Invoke-VBox @('list', 'vms'))
$matches = @($registered | Where-Object { $_ -match ('^"' + [regex]::Escape($Name) + '" ') })
if ($Action -in @('Create', 'Preflight')) {
    if ($matches.Count -gt 0 -or (Test-Path -LiteralPath $machine)) { throw "Guest name or directory already exists: $Name" }
    if (-not (Test-Path -LiteralPath $machines -PathType Container)) { throw "Missing Machines directory: $machines" }
    if ((Get-Item -LiteralPath $machines).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Machines cannot be a link.' }
    if (-not (Test-Path -LiteralPath $Iso -PathType Leaf)) { throw "Missing Windows ISO: $Iso" }
    if ((Get-FileHash -LiteralPath $Iso -Algorithm SHA256).Hash -ne $IsoSha256) { throw 'Windows ISO SHA256 mismatch.' }
    if ($Action -eq 'Preflight') { Write-Output 'Preflight passed; guest absent; ISO verified. No VM changed.'; return }
    Invoke-VBox @('createvm', '--name', $Name, '--ostype', 'Windows11_64', '--basefolder', $machines, '--register')
    # Failure preserves partial assets for inspection; never delete or overwrite automatically.
    Invoke-VBox @('modifyvm', $Name, '--cpus', '4', '--memory', '8192', '--firmware', 'efi', '--tpm-type', '2.0', '--graphicscontroller', 'vboxsvga', '--vram', '128', '--nic1', 'none', '--clipboard-mode', 'disabled', '--clipboard-file-transfers', 'disabled', '--drag-and-drop', 'disabled', '--boot1', 'dvd', '--boot2', 'disk', '--audio-enabled', 'off', '--usb', 'off')
    $disk = Join-Path $machine 'System.vdi'
    Invoke-VBox @('createmedium', 'disk', '--filename', $disk, '--size', '102400', '--format', 'VDI', '--variant', 'Standard')
    Invoke-VBox @('storagectl', $Name, '--name', 'SATA', '--add', 'sata', '--controller', 'IntelAhci')
    Invoke-VBox @('storageattach', $Name, '--storagectl', 'SATA', '--port', '0', '--device', '0', '--type', 'hdd', '--medium', $disk)
    Invoke-VBox @('storageattach', $Name, '--storagectl', 'SATA', '--port', '1', '--device', '0', '--type', 'dvddrive', '--medium', $Iso)
    return
}
if ($matches.Count -ne 1) { throw "Expected exactly one registered guest: $Name" }
# Refuse to operate on a same-name guest registered outside the dedicated directory.
$info = @(Invoke-VBox @('showvminfo', $Name, '--machinereadable'))
$config = @($info | Where-Object { $_ -like 'CfgFile=*' })
if ($config.Count -ne 1) { throw 'Cannot establish guest configuration path.' }
$configPath = $config[0].Substring(8).Trim('"').Replace('\\', '\')
if ([IO.Path]::GetFullPath($configPath) -ne (Join-Path $machine "$Name.vbox")) { throw 'Guest registered outside dedicated directory.' }
if ($Action -eq 'Start') {
    foreach ($required in @('nic1="none"', 'clipboard="disabled"', 'clipboard_file_transfers="off"', 'draganddrop="disabled"')) {
        if ($info -notcontains $required) { throw "Guest isolation drift: expected $required" }
    }
    if (@($info | Where-Object { $_ -match '^SharedFolder' -or $_ -match '^nic\d+="(?!none")' }).Count) { throw 'Guest isolation drift: shared folder or additional NIC.' }
}
if ($Action -eq 'Snapshot') {
    $snapshotNames = @($info | Where-Object { $_ -match '^SnapshotName(?:-\d+)*=' } | ForEach-Object { $_.Substring($_.IndexOf('=') + 1).Trim('"') })
    if ($snapshotNames -contains $Snapshot) { throw "Snapshot already exists: $Snapshot" }
}
switch ($Action) {
    'Inspect' { $info }
    'Start' { Invoke-VBox @('startvm', $Name, '--type', 'headless') }
    'Stop' { Invoke-VBox @('controlvm', $Name, 'acpipowerbutton') }
    'PowerOff' { Invoke-VBox @('controlvm', $Name, 'poweroff') }
    'SaveState' { Invoke-VBox @('controlvm', $Name, 'savestate') }
    'Snapshot' { Invoke-VBox @('snapshot', $Name, 'take', $Snapshot) }
    'Restore' { Invoke-VBox @('snapshot', $Name, 'restore', $Snapshot) }
    'Screenshot' {
        if (-not $ScreenshotPath) { throw 'Supply a fresh ScreenshotPath inside Root/Results.' }
        $dest = [IO.Path]::GetFullPath($ScreenshotPath)
        $results = (Join-Path $Root 'Results') + [IO.Path]::DirectorySeparatorChar
        if (-not $dest.StartsWith($results, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $dest)) { throw 'Screenshot must be a new file inside Root/Results.' }
        $parent = Get-Item -LiteralPath (Split-Path $dest -Parent)
        while ($parent.FullName.Length -ge $Root.Length) {
            if ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Screenshot directories cannot be links.' }
            $parent = $parent.Parent
            if ($null -eq $parent) { break }
        }
        Invoke-VBox @('controlvm', $Name, 'screenshotpng', $dest)
    }
}
