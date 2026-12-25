# Recover the Plan-B Windows desktop

**If you can't reach the desktop**, press Ctrl+Shift+Esc to open Task Manager.
Choose **Run new task** and run `%WINDIR%\explorer.exe`. A graphics failure can
prevent the recovery window from appearing. Leave the shell registry alone.

## Released installer upgrade recovery

The public installer upgrades the genuine published v0.1.0 installation in place.
It verifies every released payload file against the unchanged published manifest
before replacing files. It does not launch a previous uninstaller, select an
executable from registration, or interpret a previous uninstall log. The fixed
default per-user installation directory and public installer registration must
agree. A development preview remains a separate ownership cohort: recover its
login registration below and remove it with its existing installer first.
Setup retains profiles and does not select old profile sources or field mappings.
Before launching with released profile data, complete the explicit
[profile import](development-profile.md#import-selected-files-once) using reviewed source
files and field selections; retained XML-only profiles need the same review.

A modified or missing released payload, a new destination occupied by another
file, an unreadable or linked path, or a startup/shortcut command with ambiguous
ownership causes refusal. Keep the installation and profiles intact. Restore a
reviewed copy of the exact published installation, or reconcile the affected
file with its owner; do not erase unknown files or change receipts to bypass the
check. Unknown locally rebuilt v0.1.0 payloads are not treated as published files.
Export and review registration and profile backups before manual recovery.

The exact released Run command and unchanged default shortcut are migrated to
the new executable. An unrelated Run command or shortcut remains unchanged;
a customized command still referring to the old installation needs explicit
review before upgrade. No installer changes Winlogon `Shell`. New shortcut
ownership uses the actual created link bytes. Later shortcut or Run edits are
preserved on uninstall. Files recreated by the user at retired payload paths
are also preserved, including when an older Inno uninstall log remains appended.
For fresh public and development installations, Settings records startup
ownership only when it creates an absent Run value in the recognized installer
cohort. Merely observing an identical pre-existing command does not acquire it.
An unrelated same-name command or a later user edit is preserved. The development
installer retains its separate prior-value receipt for explicit installer startup
opt-in, so removing that installation can restore the exact prior value and type.
If you disable startup in Settings first, it restores the prior command with its
original registry type and unexpanded text, then clears the installer receipt.
If there was no prior command or it was the same exact Plan-B string, disabling
startup removes that command. Settings leaves later edits and deletions alone.
Reinstalling with `/STARTUP` keeps an existing Settings receipt instead of taking
a second copy of the command.

Before an upgrade changes payload or registration, `.planb-upgrade` retains all
original payload files, opaque original uninstall files, the exported public
registration, any migrated shortcut, and a journal. Successful setup moves this
snapshot outside the application to
`%LOCALAPPDATA%\PlanB.Windows-UpgradeBackups\<timestamp>`. Its path is recorded in
`HKCU\Software\PlanB.Windows\InstallerOwnership\PlanBUpgradeBackupPath`.
These backups are user recovery data, survive uninstall, and are never launched.
Archive them before removing them yourself after verifying the upgraded app.

If setup fails or is interrupted, keep the in-place `.planb-upgrade` folder and
close Plan-B. A subsequent setup refuses an incomplete transaction. From a
reviewed source checkout, use PowerShell 7 to preview recovery:

```powershell
pwsh -NoProfile -File .\scripts\Restore-ReleasedUpgrade.ps1
```

Keep `Restore-ReleasedUpgrade.ps1` together with its
`ReleasedUpgradeRecovery.psm1` module from the same reviewed checkout. The tool
checks the original manifest digest, all original backup bytes, contained canonical
journal paths, candidate hashes and the installer's captured original/expected
registration snapshots. Missing, empty, retyped or edited startup values are
refused rather than recreated. Changed install registrations or ownership receipts
also refuse recovery before installation writes. A later foreign/modified shortcut
is retained for reconciliation; an unchanged, positively recorded new shortcut is
removed when the original was absent. Unrelated ownership values are preserved.
With the preview accepted, run the same
command with `-Apply`. It restores the original files and registration, removes
only unchanged new candidate files, and retains the captured failed candidate's
uninstall bytes separately. It never executes either uninstall file. Input,
destination, Run and registration state is rechecked when applying and immediately
before the corresponding mutations. Close other writers before applying: recovery
is not an atomic transaction against arbitrary concurrent edits. If a later edit
is detected during application, it stops and retains the originals and diagnostic.
Missing transaction snapshots, unknown uninstall bytes, or an unexpected registry
layout require manual reconciliation. Journals from earlier experimental builds
without these proofs must not be completed by guessing or recapturing current
state. If recovery stops,
retain all snapshots and the printed diagnostic for manual reconciliation.
After successful recovery, move the retained `.planb-upgrade` directory outside
the installation before retrying setup. Do not delete it to skip validation.
The tool leaves both profile roots and unrelated files untouched.

## Remove a preview shell registration before upgrading

New installers run alongside Explorer and do not acquire, restore or delete
Winlogon `Shell`. They refuse to overwrite or remove a binary still referenced
by sign-in, and preserve legacy ownership metadata for the preview uninstaller.
An unrelated shell or startup value is never replaced during this check.

1. Stay signed in. Do not reboot, sign out, delete the installation directory or
   replace its executable/uninstaller while a preview shell registration remains.
2. From Task Manager, run `%WINDIR%\explorer.exe` to restore the current desktop,
   then choose **Exit Plan-B Windows**. Starting Explorer restores this session;
   it does not repair the next sign-in registration.
3. Before uninstalling, inspect the current user's
   `Software\Microsoft\Windows NT\CurrentVersion\Winlogon\Shell` and
   `Software\PlanB.Windows\Ownership` (`ShellOwned`, `ShellType`, `ShellPrevious`).
   Keep exported backups. If the current shell still references the preview
   directory but differs from the exact saved `ShellOwned` string, **do not run
   the old uninstaller yet**. Case changes, extra arguments and compound shell
   commands count as user changes to that uninstaller: it could leave the
   reference behind while deleting its target. First have the registration's
   owner restore the intended safe sign-in configuration from reviewed backups,
   retaining any unrelated commands. Do not guess, delete metadata, or rewrite
   the value to match `ShellOwned` just to bypass this check.
4. Once the live value exactly matches the preview-owned value with valid saved
   recovery metadata, or no longer references that installation, use
   **Installed Apps** to uninstall the existing NSIS preview, or run its
   existing `%LOCALAPPDATA%\Programs\PlanB.Windows\RemovePlanBWindows.exe`.
   That version owns the saved prior shell value and restores it only if the
   live value still exactly matches what it wrote. A later user change remains
   untouched. Keep the installation intact if the uninstaller reports failure.
5. Inspect the current user's `Software\Microsoft\Windows NT\CurrentVersion\Winlogon`
   `Shell` value and the preview's recovery metadata before retrying setup.
   The preview uninstaller must have completed successfully; confirm that the
   value is absent, Explorer, or your deliberately configured other shell, and
   that it no longer references the preview binary. Check the per-user `Run`
   value too, so no removed executable will start at the next sign-in.

If the old binary/uninstaller is missing, the shell target is stale, or ownership
metadata is unreadable or damaged, keep this account signed in with Explorer
running and retain the original installation/profile backups. Repair or recover
the exact preview uninstaller and its saved registration before removing it.
Do not delete recovery metadata or substitute a guessed shell value to bypass
the refusal. A manually configured or third-party shell needs its owner's
recovery procedure. Repeat setup only after the sign-in target is safe.

## Explorer availability at startup

Plan-B Windows requires Explorer to own the current session desktop. It waits
up to five seconds for `%WINDIR%\explorer.exe`, then exits with code 2 and a
`startup blocked` lifecycle diagnostic if it is unavailable. It never starts or
terminates Explorer automatically. Use Task Manager to start Explorer as above,
then retry Plan-B Windows. Old `/shell` and `/noshell` arguments no longer select
a desktop ownership mode; remove them from shortcuts.

## Start in recovery mode

1. From the application folder, run `.\PlanBDesktop.exe /recovery=true`.
   This skips optional extensions and custom themes. Built-in services still run.
2. Select **Open diagnostics**. Keep `%LOCALAPPDATA%\PlanB.Windows\lifecycle.jsonl`.
   The log records UTC times, process IDs, startup phases and launch results.
3. Choose **Close Plan-B Windows**. Explorer keeps running. Closing the recovery
   window alone leaves the app running.
4. Back up [your profile](development-profile.md). Check the `Extensions` folder
   beside the executable and `%LOCALAPPDATA%\PlanB.Windows\Extensions`. Move
   suspect extensions aside. If the theme failed, set it to `Default` in
   `PlanBSettings.json`.
5. To retry a normal start, remove only `recovery-state.json` from
   `%LOCALAPPDATA%\PlanB.Windows` and start the app again. Recovery preserves
   settings, stacks and Programs groups.

## Quarantine configuration without deleting your profile

`/recovery=true` bypasses optional extensions and custom legacy themes. It still
loads `Settings.Instance` and validates TOML; it does not disable declarative
configuration or repair files. Use this separate reversible procedure for a
configuration problem:

1. Exit Plan-B Windows. If necessary use Task Manager to start Explorer as above,
   then wait until `Get-Process PlanBDesktop -ErrorAction SilentlyContinue` returns
   no process. Back up both profile folders and retain diagnostic logs.
2. Rename `%APPDATA%\PlanB.Windows\config` to a new unused sibling name. This
   keeps every original byte, alias backup and palette. Do not remove
   `PlanBAppConfig.xml`, its `.bak`/import backups, stacks or `PlanBSettings.json`.
3. From the application folder, validate the now-absent config directory:

   ```powershell
   & '.\PlanB.Cli.exe' config validate --config (Join-Path $env:APPDATA 'PlanB.Windows\config') --json
   ```

   A missing directory reports
   defaults without creating it. Restart the desktop when ready: saved preferences
   remain, shipped menu structure returns, and Programs/pins remain in their XML.
4. Fix and validate a copy of the quarantined files offline. Keep the desktop
   closed while restoring the reviewed directory, preserving the quarantine copy
   until the recovered configuration is confirmed. Do not overwrite another save.

For an imported menu problem, retain the current primary and `.bak` files before
restoring the exact known-good import backup. Close the app first. If the backup
contains the wanted entries, move damaged files aside and copy it to
`%APPDATA%\PlanB.Windows\PlanBAppConfig.xml` without overwrite; compare SHA256
before restarting. A `.migration-backup` contains the exact selected original;
it is never chosen automatically by normal loading. The ordinary `.bak` recovery
file is separate. To migrate a selected released menu into an absent canonical
target, follow [explicit file import](development-profile.md#import-selected-files-once).
An existing canonical menu is a protected conflict; retain it and resolve the
choice outside the app. Configuration export never exports
or repairs imported XML. CLI [exit codes](customization.md) distinguish validation,
file refusal and reload failure.

## Why recovery starts automatically

After two normal restarts in two minutes, the next launch enters recovery.
The single-instance lock protects the restart count in `recovery-state.json`.
If that file is corrupt or unwritable, the app opens in recovery mode.
A minute of normal UI activity resets the count.

A failed relaunch leaves the current process open with recovery controls.
Recovery mode never restarts itself. A broken theme or extension can also
trigger recovery without changing your preferences.

## If shutdown hangs

The app has eight seconds to finish. It runs exit callbacks, gives settings
two seconds to flush, restores the Explorer taskbar and stops extensions.
It requests cancellation after three seconds of host shutdown. Disposal waits
for callbacks to finish and runs on the UI thread.

At the deadline, a stuck process exits with code 2. The last log entry may
identify the stalled step. Keep backups
if the settings flush timed out.

Hosted tests inject dispatcher exceptions through a test extension. Physical
GPU failure, RDP, ARM64, docking and monitor disconnect or reconnect remain
untested.
