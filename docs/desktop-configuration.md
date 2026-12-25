<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Desktop configuration

The menu grammar is compiled in two phases. The shared TOML reader and Common
compiler produce an immutable document before command startup; late binding checks
the admitted configurable action descriptors and explicit catalog, category and
local folder IDs before producing a renderable tree. Compilation never launches
or probes availability. A temporarily unavailable action remains structurally valid.
`menus.toml` is optional and active. Without it, the shipped Plan-B, Programs and
Places controls keep their existing behavior. Startup holds the entire settings,
aliases and menu candidate until the command registry is admitted. Failure keeps
the complete lower-layer generation and reports a located configuration error.

The version-one menu document uses ordered `[[menu]]` tables. Each requires a
case-sensitive token `id` and exactly one of `source` or `items`. Optional `label`
is explicit authored menu text, limited to 128 characters without control codes.
Alternatively `label_key` selects a localized built-in heading (`sProgramsMenu` or
`sPlacesMenu`). References to another definition make that definition a submenu;
unreferenced definitions form the top-level order. The default tree preserves the
Plan-B command order, Programs and Places, with a structural extension slot after
Windows Settings. Skipping a missing command cannot move that slot.

```toml
schema = 1
[[menu]]
id = "tools"
label = "Tools"
items = ["command:shell.about", "separator", "submenu:settings", "extensions"]
[[menu]]
id = "settings"
label = "Settings"
items = ["command:shell.open-settings"]
[[menu]]
id = "applications"
label_key = "sProgramsMenu"
source = "programs"
```

Item kinds are `command:`, `app:`, `category:`, `folder:` and `submenu:`, plus
the exact tokens `separator` and `extensions`. Command references use the existing
configurable action allowlist and only schemas admitting omitted arguments. They
cannot expose internal commands or bypass destructive-action confirmation. The
default compatibility tree alone may invoke trusted legacy command IDs. App IDs
are explicit `catalog.<digest>` references; category and local folder IDs come
from trusted source bindings. Paths and executable strings are never accepted as
references. Sources are `programs`, `places`, `categories`, `collections`,
`bookmarks`, `running`, `recent` and `folder:<bound-id>`. Recent-source availability
requires separate opt-in history controls; naming the source cannot enable history.

Compilation rejects unknown fields, sections, references, duplicate IDs, repeated
extension slots (including repeated submenu expansion), cycles, depth above eight,
more than 64 definitions and more than 512 expanded nodes. Leading, trailing and
adjacent separators collapse after availability filtering. An empty extension set
has no effect. Every error contains an opaque located diagnostic, with no supplied
label, path or reference in its message. Nothing is written during compilation.

Dynamic menu sources read the live catalog and its original application objects.
They never request App Grabber's discovery getters, clone its storage or edit a
category. Programs/category rows preserve imported shortcut actions; their captions
use the existing safe application naming policy. Equal live captions receive
neutral ordinals. Running applications use current opaque window action contexts,
bounded asynchronous metadata and the same exact dispatch revalidation as other
configurable actions. A title never enters the naming inputs.

Collections and bookmarks are explicit selections in the same document, rather
than automatic copies of categories or lists of recently opened files:

```toml
[[folder]]
id = "workspace"
path = 'C:\Work'
label = "Work files" # optional; otherwise the local directory caption is used
[[bookmark]]
id = "workspace"
label = "Workspace"
folder = "workspace"
[[collection]]
id = "editors"
label = "Editors"
apps = [] # explicit admitted catalog.<digest> application references, in order
```

Use the existing catalog reference inventory to choose collection app IDs. Empty
selections remain empty. A collection cannot contain a path, shortcut string or
unregistered target. Its references are checked against the admitted application
inventory before rendering and rechecked at activation. Bookmarks reference an
explicitly configured folder ID. Folder IDs beginning `place.` are reserved for
built-in Places roots. Source definitions have a combined limit of 64; collections
permit at most 128 distinct applications. Labels are authored menu labels, with the
same bounds as menu captions. Source definitions do not activate any launch.

Folder sources browse local directories one level at a time on at most two
shared workers. UNC/mapped-network roots, environment-variable expansion, path
traversal, reparse ancestors and junction cycles are refused. Each read examines
at most 128 filesystem entries, including files that are filtered out, and reports
truncation. It returns directory rows only. Each root or child includes an explicit
Open action through the existing file browser; expanding a row never opens it.
Folder identity includes volume and directory identities for the whole pinned
ancestor chain. A replaced folder/ancestor, changed drive identity, revoked popup
or unsafe redirect cannot reuse a captured action. The existing file browser still
provides normal file browsing after an explicit Open. These app-menu sources do
not change other file-content surfaces.

The recent-applications source starts disabled. Its Enable action explicitly
consents to session-local app-ID history, shared across every bar. Clear and
Disable and clear affect all bars and revoke old/in-flight recordings. Naming a
recent source or opening a menu cannot consent. At most 20 successful eligible
application dispatches are retained for seven days within the current process;
nothing is written to disk and restarting clears both history and consent.
Only app IDs enter history. Documents, window captions, paths, arguments,
ambiguous targets, elevation preferences and unreplayable shortcuts are excluded.
Programs uses its compatible success-aware launch boundary; a legacy void-only
catalog implementation cannot report successful history. Every later recent
activation resolves the current admitted application again.

Each opened source result owns its cancellation and captured actions. Closing a
popup rejects late reads. WPF may dismiss it before delivering the selected row's
Click: that input turn can admit one action, whose asynchronous folder pin remains
held until the browser callback returns. Reopening revokes unselected old rows;
window or configuration replacement cancels every retained action. Catalog and
alias changes invalidate affected application results. Window changes affect only
running rows, leaving unrelated folder and collection branches intact.

File save, manual reload and alias-editor validation share the same compiler and
late binding. All present files validate before any state changes. The coordinator
waits until open submenus close, then replaces changed root branches and retains
unchanged controls and focus. A failed view update compensates settings, aliases
and menu controls together. Each repeated command occurrence is independent, with
one shared live availability subscription; closing or replacing the bar releases
it. Hotkeys resolve the current composed roots; omitting Programs also removes its
hotkey target. Programs retains search, drag/drop and original imported actions.
Places retains the complete existing shell-folder list and extension order.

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

The final editor commit permits child writes only in the pinned configuration
directory; ancestors and ordinary readers retain strict sharing. An exclusively
created guard stays open without delete sharing and is deleted on close. It keeps
the directory nonempty while atomic rename/replacement and failure cleanup run.
Directory rename protection overlaps the handoff. Brief sharing conflicts with a
reader receive bounded retries, each with a fresh complete revision check.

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
application surfaces without requiring an alias file.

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

Optional configuration lives in `%APPDATA%/plan-b-windows/config/desktop.toml`.
Missing files use existing preferences. Reading never creates, rewrites or repairs
a file. Syntax errors preserve the original bytes. Saving an approved file
reloads it after edits settle. **Reload configuration** in Settings retries the
same read and validation path without restarting the shell.

Built-in defaults, existing `PlanBSettings.json` preferences and explicit TOML fields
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
Settings-triggered menu and extra hotkey changes run synchronously;
a replacement chord must register before the old chord is released. Native
refusal keeps the existing registration and restores the preference. Startup
registration failures remain nonfatal diagnostics.

The Settings footer reports located errors without opening a modal dialog or
stealing focus. Correct the indicated file and use **Reload configuration**, or
save it again. Owned controls identify `desktop.toml`, the key and its source
line/column. Repeated invalid polling does not create repeated alerts. Shutdown
invalidates pending reads and queued UI edits before preferences are flushed.

Every document requires the case-sensitive root field `schema = 1`, with an
integer value. `desktop.toml`, `aliases.toml` and `menus.toml` have active typed
consumers. `keybindings.toml`, `rules.toml` and `themes/` remain reserved in this
directory. Includes, interpolation, scripts and network sources are unsupported.
Every present approved file is read and validated before any override applies.
For now, a present `keybindings.toml` or `rules.toml` is an inactive-file error, even if it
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
