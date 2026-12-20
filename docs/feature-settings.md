# Feature settings and existing profiles

`Settings` remains the flat JSON compatibility model and the Settings UI edit
surface. Existing paths, defaults, safe writes and recovery protection are
unchanged. `FeatureSettings.Capture(settings)` projects immutable values for
bars, tasks, input, appearance and privacy on the owning thread. It neither
subscribes nor saves. Hotkey arrays are copied into read-only collections.
Consumers capture again when their relevant preference changes; snapshots do
not have a lifetime or require disposal. `BarSettingsPolicy` consumes only the
narrow bar snapshot, including during profile deserialization.

Numeric modes have explicit names independent of other libraries' enum order.
`SavedMode<T>.Raw` always retains the saved number; `Known` is null for unknown
values. Reading never repairs an unknown number. Existing consumer fallbacks
remain authoritative: unknown taskbar modes reserve space, unknown grouping
uses application categories with separate buttons, unknown monitor modes
filter by screen without advertising secondary button bounds, and unknown
middle-click modes launch with either Shift state. Unknown menu layouts and
desktop labels remain unselected in Settings. Wallpaper styles reuse the
existing `CairoWallpaperStyle` numbers. Existing enum setters still reject
unsupported values, and vertical bar edges remain unsupported.

Background modes preserve their raw identifier, including null and unknown
values. `SavedBackgroundMode.Known` names only the exact, case-sensitive
identifiers `windowsDefaultBackground`, `cairoImageWallpaper`,
`cairoVideoWallpaper`, `bingWallpaper` and `colorWallpaper`. Its `Effective`
value uses Windows for null, unknown or differently cased identifiers, matching
the desktop adapter. Projection never writes that fallback to the preference.

Bar edits produce an ordered, read-only list of changes. Enabling menu auto-hide
first moves a colliding auto-hidden taskbar to the opposite edge. Enabling taskbar
auto-hide on an occupied edge, or moving either auto-hidden bar onto the other,
first disables menu auto-hide. The compatibility adapter applies each change and
raises its original synchronous notification before applying the next one.
Listeners therefore retain their existing intermediate state and notification
order. The order of edits or imported JSON properties still matters.

`SettingsConfiguration` owns the stable `Settings.Instance` consumed by existing
services and Settings UI. Built-in defaults are filled by the existing JSON
loader; successful primary or backup loading retains its present property names
for provenance. The owner then applies optional typed `DesktopOverrides` above
those preferences. It exposes built-in, settings.json, explicit TOML and derived
origins through `GetProvenance`, including the public key and source location.
`PreferenceSnapshot` describes base preferences; `Snapshot` describes effective
values. Both are detached projections.

Typed inputs cover `menubar.position`, `menubar.autohide`, `taskbar.position`,
`taskbar.autohide`, `taskbar.labels`, `taskbar.icon_size`, `taskbar.grouping` and
`taskbar.thumbnails`. Positions are Top/Bottom, task icons Small/Medium/Large,
and grouping uses the three named existing modes. Null fields mean absent.
Applying null removes the override layer. Combined bar requests resolve their
final edges and auto-hide modes together, before deriving a conflict correction;
explicit requests that cannot all survive are rejected without publication.
The file compiler feeds these types through the owner's nonmutating `Validate`
path, which shares the same legacy policy compiler as `Apply`. Startup reads and
validates all approved files before applying one immutable candidate. See
[Desktop configuration](desktop-configuration.md) for wire types and diagnostics.
The owner contains no parser, file access or live reload.

Effective changes never invoke the safe writer. UI edits to unowned properties
update detached base preferences and use the existing `SettingsFile` queue,
validation, atomic replacement and recovery protections. Explicit and derived
keys refuse UI writes. Related edits also refuse changes that would indirectly
evict an owned effective value or its retained base preference. A refused edit
refreshes the binding without saving; `LastEdit` reports the status. Settings UI
disables owned controls and exposes their source key in the tooltip. Removing
ownership restores each control's original local value or binding, including
when its parent is disabled. Publication blocks reentrant edits; consumers keep
ordinary dependency-first notifications when no overrides are present.

Preference copies retain fields directly rather than replaying interdependent
setters or invoking serialization. This preserves a valid auto-hidden Bottom
menu with an auto-hidden Top taskbar, and lets the existing writer report
unsavable runtime values. JSON output writes `MenuBarEdge` before
`EnableMenuBarAutoHide` so that valid pair survives a real reload. Legacy JSON
input still follows its original property order and conflict behavior.

Programs categories, shortcuts, pins and stacks keep their existing roaming
files. No catalog data, native window state or caches enter the snapshot or
the override layer; logs, extensions and disposable caches remain local.
Creating or applying an override does not create, migrate or rewrite profiles.

Run `FeatureSettingsTests` and `BarBehaviorTests` in the application suite, plus
`SettingsConfigurationTests` and `SettingsControlOwnershipTests` in the
application suite, plus `FeatureSettingsProfileTests`,
`SettingsConfigurationProfileTests` and `SettingsStoreTests` in FolderView.Tests with
the locked Windows AMD64 .NET 10/TRX/coverage procedure in [TESTING.md](TESTING.md).
The profile cases use synthetic temporary files and the production Settings
serializer, including legacy versions, partial data, unknown modes, ordered
conflicts and protected backup recovery. Layer tests compare synthetic upstream
and preview import trees byte for byte, preserve Programs/stacks/pins/import
backups through overrides, refuse related base conflicts, recover interrupted
saves, and reload the valid Bottom-menu/Top-taskbar pair. Full Verify remains
the L8 gate.
