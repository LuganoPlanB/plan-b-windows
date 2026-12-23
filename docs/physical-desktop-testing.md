# Reviewed physical desktop verification

This test-only path runs `HorizontalBars`, `TaskWidgets`, or `VerticalLauncher` on an explicitly
approved Windows 11 x64 console. It uses standard production binaries and the
original synthetic scenarios. GitHub-hosted authorization and its guards remain
separate. A physical run establishes fresh application state, not guest isolation.
It does not install or register a shell, enable startup, import a profile or run
installed recovery scenarios.

The operator must launch PowerShell 7.4 or newer with an interactive token in the
already logged-on, unlocked local console account, at ordinary privilege. SSH
may stage inputs and submit that launch; executing the GUI process inside an SSH
session or session zero does not meet the console guard. No RDP, reboot, sign-in,
docking, custom driver, virtual display or elevation is supplied by this runner.

Build the reviewed clean checkout with its locked .NET 10 SDK. Run full Verify,
retain its TRX/coverage, then build the controlled host against that exact output:

```powershell
./build.ps1 -Target Build -Profile x64
dotnet build 'Cairo Desktop/Tests/CairoDesktop.ComponentHost/CairoDesktop.ComponentHost.csproj' `
  -c Release -f net10.0-windows -p:Platform=x64 -r win-x64 `
  -p:RestoreLockedMode=true "-p:CairoComponentBin=$bin" --artifacts-path artifacts/physical-host
```

`$bin` must be the unique production output of this checkout. Retain the host's
DLL, deps/runtimeconfig and every production dependency, including satellites.
The baseline snapshot on the packaging compatibility base and a later harness
snapshot are different candidates; do not reuse their source identities.

## Read-only capability probe

Run this exact reviewed script in the console, with no review file required:

```powershell
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDesktop.ps1 -Operation Probe
```

The probe reports console, obstruction and profile-absence flags, current
physical resolution/DPI/effective WinRT text size and advertised/testable display
modes. Mode tests use `CDS_TEST`; it does not change settings, enumerate titles,
read WTS names, emit private identity values or capture screenshots. Anonymized
blocker categories distinguish visible user/task, minimized, unverified cloaked
frame, inaccessible/racing and unverified system surfaces. Pointer observation
reports only availability and whether it is over the Explorer taskbar, without
coordinates or any foreign window identity. It grants
no authorization. A bounded mode list explicitly records whether it is complete.
An active session alone is insufficient: the process must occupy the active
physical console's unlocked `Default` desktop and interactive window station.

The required targets remain:

| Scale | Physical pixels | Effective DPI | Effective WinRT text |
| --- | --- | --- | --- |
| Low | 1366 × 768 | 96 (100% display) | 100% |
| High | 1920 × 1080 | 144 (150% display) | 125% |

Missing advertised/testable modes block that named case. A different native
resolution is supplemental evidence only; never resize a capture to claim a
required target. Any monitor/docking alternative requires separate authority.

## External review and pinned launch

Machine-specific identity and paths belong only in an external JSON review file,
outside the checkout. The reviewer must inspect its values and approve its exact
SHA256. Do not commit the review file or derive approval from the probe itself.
One review/run ID authorizes one scenario and scale; use fresh IDs/output for a
retry. Review files expire within 24 hours and schema fields are strict.

The camel-case schema is `PhysicalReview` in `scripts/PhysicalDesktop.Contract.cs`:

- `schema=1`, `runId` (32 hexadecimal GUID characters), `expiresUtc`;
- `machineName`, `userSid`, `sessionId`: independently verified console identity,
  not the SSH process's session ID;
- `workspace`, exact clean `head`, complete Git `tree`, `baseCommit`;
- workspace-relative `host` and `binaries`; absolute `dotnetPath`, its
  `dotnetSha256`, and exact `sdkVersion` in the maintained 10.0.4xx band;
- absolute `outputDirectory`, exactly
  `workspace/artifacts/physical-desktop/runId`;
- actual standard `profileLocalDirectory` and `profileRoamingDirectory`;
- `scenario` (`HorizontalBars`, `TaskWidgets`, or `VerticalLauncher`), `scale`, `timeoutSeconds`
  (60–1200), `allowResolutionChanges`, `allowScaleChanges`,
  `allowTaskbarTooltipHoverRecovery` (separate pointer-only recovery consent);
- with scale consent: exact observed `settingsWindowName`, `settingsApplyName`,
  `displayScale100Name`, `displayScale150Name`, and the actual baseline choice
  (`displayScale125Name`, `displayScale175Name` or `displayScale200Name` as needed).
  These localized OS names stay in the external review;
- `baseline`: the original approved width, height, DPI, text percent, frequency,
  bits per pixel and orientation, captured before any display preparation;
- `files`: workspace-relative `path`/`sha256` entries for the physical scripts,
  common module, both physical C# sources, shared native source, host directory's
  complete file inventory and the production binary directory's complete file
  inventory. Unexpected binary files, altered hashes or linked paths fail.

The required scripts are `PhysicalDesktop.ps1`, `PhysicalDisplay.ps1`,
`PhysicalDesktop.Common.psm1`, `PhysicalDesktop.Contract.cs`,
`PhysicalDesktop.Native.cs`, and `HostedDesktop.Native.cs`, all under `scripts/`.
The reviewer checks the dotnet executable hash and the SDK selected from the
checkout. Keep the external JSON and its private values out of published evidence.

The account's two standard `PlanB.Windows` profile directories must be absent.
The runner never moves, deletes or imports an existing profile. It rejects
unrelated visible windows, minimized windows and native task candidates by
ownership/class/style, without reading titles. Only verified Explorer desktop
and taskbar surfaces, and narrowly identified cloaked OS infrastructure, are
exempt. Cloaked Explorer tool windows must have the observed helper classes;
TextInputHost must be the protected SystemApps executable with the observed
cloaked core-window class. Unclassified windows, task candidates, minimized
apps and third-party cloaked windows still block. Invisible nonminimized
APPWINDOWs do not count as actual visible apps. A closed Settings frame requires
a unique protected OS SystemSettings core-window/shell-cloaked ApplicationFrameHost
pair with no other blocker; a class name or cloaking alone grants no exemption.
The observed ShellExperienceHost core window is exempt only with its verified
protected SystemApps executable, same session, exact CoreWindow class, visible
zero-by-zero surface, shell-cloak flag exactly 2, and no APPWINDOW/minimized state.
Nonzero, unverified, task or minimized variants still block.
Use a reviewed headless console launch (for example `conhost.exe --headless pwsh
-STA` via the interactive task); a minimized Terminal remains a real blocker;
do not dismiss unknown prompts to make a run pass.

```powershell
# All variables identify reviewed local files/values; the digest is approved separately.
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDisplay.ps1 `
  -Operation Prepare -Preconfigured -ReviewFile $review -ReviewSha256 $digest
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDesktop.ps1 `
  -Operation Run -ReviewFile $review -ReviewSha256 $digest
```

The host independently repeats source, file, console, profile and target checks.
It requires the live wrapper receipt and exclusive test lock; a direct unreviewed
host launch does not gain access. It permits only the assigned after/cold scenario.
No GitHub environment or PR payload is fabricated. Fixtures deliberately retain
their `en_US` application settings even on an Italian operating system.

A scheduled interactive token does not itself prove native input ownership.
Before either physical scenario dispatches interactions, its host shows a normal,
focusable synthetic input window and verifies native foreground and keyboard
focus. If ordinary activation is refused, it may click only the verified visible,
unoccluded owned surface after checking its exact process and native point hit.
It then transfers native foreground to the owned bar, closes the temporary window,
restores the pointer and verifies that the handoff survived closure. It never
targets the prior foreground window or changes foreground policy/user settings.
The host verifies native foreground again at the actual dispatch boundary.

Programs tests wait for the real reloaded root's loaded native presentation and
retain bounded submenu lifecycle/foreground diagnostics. The task-switch target
is shown without activation, asserted not foreground before the production
caption action, and required to become the exact native foreground afterward.
No helper reacquires the expected target after dispatch. The bootstrap is closed
before privacy captures and is excluded from synthetic task inventories.

## Display preparation and restoration

`PhysicalDisplay.ps1 -Operation Prepare` first requires the incoming full display
state to equal the externally reviewed baseline. It changes only an advertised,
testable physical resolution with `allowResolutionChanges=true`. Changing display
DPI or text also requires `allowScaleChanges=true` and exact reviewed OS labels.
`-Preconfigured` performs no display mutation and verifies the entire target.
A failed preparation restores its incoming mode/scale and records compensation.

The separate adapter uses the physically verified Windows Settings UIA identities:
`SystemSettings_Display_Scaling_ItemSizeOverride_ComboBox` (ExpandCollapse and
SelectionItem), `SystemSettings_EaseOfAccess_Experience_TextScalingDesktop_Slider`
(RangeValue), and `SystemSettings_EaseOfAccess_Experience_TextScalingDesktop_ButtonRemove`
(Invoke). Localized window/choice/apply labels come only from the external review.
It opens the supported `ms-settings:display` and `ms-settings:easeofaccess-display`
pages, validates protected OS executable/session ownership before reading names,
waits for control readiness, reads back actual effective DPI/text, and closes each
owned Settings window once on success or failure. A preexisting visible app or
Settings panel blocks admission. No blind input, registry edits or foreign window
closure is used. Missing identities/patterns/effective readback fail closed; an
independently preconfigured exact target remains available.

```powershell
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDisplay.ps1 `
  -Operation Restore -ReviewFile $review -ReviewSha256 $digest
pwsh -NoLogo -NoProfile -NonInteractive -STA -File scripts/PhysicalDisplay.ps1 `
  -Operation VerifyRestore -ReviewFile $review -ReviewSha256 $digest
```

Restore selects the original exact supported physical mode and, when explicitly
authorized, the original scale/text through the same verified controls. It then
verifies the entire baseline. The baseline is the actual reviewed incoming state
(for example 1920×1200 at 125% display/100% text), never a hard-coded 150% or
default 100% reset. Without scale consent, prepare those settings independently
and repeat VerifyRestore.
Keep every failed and successful display receipt. A component pass is not complete
physical-run evidence until its separate original-baseline restoration passes.

## Bounded Explorer tooltip recovery

With separately reviewed `allowTaskbarTooltipHoverRecovery=true`, the physical
helper may perform up to three revalidated pointer-only hover/return attempts
for the same persistent tooltip during a clean-state wait when
there is exactly one blocker and it matches the directly observed OS taskbar
popup. No clicks, keys, activation, dismissal messages or window closure are sent.
The ordinary guard continues to reject that popup until it actually disappears.

The candidate must be a visible, uncloaked, nonminimized, non-task/non-tool
`Xaml_WindowedPopupClass` owned by the exact same-session protected Explorer as
the visible taskbar. Foreground must be that taskbar or the actual protected
Explorer desktop shell window. The popup must be 32–80 DIP wide and 24–56 DIP
high, wholly on the display and 0–8 DIP immediately above its full-width bottom
taskbar. Any additional window or dirty profile prevents the gesture, except the already
observed exact protected closed Settings pair (one shell-cloaked/non-task/
nonminimized ApplicationFrameHost frame and one protected SystemSettings core
window). That independent bounded proof can account for the guard’s secondary
frame blocker when the sole precise tooltip exists; it never exempts the popup
or changes the ordinary clean guard. Extra or unverified frames still block.

At the empty taskbar quarter, both native point hit and UIA must identify the
exact `Shell_TrayWnd` pane, with no supported control patterns and not keyboard
focusable. Identity/foreground/geometry are rechecked immediately before motion.
The UIA query and gesture use the same scoped physical DPI context, restored
afterward; individual background predicates are recorded as booleans only.
The helper first requires two observations with identical native identity and
rectangles, then pins that exact tooltip. Before each attempt it rechecks the
complete native/UIA proof. The pointer must start outside the taskbar, reach the
verified quarter and remain there for 750 ms, then return to its exact original
coordinates in `finally` and be verified outside the target again. Each attempt
waits at most two further seconds for disappearance; changed identities/bounds
stop repetition. The aggregate clean-state window is 25 seconds, reserving time
for the final three clean samples; no motion may begin past the gesture deadline.
full clean/profile/display/work-area checks still decide acceptance. No private
UIA Name/title or inventory is read or saved. Absent consent, mismatch, changed
state or a stubborn popup causes the usual fail-closed result.

Display transitions wait for three fully clean observations at entry, after
resolution changes and after owned Settings closure. Separate sanitized phase
observations and hover outcomes are retained, including during compensation.
This covers transient Settings teardown without relaxing any cleanliness flag.

## Evidence and recovery

Outputs are create-new under the approved physical evidence root. Display
preparation receipts may precede the single `run-start.json`; reusing a completed
run is rejected. Each scenario creates/removes its own fresh synthetic profile,
uses controlled task/catalog inventories, retains original native assertions and
privacy positive controls, and captures only verified owned synthetic surfaces.
`metadata.json` records physical provenance, source/review hashes, assertion count,
entry/exit state and cleanup. Original PNG/UIA filenames remain unchanged under
`component/`. No whole desktop screenshot or raw foreign title inventory is saved.

The wrapper monitors console continuity and the bounded child lifetime. It may
terminate only the child it started, never a process tree. After Explorer restart
or failure it verifies/reveals the current-session OS taskbar and renews its shell
automation connection and restores the cursor. An already visible Explorer taskbar
is not activated during cleanup; a hidden one is revealed without activation.
The runner then requires three consecutive fresh observations proving profile
absence, no unrelated native windows, original work area and unchanged entry
display within a bounded 25 seconds. Visible OS popups remain blockers and
are recorded in sanitized recovery observations. No tooltip/window exemption
or foreign dismissal is attempted.
Cleanup failure stops acceptance and the next run. Leftover profiles after a hard
failure are not blindly deleted; root must recover and re-establish clean state.
Use the separate display restoration receipt to prove the approved original
baseline as well. Escalate an inaccessible desktop, duplicate reserved edge or
stranded hidden taskbar; do not weaken assertions to continue.

## Focus fixture process isolation

The strict real-WPF region reorder/focus regression lives only in
`CairoDesktop.FolderView.Tests.HorizontalRegionHostFocusTests`, in the existing
FolderView test process. The application suite deliberately shuts down a real
`Application` in lifecycle tests; that irreversible process state cannot be
reused by a later focus fixture. The test waits for loaded input presentation and
verified outside keyboard focus, then asserts preservation without reacquisition.

For the prior locked focused application command, retain its existing filter and
add `|FullyQualifiedName~PhysicalDesktopTests`: expected 993 cases (including 47
physical guards and 22 HorizontalBar cases). For the FolderView focused command,
use `FullyQualifiedName~SettingsStartupTests|FullyQualifiedName~MenuStartupConfigurationTests|FullyQualifiedName~HorizontalRegionHostFocusTests`:
expected 19 cases (18 startup plus the one strict focus case). Execute both test
projects in their normal separate processes and retain fresh TRX and coverage.
The expected full totals are 1854 application and 202 FolderView cases. The native
horizontal scenario also waits for exact default native reservations and the
original legacy work area before leaving combined-to-default recovery; it does
not repair registration to make that observation pass.

Run `.github/scripts/Test-PhysicalDesktop.ps1` for synthetic source/hash, binary
inventory, linked-directory, review-expiry/schema, create-new receipt and replay
contracts. These contracts perform no console mutation or GUI execution.

The task minimized-bounds fixture shows its owned target before taking the
baseline, then requires three stable native queries matching the actual arranged
widget. It records only boolean geometry diagnostics and retains the exact
before/after minimization assertion without post-action retries to force equality.

`VerticalLauncher` exercises actual left/right registrations alongside the original
horizontal bars, exact settled work areas, retained views/HWND/focus, native
keyboard navigation, inward task-list/overflow, validation and registration
rollback, and removal. Its synthetic side capture is
`vertical-launcher-{Low,High}.png` with matching `.uia.json`. Negative origins and
mixed DPI are production geometry fixtures; the approved console remains one
physical monitor. The hosted scenario allowlist is unchanged. Use a fresh review,
output, host/source hashes and application profile for each scale as above.

### Pixel privacy for translucent surfaces

A window ownership or hit-test check does not prove that composited pixels are
private: a translucent bar can reveal desktop icons behind it. The direct crop
helpers now create a separate, opaque black synthetic native backdrop exactly
behind the captured surface. They verify process ownership, full bounds,
nonactivation, stacking order, square corners and disabled transitions, repaint
and flush composition, and verify every backdrop pixel from an owned-window
print into sentinel-filled memory. A private native class paints with an owned
`CreateSolidBrush(0)` brush; the themed system frame color is never accepted as
black. All three physical scenarios retain whitelisted capture failure fields
without native/process identifiers or foreign hit-test details. The actual controls keep their opacity,
styling and contrast over this known opaque base. Captured pixels are never
edited. Backdrop verification precedes screen copying and is repeated before
saving; teardown removes only the owned backdrop. Successful class
unregistration releases its background brush; manual brush deletion is reserved
for failed registration, and cleanup can be retried without double deletion. The physical shared helper
also waits for settled control animation. A failed gate writes no screenshot.

This protection covers the physical HorizontalBars, TaskWidgets (including its
popup), and VerticalLauncher captures, and the direct menu component crop
helper. The older whole-screen component helper remains restricted to its
separate hosted scenarios; the physical allowlist does not admit those cases.
The V9 launcher screenshots failed privacy review and are not visual evidence.
Use fresh protected captures. A vertical capture must show actual keyboard focus
and the real accessible task-list control name, not only a focused container.

### Transition and Watch review additions

`DesktopTransitions` and `DesktopWatch` require `syntheticProfileManifest`, a
workspace-relative, SHA-256-pinned entry in `files`. Use the scenario's fixed
profile JSON under `Cairo Desktop/Tests/PhysicalFixtures`. It is reviewed input,
not an existing profile snapshot. `DesktopWatch` additionally requires absolute
`pwshPath` and `pwshSha256`. These scenarios retain fresh-profile admission;
only ongoing transition scale admission accepts the matching owned profile.
The live transition wrapper consumes three ordered away/restored pairs for
default, combined and recovered layouts. All original Settings automation,
identity, desktop ownership, capture and display-restoration checks remain.
Watch creates its own isolated source directory and private console; do not
supply live user data, manually edit that clone, or send Ctrl+C to another console.
See [the scenario details](TESTING.md#real-transitions-and-the-source-watch-loop)
for exact process scope, cleanup and deferred coverage.

`allowSearchHostRecovery` is a separate, default-false consent field accepted
only for `DesktopTransitions`. It permits one Win+S/Esc sequence per verified
Explorer restart, only in the post-replacement settle phase before capture or
owned input fixtures. Admission, scale changes and cleanup never dismiss Search.
Recovery requires the reviewed active console, live pinned child and owned
synthetic profile, a valid Authenticode signature at the exact Windows
`SystemApps/MicrosoftWindows.Client.CBS_cw5n1h2txyewy/SearchHost.exe` path, Explorer
desktop foreground, exactly three center-column Search probe hits and six Explorer
desktop hits, and no unrelated windows, held keys, user activity or cursor motion.
After Win+S, Esc is allowed only for that same verified Search process in
foreground. Its exact foreground HWND is accounted for only during the closing
check; all other window classification is unchanged. The full live clean-state
guard must settle after Esc. Bounded outcomes appear in `searchHostRecoveries`;
a mismatch, input activity, changed foreground or failed dismissal stops the run.
No title, Search UIA text or foreign pixels are read. This consent changes no
Search/taskbar preference, process lifetime, registry or policy. Explorer bar
visibility required by the fixture is independent of the user's Search-item Hide
preference. Cursor parking is not added: retained obstruction receipts already
show the pointer outside the Explorer taskbar, so its causal benefit is unproven.

## Exact installed package recovery

`InstalledRecovery` is an external UIA/controller scenario. Its tested windows
belong to the canonical installed shipping `CairoDesktop.exe`; the controller
never loads a substitute application, fault extension, or shipping hook. Its
separate input and opaque capture backdrop windows are not product evidence.
The per-user installation must first be authorized for the disposable console.
`allowPerUserInstallation` defaults to false. `PhysicalDesktop.ps1 Run`, profile
creation and the controller all reject installation without that explicit flag.
Other scenarios reject the flag and all installed artifact fields.

Use the second retained pass from `.github/scripts/Test-Package.ps1`. Under
`artifacts/package-checks/<check-id>/pass-2/runs/<run-id>/packages`, supply these
workspace-relative review paths and their exact SHA-256 values:

| Path field | Hash field | File |
| --- | --- | --- |
| `installer` | `installerSha256` | `Plan-B-Windows-<version>-net10.0-win-x64.exe` |
| `packageManifest` | `packageManifestSha256` | `package.json` |
| `releaseManifest` | `releaseManifestSha256` | `release-manifest.json` |
| `sbom` | `sbomSha256` | `sbom.cdx.json` |
| `packageChecksums` | `packageChecksumsSha256` | `SHA256SUMS` |

All five must share that directory and appear in `files`. Set `binaries` to the
workspace-relative `publishDirectory` in the parent run's `summary.json`. Pin
its complete payload, all controller output files, the usual physical scripts,
`scripts/PhysicalInstalled.Contract.cs`, and
`Cairo Desktop/Tests/PhysicalFixtures/InstalledRecovery.Profile.json`. The latter
is `syntheticProfileManifest`. Use `scenario: "InstalledRecovery"`, the usual
reviewed machine/SID/session/source/toolchain/display/output fields, and a
per-scale `timeoutSeconds` up to 1200. `allowSearchHostRecovery` stays false.
The host build command is unchanged; point `CairoComponentBin` at that exact
retained publish directory. No installation path override is accepted.

Before mutation the controller requires absent canonical install, current-user
and machine registrations in both registry views, owned shortcut locations,
profiles, known upstream/preview import sources, application process and mutex,
and startup entry. It pre-seeds a reviewed synthetic existing profile. The
installer runs with `/S`, without shell/startup options or elevation. Package,
release, SBOM, checksums and retained publish hashes must agree with the exact
clean candidate. Both apphosts, runtime files, CLI and notices are required;
test/sample/scripting payload names, test types and scripting references are
rejected. Normal OS application discovery inside the shipping application is
permitted on the authorized disposable guest. The fixture never inventories,
exports, edits, logs or captures other discovery results: it queries only the
unique synthetic `Seed Studio` row and fixed product controls. An ambiguous
match fails closed.

The scenario records real alias editing to `Installed Studio`, backup bytes,
live/startup malformed TOML behavior, missing optional widget rejection through
both offline CLI and the production reload endpoint, usable retained menu,
explicit `/recovery=true`, repair and normal retry, normal exit, uninstall, and
byte-for-byte profile retention. CLI rejection requires the expected diagnostic,
not a transport error. Recovery images include the complete static explanation
and both real controls. UIA records actual queried IDs, roles, allowed names,
enabled/offscreen/focus state, bounds and owning PID. Captures contain only
verified owned crops over an opaque controller backdrop; all existing hit-test,
DPI, composition, foreground, taskbar and privacy guards remain mandatory.
Required evidence includes `installed-recovery-{Low,High}.png` and `.uia.json`,
installed menu images, the synthetic alias row and the component report.

Known UIA queries deduplicate equal runtime identities exposed through both bar
and popup roots, then require exactly one visible identity. Distinct visible
controls still fail closed. Only the exact synthetic alias row may be retrieved
offscreen for scrolling. Bounded query diagnostics publish local ordinals,
requested safe IDs/names, roles, state and geometry even for unique queries,
rather than native runtime IDs or unrelated discovery results. A failed wait
also retains its final filtered query. Keyboard focus uses the live, visible,
same-session logical native owner; a merged popup peer may extend outside that
owner. Capture separately requires containment and, for a physical popup,
the same filtered runtime identity. Bounded owner diagnostics record owned
window dimensions and center-hit ownership without foreign names or handles.
All existing pixel/capture guards still apply. Programs waits for expansion
and category selection, resolves the label within its category control to
exclude the duplicate Quick Launch entry, and captures the verified logical
bar after collapse.

Alias discovery may append a custom synthetic alias after the internally
discovered applications, beyond the realized ListBox viewport. The controller
queries only its exact initial or edited synthetic caption, then scrolls that
owned list to the bottom first. If absent it checks the top and at most 64
further pages, failing closed at exhaustion or a guard failure. It never reads
unmatched row names or row counts. The same search runs after the owned alias
file is saved and the editor settles. Confirmation and Apply use the outer
Settings scroll viewport; the final synthetic row must fit every scroll
ancestor. Before and after capture, UIA point probes must resolve within that
row as well as passing the existing native pixel guards. Diagnostics contain
only the requested synthetic caption, bounded search progress and owned scroll
geometry/state.

The shipping alias list disables horizontal scrolling and stretches each
container's content so wrapped captions and previews measure within the visible
width. `SyntheticAliasRowsFitViewportAtBothAcceptanceScales` measures the actual
production ListBox XAML and row template offscreen with long synthetic labels,
two layout/text scales, control bounds and rendered glyph clipping checks.
It is a layout regression, separate from the installed process and physical DPI
evidence. The installed scenario continues to require the complete synthetic
row inside all visible viewports; its crop guards are unchanged.

Installed captures run full desktop admission immediately before creating the
controller's owned backdrop and after disposing it, including failure paths.
During that lifetime, the shipping surface, backdrop, identity, native pixel
probes and synthetic UIA crop are checked directly before and after the bitmap.
Full desktop enumeration is not called from that protected crop callback: the
ordinary admission correctly treats an additional controller HWND as unrelated.
Disposal and post-disposal admission failures are recorded independently from
the primary capture failure. Capture stages and bounded failed admission flags
remain in the component report. Hidden UIA bounds serialize as null when empty;
hidden names/help are omitted, while visible nodes retain exact synthetic-name
and finite-geometry checks.

Installed exit, prelaunch and startup admission observe four continuously clean
seconds before proceeding. Exit/prelaunch use the stopped-actor console reader;
startup uses the pinned live actor and also waits for its visible native window.
The authorized owned profile remains present during these checks. A narrowly
verified Explorer taskbar popup may reset the quiet streak and be observed
without UIA, input or capture: exact class/style/geometry, canonical Explorer
owner in the reviewed session and same PID as the taskbar, with no other blocker
except the existing verified closed-settings pair. It never counts as clean or
becomes an exclusion. Every other blocker fails closed. Observation is bounded
to 30 seconds, or 45 seconds for healthy startup; onset/disappearance and complete
clean admission are recorded with safe native state and timestamps. All later
live, action and capture guards remain unchanged.

The controller snapshots its effective DPI context before overriding it. Cleanup
restores that verified predefined context and checks the actual resulting mode,
rather than treating the setter's opaque restoration token as the initial
measurement. Reports retain safe effective/token mode comparisons; a mismatch
still fails cleanup. This affects only the test controller's own thread and does
not change the shipping application or system display preferences.

The controller measures display data separately from its lightweight identity
read before enforcing the target; an identity-only observation cannot satisfy a
display guard. Installer launch is marked attempted only after preflight and
immediately before the native process-start boundary. An earlier failure may
remove only the exact owned seed and marker, after fresh install/registry/
shortcut/autoimport absence and stopped-process/mutex checks. A native start
attempt or ownership/content mismatch requires the existing guarded recovery.
All awaits and final cleanup run on the controller's owning dispatcher, which
actually finishes shutdown before DPI restoration. Reports retain the original
failure separately from dispatcher, DPI and other cleanup failures.

Shipping and harness source revisions must match. Reusing an earlier package
with a later harness would require a separately designed revision guard and
review contract; this runner provides no overlay bypass. Repackage each reviewed
candidate and retain its exact package hashes.

Cleanup verifies marker identity, stopped writers, complete known contents,
unchanged shipping hashes, registry/shortcut ownership and shell/startup values
before invoking the owned uninstaller. It hashes retained profile bytes before
and after uninstall, then removes only verified synthetic files and empty known
directories. Unknown contents, ownership drift, a partial unverified install or
a hard-killed controller leave state with a failure receipt for separately
reviewed recovery. No recursive deletion, arbitrary app termination, general
window dismissal, default-shell/startup change or personal-data removal is
permitted. Wrapper timeout requests cooperative abort before stopping its own
controller; it never blindly removes installed state.

`scripts/New-DesktopAcceptanceIndex.ps1 -EvidenceManifest <private.json>
-OutputFile <fresh-index.json>` creates the review evidence index without
running a test or granting permission. Its schema-1 input supplies exact
`candidate` (`head`, `tree`, `start`, `originalBase`), `checks`, `requirements`
and `limitations`. Each check has a unique `id`, `head`, exact `command` array,
`cwd`, original `observedAt`, `exit`, `executed`, `failed`, `skipped`, `total`,
`unknownReason` (null when known), `limitations`, and `evidence` references
(`path`, `sha256`, `locator`). Timestamps require an explicit UTC `Z` or offset;
the index preserves the instant and writes UTC round-trip values independently
of the current culture, including values materialized as dates by JSON parsing.
Counts describe the referenced test/assertion
report; unknown values require a reason. Each requirement maps `id` to check
IDs and limitations. Required IDs are `verify`, `workflow-contracts`,
`package-x64-twice`, `package-clean-provenance`, `package-notices-sbom-cli`,
`package-no-test-hooks-scripting`, `installed-Low`, `installed-High`,
`recovery-Low`, `recovery-High`, `alias-edit`, `damaged-config`, `missing-widget`,
and `exit-uninstall-retention`. Include explicit visual inspection and actual
physical restoration receipts in the corresponding checks. Evidence hashes are
verified and historical candidate checks stay supporting evidence. Missing,
unknown-count, zero-execution or skipped checks remain `needs-evidence`. A nonzero
exit or known positive failure count independently records `failed`, even when
the other value or remaining counts are unknown. Preserve all earlier failed
runs and unresolved limitations in the input; the index is navigation rather
than an acceptance decision. Sign-in/default-shell, natural crash-triggered
recovery and real docking remain outside this installed scenario.

Malformed live reload retains the already applied alias. A malformed file at
new-process startup rejects the whole candidate atomically, so the synthetic
menu entry uses its safe executable stem while the alias file remains intact;
repair restores the saved alias on the next normal launch. These are separate
expectations, not a claim that rejected aliases remain applied across restarts.

The installed scenario has a separate, opt-in tooltip hover route during
stopped-actor exit and prelaunch waits only. It requires both
`allowTaskbarTooltipHoverRecovery` and `allowPerUserInstallation`, a reverified
complete owned synthetic profile, unchanged registrations, and no live product
process. The existing profile-absence recovery route retains its original guard.
The installed route pins the same exact Explorer popup/taskbar geometry and
foreground, requires idle keys and an empty native taskbar pane proven by UIA
without reading names or text, and allows at most three pointer-only attempts.
It restores the original cursor in `finally`, records bounded outcomes and
restoration failures, and requires a fresh complete four-second clean streak.
It cannot run during startup, product UI actions/capture, or final profile-absent
cleanup; unexpected windows still fail closed. No taskbar preference is changed.

After the bounded hover dwell, the installed controller checks only the reviewed
console, pinned Explorer taskbar ownership/geometry and foreground, cursor target,
and empty UIA pane. Popup departure is expected. It returns the cursor immediately
in `finally` on success or the first failed held proof; it performs no popup replan,
profile content reads, full desktop enumeration or additional wait while held. Safe held
proofs and return timing are recorded after the return attempt. Only afterward does
it reverify the owned profile and classify a fresh full desktop. An exact transient
remains blocked, unrelated windows stop the run, and another attempt requires the
full original pre-move plan again. Four fresh clean seconds are still required.
