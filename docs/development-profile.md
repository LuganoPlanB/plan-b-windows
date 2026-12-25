# Preserve a v0.1.0 profile before upgrading

Exit Plan-B Windows before upgrading. Keep copies of both `%LOCALAPPDATA%\PlanB.Windows`
and `%APPDATA%\PlanB.Windows`, including backups, logs, configuration and extensions.
Do not remove the originals. Record source hashes with `Get-FileHash`.
The profile roots and `PlanB.Windows` application identity stay the same.

The companion uses these canonical files:

| Data | Current file |
| --- | --- |
| Saved preferences | `%LOCALAPPDATA%\PlanB.Windows\PlanBSettings.json` |
| Programs categories and Quick Launch pins | `%APPDATA%\PlanB.Windows\PlanBAppConfig.xml` |
| Stacks | `%APPDATA%\PlanB.Windows\PlanBStacksConfig.xml` |

Before first launch, explicitly select the v0.1.0 files you want to retain.
No directories are searched for import sources. The app refuses to start a new
canonical profile when the old `settings.json`, or recognized released Programs
or Stacks XML content, remains in its owned profile roots without a corresponding
canonical target. XML recognition is bounded to 4 MiB and validates the whole
document. Nonempty Stacks must contain absolute filesystem or shell-namespace
locations; Programs must include the released special categories and meaningful
categories or valid application paths. An unrelated XML document with the same
root name is insufficient. This also covers accounts with only XML lists. Unrelated files,
backups and extensions do not trigger this check. After a successful import,
originals can remain beside the canonical files and repeated launches use the latter.

## Import selected files once

Use PowerShell 7 from the published application folder. `PlanB.Cli.exe` imports
without opening the GUI. Select absolute paths yourself; the filenames below
are v0.1.0 source names, not fallback locations used by the app.

```powershell
$settings = "$env:LOCALAPPDATA\PlanB.Windows\settings.json"
$programs = "$env:APPDATA\PlanB.Windows\CairoAppConfig.xml"
$stacks = "$env:APPDATA\PlanB.Windows\CairoStacksConfig.xml"
```

If you have only Programs or Stacks, select just that file:

```powershell
.\PlanB.Cli.exe profile import --programs $programs
if ($LASTEXITCODE -ne 0) { throw 'Import refused; retain originals and resolve the reported problem.' }
# Or: .\PlanB.Cli.exe profile import --stacks $stacks
```

For saved preferences, review these one-time operator selections. Two menu hotkey
keys change names. The listed desktop and overlay preferences were retired because
Explorer owns the desktop. They are omitted from the new preferences, while the
exact selected source remains in a migration backup. No runtime aliases for these
keys are retained. The selection includes only fields actually present, so partial
and default profiles work too. Additional unrecognized fields cause refusal and
need an explicit reviewed mapping or omission; the importer never silently drops them.

```powershell
$fields = (Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json -AsHashtable).Keys
$renames = @{
    CairoMenuHotKey = 'PlanBMenuHotKey'
    EnableCairoMenuHotKey = 'EnablePlanBMenuHotKey'
}
$retired = @(
    'FoldersOpenDesktopOverlay', 'EnableDesktop', 'EnableDynamicDesktop',
    'DesktopDirectory', 'DesktopNavigationToolbarLocation', 'DesktopLabelPosition',
    'DesktopIconSize', 'EnableDesktopOverlayHotKey', 'DesktopOverlayHotKey',
    'DesktopBackgroundType', 'BingWallpaperStyle', 'CairoBackgroundImagePath',
    'CairoBackgroundImageStyle', 'CairoBackgroundVideoPath', 'EnableWinKey'
)
$selected = @('profile', 'import', '--settings', $settings)
foreach ($name in $renames.Keys) {
    if ($fields -ccontains $name) { $selected += @('--rename-setting', "$name=$($renames[$name])") }
}
foreach ($name in $retired) {
    if ($fields -ccontains $name) { $selected += @('--omit-setting', $name) }
}
# Add only the files you have explicitly selected:
if (Test-Path -LiteralPath $programs) { $selected += @('--programs', $programs) }
if (Test-Path -LiteralPath $stacks) { $selected += @('--stacks', $stacks) }
.\PlanB.Cli.exe @selected
if ($LASTEXITCODE -ne 0) { throw 'Import refused; retain originals and resolve the reported problem.' }
```

Each selected regular file must be at most 4 MiB. JSON fields, versions and values,
Stacks and Programs structures are validated before that file is copied. Links,
unknown formats, duplicate keys, unknown or conflicting mappings, malformed files
and missing selected files are refused. Disconnected pins remain valid; no target
application is executed and no theme or extension is copied. Per-file progress can
be partial: earlier completed files remain valid if a later selected file fails.

Each destination has an exact-byte `.migration-backup` of the selected original.
The importer flushes temporary files and creates the backup and canonical target
atomically without overwriting existing files. An interrupted copy is safe to retry
with the same selection. A repeat with the same backup preserves later canonical
edits; a different source or pre-existing target without a matching migration backup
is a conflict. Retain all files and resolve that conflict explicitly outside the
app. Never delete a newer canonical file just to make import succeed.

Compare original and `.migration-backup` SHA256 hashes. XML destinations must also
match. JSON intentionally changes only explicitly mapped/omitted fields and formatting;
verify the retained preferences and hotkey after launch. To undo, exit the app,
move canonical files and their backups aside and restore the saved profile folders.
The source files and user documents are never changed by import. Run startup and
Start menu shortcuts are managed by setup, not the profile importer.

## Extensions and commands

Rebuild extensions against the renamed PlanB assemblies and namespaces before
re-enabling them. Keep extension source and data; compiled extensions targeting
retired assembly identities are not runtime aliases. Bundled extensions remain
beside the executable and user extensions remain under `%LOCALAPPDATA%\PlanB.Windows\Extensions`.
Use `PlanB.Cli.exe commands list` for current stable action IDs. The removed desktop
overlay action has no replacement. The GUI command becomes `PlanBDesktop.exe` in
the companion rename; old upstream/preview import switches are removed. Check
custom launchers, tasks and scripts after upgrade. Owned setup startup and shortcut
targets are verified with the final installer gate.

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

Startup reads `PlanBSettings.json` first, then `PlanBSettings.json.bak` if the primary
is missing or unusable. The `.bak` recovery file is separate from the
`.migration-backup` copy retained by explicit profile import. Loading never
rewrites either file. Legacy flat JSON without `$version` remains readable.
Explicit integer versions 0 and 1 are accepted in the same flat format.
Newer versions, invalid version metadata, malformed JSON, JSON null and
invalid required fields are rejected. Theme must be non-null and the menu hotkey
array must contain three entries. Missing properties keep their existing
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
previous valid primary as `PlanBSettings.json.bak`. A valid backup can recover a
missing or malformed primary and then save new preferences. A malformed
primary is retained under a unique `PlanBSettings.json.recovered-*` name and the
good backup stays intact. Unsupported atomic replacement fails safely rather
than falling back to truncating the primary. Failed temporary files are cleaned
up and pending preferences can be retried by a later edit or flush.

Shutdown waits up to two seconds for queued settings writes. Timeout, protected
edits and failed writes produce an unsuccessful flush. A blocked disk operation
may remain unfinished after that bound, so retain backup files if shutdown
reports a settings warning. A successful flush persists the latest queued
snapshot. Invalid edits and serialization failures are reported through the
settings save diagnostic and cannot count as a successful flush.

For manual recovery, exit Plan-B Windows first and retain copies of both files.
Use a compatible newer build for newer-version data. For damaged data, copy
a known-good compatible settings file to `PlanBSettings.json`, or move both files
aside to start with defaults, then restart Plan-B Windows. Keep retained copies
until the recovered configuration is confirmed. Changes made while automatic
writes are disabled are temporary and do not repair the files on disk.
