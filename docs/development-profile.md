# Internal development profile

The reversible build identity is `CairoShell.Dev` (CairoShell Development).
Public branding remains undecided. App and installer use this identity for the
session mutex, Run entry, installation directory and uninstall registration.
Run `pwsh -NoProfile -File scripts/Sync-ApplicationIdentity.ps1 -Check` to verify
the generated installer include; omit `-Check` after changing the C# constants.

The app starts with a clean profile under `%LOCALAPPDATA%\CairoShell.Dev` and
`%APPDATA%\CairoShell.Dev`. Settings, logs and user extensions live in the local
directory; stacks and App Grabber configuration live in the roaming directory.
Bundled extensions remain in the installation's Extensions directory. Upstream
extensions are never imported or loaded automatically.

## Import old Cairo settings

Import is opt-in and copies only these files. Upstream data stays separate and
is never edited.

| Data | Old upstream path | New development path |
| --- | --- | --- |
| Settings | `%LOCALAPPDATA%\Cairo Desktop\settings.json` | `%LOCALAPPDATA%\CairoShell.Dev\settings.json` |
| Stacks | `%APPDATA%\CairoStacksConfig.xml` | `%APPDATA%\CairoShell.Dev\CairoStacksConfig.xml` |
| Programs menu categories, shortcuts and Quick Launch (App Grabber) | `%APPDATA%\CairoAppConfig.xml` (directly in Roaming) | `%APPDATA%\CairoShell.Dev\CairoAppConfig.xml` |

1. Exit upstream Cairo and the preview. Keep Explorer available using the
   [recovery procedure](RECOVERY.md) if needed. In PowerShell, check
   `Get-Process CairoDesktop -ErrorAction SilentlyContinue`. Proceed only when
   no Cairo process remains. Work as the same Windows user who owns the old data.
2. Pre-check the three old paths above with `Test-Path -LiteralPath '<expanded-path>'`
   and record their SHA256 values with `Get-FileHash -LiteralPath '<expanded-path>'`.
   Replace placeholders with actual paths. `%LOCALAPPDATA%` and `%APPDATA%` in
   PowerShell are `$env:LOCALAPPDATA` and `$env:APPDATA`. Missing source files are
   skipped. Confirm these are the settings you want before continuing.
3. If you have already launched the preview, preserve **both entire development
   profile directories**, including `.bak`, `.upstream-backup`, logs, extensions
   and recovery files. Rename each existing `CairoShell.Dev` directory beside
   itself to an unused name such as `CairoShell.Dev.before-import-20261218`.
   Check that the chosen name is absent first. Never overwrite a previous backup.
   This also preserves any preview customizations. Do not rename upstream paths.
   For a selective import instead, move the chosen destination file and its
   `.upstream-backup` aside to unique retained names, leaving other files alone.
4. Run this command from the directory containing the preview executable.

   ```powershell
   Start-Process -FilePath ./CairoDesktop.exe -ArgumentList '--import-upstream-profile' -Wait
   ```

   The command exits without starting the desktop. Existing destination files
   always win. For each absent destination with an existing source, import first
   retains `<destination>.upstream-backup`, then copies that backup to the
   destination. **If that backup already exists, its bytes are reused instead
   of the current upstream source.** Move it aside as in step 3 when you intend
   to import the current upstream bytes. A partial import can be retried without
   overwriting completed destinations. Filesystem links in profile paths are rejected.
5. Before launching, compare `Get-FileHash` for each imported file, its
   `.upstream-backup` and the selected source. With fresh destinations/backups,
   all three hashes must match. Recheck that upstream hashes did not change.
   Review imported theme and extension paths for availability. Extensions and
   themes themselves are not copied. Upstream extensions are not loaded automatically.
6. Launch only the preview and check settings, stacks and application groups.
   Retain the saved development directories until satisfied. To undo, exit Cairo,
   move the newly created development directories to other unused retained names,
   then rename the original saved directories back. For selective import, restore
   the moved files with Cairo stopped. Keep upstream profiles untouched.

The fork blocks another instance of itself in the same interactive session.
Its identity is independent of upstream, so this is not a mutual exclusion
guarantee against upstream Cairo. **Never run two replacement shells concurrently.**
Stop upstream Cairo before launching this build. Installer execution and host
shell replacement are outside the development verification procedure.

## Restore only the Programs menu after first launch

Menu contents are in `%APPDATA%\CairoAppConfig.xml`, directly in Roaming.
The Programs menu layout preference is in `settings.json`. Restoring categories,
shortcuts and Quick Launch does not restore that separate layout preference.
The import flag fills **all** missing profile files. For only the menu, use this
selective copy procedure with upstream Cairo and the preview stopped.

1. Before changing anything, inspect the old XML and identify your expected
   category names and shortcut entries. In PowerShell, run
   `Select-String -LiteralPath "$env:APPDATA\CairoAppConfig.xml" -Pattern 'Category|Application|Name|Path|Target'`.
   Confirm it contains your menu. Keep this output local as it can contain personal
   paths. If the file is absent or unfamiliar, locate a verified original backup
   before proceeding.
2. Keep copies of that verified original and its SHA256 hash. Preserve the current
   preview's `CairoAppConfig.xml`, `CairoAppConfig.xml.bak` and
   `CairoAppConfig.xml.upstream-backup` by moving each existing file to a unique
   retained name beside itself. Check each backup name is unused first. Preserve
   `.bak` because it is the load fallback. Preserve `.upstream-backup` because a
   later explicit import reuses its possibly stale bytes. Leave settings, stacks
   and all other profile data alone.
3. Copy the verified original only to the now-absent preview menu path. This
   PowerShell example uses the standard old path checked in step 1 and refuses
   to overwrite an existing destination.

   ```powershell
   $oldMenu = "$env:APPDATA\CairoAppConfig.xml"
   $previewMenu = "$env:APPDATA\CairoShell.Dev\CairoAppConfig.xml"
   [System.IO.Directory]::CreateDirectory((Split-Path $previewMenu)) | Out-Null
   [System.IO.File]::Copy($oldMenu, $previewMenu, $false)
   Get-FileHash -LiteralPath $oldMenu, $previewMenu -Algorithm SHA256
   ```

   Require matching hashes and unchanged original bytes. Use ordinary directories
   and files without filesystem links. Keep the saved preview files until the
   restored menu is confirmed.
4. Start only the preview and check the expected category names, shortcuts and
   Quick Launch entries. If absent, inspect the newest log under
   `%LOCALAPPDATA%\CairoShell.Dev\Logs` for the `AppGrabber` load diagnostic.
   `Loaded primary settings.` confirms primary XML loading. `Recovered backup`
   indicates `.bak` fallback and `Using defaults` indicates neither file was
   usable. Stop Cairo before further repair and keep all evidence. Check XML
   validity and shortcut targets if loading failed. To undo, move the new menu
   file and any newly generated backup aside and restore the retained preview
   menu files with Cairo stopped.

## Settings recovery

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
the Default theme, Win+Shift+D desktop overlay hotkey and Win+Shift+Z Cairo
menu hotkey. Logs identify primary, backup or defaults as the load outcome.
Newer formats and files whose version cannot be established because reading
was denied remain protected from automatic writes, including future backups.
Defaults used after rejecting both sources also remain read-only.
A profile with neither file present permits its first save normally.

Changes are queued as JSON snapshots. Rapid changes are coalesced and one
background writer commits them in order using a same-directory temporary file,
a disk flush and atomic replacement. A successful replacement retains the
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
