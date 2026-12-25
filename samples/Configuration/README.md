<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Portable configuration examples

These optional GPLv3-or-later examples use built-in widgets and commands only.
They contain no application installation paths, catalog tokens, hardware IDs,
plugins or executable configuration. Nothing installs or selects them automatically.
Start with one directory, keeping its relative file names and `themes/` directory.
Do not combine entire profiles: that can duplicate a widget on the same screen.
Back up existing configuration before merging individual settings.

| Directory | Expected graph on factory preferences |
| --- | --- |
| [minimal](minimal/desktop.toml) | Two original bars and the default Plan-B, Programs and Places menus; no setting is owned |
| [shipped-default](shipped-default/desktop.toml) | Explicit shipped widget order: Plan-B, Programs, Places / Stacks / tray, volume, action center, clock, search, compatibility; Quick Launch / windows / task-list |
| [combined](combined/desktop.toml) | One 40-DIP top `unified` bar replacing both originals: menu, Programs, Quick Launch / windows, Stacks / tray, clock, task-list |
| [multi-monitor](multi-monitor/desktop.toml) | Original two bars on every available screen; removing a screen leaves the primary pair |
| [vertical-launcher](vertical-launcher/desktop.toml) | Original menu, a 64-DIP left launcher with Quick Launch and task-list, and the original bottom bar with windows |

The reference task thickness is 37 DIP (29 button height plus 8 for medium icons).
Omitted sizes, monitor choices and settings still inherit saved preferences.
`shipped-default` reproduces factory region order and explicitly listed values;
it does not reset JSON settings, enable disabled features or clear imported data.
The minimal example preserves existing preferences, including unfamiliar saved modes.

The combined profile includes six files. Its `menus.toml` has Tools → Settings
and Tools → Programs categories submenus, plus a dynamic Programs root. Category
contents come from the existing Programs catalog; it neither invents nor renames
categories. `keybindings.toml` maps Ctrl+Alt+F10 to About; offline validation does
not reserve the chord or prove that another app has not claimed it.
`themes/evening.toml` supplies clock/bar colors; `desktop.toml` selects it and
formats the clock. High contrast still uses system colors. Global thumbnails
are disabled. `rules.toml` also suppresses previews for the synthetic editor
identity, demonstrating per-app protection if global previews are later enabled.
Suppression happens before image acquisition. Safe captions do not redact pixels
in enabled live previews.

Validate from the published folder with PowerShell 7, substituting the source
checkout directory. This reads the sample without selecting it for the desktop:

```powershell
$sample = (Resolve-Path 'C:\Source\plan-b-windows\samples\Configuration\combined').Path
.\PlanB.Cli.exe config validate --config $sample --json
if ($LASTEXITCODE -ne 0) { throw 'Configuration is invalid' }
.\PlanB.Cli.exe config export --config $sample --file aliases.toml
```

Validation uses the production grammar and reports `portable-syntax-and-schema`.
It does not verify installed catalog targets, native resource ownership, real
monitor geometry or OS hotkey availability. The examples deliberately avoid
those machine-specific references. Exact screen overrides are supported but
are not portable; an absent exact screen falls back to primary. An absent
screen override stays dormant. See [layout rules](../../docs/bar-layout.md).

`ConfigurationExampleTests` runs in the existing CI Verify suite. It asserts the
exact five-directory/nonempty-file inventory before invoking the L19 CLI, checks
production descriptors and simulated two-screen/one-screen graphs, exports and
reimports every file, and preserves synthetic imported categories, Quick Launch,
settings and backups byte-for-byte. Unknown keys, unsafe aliases, duplicate keys,
unquoted dotted keys and obsolete/future schemas are rejection cases in that suite.
No live desktop or personal profile is needed. Samples are test inputs, excluded
from test publication; installing the application never activates a sample.

## Application labels

These nine executable aliases ship in the production policy and need no user file:

| Executable leaf | Label |
| --- | --- |
| explorer.exe | Explorer |
| Code.exe | Code |
| firefox.exe | Firefox |
| chrome.exe | Chrome |
| msedge.exe | Edge |
| WindowsTerminal.exe | Terminal |
| WINWORD.EXE | Word |
| EXCEL.EXE | Excel |
| POWERPNT.EXE | PowerPoint |

The combined alias file demonstrates two synthetic new apps: `ExampleEditor.exe`
→ Editor and the exact `Example.Suite_abc123!Draw` → Draw. Quote every executable
and AUMID key. Unquoted `Code.exe` is a dotted TOML key, not one executable leaf.
Executable matching ignores case; AUMIDs match exactly, including case. Never use
a path or wildcard as an alias key. Labels reject paths, controls, spoofing text,
document-like strings and unsafe metadata. Duplicate normalized keys reject the
whole candidate. Different apps may share a label without sharing actions or
identity. A basename may match several installations; review collision counts
before saving a display hint.

Automatic names require no discovery or alias save. Resolution tries user AUMID,
user executable, shipped AUMID, shipped executable, exact packaged app name,
ProductName, FileDescription and safe executable stem, then localized Application.
Unsafe or generic candidates are skipped; shared hosts do not name their child
apps. Window titles never supply names. Settings discovery and explicit CLI
`aliases suggest --image` propose names for review; they never adopt them
automatically. Saving an alias is a separate deliberate edit. Deleting its key
restores the next eligible source, including the shipped default.

An absent configuration directory/file uses lower layers without creating it.
An invalid save retains the last valid complete generation and reports a located
error; startup retains lower-layer defaults/preferences. Missing selected palette
files are errors. Clearing an override restores its saved preference; this never
deletes Programs XML or pins. Keep imports separate from configuration export:
export includes explicit TOML, not legacy profile data. Missing `menus.toml`
cannot export its implicit default tree. Folder/catalog/category references and
exact monitor identities require manual review and can be refused as nonportable.
See [configuration grammar](../../docs/desktop-configuration.md),
[CLI and exit codes](../../docs/desktop-cli.md),
[profile backups](../../docs/development-profile.md) and
[recovery](../../docs/RECOVERY.md).
