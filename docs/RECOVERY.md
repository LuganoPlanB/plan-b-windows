# Cairo recovery

Use the development build in a local Windows x64 session. Recovery never removes settings, stacks or application groups.

Start `CairoDesktop.exe /recovery=true` to bypass optional extension discovery and custom themes before startup. Inbox services remain available. The recovery window provides **Open diagnostics** and **Restore Explorer and exit Cairo**. Closing that window leaves Cairo running. If the desktop is unavailable, press Ctrl+Shift+Esc, choose Run new task, and run `%WINDIR%\explorer.exe`. Do not change the shell registry to troubleshoot this build.

Diagnostics are in `%LOCALAPPDATA%\CairoShell.Dev\lifecycle.jsonl`. Each record includes UTC time, process, startup phase or launch outcome. `recovery-state.json` holds a shared restart budget under the existing single-instance mutex. Two normal relaunches are allowed within two minutes; the third starts recovery. A process in recovery never automatically relaunches. Failed launches retain the current process and show recovery controls. A healthy normal desktop resets the budget after 60 seconds of dispatcher activity. A corrupt or unwritable state selects recovery rather than permitting an untracked restart.

After exiting Cairo, back up the profile, repair or move optional extensions from the binary `Extensions` folder and `%LOCALAPPDATA%\CairoShell.Dev\Extensions`, and choose `Default` in the profile's `settings.json` if a theme is broken. Remove only `recovery-state.json` to retry normal startup. Retain `lifecycle.jsonl` for diagnosis. Theme and extension errors select recovery without overwriting user settings. For a real render-thread failure, the recovery dialog itself may be unavailable; use Task Manager to start Explorer and then restart Cairo explicitly in recovery mode.

Final shutdown has an eight-second total deadline. It raises exit callbacks, flushes settings (two seconds), restores Explorer taskbar visibility, stops extensions, awaits host stop (three-second cancellation request), then disposes on the UI thread. A callback ignoring cancellation cannot race disposal. A stuck process is terminated at the deadline with shell exit code 1 or non-shell diagnostic code 2. The last best-effort stage diagnostic identifies where cleanup stopped.

Hosted tests use a separate test-only extension. Controlled dispatcher exceptions exercise restart handling; they do not prove recovery of a physically failed GPU. RDP, ARM64, physical docking and monitor disconnect/reconnect remain deferred.
