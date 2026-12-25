<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Recover the Plan B Windows desktop

**If you can't reach the desktop**, press Ctrl+Shift+Esc to open Task Manager.
Choose **Run new task** and run `%WINDIR%\explorer.exe`. A graphics failure can
prevent the recovery window from appearing. Leave the shell registry alone.

## Explorer availability at startup

Plan B Windows requires Explorer to own the current session desktop. It waits
up to five seconds for `%WINDIR%\explorer.exe`, then exits with code 2 and a
`startup blocked` lifecycle diagnostic if it is unavailable. It never starts or
terminates Explorer automatically. Use Task Manager to start Explorer as above,
then retry Plan B Windows. Old `/shell` and `/noshell` arguments no longer select
a desktop ownership mode; remove them from shortcuts.

## Start in recovery mode

1. From the application folder, run `.\PlanBDesktop.exe /recovery=true`.
   This skips optional extensions and custom themes. Built-in services still run.
2. Select **Open diagnostics**. Keep `%LOCALAPPDATA%\plan-b-windows\lifecycle.jsonl`.
   The log records UTC times, process IDs, startup phases and launch results.
3. Choose **Close Plan B Windows**. Explorer keeps running. Closing the recovery
   window alone leaves the app running.
4. Back up [your profile](development-profile.md). Check the `Extensions` folder
   beside the executable and `%LOCALAPPDATA%\plan-b-windows\Extensions`. Move
   suspect extensions aside. If the theme failed, set it to `Default` in
   `PlanBSettings.json`.
5. To retry a normal start, remove only `recovery-state.json` from
   `%LOCALAPPDATA%\plan-b-windows` and start the app again. Recovery preserves
   settings, stacks and Programs groups.

## Quarantine configuration without deleting your profile

`/recovery=true` bypasses optional extensions and custom legacy themes. It still
loads `Settings.Instance` and validates TOML; it does not disable declarative
configuration or repair files. Use this separate reversible procedure for a
configuration problem:

1. Exit Plan B Windows. If necessary use Task Manager to start Explorer as above,
   then wait until `Get-Process PlanBDesktop -ErrorAction SilentlyContinue` returns
   no process. Back up both profile folders and retain diagnostic logs.
2. Rename `%APPDATA%\plan-b-windows\config` to a new unused sibling name. This
   keeps every original byte, alias backup and palette. Do not remove
   `PlanBAppConfig.xml`, its `.bak` backups, stacks or `PlanBSettings.json`.
3. From the application folder, validate the now-absent config directory:

   ```powershell
   & '.\PlanB.Cli.exe' config validate --config (Join-Path $env:APPDATA 'plan-b-windows\config') --json
   ```

   A missing directory reports
   defaults without creating it. Restart the desktop when ready: saved preferences
   remain, shipped menu structure returns, and Programs/pins remain in their XML.
4. Fix and validate a copy of the quarantined files offline. Keep the desktop
   closed while restoring the reviewed directory, preserving the quarantine copy
   until the recovered configuration is confirmed. Do not overwrite another save.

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
