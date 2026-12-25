<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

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
dotnet build 'PlanB Desktop/Tests/PlanBDesktop.ComponentHost/PlanBDesktop.ComponentHost.csproj' `
  -c Release -f net10.0-windows -p:Platform=x64 -r win-x64 `
  -p:RestoreLockedMode=true "-p:PlanBComponentBin=$bin" --artifacts-path artifacts/physical-host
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

The account's two standard `plan-b-windows` profile directories must be absent.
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
`PlanBDesktop.FolderView.Tests.HorizontalRegionHostFocusTests`, in the existing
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

`DesktopTransitions` requires `syntheticProfileManifest`, a
workspace-relative, SHA-256-pinned entry in `files`. Use the scenario's fixed
profile JSON under `PlanB Desktop/Tests/PhysicalFixtures`. It is reviewed input,
not an existing profile snapshot. The scenario retains fresh-profile admission;
only ongoing transition scale admission accepts the matching owned profile.
The live transition wrapper consumes three ordered away/restored pairs for
default, combined and recovered layouts. All original Settings automation,
identity, desktop ownership, capture and display-restoration checks remain.
See [the scenario details](TESTING.md#real-desktop-transitions) for exact process
scope, cleanup and deferred coverage.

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
