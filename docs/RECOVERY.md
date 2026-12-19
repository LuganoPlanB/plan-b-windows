# Recover the Plan-B Windows desktop

**If you can't reach the desktop**, press Ctrl+Shift+Esc to open Task Manager.
Choose **Run new task** and run `%WINDIR%\explorer.exe`. A graphics failure can
prevent the recovery window from appearing. Leave the shell registry alone.

## Start in recovery mode

1. From the application folder, run `.\CairoDesktop.exe /recovery=true`.
   This skips optional extensions and custom themes. Built-in services still run.
2. Select **Open diagnostics**. Keep `%LOCALAPPDATA%\PlanB.Windows\lifecycle.jsonl`.
   The log records UTC times, process IDs, startup phases and launch results.
3. Choose **Restore Explorer and exit Plan-B Windows**. Closing the recovery
   window alone leaves the app running.
4. Back up [your profile](development-profile.md). Check the `Extensions` folder
   beside the executable and `%LOCALAPPDATA%\PlanB.Windows\Extensions`. Move
   suspect extensions aside. If the theme failed, set it to `Default` in
   `settings.json`.
5. To retry a normal start, remove only `recovery-state.json` from
   `%LOCALAPPDATA%\PlanB.Windows` and start the app again. Recovery preserves
   settings, stacks and Programs groups.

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

At the deadline, a stuck process exits with code 1 when running as the shell
or 2 otherwise. The last log entry may identify the stalled step. Keep backups
if the settings flush timed out.

Hosted tests inject dispatcher exceptions through a test extension. Physical
GPU failure, RDP, ARM64, docking and monitor disconnect or reconnect remain
untested.
