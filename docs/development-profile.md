<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Plan B Windows profile

The local profile is stored in `%LOCALAPPDATA%\plan-b-windows` and the
roaming profile is stored in `%APPDATA%\plan-b-windows`. On first launch
the app starts a fresh profile.

| Data | Current file |
| --- | --- |
| Saved preferences | Local `PlanBSettings.json` |
| Programs categories and Quick Launch pins | Roaming `PlanBAppConfig.xml` |
| Stacks | Roaming `PlanBStacksConfig.xml` |
| Configuration files | Roaming `config` |

Close the app and back up both directories before editing the profile.

## Extensions and commands

Rebuild extensions against the renamed PlanB assemblies and namespaces before
re-enabling them. Keep extension source and data; compiled extensions targeting
retired assembly identities are not runtime aliases. Bundled extensions remain
beside the executable and user extensions remain under `%LOCALAPPDATA%\plan-b-windows\Extensions`.
Use `PlanB.Cli.exe commands list` for current stable action IDs. The removed desktop
overlay action has no replacement. The GUI command becomes `PlanBDesktop.exe` in
the companion rename; old upstream/preview import switches are removed. Check
custom launchers, tasks and scripts after upgrade. Owned setup startup and shortcut
targets are verified with the final installer gate.

## Settings recovery

Optional live TOML files are separate from imported JSON/XML:
`%APPDATA%\plan-b-windows\config`. Back up that whole directory, including
`aliases.toml.bak` and selected palettes, alongside both profile folders.
TOML fields override saved preferences without saving them back into JSON.
Removing a field restores its prior preference; removing `menus.toml` restores
default menu structure without deleting Programs categories or Quick Launch.
Alias discovery requires review before save, and clearing a saved alias restores
automatic naming. See [customization](customization.md) and the
[configuration quarantine procedure](RECOVERY.md#quarantine-configuration-without-deleting-your-profile).

Startup reads `PlanBSettings.json` first, then `PlanBSettings.json.bak` if the primary
is missing or unusable. Loading preserves the backup. Legacy flat JSON without `$version` remains readable.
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

For manual recovery, exit Plan B Windows first and retain copies of both files.
Use a compatible newer build for newer-version data. For damaged data, copy
a known-good compatible settings file to `PlanBSettings.json`, or move both files
aside to start with defaults, then restart Plan B Windows. Keep retained copies
until the recovered configuration is confirmed. Changes made while automatic
writes are disabled are temporary and do not repair the files on disk.
