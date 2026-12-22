# Find your way around Plan-B Windows

Plan-B Windows is a WPF desktop for local Windows AMD64 sessions on .NET 10.
Paths below start at the repository root. The assembly and project paths stay
stable because extensions and WPF resources use them.

| Component | Responsibility and boundary |
| --- | --- |
| `Cairo Desktop/Cairo Desktop/` | Application entry (`Program.cs`), WPF application lifecycle, Settings UI and themes. `SettingsUI.xaml` binds to the injected settings object. `SettingsUI.xaml.cs` also coordinates UI services and immediate presentation changes. |
| `Cairo Desktop/CairoDesktop.Application/` | Interfaces consumed by the application and service implementations. Keep external effects behind the existing contracts when a test needs isolation. |
| `Cairo Desktop/CairoDesktop.Infrastructure/` | Dependency injection, command-line options, shell/window/extension/update services. `Services/WindowManager.cs` owns display orchestration. `DisplayChangeState.cs` bounds reentrant requests. `LifecycleShutdown.cs` coordinates shutdown. |
| `Cairo Desktop/CairoDesktop.Common/` | Shared settings, profile identity, localization, folder views and persistence. `ApplicationIdentity.cs` defines separate profile roots and explicit import. `Settings.cs`, `SettingsFile.cs` and `SettingsStore.cs` provide validation and serialized atomic persistence. `StacksManager.cs` and `StacksPersistence.cs` retain stack locations. |
| `Cairo Desktop/CairoDesktop.AppGrabber/` | Application categories and shortcuts. `AppGrabberService.cs` uses the persistence helpers in this project for XML validation and recovery. |
| `Cairo Desktop/CairoDesktop.DynamicDesktop/`, `Cairo Desktop/CairoDesktop.MenuBar/`, `Cairo Desktop/CairoDesktop.Taskbar/` | WPF desktop, stacks/menu and taskbar surfaces. `DesktopIcons.xaml.cs` and `StacksScroller.xaml.cs` consume folder views and preserve their respective layouts. |
| ManagedShell NuGet dependency | Shell objects, shell notifications, app bars and Windows integration. Keep COM work on its owning thread. Do not move shell access into a background sort comparer. Versions are selected in `Directory.Packages.props` and recorded in project lock files. |
| `Installer/`, `scripts/`, `.github/`, `build.ps1` | Per-user development packaging, guarded hosted checks and shared verification entry points. Installation and desktop mutation belong to disposable hosted Windows checks described in [TESTING](TESTING.md). |

## Product identity and extensions

`ApplicationIdentity.cs` defines the name you see in the UI and the ID
`PlanB.Windows` used by the installer, session lock, startup entry and profile.
After editing the constants, run `pwsh -NoProfile -File scripts/Sync-ApplicationIdentity.ps1`.
Add `-Check` to check the generated include without changing it.

Extensions that supply file or folder commands must implement
`IShellItemCommandInfo` or `IShellFolderCommandInfo`. Rebuild extensions
using the earlier interface names before loading them. [Profile import](development-profile.md)
leaves extensions behind.

## Menu bar and taskbar

The [desktop development guide](desktop-development.md#where-to-make-a-change)
maps controls, settings, layout rules and window lifetimes. It also explains
how to try a change while keeping the previous build open during compilation.

## Trace a change

For declarative customization, `DesktopConfigurationFiles` pins and reads the
optional Roaming `config` set; `DesktopTomlReader` and
`DesktopConfigurationCompiler` validate it against the production schemas.
`SettingsConfiguration` owns explicit/derived settings above saved preferences.
The session `DesktopConfigurationService` coordinates late registry admission,
popup deferral, dispatcher publication and compensation. Menu, bar, binding,
rule and appearance participants share one accepted generation. Invalid files
cannot partially publish; imported catalog/pin XML stays owned by App Grabber.
The console companion shares these readers without starting WPF or plugins.
See [editing and ownership](customization.md) and [configuration grammar](desktop-configuration.md).

For a settings change such as `ProgramsMenuLayout`, start at its radio controls in
`Cairo Desktop/Cairo Desktop/SettingsUI.xaml`, then its property in
`Cairo Desktop/CairoDesktop.Common/Settings.cs`. The setter raises
`PropertyChanged`. The settings instance queues persistence through `SettingsFile`
and `SettingsWriter`, which calls `SettingsAtomicWrite` in `SettingsWriter.cs`.
Loading uses `SettingsStore` to select the primary, backup or defaults.
`SettingsUI.xaml.cs` refreshes affected controls. Follow the relevant service
consumer too, since a saved value alone does not establish a visible effect.
Use the settings regression cases and [profile recovery contract](development-profile.md#settings-recovery).

For a folder event, follow ManagedShell's file property notification into
`Cairo Desktop/CairoDesktop.Common/FolderView.cs` (`File_PropertyChanged`,
`QueueRefresh`, `PrepareSnapshot`). Refresh runs on the view dispatcher and
captures timestamp keys through `FolderSortSnapshot.cs`. Comparison performs no
metadata I/O. Collection changes maintain subscriptions and invalidate stale
work. The desktop and stacks controls consume the refreshed view. Run the folder
regressions and benchmark in [TESTING](TESTING.md), then inspect both visual
surfaces at the documented scales. Virtual folders retain name ordering.

## Review upstream changes without changing branches

If your checkout contains the original merge, compare it with your branch locally.

```sh
git status --short
git diff --stat 8a58939 HEAD
git diff 8a58939 HEAD -- 'Cairo Desktop/CairoDesktop.Common/Settings.cs'
git diff 8a58939 HEAD -- 'Cairo Desktop/CairoDesktop.Common/FolderView.cs'
git log --oneline 8a58939..HEAD
```

Check that `8a58939` is the merged snapshot before relying on the diff. Review dependency and
lock changes alongside shell API changes. Keep identity, disabled distribution,
data compatibility, sorting and layout invariants visible. Prefer small changes
with focused regressions. Upstream synchronization is a separately reviewed
operation. This comparison only reads local objects.

`SettingsUI.xaml.cs` and `Cairo Desktop/CairoDesktop.Common/Localization/Language.cs`
are large conflict areas. Keep edits local and avoid formatting unrelated lines.
For translation completeness, compare each locale dictionary's keys with `en_US`
in `Language.cs`, report missing and extra keys, and check new strings in the real
UI. Existing English fallback leaves translation work outstanding. Preserve names,
format placeholders and access-key conventions. Check duplicate keys explicitly
because a build alone does not execute dictionary initialization. Run the following
read-only check from the repository root with Python 3, then review reported gaps.

```python
import collections
import pathlib
import re

text = pathlib.Path('Cairo Desktop/CairoDesktop.Common/Localization/Language.cs').read_text(encoding='utf-8-sig')
locales = {}
for name, body in re.findall(r'Dictionary<string, string>\s+(\w+)\s*=.*?\{(.*?)\n\s*\};', text, re.S):
    keys = re.findall(r'\{\s*"([^"\\]+)"\s*,', body)
    assert keys, name
    duplicates = [key for key, count in collections.Counter(keys).items() if count > 1]
    assert not duplicates, (name, duplicates)
    locales[name] = set(keys)
assert 'en_US' in locales and len(locales) > 1
for name, keys in locales.items():
    print(name, 'missing', sorted(locales['en_US'] - keys), 'extra', sorted(keys - locales['en_US']))
```

If you split the settings UI or translation files, check that existing themes,
translations and settings still load. Keep the [license notices](../LICENSE) with the source.
Use [BUILDING](BUILDING.md) for locked verification, [RECOVERY](RECOVERY.md) for
desktop recovery, and [RELEASING](RELEASING.md) for package provenance. Public
release and version switching remain separate from this maintenance rehearsal.
