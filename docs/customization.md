<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Customize your desktop

Start from a [tested example](../samples/Configuration/README.md): minimal,
shipped default, combined bar, multi-monitor or vertical launcher. Use one profile
at a time. No example needs an external plugin or changes Programs categories or
Quick Launch pins. Their configuration is data, never a command to install an app.

From a clean source checkout, use x64 PowerShell 7 and the pinned .NET 10 SDK:

```powershell
./build.ps1 -Target Publish -Profile x64
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
$cli = (Resolve-Path '.\PlanB Desktop\PlanB Desktop\bin\Release\net10.0-windows\publish-x64\PlanB.Cli.exe').Path
$config = (Resolve-Path '.\samples\Configuration\combined').Path
$export = Join-Path (Get-Location) 'selected-aliases.toml'
```

An installed copy normally lives in `%LOCALAPPDATA%\Programs\plan-b-windows`.
An upgrade can reuse the prior HKCU `Software\plan-b-windows` `Install_Dir`;
locate the actual application folder rather than assuming the default. Keep
`PlanB.Cli.exe` beside its published dependencies. Existing users can select
their installed companion and live configuration as follows (these assignments
only locate paths; they do not edit files):

```powershell
$install = Join-Path $env:LOCALAPPDATA 'Programs\plan-b-windows'
$registration = Get-ItemProperty -LiteralPath 'HKCU:\Software\plan-b-windows' -ErrorAction SilentlyContinue
if ($registration.Install_Dir) { $install = $registration.Install_Dir }
$cli = (Resolve-Path -LiteralPath (Join-Path $install 'PlanB.Cli.exe')).Path
$config = Join-Path $env:APPDATA 'plan-b-windows\config'
$export = Join-Path $env:TEMP ('selected-aliases-' + [Guid]::NewGuid().ToString('N') + '.toml')
```

The source setup selects the checked-in combined example directory. The installed
setup selects your live `%APPDATA%\plan-b-windows\config` directory. Validation
reads whichever directory `$config` names; export writes the explicit aliases
from that directory to the **new** `$export` file. The catalog commands list
public definitions without reading either profile:

```powershell
# guide-check: validate
& $cli config validate --config $config --json
```

```powershell
# guide-check: commands
& $cli commands list --json
```

```powershell
# guide-check: widgets
& $cli widgets list --json
```

```powershell
# guide-check: export
& $cli config export --config $config --file aliases.toml --output $export
```

Check `$LASTEXITCODE` after each invocation. Validation checks syntax and schema;
native hotkey availability, installed catalog references and actual monitor
placements are checked when the desktop applies the configuration. Export strips
comments and includes only the selected TOML file, not JSON preferences or imported
menus. Existing output is refused. Exact monitor IDs and catalog/folder references
can be nonportable. See [CLI details](desktop-cli.md).

## Edit and return to defaults

Back up both [profile folders](development-profile.md) before changing files.
The live configuration directory is `%APPDATA%\plan-b-windows\config`, containing
optional `desktop.toml`, `aliases.toml`, `menus.toml`, `keybindings.toml`,
`rules.toml` and a selected `themes\name.toml`. Copy the chosen example's contents
into this directory only after reviewing and backing up existing files; merge
keys instead of overwriting unrelated edits. Never copy a sample over
`PlanBAppConfig.xml` or `PlanBSettings.json`.

Built-in values, saved `%LOCALAPPDATA%\plan-b-windows\PlanBSettings.json` preferences
and explicit TOML fields apply in that order. Explicit or derived TOML ownership
disables the corresponding Settings control. Remove a field to restore its saved
preference; `schema = 1` alone owns no individual setting. Removing `menus.toml`
restores the shipped menu structure and keeps existing Programs XML/pins.

Save valid edits to reload in the same process, or use **Reload configuration** in
Settings. With `$cli` set above, the explicit CLI request is:

```powershell
# guide-check: reload
& $cli config reload --json
```

This command targets the running instance's own profile; it accepts no path.
Success means an applied revision was acknowledged. Invalid edits keep the last
valid complete generation; correct the located key and retry. A missing file uses
lower layers after stable removal is confirmed. A missing selected palette is an
error. If the GUI is unavailable, follow [reversible recovery](RECOVERY.md#quarantine-configuration-without-deleting-your-profile).

| Exit | Meaning |
| --- | --- |
| 0 | Success |
| 2 | Usage or unsupported input |
| 3 | Invalid configuration, nonportable export or invalid selection |
| 4 | Refused file access or destination |
| 5 | Reload: no running instance |
| 6 | Reload: user/session identity denied |
| 7 | Reload: timeout |
| 8 | Reload: apply/channel failure |
| 9 | Reload: superseded/deferred |
| 10 | Reload: shutdown |
| 11 | Reload: malformed protocol |

## Names and previews

Automatic names work without an alias file. The [example reference](../samples/Configuration/README.md#application-labels)
lists all nine shipped mappings and the fallback order. In Settings → Applications,
Discover applications proposes names; review collisions, select and confirm before
saving. An executable basename can affect several installations. Quote keys such
as `"ExampleEditor.exe"`; match AUMIDs exactly. Delete a saved key to restore the
next automatic source. Unsafe labels or duplicate normalized keys reject the
whole candidate. Alias save preserves unrelated supported syntax and keeps exact
prior bytes in `aliases.toml.bak`; a protected export is separate from application.

App captions exclude window titles, document/tab names, paths and raw identity
strings. This protects text surfaces, including tooltips and accessibility names.
Enabled live previews can still show private pixels. In `desktop.toml`, disable
them globally with:

```toml
[taskbar]
thumbnails = false
```

Per-app `previews = false` rules suppress matching
apps before capture. Safe names do not redact images.

## Source edits and checks

TOML edits reload configuration; palette/clock edits swap validated resources and
retain the last palette on failure. C#/XAML changes require exiting, rebuilding and starting the app again. See
[the development loop](desktop-development.md). Run `./build.ps1 -Target Verify`
from a clean checkout for tests, analyzers and coverage. The configuration examples
and recovery tests run there. `.github/scripts/Test-ConfigurationGuide.ps1` checks
the marked commands above against the packaged CLI with isolated synthetic paths;
it never launches the desktop or imports a personal profile.

Original documentation and examples are GPLv3-or-later; inherited licenses remain
in [LICENSE](../LICENSE) and the bundled `LICENSES` directory.
