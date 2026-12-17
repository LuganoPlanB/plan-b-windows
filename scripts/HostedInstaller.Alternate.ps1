# Executed only by the guarded hosted fixture under a temporary alternate user.
param([string]$Installer,[string]$Receipt,[string]$OriginalSid)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:GITHUB_REPOSITORY -ne 'jaromil/cairoshell' -or $env:RUNNER_OS -ne 'Windows') { throw 'Approved hosted guest required.' }
$event = Get-Content -LiteralPath $env:GITHUB_EVENT_PATH -Raw | ConvertFrom-Json
if ($event.pull_request.number -ne 1 -or !$event.pull_request.draft -or $event.pull_request.head.repo.full_name -ne 'jaromil/cairoshell') { throw 'Approved draft PR required.' }
$different = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value -ne $OriginalSid
if (!$different) { throw 'Alternate token did not differ.' }
$process = Start-Process -FilePath $Installer -ArgumentList '/S /SHELL /STARTUP' -PassThru
if (!$process.WaitForExit(30000)) { $process.Kill(); throw 'Alternate installer timed out.' }
@{differentToken=$different;exit=$process.ExitCode;ownedDirectoryCreated=(Test-Path (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs/CairoShell.Dev'));observedAt=[DateTime]::UtcNow.ToString('o')} | ConvertTo-Json | Set-Content -LiteralPath $Receipt
