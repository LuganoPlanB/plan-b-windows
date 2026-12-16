$ErrorActionPreference = 'Stop'
$helper = Join-Path $PSScriptRoot '../../scripts/Guest.ps1'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ('../../artifacts/fixtures/guest paths [spaces] ' + [guid]::NewGuid().ToString('N'))))
New-Item -ItemType Directory -Path "$root/Machines" -Force | Out-Null
$fixture = Join-Path $root 'Fake VBoxManage.ps1'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'fixtures/Fake-VBoxManage.ps1') -Destination $fixture
$iso = Join-Path $root 'Windows fixture.iso'
'fixture ISO' | Set-Content -LiteralPath $iso
$statePath = Join-Path $root 'state.json'
$trace = Join-Path $root 'calls.txt'
$state = @{ registered = $false; config = "$root/Machines/Cairo-Fixture/Cairo-Fixture.vbox"; nic = 'none'; trace = $trace; clipboard='disabled'; transfers='off'; drag='disabled'; extra=@() }
$previous = $env:CAIRO_GUEST_FIXTURE
$env:CAIRO_GUEST_FIXTURE = $statePath
$count = 0
function Assert-Rejected($Parameters, $Message) {
    $state | ConvertTo-Json | Set-Content -LiteralPath $statePath
    $defaults = @{ VBoxManage = $fixture; Root = $root; Name = 'Cairo-Fixture'; Iso = $iso; IsoSha256 = ('0' * 64) }
    foreach ($key in $Parameters.Keys) { $defaults[$key] = $Parameters[$key] }
    try { & $helper @defaults; throw 'Unexpected success' }
    catch { if ($_.Exception.Message -notlike "*$Message*") { throw }; $script:count++ }
}
try {
    Assert-Rejected @{ Name = '../escape' } 'safe path component'
    Assert-Rejected @{ VBoxManage = "$root/missing.exe" } 'Missing VBoxManage'
    Assert-Rejected @{ Root = "$root/missing" } 'Inaccessible guest root'
    Assert-Rejected @{ Iso = "$root/missing.iso" } 'Missing Windows ISO'
    Assert-Rejected @{} 'SHA256 mismatch'
    $state.registered = $true
    Assert-Rejected @{} 'already exists'
    $state.registered = $false
    # Positive preflight exercises tool/root/ISO paths with spaces and brackets.
    $state | ConvertTo-Json | Set-Content -LiteralPath $statePath
    & $helper -VBoxManage $fixture -Root $root -Name Cairo-Fixture -Iso $iso -IsoSha256 (Get-FileHash -LiteralPath $iso).Hash | Out-Null
    $count++
    New-Item -ItemType Directory -Path "$root/Machines/Cairo-Fixture" | Out-Null
    $asset = Join-Path $root 'Machines/Cairo-Fixture/System.vdi'
    'preserve guest disk' | Set-Content -LiteralPath $asset
    $assetHash = (Get-FileHash -LiteralPath $asset).Hash
    Assert-Rejected @{} 'already exists'
    Assert-Rejected @{ Action='Create' } 'already exists'
    $state.registered = $true
    $state.config = "$root/wrong.vbox"
    Assert-Rejected @{ Action = 'Start' } 'outside dedicated directory'
    $state.config = [IO.Path]::GetFullPath("$root/Machines/Cairo-Fixture/Cairo-Fixture.vbox")
    $state.nic = 'nat'
    Assert-Rejected @{ Action = 'Start' } 'isolation drift'
    $state.nic = 'none'
    foreach ($field in @('clipboard','transfers','drag')) {
        $old = $state[$field]; $state[$field] = 'bidirectional'
        Assert-Rejected @{ Action='Start' } 'isolation drift'
        $state[$field] = $old
    }
    foreach ($extra in @('SharedFolderNameMachineMapping1="personal"','nic2="nat"','nic12="bridged"')) {
        $state.extra = @($extra)
        Assert-Rejected @{ Action='Start' } 'isolation drift'
    }
    $state.extra = @('SnapshotName="Clean-test-ready"')
    Assert-Rejected @{ Action='Snapshot' } 'Snapshot already exists'
    $state.extra = @()
    New-Item -ItemType Directory -Path (Join-Path $root 'Results') | Out-Null
    $picture = Join-Path $root 'Results/existing.png'
    'preserve screenshot' | Set-Content -LiteralPath $picture
    $pictureHash = (Get-FileHash -LiteralPath $picture).Hash
    Assert-Rejected @{ Action='Screenshot'; ScreenshotPath=$picture } 'new file inside'
    Assert-Rejected @{ Action='Screenshot'; ScreenshotPath=(Join-Path $root 'outside.png') } 'new file inside'
    if ((Get-FileHash -LiteralPath $asset).Hash -ne $assetHash -or (Get-FileHash -LiteralPath $picture).Hash -ne $pictureHash) { throw 'Existing assets modified' }
    $state | ConvertTo-Json | Set-Content -LiteralPath $statePath
    & $helper -VBoxManage $fixture -Root $root -Name Cairo-Fixture -Action Start
    $count++
    $starts = @(Get-Content -LiteralPath $trace | Where-Object { $_ -eq 'startvm Cairo-Fixture --type headless' })
    if ($starts.Count -ne 1) { throw 'Expected exactly one isolated headless start' }
    $unexpected = @(Get-Content -LiteralPath $trace | Where-Object { $_ -notmatch '^(list vms|showvminfo Cairo-Fixture --machinereadable|startvm Cairo-Fixture --type headless)$' })
    if ($unexpected.Count) { throw "Unexpected mutating calls: $unexpected" }
    Write-Output "Guest failure contracts: $count passed, 0 failed, 0 skipped; only mutation is one isolated fake headless start; existing assets preserved."
} finally {
    $env:CAIRO_GUEST_FIXTURE = $previous
    Write-Output "Fixture evidence: $root"
}
