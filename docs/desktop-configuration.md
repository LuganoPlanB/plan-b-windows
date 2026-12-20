# Desktop configuration

Optional configuration lives in `%APPDATA%/PlanB.Windows/config/desktop.toml`.
Missing files use existing preferences. Reading never creates, rewrites or repairs
a file. Syntax errors preserve the original bytes. Configuration is read once
at startup; restart the application after editing it.

Built-in defaults, existing `settings.json` preferences and explicit TOML fields
apply in that order. The minimal default-preserving file is `schema = 1`.
Only explicitly supplied fields gain TOML ownership. A complete supported
example is:

```toml
schema = 1
[menubar]
position = "top"
autohide = false
[taskbar]
position = "bottom"
autohide = false
labels = true
icon_size = 24
grouping = "category"
thumbnails = true
```

Positions accept exactly `top` or `bottom`. Auto-hide, labels and thumbnails
require booleans. Task icon sizes accept integer WPF units 16, 24 or 32, matching
ManagedShell's Small, Medium and Large sizes. Grouping accepts `category`
(Programs categories), `application` (separate windows grouped by application)
or `collapsed-application` (one button per application). Strings and floating
point numbers never convert implicitly into booleans or icon sizes.

Tables, equivalent dotted keys and inline tables share the same validation.
Unknown keys, typos, duplicate definitions and unsupported sections fail the
whole candidate. Explicit auto-hidden bars cannot both occupy the same edge.
When only one dependent value is explicit, the existing bar policy derives
the other value and reports its ownership. Settings controls for explicit or
derived values remain disabled; unrelated edits persist only base preferences.
Removing a field and restarting restores its prior preference.

Every document requires the case-sensitive root field `schema = 1`, with an
integer value. `aliases.toml`, `menus.toml`, `keybindings.toml`, `rules.toml` and
`themes/` are reserved in this directory. Reserving a name does not activate its
consumer. Includes, interpolation, scripts and network sources are unsupported.
Every present approved file is read and validated before any override applies.
For now, a present reserved TOML file is an inactive-file error, even if it
contains only its schema. `themes/` is reserved and never scanned or loaded.
The inactive `clock` section and future bar layout fields also fail validation.
Future consumers must add explicit section registration and typed allowed-field
bindings to the compiler, with tests; registering a name alone accepts no fields.

A bad startup file preserves the complete legacy preference set. No partial
candidate reaches consumers. `Settings.Instance` publishes once, after its
configuration owner and candidate are ready; concurrent first readers wait.
Startup records a safe diagnostic in the existing local `lifecycle.jsonl`
journal, with phase `configuration rejected`. Configuration failure does not
enable writes to a JSON profile already protected by settings recovery.

Tomlyn 2.11.6 supplies the single TOML grammar and source spans. Its native .NET
10 asset has no package dependencies and uses BSD-2-Clause; its complete notice
ships under `LICENSES/Tomlyn-BSD-2-Clause.txt`. CsToml 1.8.6 was also evaluated:
it targets .NET 10 under MIT but adds System.IO.Hashing. Tomlyn's full syntax tree,
located duplicate-key diagnostics and shared container-depth control fit the
configuration compiler without another parser or conversion grammar.

Each approved file is at most 65,536 bytes of strict UTF-8 (optional BOM).
Container and dotted-key/table depth are limited to 16. At most 512 values and
table declarations and 8,192 syntax nodes are accepted. Dotted keys are checked
before semantic expansion. Names and quoted dots remain case-sensitive.

Windows reads open every ancestor and the file without following reparse points.
The short-lived handles refuse write/delete sharing while reading, preventing
directory replacement or link mutation during the read. Only the five exact
approved filenames are accepted; absolute paths, streams and traversal fail.
The root must be a local absolute directory. UNC paths, mapped network drives
and drives whose type cannot be established are refused before opening files.
Junctions, symlinks and other reparse
redirects fail even when their destination is another configuration file.

Diagnostics contain a relative approved filename, one-based line and column,
a known key (or `$` for a structural error) and a fixed error code. Raw parser
messages, values, exception messages and absolute profile paths are never exposed.
I/O errors use line/column 1 because no source location is available.

The deterministic `DesktopTomlReaderTests`, `DesktopConfigurationCompilerTests`,
`DesktopConfigurationFilesTests` and `SettingsStartupTests` cover production
parsing, binding, policies and synthetic profile reads. They run with the L8
settings/profile regressions and `LifecycleRecoveryTests` under the locked
Windows AMD64 .NET 10/TRX/coverage procedure in [TESTING.md](TESTING.md).
