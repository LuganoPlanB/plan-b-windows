# Desktop configuration

Open Applications in Settings and choose Discover applications to review current
names and their sources. Discovery runs only when requested. It reads the existing
catalog, registered packages and active identities without scanning directories or
executing applications. Repeating discovery writes no files. The panel reports
unresolved applications, unavailable sources and inventories that reached the limit.
It shows neutral numbered captions for duplicate names and the target count for a
shared key. Private paths, shortcut names, window titles and alias keys stay out of
the panel and accessibility captions.

Select individual rows, edit proposed names and review the preview. Confirm the
selected changes before applying them. Shared or ambiguous names require a second
acknowledgement because an executable basename can affect several applications,
including packaged applications with different identities. An edit, selection
change or reset clears the confirmations. Existing manual aliases are proposed
unchanged. Unselected drafts remain in memory after a successful selected save.
Undo discards pending edits. Reset selected removes the user override and previews
the automatic name, including the shipped Code name for Code.exe.

Apply selected preserves supported table syntax, comments, unrelated entries,
UTF-8 BOM and line endings. It checks the complete configuration and the original
file revision, writes a flushed temporary file, checks revisions again, then
replaces the primary file atomically and retains its exact prior bytes in
`aliases.toml.bak`. Conflicting saves, malformed originals or backups, read-only
files, nonlocal roots and redirected paths are protected. A no-op accept preserves
the original bytes and timestamp. Temporary files that predate the operation are
never overwritten or removed.

Some valid TOML structures cannot be safely patched without changing unrelated
syntax. Export selected creates a separate `aliases.export.toml` containing the
merged alias map for manual review and merge. It preserves the original and never
clobbers an existing export. Exported, saved, applied and reload-rejected states
have distinct messages. Saved means the disk write completed. Applied additionally
requires the requested alias snapshot and the same disk revision after reload.
Another save during reload prevents an Applied acknowledgement. Export does not
apply names. The transport-neutral editor, discovery inputs and export path are
shared boundaries for a later CLI consumer.

The optional `aliases.toml` file sits beside `desktop.toml`. The following example changes two names.

```toml
schema = 1
[aliases.exe]
"Code.exe" = "Editor"
[aliases.aumid]
"Example.Suite_abc123!Draw" = "Draw"
```

Quote every application key, including executable dots. Executable leaves match
without regard to case. Exact AUMIDs remain opaque and case-sensitive. Paths,
wildcards, empty names, unsafe labels and duplicate normalized keys reject the
whole candidate with an opaque located diagnostic. Multiple identities may share
a label. Their grouping and launch targets stay independent of that text.
User AUMID aliases precede user executable aliases, then shipped aliases and safe
application metadata. Generic shared hosts never supply executable aliases for
their child applications. The shipped defaults have one source in the naming policy.

Startup validates aliases with the other configuration files. Reload replaces one
immutable alias snapshot only after the complete candidate applies successfully.
Running tasks, Programs, Quick Launch, tray and Settings rows re-resolve cached
metadata in-process without changing catalog bytes or starting metadata reads.
Removing a key or the file restores the next eligible naming source. Invalid files
keep the last good aliases and are never repaired automatically. Discovery and an
alias editor are separate features. This file does not scan or launch applications.

On-demand application discovery reads existing catalog targets, locally registered
package identities and the shell's current task identities. It does not enumerate
folders, start task ingestion, launch applications or change any configuration or
catalog file. Missing metadata still uses the normal automatic naming policy on
desktop surfaces without requiring an alias file.

The reusable discovery service returns safe proposed labels, their naming and
inventory sources, opaque identity tokens, typed alias keys and numeric counts.
Only the proposed label is presentation text. Identity tokens and alias keys never
serve as app captions, tooltips or automation names. The pass uses an explicitly
empty user-alias layer. Existing user and shipped alias keys are skipped after
combining duplicate identity evidence from all sources.
Headless callers can supply inventory snapshot callbacks and an explicit known
alias snapshot to `ApplicationDiscoveryService` without starting desktop DI or
loading Settings. Omitting that snapshot uses the current application alias layer
only to identify existing keys. The snapshot never supplies a proposed label.

Different image targets with one executable basename remain separate candidates
with an explicit shared-key target count. Equal labels and contradictory metadata
also require selection. A basename alias affects every matching executable and is
a display hint rather than a unique application identity. Discovery never adopts
any suggestion automatically. Unresolved identities, failed inventory sources and
sources truncated at 2,048 entries are reported separately without paths or raw
exception text. Reads are bounded to eight concurrent metadata requests per call.
Cancellation rejects late results and waits for admitted reads to settle.

Optional configuration lives in `%APPDATA%/PlanB.Windows/config/desktop.toml`.
Missing files use existing preferences. Reading never creates, rewrites or repairs
a file. Syntax errors preserve the original bytes. Saving an approved file
reloads it after edits settle. **Reload configuration** in Settings retries the
same read and validation path without restarting the shell.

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
Removing a field restores its prior preference after the edit settles.

A reload reads a stable complete set on a worker. Invalid edits keep the last
valid configuration. Editor replacement gaps receive a quiet interval and a
second matching probe before removal restores lower layers. Sharing failures
retry within a bound; a later save or manual reload can retry again. Missing
configuration directories are discovered without monitoring other profile data.

Application runs on the UI dispatcher. Only changed settings notify their
existing consumers. Native bar handles, unchanged controls and the process stay
alive. Open bar menus defer unsafe changes; the latest file generation wins.
Settings edits made while a popup is open are queued and rechecked against current
ownership after it closes. A failed participant restores the prior complete
settings/provenance before compensating attempted listeners in reverse, including
the listener that threw. Display, DPI, work-area and Explorer notifications wait
until the transition ends. Unchanged hotkeys are not re-registered.
Rejected preference edits refresh the actual Settings controls after restoration
without replaying unattempted native listeners or saving the refused value.
Their localized status asks for another selection, and remains until that same
preference is successfully edited. File diagnostics have an independent lifetime:
an unchanged poll cannot erase a preference error, and fixing a preference cannot
erase an invalid file. Apply failures use the failed key's actual safe TOML
location when present; removal or preflight failures show a general reload action.
Settings-triggered menu, extra and desktop hotkey changes run synchronously;
a replacement chord must register before the old chord is released. Native
refusal keeps the existing registration and restores the preference. Startup
registration failures remain nonfatal diagnostics.

The Settings footer reports located errors without opening a modal dialog or
stealing focus. Correct the indicated file and use **Reload configuration**, or
save it again. Owned controls identify `desktop.toml`, the key and its source
line/column. Repeated invalid polling does not create repeated alerts. Shutdown
invalidates pending reads and queued UI edits before preferences are flushed.

Every document requires the case-sensitive root field `schema = 1`, with an
integer value. `menus.toml`, `keybindings.toml`, `rules.toml` and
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
