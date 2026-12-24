# Recover the Plan-B Windows desktop

**If you can't reach the desktop**, press Ctrl+Shift+Esc to open Task Manager.
Choose **Run new task** and run `%WINDIR%\explorer.exe`. A graphics failure can
prevent the recovery window from appearing. Leave the shell registry alone.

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

1. From the application folder, run `.\CairoDesktop.exe /recovery=true`.
   This skips optional extensions and custom themes. Built-in services still run.
2. Select **Open diagnostics**. Keep `%LOCALAPPDATA%\PlanB.Windows\lifecycle.jsonl`.
   The log records UTC times, process IDs, startup phases and launch results.
3. Choose **Close Plan-B Windows**. Explorer keeps running. Closing the recovery
   window alone leaves the app running.
4. Back up [your profile](development-profile.md). Check the `Extensions` folder
   beside the executable and `%LOCALAPPDATA%\PlanB.Windows\Extensions`. Move
   suspect extensions aside. If the theme failed, set it to `Default` in
   `settings.json`.
5. To retry a normal start, remove only `recovery-state.json` from
   `%LOCALAPPDATA%\PlanB.Windows` and start the app again. Recovery preserves
   settings, stacks and Programs groups.

## Quarantine configuration without deleting your profile

`/recovery=true` bypasses optional extensions and custom legacy themes. It still
loads `Settings.Instance` and validates TOML; it does not disable declarative
configuration or repair files. Use this separate reversible procedure for a
configuration problem:

1. Exit Plan-B Windows. If necessary use Task Manager to start Explorer as above,
   then wait until `Get-Process CairoDesktop -ErrorAction SilentlyContinue` returns
   no process. Back up both profile folders and retain diagnostic logs.
2. Rename `%APPDATA%\PlanB.Windows\config` to a new unused sibling name. This
   keeps every original byte, alias backup and palette. Do not remove
   `CairoAppConfig.xml`, its `.bak`/import backups, stacks or `settings.json`.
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
`%APPDATA%\PlanB.Windows\CairoAppConfig.xml` without overwrite; compare SHA256
before restarting. The [profile guide](development-profile.md#restore-only-the-programs-menu-after-first-launch)
explains import-backup precedence and retry. Configuration export never exports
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
