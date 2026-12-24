# Bring your settings and Programs menu to Plan-B Windows

If your categories and shortcuts are missing, check the old menu file first.
The original desktop saved it directly in `%APPDATA%`, the Roaming folder.
The early preview used a subfolder. Plan-B Windows starts with its own profile
and leaves both earlier profiles alone.

| What you want | Original installation | Early preview | Plan-B Windows |
| --- | --- | --- | --- |
| Programs categories, shortcuts and Quick Launch | `%APPDATA%\CairoAppConfig.xml` | `%APPDATA%\CairoShell.Dev\CairoAppConfig.xml` | `%APPDATA%\PlanB.Windows\CairoAppConfig.xml` |
| Stacks | `%APPDATA%\CairoStacksConfig.xml` | `%APPDATA%\CairoShell.Dev\CairoStacksConfig.xml` | `%APPDATA%\PlanB.Windows\CairoStacksConfig.xml` |
| Settings, including menu layout | `%LOCALAPPDATA%\Cairo Desktop\settings.json` | `%LOCALAPPDATA%\CairoShell.Dev\settings.json` | `%LOCALAPPDATA%\PlanB.Windows\settings.json` |

## Before you copy anything

1. Sign in as the user who created the menu. Close all versions of the desktop.
   [Start Explorer](RECOVERY.md) if needed. Run `Get-Process CairoDesktop -ErrorAction SilentlyContinue`
   in PowerShell and wait until it returns nothing. Each version has its own
   single-instance lock, so opening one won't stop another.
2. Check the source files in the table. Use `$env:APPDATA` and `$env:LOCALAPPDATA`
   in PowerShell. Keep a backup of the originals and record their hashes with
   `Get-FileHash`. Use regular files and directories. The importer refuses links.
3. If you've used Plan-B Windows already, back up both `PlanB.Windows` folders,
   including logs, extensions, recovery files and backups. To import everything
   afresh, rename those two folders to unused names beside them. To keep your
   current preferences, leave the folders in place. Existing files always win.

## Import a profile

Open PowerShell in the [published application folder](BUILDING.md#build-and-run-on-windows-11).
Choose **one** source. If you only need the menu, skip to the next section.

For the original installation, run

```powershell
Start-Process .\CairoDesktop.exe -ArgumentList '--import-upstream-profile' -Wait
```

For the early preview, run

```powershell
Start-Process .\CairoDesktop.exe -ArgumentList '--import-preview-profile' -Wait
```

The command fills missing files and exits without opening the desktop. It skips
missing sources. It never copies themes or extensions. Check any custom theme
paths before launching. User extensions live under `%LOCALAPPDATA%\PlanB.Windows\Extensions`.
Bundled extensions live beside the executable in `Extensions`.

Each copy starts with a backup next to the destination. The importer uses
`.upstream-backup` for the original installation and `.preview-backup` for
the preview. **On a retry it reads that backup again.** To take a fresh copy,
move both the destination and the corresponding import backup to unused names
first. A partial import is safe to retry.

Before launching, compare the source, fresh backup and destination with
`Get-FileHash`. All three SHA256 hashes should match. Check that the originals
haven't changed. Start Plan-B Windows and verify your settings, categories and
stacks. To undo the import, exit the app, move the new folders aside and put
the saved folders back. If you imported individual files, restore just those.

## Restore only the Programs menu after first launch

This keeps the current layout, settings and stacks. Close all versions first.

1. Pick your source in PowerShell. For the early preview, use the commented
   path instead. Look for familiar categories and shortcuts. Keep the output
   private because it can contain personal paths. If the file is absent or
   unfamiliar, find a backup with the right entries before continuing.

   ```powershell
   $oldMenu = "$env:APPDATA\CairoAppConfig.xml"
   # $oldMenu = "$env:APPDATA\CairoShell.Dev\CairoAppConfig.xml"
   Select-String -LiteralPath $oldMenu -Pattern 'Category|Application|Name|Path|Target'
   Get-FileHash -LiteralPath $oldMenu
   ```

2. In `%APPDATA%\PlanB.Windows`, move `CairoAppConfig.xml` and its `.bak`,
   `.upstream-backup` and `.preview-backup` copies to unused names. Keep them.
   App Grabber can load `.bak` if the main file is unreadable.
3. In the same PowerShell window, copy the menu. The copy refuses to overwrite
   an existing file. Check that both hashes match the one from step 1.

   ```powershell
   $menu = "$env:APPDATA\PlanB.Windows\CairoAppConfig.xml"
   [System.IO.Directory]::CreateDirectory((Split-Path $menu)) | Out-Null
   [System.IO.File]::Copy($oldMenu, $menu, $false)
   Get-FileHash -LiteralPath $oldMenu, $menu
   ```

4. Open Plan-B Windows and check Programs and Quick Launch. If anything is
   missing, find `AppGrabber` in the newest log under `%LOCALAPPDATA%\PlanB.Windows\Logs`.
   `Loaded primary settings.` means the XML loaded. `Recovered backup` means
   the app used `.bak`. `Using defaults` means neither copy worked. Close
   the app before checking XML or repairing shortcut targets. To undo, move
   the new menu and any new backups aside and restore the files from step 2.

Programs edits report unsuccessful saves and keep the previous valid menu visible.
App Grabber keeps its draft open after a save refusal so it can be retried or
cancelled. A menu changed by another editor or process is preserved: close the
editor, restart Plan-B Windows, then reopen the editor before retrying. Check disk
space and profile access for other failures. If recovery is required, close the
app and restore a valid retained menu backup using the procedure above. Error
messages do not include shortcut targets or profile paths.

## Settings recovery

Optional live TOML files are separate from imported JSON/XML:
`%APPDATA%\PlanB.Windows\config`. Back up that whole directory, including
`aliases.toml.bak` and selected palettes, alongside both profile folders.
TOML fields override saved preferences without saving them back into JSON.
Removing a field restores its prior preference; removing `menus.toml` restores
default menu structure without deleting Programs categories or Quick Launch.
Alias discovery requires review before save, and clearing a saved alias restores
automatic naming. See [customization](customization.md) and the
[configuration quarantine procedure](RECOVERY.md#quarantine-configuration-without-deleting-your-profile).

Startup reads `settings.json` first, then `settings.json.bak` if the primary
is missing or unusable. The `.bak` recovery file is separate from the
`.upstream-backup` copy retained by explicit profile import. Loading never
rewrites either file. Legacy flat JSON without `$version` remains readable.
Explicit integer versions 0 and 1 are accepted in the same flat format.
Newer versions, invalid version metadata, malformed JSON, JSON null and
invalid required fields are rejected. Theme must be non-null and both hotkey
arrays must contain three entries. Missing properties keep their existing
application defaults. Optional null properties remain supported.

If neither source is usable, the app uses its built-in defaults, including
the Default theme and Win+Shift+Z menu hotkey. Explorer owns the desktop and native Win+D. Logs identify primary, backup or defaults as the load outcome.
Newer formats and files whose version cannot be established because reading
was denied remain protected from automatic writes, including future backups.
Defaults used after rejecting both sources also remain read-only.
A profile with neither file present permits its first save normally.

The app groups rapid changes into JSON snapshots. One background writer saves
them in order. It writes a temporary file in the same folder, flushes it to disk
and replaces the primary file atomically. A successful replacement retains the
previous valid primary as `settings.json.bak`. A valid backup can recover a
missing or malformed primary and then save new preferences. A malformed
primary is retained under a unique `settings.json.recovered-*` name and the
good backup stays intact. Unsupported atomic replacement fails safely rather
than falling back to truncating the primary. Failed temporary files are cleaned
up and pending preferences can be retried by a later edit or flush.

Shutdown waits up to two seconds for queued settings writes. Timeout, protected
edits and failed writes produce an unsuccessful flush. A blocked disk operation
may remain unfinished after that bound, so retain backup files if shutdown
reports a settings warning. A successful flush persists the latest queued
snapshot. Invalid edits and serialization failures are reported through the
settings save diagnostic and cannot count as a successful flush.

For manual recovery, stop the shell first and retain copies of both files.
Use a compatible newer build for newer-version data. For damaged data, copy
a known-good compatible settings file to `settings.json`, or move both files
aside to start with defaults, then restart the shell. Keep retained copies
until the recovered configuration is confirmed. Changes made while automatic
writes are disabled are temporary and do not repair the files on disk.
