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

Exit both shells before import. Run `CairoDesktop.exe --import-upstream-profile`
explicitly to copy upstream settings.json, CairoStacksConfig.xml and
CairoAppConfig.xml into the new profile. This command exits without starting the
desktop. Each imported file gets a `.upstream-backup` beside it before copying.
The source is never edited. Existing fork files win; repeating import leaves
them intact. A failed partial copy can be retried. To undo, stop the fork and
remove only its profile directories after retaining any desired changes.
Themes and extension paths stored inside imported settings should be reviewed
before starting the fork. Import rejects filesystem links in profile paths.

The fork blocks another instance of itself in the same interactive session.
Its identity is independent of upstream, so this is not a mutual exclusion
guarantee against upstream Cairo. **Never run two replacement shells concurrently.**
Stop upstream Cairo before launching this build. Installer execution and host
shell replacement are outside the development verification procedure.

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
