# Test Plan-B Windows

## Physical console verification

For explicitly approved dedicated-machine testing, use the separate
[physical desktop runner](physical-desktop-testing.md). Its console/review guard
does not replace or relax the GitHub-hosted guards below. Keep physical evidence
and restoration receipts separate from guest evidence.

From PowerShell 7 on Windows, run `./build.ps1 -Target Verify`. It rebuilds
the x64 application, runs both test suites on .NET 10, checks fresh TRX
reports and enforces [coverage policy](../coverage-policy.json). Use
`-Target Test` to skip the application build. See [Build and run](BUILDING.md)
for tools and output paths.

## New deterministic logic

`ConfigurationExampleTests` validates all five checked-in profile inventories
through the production CLI, checks expected descriptor/topology graphs and
portable export/reimport with synthetic imported data. `ConfigurationRecoveryGuideTests`
exercises failed configuration, clearing ownership, directory quarantine and
retained-backup recovery of imported categories/pins. No personal profile or
live shell is used. After packaging, CI runs `Test-ConfigurationGuide.ps1` against
the actual published companion. Its 15 checks execute 14 marked CLI invocations
from the customization guide, retain stdout/stderr/exit/time and command hashes,
and verify links, existing licenses and the source-level recovery contract.
Markdown commands must match a fixed allowlist and use fixed argument dispatch.
The no-instance reload holds the production mutex and requires no CairoDesktop
process before and after the expected exit 5; it never creates a desktop host.
That source check does not claim a live recovery-window or installed behavior test.

`DesktopOfflineCliTests` covers the production console transport, runtime parser
and compiler, portable exports, source-byte preservation, private trivia removal,
explicit metadata discovery and selection. Its deliberate raw-source export
control must fail the canary assertions. `DesktopOfflineCli.cs` retains the 80%
line floor. Run `.github/scripts/Test-DesktopCli.ps1` with the actual published
`PlanB.Cli.exe`, a built test-only `CairoDesktop.CliFixture.exe` and a fresh
evidence directory. Its 28 cases run redirected commands both offline and with
a synthetic process hosting applied production configuration and the production
instance mutex. It does not create desktop windows or claim whole-shell testing.
Build the fixture from `Cairo Desktop/Tests/CairoDesktop.CliFixture` with locked
restore; it accepts only a synthetic configuration root and exits on stdin stop.
Package checks also verify the published companion and its AMD64 runtime.

`DesktopReloadReceiptTests` covers acknowledged revisions, deduplication,
invalid/unpublished generations, reentrant invalidation, permanent lease
retirement, queued cancellation and shutdown. Retain the existing
`DesktopConfigurationReloadTests` and watcher regression suites.
`DesktopReloadChannelTests` exercises native message pipes, peer session checks,
ownership, timeouts, disconnection, malformed/oversized/split frames, recovery
and explicit endpoint lifetime. The request has no profile or action payload.
Run `Test-DesktopReload.ps1` with the packaged CLI and test fixture. Its 17
subprocess cases host the actual dispatcher configuration coordinator and native
endpoint against synthetic files without starting shell windows or services.
They cover current and changed revisions, validation/apply recovery, concurrent
requests, native malformed clients, anonymous-principal DACL denial, a kernel
session expectation mismatch, bounded channel timeout and orderly restart.
The anonymous principal and changed expected session avoid creating accounts or
switching sessions; they do not claim a second interactive-user/session test.
The isolated real-application lifecycle probe queues a reload callback behind
the blocked UI thread, then verifies direct exit releases endpoint ownership
before configuration disposal without pumping that callback. Hosted shutdown
subsequently drains the canceled callback; it never applies. Channel regressions
also require a timed-out client and an unread/unacknowledged reply to release
their I/O and accept a subsequent valid request before endpoint disposal.

`AppearanceConfigurationTests` and `AppearanceRuntimeTests` cover bounded tokens,
palette precedence, system color pairs, actual-culture clock bounds, atomic
resource replacement, transaction compensation, text scaling, native bar metric
decisions and disposal. Include existing bar/compiler, selected-palette file,
watcher and region-focus regressions. Run the existing physical contract fixture;
its required inventory includes `scripts/PhysicalScale.Common.psm1`.
`AppearanceRenderingTests` renders the actual compiled menu template at both text
scales. Its deliberate legacy-height control must detect clipped text. Native
LiveTheme also checks intrinsic text dimensions, every ancestor clip, nonempty
glyph pixels, the task-list icon and its painted focus cue before capture.

The guarded physical `LiveTheme` scenario uses actual navigation and task widgets,
clock/calendar and horizontal region layout in one owned component window. Input
catalog/configuration files live only under its owned output and are removed
before the final receipt. Canonical profiles stay absent and Explorer remains
visible. It exercises palette notifications, retained category/calendar state,
bad final tokens, later-participant compensation, native high-contrast events
and bounded clock rendering. The wrapper snapshots high-contrast flags and
restores/verifies them even after child failure, without persisting changes.

Use the standard physical review with `scenario = LiveTheme`, both named scales
and explicit scale-change authorization. The wrapper uses the shared reviewed
Settings UIA adapter to change display DPI and text scale away and back while
the same child remains alive. Only that exact child process can be exempted
from the live pre-scale clean-window scan; all other admission checks remain.
The child asserts effective HWND DPI and text metrics at each step, then
reacquires native focus and verifies actual menu, task-list and overflow use.
Retain `live-theme-{Low,High}.png`, corresponding `.uia.json`, native state
receipts and normal wrapper restoration evidence. Captures happen only after
the entry target is restored. This component does not register appbars; actual
work-area/native registration regressions remain the existing bar scenarios.

`ApplicationRuleTests` exercises the ordered `rules.toml` policy: exact executable
and opaque AUMID identity, per-property winners, explicit catalog references,
hosted apps, pending privacy and global preview suppression. It rejects title/tab
matching and execution fields. Include startup and watcher last-file atomicity
regressions when changing the rule grammar or candidate publication.

`ApplicationRuleIntegrationTests` covers stable catalog/pin targets, exact AUMID
precedence, process fallback identity, scoped async refresh and the pending pixel
fence. The guarded physical `ApplicationRules` scenario uses actual taskbar,
popup, configuration watcher and decorated DWM/Peek adapters with owned synthetic
HWNDs. It checks hidden-peer membership, native keyboard access through the task
list, restrictive reload before popup closure and byte preservation of imported
menu and backup. Run both physical scales and inspect `application-rules-Low`
and `application-rules-High` PNG/UIA pairs, including the additional popup PNGs.
The scenario closes its surfaces, archives only its four owned synthetic input
files, removes the profile and launches a separately guarded fresh process. That
process restores those exact files after the clean-console guard and repeats the
rules checks. Its receipts and captures are under `component/restart`.

`TaskWidgetTests` covers the task widget registry, explicit host eligibility,
per-monitor instances, stable remounts, popup binding retention, separate running
and popup sources, context revocation and per-window geometry ownership. Partial
overlap during replacement must still report the queried window; removing an old
presentation transfers ownership without losing another member's rectangle.
The context, runtime and geometry registry retain the 80% line floor. Include
`BarBehaviorTests`, task input/session, task group, safe name binding and preview
session tests with the existing widget regressions.

The guarded `-TaskWidgets` hosted mode uses a real native Taskbar/AppBar owner
with an explicitly synthetic inventory and counted catalog/system actions. It
exercises grouping, native caption switching, minimized bounds, distinct filtered
and unfiltered sources, actual drag handlers, deferred popup reloads, twelve live
reloads, popup detach/remount and native owner recreation. Counts include both
geometry leases and native GetButtonRect subscriptions. Simulation covers screen
modes/orphan policy; physical monitor transitions remain outside this fixture.
Retain `TaskWidgets-after-cold-{1366x768,1920x1080}.json`,
`task-widgets-{Low,High}.{png,uia.json}`, corresponding `-popup.png` crops and
`-closed.uia.json` records, and the same files for `task-widgets-reloaded-{Low,High}`.
The bar is captured with the popup's native window hidden; native keyboard input
then opens the popup for its separate capture and scoped focus assertion. Both
states retain privacy-checked UIA. Physical ownership and obstruction rejection
are checked for each crop before and after native owner recreation. Low/Create and High/Verify
use the unchanged approved PR, source-tree, fresh guest and display guards.

`NavigationWidgetTests` covers per-surface context revocation, shared catalog data,
independent WPF parents, default root order, retained disabled state, parent
rejection and stacks filling the remaining bar area under constrained width.
Run with `MenuRendererTests`, `MenuBarWidgetTests` and `WidgetHostTests` on Windows
AMD64. `NavigationContext.cs` retains the 80% line floor. Navigation views consume
catalog, commands, settings, popup geometry and opening operations through that
context; they do not depend on a concrete native bar window.

Use the guarded `HostedDesktop.ps1 -NavigationWidgets` candidate mode with the
same explicit review, source-tree and fresh hosted guest arguments described
below. Low/Create and High/Verify retain all existing guards and display checks.
The production menu renderer and widget host run on two synthetic presentations
sharing one synthetic catalog. The fixture checks independent parents, source
visibility, constrained width, keyboard focus, UIA privacy positive controls and
closing one presentation while the other popup remains usable. It retains
the shipped localized headings: en_US has no declared Programs/Places mnemonic.
Keyboard checks focus the real Programs root, send native Enter, wait for the
loaded popup and native input readiness, then send Tab inside the search control.
Bounded failures retain the exact check, root flags, safe focus role, header
access-key codes and native readiness reason; they contain no app or window text.
The fixture retains
`NavigationWidgets-after-cold-{1366x768,1920x1080}.json`,
`navigation-widgets-{Low,High}.{png,uia.json}` and
`navigation-widgets-secondary-{Low,High}.{png,uia.json}` plus corresponding
`navigation-widgets-{Low,High}-popup.png` and secondary popup crops. Inspect both scales for
order, focus, localized text, disabled Places and clipping. These synthetic
presentations do not establish physical multi-monitor or docking behavior.

`WidgetHostTests` exercises production widget descriptors and the session-wide
host policy with fake bar adapters. Cases cover control-free preflight, typed
settings/defaults, duplicate IDs, required services, location and singleton
conflicts, independent per-monitor views, idempotent mount/update/teardown,
reparent rejection, failed factories, partial attachment, cleanup failures and
owning-thread enforcement. The three contract/policy files are registered at the
80% line threshold. Run `FullyQualifiedName~WidgetHostTests` with the focused
Windows x64 TRX and coverage arguments below. A portable linked-source probe
does not establish WPF parent handling, native ownership, Windows test execution
or coverage. Built-in adapters and their visual/Explorer scenarios are separate
integration gates.

`MenuBarWidgetTests` adds pumped-STA coverage for the production WPF adapter:
clock-only enablement, retained controls, registration-order compatibility slots,
column reordering without reparenting, per-monitor views, factory isolation,
descriptor collisions, parent rejection and repeated shell extension start/stop.
Same-ID extension replacement must retire all old presentations and release the
old registration before the replacement can create controls.
Include it with `WidgetHostTests`, `MenuRendererTests`, `BarBehaviorTests`,
`TrayOwnerNameTests` and the existing configuration/settings focused filters.

Run the guarded candidate component with `-MenuExtrasHost`, `-ComponentHost`,
`-AfterBin`, `-ReviewedSourceTree` and the same explicit approved draft PR,
branch and pinned-head arguments as `-MenuComposition`. Use fresh hosted Windows
AMD64 Low/Create and High/Verify jobs. This mode retains the source, output,
display, cold-only, exclusive-selection and marker guards. It is never run on
an operator desktop. The fixture hosts real built-in extensions through the
production WPF widget service, controlled bar hosts, synthetic icon inventories
and owned native notification icons. Two presentation identities test monitor
unload; this is not physical multi-monitor or docking evidence. Existing OS/shell
eligibility still controls volume/action center and search provider availability.
The shared native owner starts before either presentation is constructed. Both
presentations bind fixed owned synthetic collections; live notification input is
detached from these test surfaces. Assertions require exactly the synthetic tray
rows on each capture. Promotion cleanup is exercised through the production
promotion method with a synthetic icon. The calendar command is exercised with
only the primary clock mounted to avoid competing WPF popups.

Retain `MenuExtrasHost-after-cold-{1366x768,1920x1080}.json`,
`menu-extras-host-{Low,High}.{png,uia.json}` and
`menu-extras-host-restarted-{Low,High}.{png,uia.json}` under the component output.
Assertions cover retained views on clock toggle/reorder, failing compatibility
factories, repeated start/stop, actual clock timer release, UIA canary detection,
safe tray names, keyboard focus, disabled controls and localized headings.
The guest restarts only verified current-session Explorer, observes TaskbarCreated,
re-registers owned icons and verifies the same shared notification service.
Taskbar observation selects the unique `Shell_TrayWnd` owned by the verified
current-session Explorer desktop; a hidden ManagedShell notification owner with
the same class is never shown or accepted as Explorer. The capture receipt records
numeric first-match/native-owner/Explorer topology and the exact physical capture
check and metrics on failure. Capture waits boundedly for genuine Explorer and the
synthetic window to be unoccluded, then runs the unchanged physical crop checks.
The synthetic native icon handles startup and restart broadcasts as separate
generations and proves registration with native modify calls. Cleanup deletes the
owned icon and releases its HWND before WPF shutdown on success and failure.
Inspect both scales for clipping, ordering, focus, context-menu compatibility and
recovery. Portable tests and guard fixtures do not establish this native/visual
gate. Full `./build.ps1 -Target Verify` with both suites/analyzers and the unchanged
80% per-file threshold remains required for L13 acceptance.

`MenuConfigurationTests` exercises the shared menu grammar, immutable compatibility
tree, typed late binding, localization, unavailable versus absent commands,
production configurable-action exposure and confirmation, catalog/root admission,
nested/repeated references, extension placement, separator normalization and graph
bounds. Include it with `BarBehaviorTests`, `ConfigurableActionTests`,
`CommandServiceTests`, `DesktopTomlReaderTests` and
`DesktopConfigurationCompilerTests` in focused Windows AMD64 runs. The compiler,
binding and tree files retain the 80% executed-line floor.

`MenuSourceConfigurationTests`, `MenuSourcesTests` and `MenuFolderSourceTests`
add explicit source choices, shared consent/clear epochs, imported-catalog byte
preservation, original action identity, safe metadata/alias refresh, duplicate
caption ordinals, bounded readers, cancellation and closed-result revocation.
Native folder cases use only owned synthetic Windows temporary directories. They
cover all-entry budgets (including files), empty/mixed directories, junction
cycles, redirected ancestors, identity replacement and an explicit dispatcher
browser callback. No installed application or real user folder is opened.
`DesktopActionTargetsTests` additionally verifies that menu inventory references
are the original admitted window tokens and are revoked by identity replacement.
The same focused app/store Windows commands and 80% executed-line threshold apply
to the extracted source policies, adapters and lifetimes.

`MenuRendererTests`, `MenuConfigurationTransactionTests` and
`MenuStartupConfigurationTests` cover live subscriptions, repeated commands,
rollback, late startup admission, safe literal captions, scoped invalidation,
popup dismissal before Click, rapid reopen, active asynchronous selections and
window disposal. The dispatcher cases run on a real pumped STA. Native reader
tests demonstrate that the former attributes-only lease permits a rename, then
prove production configuration pins prevent both leaf and ancestor replacement.
Editor cases additionally prove successful create/replace/export, leaf and
ancestor rename denial, refusal of a real reparse mutation with an unpinned
positive control, guard cleanup after cancellation/conflict, and sharing retries
that recheck revisions. Preexisting unowned temporary files stay unchanged.

The guarded hosted scenario uses `HostedDesktop.ps1 -MenuComposition` with the
same reviewed source/tree, candidate binaries, `-ComponentHost` and paired
Low `-Phase Create` and High `-Phase Verify` invocation as `-SettingsLiveReload`. It emits
`MenuComposition-after-cold-{1366x768,1920x1080}.json` and
`menu-composition-{Low,High}.{png,uia.json}`. Additional `menu-default`,
`menu-programs` and `menu-places` pairs retain compatibility evidence. Inspect all
four popup crops and real UIA at both scales. The scenario uses production bars,
registry, coordinator, WPF menus and native local folder pins. Installed-app and
system dispatch, catalog discovery and drag payloads are controlled synthetic
inputs. Actual keyboard/mouse activation requires owned foreground and an
unobstructed popup; drag/drop uses the original application object through real
production routed handlers. Checks cover an open nested submenu during reload,
retired controls, bar recreation, canary negative controls and unchanged profiles.
Reload assertions wait for structural menu/settings/aliases convergence and the
current queued diagnostic, since a single reload task can be superseded. Open
submenu tests first observe the coordinator's actual pending state. Failures
retain only bounded diagnostic codes/locations, counts, digests and state flags.
Local guard fixtures perform no desktop system calls; Linux syntax/linked-source
probes do not establish native WPF or screenshot success.

Give each production change a named regression test. Cover failure cases too.
For example, profile import tests should check which menu the importer picks,
what it saves as a backup and whether a second import preserves local edits.

Add new or extracted deterministic C# files to `newLogic` in
`coverage-policy.json`. Use paths from the repository root with forward slashes.
Keep decisions about sorting, profiles, recovery, displays and shutdown in
small files so you can test them separately from WPF or native calls.

Each registered file must have at least 80% executed source lines on **each**
maintained target. Exactly 80% passes. Branch coverage remains visible in reports;
the initial threshold applies to lines. The checker unions line hits across
suites by source/line, rejects conflicting line inventories, and gives identical
duplicate suite/target reports no additional credit. Conflicting duplicates,
missing targets/reports/scoped files, malformed XML or line values, and empty
coverage fail. Synthetic fixture targets retain partial-failure checks. A passing report cannot
compensate for a failing report.

If `newLogic` is empty, the checker reports `no-new-deterministic-logic`.
It still requires valid coverage reports. Review the file list against the
diff and explain any removal or new exclusion.

WPF rendering and COM/native interop remain outside this initial deterministic
threshold. Generated obj/WPF code is excluded by collector settings. Authored
async and lambda code is included. Extracted decisions from these components
belong in the deterministic scope; exclusions do not excuse regression cases.
Visual, shell lifecycle, display and installer behavior require separate isolated
GitHub-hosted Windows guest scenarios and screenshots at 1366x768 with 100% display and text
scale, and 1920x1080 with 150% display and 125% text scale. Inspect clipping,
ordering, accessible controls, taskbar availability and recovery at both settings.
Unit coverage does not establish guest or desktop usability.

## Folder refresh and ingestion

Run the production-linked refresh benchmark on Windows AMD64 with PowerShell 7.

```powershell
./scripts/Measure-FolderView.ps1
```

The driver builds Release for net10.0-windows and win-x64 with locked dependencies.
Its default fixtures and fresh results live under `artifacts/benchmarks`. Reuse
`-FixtureDirectory` for paired runs and supply a new `-OutputDirectory` each time.
The harness verifies 1,000 and 10,000 real one-byte files with seed 314159 and
repeated UTC timestamps. It performs three warm-ups and 20 measured refreshes
per size. Only `FolderView.DisplayItems.Refresh()` is timed. Fixture creation,
shell enumeration and full reference-order assertions are outside that interval.
Every sample must match the complete newest-first order with its name tie-break.
Content, timestamps, inventory and source enumeration are checked before and after.

Results retain raw samples, median, nearest-rank p95, input and order hashes,
assembly hashes and metadata-reader calls. The p95 is the sorted sample at
one-based index `ceil(0.95*n)`. A completed filesystem refresh reads each distinct
path once through the actual single-query timestamp reader. Comparisons use
captured immutable keys and perform no filesystem or shell lookups. Logical
reader counts do not count the shell library's separate watcher activity.

These workloads answer different questions.

| Workload | Evidence | Limits |
| --- | --- | --- |
| Stable refresh | Twenty timed sorts per size with exact output and read counts | Local fixtures, warm metadata, watchers disabled |
| Async ingestion | Real incremental shell collection additions, allocations and input gaps | Includes enumeration and subscription setup, separate from refresh timing |
| Watcher and lifetime regression | Named tests for real writes, rename, deletion, aliases, reset, cancellation and teardown | Controlled local fixtures |
| Cold visible loading | Real controls attached during asynchronous enumeration, with the original 90-second watchdog | Includes repeated nonvirtualized layout and icon realization |
| Stable visible components | Real controls populated off-tree, then attached for screenshot bounds, order, wheel movement and dispatcher response | A separate workload that does not establish cold-load readiness |

Refresh remains synchronous on its owning dispatcher. Worker property events
coalesce into a dispatcher refresh, and invalidated work is discarded between
lookups. An operating-system metadata query already in progress cannot be
interrupted. A slow or unavailable network path can still block that dispatcher
until the query returns. Local benchmark gains do not establish network-path
latency or replace the component input-response checks.

An internally created asynchronous desktop folder preserves its first visible
item immediately and forwards subsequent initial additions in 33 ms batches.
The shell library's initial empty Reset is preserved. A 250 ms quiet interval
followed by a dispatcher idle barrier ends this policy. Other resets, explicit
refreshes and structural interruptions rebuild the current source and end it.
Ordinary public folder bindings and stacks keep synchronous collection updates.
An initially empty owned desktop holds no timer before its first file arrives.
Its first later addition starts the same one-time policy, so a second rapid
addition can wait for the next batch. Slow enumeration can still start this
policy after a long initial delay.

Run focused regressions and collect their coverage with the following command.
Choose fresh results and build directories for each verification.

```powershell
dotnet test 'Cairo Desktop/Tests/CairoDesktop.FolderView.Tests/CairoDesktop.FolderView.Tests.csproj' `
  -c Release -f net10.0-windows -p:Platform=x64 -r win-x64 `
  --filter FullyQualifiedName~FolderView --collect 'XPlat Code Coverage' `
  --settings coverage.runsettings --logger trx `
  --results-directory artifacts/focused-folder/results `
  --artifacts-path artifacts/focused-folder/build
```

Pass the resulting Cobertura report to `.github/scripts/Test-CoveragePolicy.ps1`
with its project, framework and repository root. The registered snapshot,
timestamp reader, weak property relay and `FolderCollectionView` must each meet
the unchanged 80% floor.
The parent verification still runs `./build.ps1 -Target Verify`.

## Hosted component reproduction

The [regular build](CI.md) runs `.github/scripts/Test-HostedDesktop.ps1` with simulated job and
desktop observations. Its 74 cases make no desktop system calls. Real component
checks require a separately reviewed, same-repository draft job on `windows-2022`.
The helper requires the AMD64 process and runner architecture, the exact approved
PR and branch pair, a pinned reviewed checkout and explicit system-test consent.
It rejects operator desktops, self-hosted runners and unreviewed contexts.
Use read-only repository permission, no secrets and no persisted Git credentials.
See GitHub's [hosted runner description](https://docs.github.com/en/actions/concepts/runners/github-hosted-runners)
and [security guidance](https://docs.github.com/en/actions/reference/security/secure-use).

The operator supplies `CAIRO_BEFORE_BIN` and `CAIRO_AFTER_BIN` from reviewed
production builds. Select the pre-snapshot FolderView source and the candidate
explicitly. Build both with the same supported .NET 10 AMD64 configuration, SDK,
ManagedShell package and embedded `Cairo.xaml` theme. Keep source revisions, selected
Git blobs and per-version DLL hashes with the job evidence. Historical runtime
and architecture profiles must not be restored or built for this comparison.
The source pair must remain fixed throughout both scale jobs.

Build the candidate through `./build.ps1 -Target Build -Profile x64`, prepare the
reviewed reference build, and compile one portable host against the candidate.
The host resolves each supplied production directory in its own process.

```powershell
dotnet build 'Cairo Desktop/Tests/CairoDesktop.ComponentHost/CairoDesktop.ComponentHost.csproj' `
  -c Release -f net10.0-windows -p:Platform=x64 -r win-x64 `
  -p:RestoreLockedMode=true "-p:CairoComponentBin=$env:CAIRO_AFTER_BIN" `
  --artifacts-path artifacts/component-host
$componentHost = Join-Path $env:GITHUB_WORKSPACE 'artifacts/component-host/bin/CairoDesktop.ComponentHost/release_net10.0-windows_win-x64/CairoDesktop.ComponentHost.dll'
pwsh -NoProfile -NonInteractive -STA -File scripts/HostedDesktop.ps1 `
  -Scale Low -Phase Create -ReviewedSystemTest `
  -TrustedRepository '<approved-owner/repository>' `
  -ReviewedHeadSha '<reviewed-40-character-head>' `
  -ApprovedPullRequest <approved-number> `
  -ApprovedHeadRef '<approved-head-branch>' `
  -ApprovedBaseRef '<approved-base-branch>' `
  -ComponentHost $componentHost `
  -BeforeBin $env:CAIRO_BEFORE_BIN -AfterBin $env:CAIRO_AFTER_BIN `
  -ComponentLoadMode stable -IncludeCandidateCold
```

A dependent fresh `windows-2022` job repeats the reviewed setup with `-Scale High
-Phase Verify`. Low requires 1366x768, taskbar DPI 96 and effective WinRT text
100%. High requires 1920x1080, DPI 144 and text 125%. A one-byte run marker created
by Low must be absent in the fresh High machine. The scale wrapper checks a real
unoccluded Explorer desktop before display changes and restores the display,
text scale and window state afterward.

An obstructed preflight provides no component UI evidence. Do not dismiss setup,
privacy or unrelated system dialogs. Retry the blocked job on a fresh runner
within the same GitHub run and keep its reviewed checkout and source pair fixed.
A successful Low/Create result from an earlier attempt of that run remains the
marker reference for High/Verify. Retain both attempt receipts and screenshots.
The marker ID uses the run ID across attempts, and High must verify its absence.
If the run ID or reviewed source changes, repeat Low/Create and High/Verify as a
new pair. An isolated numeric result or an earlier screenshot cannot replace a
missing scenario.

Each scale runs before and after processes for real `DesktopIcons` and
`StacksScroller`, using the embedded `Cairo.xaml` from the supplied application.
Synthetic files live in fresh `RUNNER_TEMP` directories. The host uses ordinary
component constructors, controlled collaborators and disabled commands. It does
not launch Plan-B Windows, register a shell, initialize an updater or use
production credentials. Do not execute this visible host locally.

`-ComponentLoadMode cold` attaches the controls during loading and retains the
full 90-second ready gate. Stable mode pumps the same owning STA until all
1,000 files are present off-tree, then attaches the real controls and applies
the same visible ready predicate with its own 90-second gate. Desktop already
owns its view during this preparation. Stack enumeration starts through the
actual folder getter, and the normal Loaded handler creates its view after
attachment. No Loaded event is synthesized. Record cold and stable outcomes
separately. A stable rendering pass does not convert a failed cold watchdog
into a pass.

`-IncludeCandidateCold` requires stable component mode and runs both candidate
controls visibly from their first additions after the four stable comparisons.
This produces six component receipts per scale in distinct mode directories.
Every receipt records its load mode and retains the same readiness deadline.
The marker identity uses the numeric GitHub run ID and remains unchanged across
attempts of that run. A retried High job checks absence of the exact Low marker.
Attempt numbers remain separate provenance fields.

Only sanitized JSON and real PNG evidence belongs under `artifacts/hosted-desktop`.
Component outputs are in `components/<mode>-<variant>-<component>/`. Metadata filenames
include component, variant and resolution. PNG names also include the scenario.
Captures use direct physical-pixel screen copies with no compositing or redaction.
Each capture waits for distinct composition frames, WPF idle and a successful
DWM flush. Ordered and scrolled images must have different hashes of the actual
control pixels. A stale image fails even when measured element coordinates moved.
They require the intended host window and taskbar to be unoccluded. Inspect both
scales for order, horizontal rows, wrapped desktop layout, labels, clipping and
taskbar access. Check the measured wheel displacement, input turns, refresh gaps
and reload results against the paired reference. Early failures report bounded
stage and exception information without account fields or raw desktop contents.
Never upload fixture directories, event payloads, environment dumps or raw logs.

## Task name surfaces

The guarded component host also accepts `-TaskbarNames` through
`scripts/HostedDesktop.ps1`. This mode requires candidate binaries, a compiled
component host and `-ReviewedSourceTree <reviewed-delivery-tree>`, in addition to
the existing explicit hosted Windows AMD64, draft PR, repository, branch and
pinned head checks. It rejects reference binaries and other scenario modes.
The host verifies a clean checkout and its Git tree after excluding only the
separate verification workflow `.github/workflows/taskbar-names-verify.yml`.
Keep that PR-specific workflow outside the delivery change and review its
independent source-tree pin before running it.

Use separate fresh Low/Create and High/Verify jobs with the existing marker,
effective display/text measurement and restoration checks. This scenario uses
the production task list, buttons, grouped navigation and thumbnail captions
with synthetic windows and aliases. The real asynchronous Windows metadata
service runs behind a controlled UI-publication barrier. A deliberately unsafe
binding must first be detected by both the WPF and real UI Automation probes;
its diagnostic retains only the canary kinds. Candidate checks cover grouping,
labels off, category transitions, duplicate applications, title churn, identity
refresh, monitor/orphan simulation, closure, rebinding, keyboard focus, disabled
actions, theme changes and native selection of the intended synthetic HWND.

Only contained, unobstructed synthetic task surfaces are captured as
`taskbar-names-Low.png` and `taskbar-names-High.png`, with corresponding `.uia.json`
files and per-scenario assertions. This mode does not produce the older full
Explorer desktop capture. Review both crops for clipping, order, localized
labels, keyboard focus and usable navigation. The same guarded scenario also
produces `task-preview-privacy-{Low,High}.png` and UIA. Its preview phase forwards
counted calls to the production native adapter for an enabled-thumbnail and Peek
positive control, then asserts zero acquisition, refresh and Peek-enable calls
while globally or individually suppressed. Cleanup calls are recorded separately.
It checks disable during a real hover delay and while open, fresh re-enable,
identity replacement with the same label, group size six to five and back,
public handle retargeting, queued selection and caption-only keyboard selection.
Controlled native status failures wrap the real adapter to exercise registration,
refresh and uncertain cleanup. Uncertain removal tears down the popup HWND and
keeps subsequent navigation in captions until the setting is explicitly enabled
again. The test captures only suppressed navigation; it never claims pixel
redaction from a safe caption. No appbar, shell task enumeration, updater,
installation or production profile is started by this host.

`Settings.EnableTaskbarThumbnails` controls images and Peek before native work.
Disabling it synchronously revokes registrations, ends active Peek and cancels
pending hover requests. Group navigation remains available through safe captions,
including Enter/Space and Escape. Enabled previews display live content and can
contain private pixels even when their labels are safe. `TaskDisplayNames.Previews`
provides a reference-keyed `SetSuppressed(window, bool)` seam for later per-app
rules; callers must use the current window lifetime, never its displayed label.
Validated identity revisions invalidate imagery independently of label changes.
Unknown identity, missing composition and groups larger than five use captions.

## Task and shortcut interactions

Use the same guarded candidate host procedure with `-TaskInteractions`,
`-ReviewedSourceTree`, `-AfterBin` and the explicit approved PR, head and branch
arguments. This mode requires cold components and refuses reference binaries or
another scenario. Run Low/Create then High/Verify on separate fresh hosted AMD64
Windows guests. The existing display, text, marker, source pin, output and cleanup
guards apply. Do not execute this visible fixture on an operator desktop.

Build the candidate with `./build.ps1 -Target Build -Profile x64`, then build the
component host with the `CairoComponentBin` argument in the component procedure.
Invoke the existing `scripts/HostedDesktop.ps1` command there with
`-TaskInteractions -ReviewedSourceTree <reviewed-delivery-tree>` and candidate
`-ComponentHost` and `-AfterBin` only. Keep the independently reviewed verification
workflow `.github/workflows/taskbar-names-verify.yml` outside the delivery tree.

Under `components/cold-after-TaskInteractions/`, retain
`TaskInteractions-after-cold-<resolution>.json`, `task-interactions-{Low,High}.png`
and matching `.uia.json`. The receipt lists assertion IDs, per-action counts,
profile byte preservation and a bounded failed-check ID. Inspect both captures
for visible controls, clipping, localized headings, focus and disabled shortcuts.

The fixture uses real handlers, native owned synthetic HWNDs, real dispatcher
timers and real UI Automation providers. It checks group navigation and caption
focus, single versus group close, launch target references, cancel, unmatched
releases, rebind, delayed hover and drag, failed dispatch recovery, unloaded work
and queued UIA cancellation. Final launch/close/pin callbacks are replaced with
counted collaborators. An isolated catalog proxy blocks all modal or mutating
calls. This proves adapter decisions without claiming native launch or close
coverage. Deliberate WPF/UIA canaries must first be detected, then removed before
the safe final capture. No appbar, shell inventory, updater or profile is started.

Focused deterministic coverage includes `TaskInputPolicyTests`,
`TaskInputSessionTests`, `BarBehaviorTests`, `TaskNameBindingTests`,
`TaskPreviewSessionTests`, `TaskGroupStateTests`, `CatalogApplicationNamesTests`
and `ConfigurableActionTests`. Use the same locked restore, x64 net10.0-windows,
TRX and coverage arguments as the focused procedure, selecting these classes.
The full `./build.ps1 -Target Verify` remains required for L7 acceptance.

## Programs menu save recovery

Use the guarded component procedure above with `-ProgramsRecovery`, a candidate
`-ComponentHost`, `-AfterBin` and an independently reviewed `-ReviewedSourceTree`.
Supply the same explicit hosted Windows AMD64, draft PR, pinned head and approved
branch arguments. This mode refuses reference binaries and other scenario modes.
Use fresh Low/Create and High/Verify jobs in the same run. The source check excludes
only the separate verification workflow `.github/workflows/taskbar-names-verify.yml`.
Never run this visible host on an operator desktop.

The host imports a synthetic upstream menu through the production importer and
opens the actual Programs menu and App Grabber editor. It checks cancel, a native
sharing refusal during atomic replacement, rollback, one outcome notification,
retry and a newly constructed catalog reading the saved file. It supplies a
synthetic discovery list and disables unrelated system actions. It starts no
appbar, shell inventory, updater or installed application. A catalog restart is
checked; reboot and interactive sign-in are outside this scenario.

Under `components/cold-after-ProgramsRecovery/`, retain
`ProgramsRecovery-after-cold-<resolution>.json`,
`programs-save-recovery-{Low,High}.png` and corresponding `.uia.json` files.
The additional `programs-save-restarted-{Low,High}` PNG/UIA pair shows the reloaded
menu. Inspect both scales for wrapped errors, localized headings, focus, disabled
actions, navigation and restored entries. Captures contain only the unobstructed
synthetic component crop. Assertion IDs and bounded failures remain in metadata.

## Launcher application names

The guarded component procedure accepts `-LauncherNames` with the same candidate
host, binary directory and independently reviewed source tree as Programs recovery.
It requires fresh Low/Create and High/Verify jobs and preserves every hosted,
AMD64, draft PR, source pin and display guard. Run no visible host on an operator
desktop. Unknown shortcuts use a neutral application label; direct folders and
explicit script commands retain their authored labels. The projection never probes
folder shortcuts, resolves launch actions or writes aliases into the menu XML.

Under `components/cold-after-LauncherNames/`, retain
`LauncherNames-after-cold-<resolution>.json`, `launcher-names-{Low,High}.png`
and matching `.uia.json`. The additional `launcher-grabber-{Low,High}` PNG/UIA
pair shows the real App Grabber. Inspect concise names, neutral duplicate profile
ordinals, localized headings, focus, clipping and disabled pins at both scales.
The `launcher-search-{Low,High}` PNG/UIA pair retains the production search rows.
UIA assertions require visible Firefox, packaged app and folder MenuItems in the
categorized view and both distinct actions in search before and after alias reload.
The same search control must also expose an empty result, a new synthetic Chrome
model, restored original profiles, and an exact ordinal query after alias refresh.
Retain `launcher-search-{empty,repopulated,ordinal,mixed}-{Low,High}.uia.json` as scoped
UIA probes. Every probe requires the actual production List and exactly its current
realized MenuItem peers, with visible positive rows for nonempty results; the host
never invalidates the peer cache. Dispatch comes
from those actual rows. An ambiguous command target ending in another executable
must remain a visible neutral application entry with its original action intact.
App Grabber captures crop its opaque content border, excluding transparent margins.
The host proves the WPF and UIA canary probes fail on a deliberate unsafe label,
then checks Programs, Quick Launch, search, alias changes, App Grabber and unchanged
primary/backup byte hashes after browsing and reload. Two real synthetic shortcuts
retain their original arguments, custom icon locations and complete byte hashes.
Production Programs click
handlers dispatch each original action reference to a controlled launch collaborator;
this scenario does not execute installed applications or claim native launch coverage.

## Tray and Settings application names

Use the same guarded candidate host procedure with `-TraySettingsNames`,
`-ReviewedSourceTree`, `-AfterBin` and the explicit approved PR/branch arguments.
Run Low/Create then High/Verify on fresh hosted Windows AMD64 guests. This mode
retains the source-tree pin, review, exclusive scenario and display guards. Never
run the visible host or Explorer restart on an operator desktop.

The host displays real pinned, unpinned and promoted tray controls and actual
Settings rows. Real owned hidden HWNDs supply exact synthetic identities to L2.
It requires successful native Shell_NotifyIcon registration, a verified current-session
Explorer replacement, observed TaskbarCreated broadcasts, native re-registration
and successful deletion before the owned HWNDs or dispatcher are disposed. After
restart it reconstructs synthetic NotifyIcon collections; it does not start the
ManagedShell tray-ingestion service. See the [surface matrix](application-label-surfaces.md)
for the content exceptions and this verification boundary.

Under `components/cold-after-TraySettingsNames/`, retain
`TraySettingsNames-after-cold-<resolution>.json` and these PNG/UIA pairs:

- `tray-settings-names-{Low,High}`: collapsed/pinned/promoted and expanded tray.
- `tray-settings-rows-{Low,High}`: actual Settings icon rows and keyboard focus.
- `tray-settings-names-restarted-{Low,High}` and
  `tray-settings-rows-restarted-{Low,High}`: recreated rows after Explorer restart.

Assertions require visible named peers in every scoped list, including missing
owners with a neutral label. They cover malicious status/path values, silent
same-object HWND replacement, unload, a deliberately unsafe WPF/UIA control,
disabled state, keyboard focus/traversal and profile absence. Inspect both scales
for clipping, usable focus and restored icons. Deterministic TrayOwnerName tests
separately gate delayed stale publication, same-handle refresh, shutdown and rejected
dispatch. Launcher tests and the `-LauncherNames` pair remain required for the
whole L5 candidate because the packaged application metadata adapter changed.
Readiness requires each realized row to refer to its exact current NotifyIcon
object and expected name. A separate hidden collection-reset probe reuses the
same Settings window and retains `tray-settings-reset-probe-{Low,High}.uia.json`.
The real UIA client must observe exactly the current visible peers in both Settings
lists; the host never invalidates production peers itself. Failure metadata records
allowlisted row names, current-object membership, visibility and UIA counts.

## Build and coverage failure contracts

Run these checks locally and in CI to confirm that broken inputs fail the build.

```powershell
./.github/scripts/Test-Build.ps1
./.github/scripts/Test-CoveragePolicyFixtures.ps1
./.github/scripts/Test-RuntimeMatrix.ps1
```

The fixtures cover passing and exactly-80% files, uncovered logic, partial target
failure, empty/missing/malformed reports, duplicate reports, conflicting duplicates
and inventories, complementary suite hits with a shared line, missing scoped
sources, valid empty policy scope, and required nonempty merged outputs.
Shipping matrix fixtures also validate the x64 profile, native input selection
and every maintained SDK lock. Negative cases check missing and extra profiles,
wrong platform and RID, missing locks and retired target groups. Build fixtures
reject x86 and ARM64 profile parameters before any dotnet invocation.

## Display state regressions

Run `Cairo Desktop/Tests/Cairo Desktop.Tests/Cairo Desktop.Tests.csproj` in Release,
net10.0-windows, x64, win-x64 with `--filter FullyQualifiedName~WindowManager`
and the same coverage collector, settings, TRX and fresh artifacts directories
as the focused example above. Twelve named facts exercise throw/retry, nested
reasons, pending reasons after failure, repeated setup-state entry failure, partial multi-service retry, identical
and reordered topology, zero screens, primary swap, mixed DPI bounds and cache
compatibility. `DisplayChangeState.cs` is registered at the unchanged 80% floor.
DPI-only notifications still refresh windows when physical bounds are identical.
These synthetic checks do not prove monitor transitions or usable desktop bars;
the L9 hosted display scenarios remain a separate required gate. RDP is deferred.

## Hosted display transitions

Use the reviewed candidate application build with `scripts/HostedDesktop.ps1
-DisplayTransitions -AfterBin $env:CAIRO_AFTER_BIN` and all existing explicit
repository, pinned head, approved draft PR and branch arguments. Do not pass a
component host or reference binaries. Run Low/Create then High/Verify in separate
fresh `windows-2022` AMD64 jobs in the same run; the existing marker proves the
second job did not reuse the first machine. The opt-in is rejected before native
actions on operator desktops and non-hosted jobs. No shell registration, updater,
installation, production profile or RDP test is performed.

Each job starts the actual `CairoDesktop.exe --NoShell true` with a fresh disposable
development profile: first-run tour, desktop, notification tray and menu shadow
off; normal primary MenuBar and Taskbar enabled. A single process remains alive
through 1366x768 at 96 DPI / 100% text and 1920x1080 at 144 DPI / 125% text, then
returns to the job's initial pair. Scale is lowered before shrinking resolution.
The next scenario stops only the verified Windows Explorer process in the current
disposable session and checks replacement shell recovery with the same Plan-B Windows process ID.
Cleanup stops only the process started by the test, restores Explorer visibility, display and
text scale, and removes only the two profile directories created by this run.
Preexisting profile directories cause rejection. Failures retain bounded stage,
line, numeric window/command counts, HWND DPI, geometry and work-area diagnostics
in `display-transitions.json`; cleanup failures keep the result failed.

Paired direct physical screenshots are named `MenuBar-<scenario>-<resolution>-<dpi>.png`
and `Taskbar-<scenario>-<resolution>-<dpi>.png`, before and after DPI change and
Explorer restart, with an additional DPI-return pair. Metadata retains hashes,
process identity, enabled onscreen UI Automation commands, command-center
occlusion checks, exact bar counts, screen containment and reserved work area.
Inspect each pair for clipping, accessible menu/task-list controls, placement,
ordering and stranded windows. Automated numeric checks supplement that image
review; guard fixtures do not establish desktop behavior.

`GetDisplayConfigBufferSizes` records active/all-path buffer capacity estimates,
not an enumerated connector inventory. A one-screen guest cannot prove docking,
physical monitor disconnect/reconnect, mixed-DPI multi-monitor movement or primary
swap. Physical docking and monitor disconnect or reconnect remain
**unverified**. Live DPI changes and Explorer restart remain required at both
scale pairs. The automatic procedure records docking and reconnect as **unavailable**
without a controllable physical fixture; it never relabels resolution changes as
those scenarios. If a hosted environment exposes an actual controllable dock or
connector, retain its device/path inventory, perform a genuine disconnect and
reconnect in the same process, and collect the same paired component captures
at both scale pairs. Verify one expected bar per enabled screen, restored work
areas and no strays. That procedure requires a reviewed extension for that
fixture; do not install virtual display devices or claim simulated transitions.
RDP support and testing remain deferred. A `passed-with-unavailable-scenarios`
receipt covers only its listed live DPI and Explorer scenarios.

## Settings live reload

Run the guarded component procedure with `-SettingsLiveReload`, candidate
`-ComponentHost`, `-AfterBin`, `-ReviewedSourceTree` and the explicit approved
draft PR, branch and pinned head arguments. Use fresh hosted Windows AMD64
Low/Create and High/Verify jobs. This mode retains TaskInteractions' source pin,
exclusive selection, output, display and marker guards. Never run it on an
operator desktop.

The host runs production MenuBar/Taskbar window services, native appbar manager,
Settings controls and configuration coordinator. Catalog data and task inventory
are synthetic; task/tray ingestion, extensions, updater and system commands stay
disabled. Both profile directories must be absent before the fixture creates its
owned synthetic files. It checks all supported desktop keys, actual open-popup
deferral, latest-generation selection, failing-listener rollback, queued DPI/work
area notifications, native registrations/bounds, unchanged process/controls/focus
and exact profile/file bytes. It closes owned bars, restores Explorer/work areas
and requires zero native registrations before capturing the Settings crop.
The real menu shortcut combo selects an occupied synthetic chord, verifies that
the rejected choice refreshes to the retained registration, then successfully
selects another chord through the same control. Preference errors must survive
an unrelated no-op reload, coexist with an invalid file, and recover independently
from that file. No synthetic preference rejection writes the owned profile.

Retain `components/cold-after-SettingsLiveReload/SettingsLiveReload-after-cold-<resolution>.json`,
`settings-live-reload-{Low,High}.png` and matching `.uia.json`. Inspect source
ownership, disabled controls, located non-modal errors, keyboard focus, recovery
action and clipping at both scales. The receipt records bar bounds and actual
registration counts before cleanup; the capture contains Settings only.

Receipts also retain numeric `nativeStates` for startup, the pre-fault state after
auto-hide/layout/reservations settle, immediate compensation, settled compensation,
read-lock release and cleanup. Each snapshot contains work area, bar modes/edges,
rectangles/handles and normal, auto-hide and overlap registration membership.
Rollback requires exact stable equality with the measured known-good area.
The synthetic TOML is held exclusively during compensation observation to prevent
periodic reapplication from masking failure, then coherence is asserted again
after release. Fault attempts are counted. Separate prelistener faults cover an
initially auto-hidden menu and an overlapping taskbar using actual native calls;
all memberships and visible-generation counts are asserted independently.

Focused deterministic coverage adds `SettingsTransitionTests` to the L10.1
settings/reader/watcher filters. The full `./build.ps1 -Target Verify` remains
required, along with hosted guard fixtures. Historical component comparisons use
the shared synthetic bootstrap, selecting current SettingsStartup publication or
the reviewed historical singleton fields without loading a real profile.

## Application alias refresh

Use the guarded candidate component procedure with `-AliasRefresh`, candidate
`-ComponentHost`, `-AfterBin`, `-ReviewedSourceTree` and the explicit approved
draft PR, branch and head arguments. Run Low/Create then High/Verify on fresh
hosted Windows AMD64 guests. All existing guest, source pin, output, display and
exclusive-scenario guards apply. Do not run this visible fixture on an operator
desktop. No task/tray inventory ingestion, appbars or installed app execution starts.

The host uses owned hidden HWNDs, real identity lookup, configuration watcher and
coordinator, taskbar/list controls, Programs, Quick Launch, tray and Settings rows.
It detects deliberate WPF/UIA canaries first, checks exact equal-profile selection
and dispatch, active search, adding/replacing/removing aliases, invalid-file byte
preservation, unchanged catalog bytes and lower-layer restoration. Pure regressions
separately hold delayed metadata and identity revalidation at deterministic barriers.
Retain `components/cold-after-AliasRefresh/AliasRefresh-after-cold-<resolution>.json`
and `alias-refresh-{Low,High}` plus `alias-refresh-settings-{Low,High}` PNG/UIA pairs.
Inspect clipping, keyboard focus, disabled controls and localized category text.
The Settings capture requires the actual pinned row and Pinned Icons heading
inside the real ScrollViewer viewport after layout. The same open window replaces
and restores its alias while retaining the realized row and keyboard focus.
Tooltip, help text and scoped UIA names must follow both changes. Retain the
additional `alias-refresh-settings-{before,replaced,restored}-{Low,High}.uia.json`
probes and the receipt's viewport bounds with the final visible capture.
Focused `AliasConfigurationTests` run with existing naming, catalog, task/tray,
reader/compiler, startup, settings transition and watcher regressions. The full
`./build.ps1 -Target Verify` remains required.

`ApplicationDiscoveryTests` and `ApplicationDiscoveryServiceTests` cover the pure
suggestion compiler and production discovery orchestration with synthetic sources.
They exercise package/catalog/window deduplication, cross-source known aliases,
shared hosts and basenames, localized metadata, missing and inaccessible images,
source failure, bounds and cancellation. The catalog integration opens synthetic
XML and verifies original catalog, backup and manual configuration bytes after
repeated discovery. It does not scan directories, enumerate real user profiles or
start installed apps. The discovery compiler, service and shared stateless target
grammar retain the 80% coverage floor. Native metadata lookup already has separate
controlled Windows regressions.

## Application alias editor

The alias editor adds `ApplicationAliasEditorTests` to the application filter and
`AliasDocumentEditorTests` plus `AliasEditorStoreTests` to the store filter. They
cover confirmation invalidation, selection, shipped/manual sources, ambiguous
scope, undo/reset, revision conflicts before and after reload, exact-byte no-op,
BOM/CRLF and inline comments, atomic backup, read-only and redirected paths,
malformed protected files, export collisions and temporary-file ownership.
All three extracted logic files retain the 80% executed-line floor.

Run the guarded candidate component with `-AliasEditor` through the same reviewed
PR and source procedure as `-AliasRefresh`. Use Low/Create and High/Verify on
fresh hosted Windows AMD64 guests. The scenario opens the real Settings panel
with an owned synthetic imported menu and copied test images. Only its explicit
catalog snapshot is supplied. No live task inventory or installed packages are
enumerated and no catalog entry is executed. It checks actual row bindings,
selection, preview, confirmation, undo, no-op accept, conflicting manual save,
read-only refusal, reset to the shipped source and separate protected export.
The main capture requires visible disambiguated rows, source text, safe UIA and
real keyboard focus inside the actual scrolling viewport.

Retain `components/cold-after-AliasEditor/AliasEditor-after-cold-<resolution>.json`
and `application-alias-editor-{Low,High}` PNG/UIA pairs. The component then exits
its WPF application and launches a fresh guarded component process against only
the same owned synthetic profile. That process reloads the confirmed alias using
the production coordinator and reopens Settings. It preserves imported settings,
menu and import backups byte-for-byte. Retain the additional receipt
`components/cold-after-AliasEditor/restart/AliasEditor-after-cold-<resolution>.json`
and `application-alias-editor-restarted-{Low,High}` PNG/UIA pairs in that restart
directory. This verifies a real process restart of the hosted Settings and
configuration components. It does not replace full sign-in or installer gates.
An independent profile is never imported. It first adopts a confirmed name
through the production editor and verifies the exact revision and current source
again in the restarted process. Both profiles retain their own aliases. The
imported profile also retains an unselected localized manual name. The capture
checks that name, visible actions and real backward/forward keyboard traversal
between the row selection and proposed-name editor.
Rerun `-AliasRefresh` on the same candidate to verify existing Settings surfaces.
The full `./build.ps1 -Target Verify` remains required after all alias checkpoints.

## Real transitions and the source watch loop

Run `DesktopTransitions` and `DesktopWatch` through the independently reviewed
physical runner at both Low and High, with fresh review IDs and a timeout of at
most 1200 seconds per run. These exercise the approved console, not a fresh guest.
Each review pins `syntheticProfileManifest` in `files`; use the corresponding
`Cairo Desktop/Tests/PhysicalFixtures/{Scenario}.Profile.json`. Watch also pins
`pwshPath` and `pwshSha256` to the exact PowerShell 7 x64 executable.

`DesktopTransitions` reuses the integrated production service graph in
ComponentHost. Default, combined, and recovered default layouts each undergo a
real same-process DPI/text away-and-back change and two real Explorer restarts.
Recovered means rejecting invalid explicit layout bytes, then removing that
owned invalid file to restore lower-layer defaults. It does not mean installed
recovery. Every boundary checks visible Programs/list popups, safe UIA, actual
owned-pointer grouped hover with zero native thumbnail/Peek calls, observed
work-area reservations, minimized-target bounds, registration/handler counts,
and preserved synthetic imported inputs. DPI events, native/WPF DPI values and process/thread/window awareness
are recorded separately. The dotnet-hosted transition fixture selects its PMv2
dispatcher context before WPF initialization; the actual desktop executable uses
its own PMv2 manifest. Required final crops/UIA are
`desktop-transitions-{Low,High}.{png,uia.json}`; intermediate evidence remains.
The original desktop-clear observation remains recorded. Ongoing live admission
may separately account for only an exact child's narrow full-width WPF edge bar
covering a desktop probe after DPI growth; fresh admission is unchanged.

`DesktopWatch` runs the unmodified `scripts/Watch-Desktop.ps1` in a fresh source
clone under the reviewed workspace's ignored artifacts directory. Only that
clone receives a Debug-only startup probe; shipping sources and projects have no
probe hook. The actual `CairoDesktop.exe` process reports its PID/start time,
binary digest, native bars, UIA and narrow captures. Visible XAML and C# menu margin edits (12 and 24 DIPs) are verified through
actual icon and Programs displacement in physical pixels. A failed compiler
build, repair and automatic config-only
reload are observed. The failed build retains the last working process and its
actual rendered evidence. Config-only save must apply without restarting it.
The probe awaits a real startup coordinator completion before restoring Explorer
for evidence; config-only saves still wait for automatic publication.
The scenario uses a new private console, proves its exact watcher/app membership,
and sends a real scoped Ctrl+C while ignoring only the attached controller.

Both scenarios reject preexisting canonical profile state, use only pinned
synthetic content, verify ownership and known files/directories before removal,
and retain mismatched state with a failure receipt. Watch refuses existing
automatic import sources, stops its owned writers before cleanup and restores
its temporary source edits. An unrecognized file, even an empty directory or a
link, prevents profile removal. Physical output contains JSON and PNG only.
Docking, mixed-DPI monitor changes, RDP, sign-in and installed recovery remain
separate evidence requirements. Deterministic monitor-removal policy fixtures
do not replace physical monitor coverage.

## Integrated physical desktop and starting-build comparison

`DesktopIntegrated` uses the independently reviewed physical runner described in
[physical desktop testing](physical-desktop-testing.md). Run Low and High with
fresh review IDs, exact source/binary inventories and a 1200-second timeout.
The tested PID is ComponentHost, which owns production configuration, menu,
taskbar, layout, widget and native appbar services. Task inventory and one
registered counting command are synthetic; this does not prove executable
startup, installed recovery or guest isolation.

The fixture imports a categorized synthetic upstream profile through the actual
import API, retains its backups, checks the nine executable labels and packaged
alias, and reloads 50 generations. Each generation records actual HWND/PID,
geometry claims, native handler counts, views, metadata operations, private and
managed memory, and dispatcher latency. The optional internal metadata observer
is accompanied by per-generation ownership snapshots: native registration
handles, shared name owner, widget root identities, actual task container IDs,
and unloaded replaced rows. Collection-view refresh may regenerate item
containers; the production widget roots and registrations must remain stable.
Cleanup disposes appearance and services before dispatcher shutdown and reports
each failed owner independently with typed method evidence. The observer
is unset in normal desktop use. It receives fixed operation IDs only. Native
reload request completion can be superseded, and file diagnostics reach the UI
through a separate dispatcher callback. Failure scenarios wait for their located
diagnostic and known-good resource/native state; repairs independently wait for
the applied identity and cleared diagnostic. Receipts retain request status,
requested file digest and observed diagnostic rather than treating an awaited
reload request as publication evidence. Native
identity probes and metadata cache misses must execute away from the UI thread.
Invalid saves, open-popup deferral, failed widget mounting, invalid appearance,
task-list and grouped caption privacy, keyboard focus, tray and Settings surfaces
retain assertions and UIA. Inspect `desktop-integrated-{Low,High}.png`, list,
tray and Settings PNG/UIA pairs, caption UIA and the complete scenario JSON.
Each capture has an explicit phase and waits for settled geometry, opacity and
the owned foreground. The shared capture helper retains every provider,
containment, occlusion and opaque-backdrop guard. A failed image retains its
public check ID and metrics; after safe popup closure, later surfaces may
collect independent evidence. Any failed or missing capture still fails the
scenario. Inspect `captureFailures`, `capturedSurfaces` and source-state fields.
Layout transactions may reapply Explorer replacement. The fixture explicitly
restores visible Explorer after final compensation and independently verifies
its visible, unoccluded, settled state before every image. Settings uses the
same coordinator/metadata, with menu extras retired before notification controls
are enabled and the existing lazy tray owner contains only the same synthetic
icon. Its native tray handle must remain absent. Its capture includes the actual
WPF content inside the Settings window; native nonclient chrome lies outside
the crop and the usual containment/backdrop guards still apply.
After keyboard traversal, the actual pinned row and heading are scrolled into
the existing viewport. Before and after capture, their bounds must fit both the
viewport and physical content crop, with retained visible keyboard focus.
Inspect the recorded viewport bounds and scoped pinned-row UIA alongside PNGs;
an off-viewport row in an automation tree does not establish visual evidence.
Each of the 50 reloads positively checks both current packaged task UIA names,
rejects the prior generation's label, and rejects both synthetic classic window
titles as well as the shared privacy canaries. The title oracle first detects
both deliberately exposed classic titles through real UIA.
The memory guard permits less than 64 MiB growth after ten warmup reloads;
the 50 raw samples and elapsed input measurements must still be reviewed for a
trend. This finite test does not prove an asymptotic memory bound.

Run the separate physical `DesktopComparison` scenario on both original and
current production assemblies before running integrated scenarios, with identical
display, text, SDK and clean-console conditions (300-second timeout). The shared
workload invokes the production `ApplicationInfo.Name` getter used by the original
Programs binding, and `DisplayName` used by the current binding. It constructs 20
descriptors, reads their labels 1000 times in the cold phase, then reuses exactly
those descriptors for another 1000 warm reads. It checks expected labels and
records actual rendering events, dispatcher samples and private/managed memory
in `desktop-comparison.json`. Cold means the first descriptor batch, not an OS
cache reset. The original build has no live configuration coordinator or naming
cache instrumentation; these measurements are not reload or metadata parity.
Explain measured differences using both raw reports and their production getter
and binary identities. Do not compare the isolated label workload's memory to
the integrated service graph's memory.

For the original build, overlay only the baseline host, shared workload,
physical authorization adapter and physical runner sources onto an isolated
checkout of the original base. Keep every original production file unchanged.
Build the original app normally, then build:

```powershell
dotnet build 'Cairo Desktop/Tests/CairoDesktop.DesktopBaselineHost/CairoDesktop.DesktopBaselineHost.csproj' `
  -c Release -p:Platform=x64 -r win-x64 -p:RestoreLockedMode=true `
  --artifacts-path artifacts/physical-baseline-host
```

This reflection-only host runs the same physical admission and comparison code
without referencing later production APIs. Include its complete output and the
original production binary directory in the independent review inventory.
The candidate uses its normal ComponentHost build. Both admit comparison only
through the physical authorization channel; hosted guards are unchanged.

Focused deterministic evidence includes the two observer regressions in
`WindowMetadataCacheTests` and the two physical admission cases in
`PhysicalDesktopTests.IntegratedAndComparisonScenariosRetainAllPhysicalGates`.
Full Verify remains the separate milestone gate.

## Historical measured baseline

Local Release measurements on 2026-12-16, SDK 10.0.401, preserve 10 folder
cases and two parser cases per framework: 24 executed, zero failures or skips.
Coverage merges both suites by source within each framework. Those historical framework totals are independent. Running identical source on
two frameworks earned no extra lines.

| Production scope | Target | Lines | Branches |
| --- | --- | --- | --- |
| CairoDesktop.Common | net480 | 100/7166 (1.40%) | 71/671 (10.58%) |
| CairoDesktop.Common | net10.0-windows | 100/7166 (1.40%) | 71/671 (10.58%) |
| FolderView.cs | net480 | 61/78 (78.21%) | 45/60 (75.00%) |
| FolderView.cs | net10.0-windows | 61/78 (78.21%) | 45/60 (75.00%) |

These numbers cover only the listed code. Raw reports name
`CairoDesktop.Interop` but contain no classes for it. Tests load production Common rather than linked copies. HTML,
raw Cobertura, merged Cobertura, JSON and TRX remain under each unique run.
Failure runs retain generated reports and CI uploads them with `always()`.

L15 side-launcher checks include `VerticalBarTests` (schema, real topology and
physical/DIP geometry) and the isolated `HorizontalRegionHostFocusTests` in the
FolderView project (retained orientation and overflow views). The separate
physical harness runs `VerticalLauncher` at both named scales, producing
`vertical-launcher-Low.png`, `vertical-launcher-High.png` and matching UIA.
See [physical desktop testing](physical-desktop-testing.md) for console and
review requirements; full Verify and coverage policy remain acceptance gates.

Installed delivery acceptance uses the exact second x64 package-check output
with the separately authorized `InstalledRecovery` physical scenario at both
scales. The external controller pre-seeds synthetic existing data, edits one
real alias row, verifies malformed/missing-widget rejection and usable menus,
then exercises explicit recovery, exit, uninstall and profile retention.
Installation is default-off and never authorized by a build or test pass.
See [the installed recovery contract](physical-desktop-testing.md#exact-installed-package-recovery)
for exact review fields, package paths, cleanup boundaries and the repeatable
`New-DesktopAcceptanceIndex.ps1` evidence format.
