# Check a Plan-B Windows candidate

Start with a clean checkout on Windows AMD64. Use PowerShell 7, NSIS 3.10 or newer
and the SDK in [global.json](../global.json). The only supported target is
`net10.0-windows` on `win-x64`.

Keep the revision, commands, UTC timestamps, tool versions, exit codes and
artifacts together. Leave a box unchecked if you can't verify the result.
The [recorded rehearsal](#candidate-evidence-record) predates the rebrand.

## Identify and rehearse the candidate

- [ ] Check the product name in About, the Start menu and the installer.
  Confirm that both copyright notices appear and that the package includes
  `LICENSE` and both files from `LICENSES`. Test profile import with a saved
  Programs menu from each supported source. Verify that a retry preserves edits.

- [ ] Record the source revision and confirm a clean starting checkout with
  `git rev-parse HEAD` and `git status --short --untracked-files=all`.
  For a transferred candidate, compare its complete source inventory with the
  reviewed local candidate, including intended untracked deliverables. Record
  both revisions and any differences before reusing a result.
- [ ] Run `dotnet --info`, `pwsh --version` and the selected
  `makensis.exe /VERSION`. Retain their outputs. Resolve tool paths explicitly
  when absent from PATH. Restore from trusted NuGet sources without committing
  machine-specific paths or credentials.
- [ ] Execute the following commands. Stop on any nonzero exit and retain all
  diagnostics. Each command must produce fresh results.

```powershell
./build.ps1 -Target Verify
./scripts/Sync-ApplicationIdentity.ps1 -Check
./.github/scripts/Test-Build.ps1
./.github/scripts/Test-CoveragePolicyFixtures.ps1
./.github/scripts/Test-RuntimeMatrix.ps1
./.github/scripts/Test-HostedDesktop.ps1
./.github/scripts/Test-PackageInputs.ps1
./.github/scripts/Test-ReleaseManifest.ps1
./build.ps1 -Target Package -Profile x64
./.github/scripts/Test-Package.ps1
./scripts/Measure-FolderView.ps1
```

`Test-Package.ps1` packages twice and checks clean staging, architecture,
provenance, failure contracts and unchanged source. Supply `-NsisPath` to Package
and Test-Package when required. These commands produce unsigned development
artifacts and do not install the application. The hosted-desktop contract script
uses simulated observations and does not establish real desktop behavior.

- [ ] Record named executed/passed/failed/skipped counts from both maintained
  Release suites. Inspect fresh TRX and `artifacts/runs/<run>/summary.json`.
  Require nonempty discovery, no failures or skips and successful production x64
  compilation with analyzers. A failed restore or missing report fails the gate.
- [ ] Record source-mapped line and branch coverage from merged Cobertura and
  `coverage/net10.0-windows/Summary.json` under the run. Check every registered
  `newLogic` file against `coverage-policy.json` at the unchanged 80% line floor.
  Retain raw reports and HTML. GUI and whole-shell coverage remain unmeasured.
- [ ] Compare the runtime matrix with [BUILDING](BUILDING.md#publish-profiles),
  `Directory.Build.props`, the x64 publish profile and the generated runtime
  configuration. Require only .NET 10 / win-x64 with AMD64 native inputs and
  permitted architecture-neutral managed IL. Compare both package input
  inventories, version, source revision, toolchain and hashes. Verify
  `package.json`, `release-manifest.json`, `sbom.cdx.json` and `SHA256SUMS` with
  [RELEASING](RELEASING.md). Preserve compiler logs and checks receipts.
- [ ] Retain benchmark `inputs.json`, `commands.json`, raw samples and
  `net10.0-windows.json` from `artifacts/benchmarks/runs/<run>/`. Record medians,
  p95, reader counts and order hashes for the current 1,000 and 10,000 file workload.
  A new speedup claim requires a reviewed baseline on the same machine using the
  same fixture and distinct fresh output directories. Keep earlier speed measurements
  separate from this run. Separate stable
  refresh from ingestion and cold visible loading.
  Local timing does not establish network-folder latency. See [TESTING](TESTING.md#folder-refresh-and-ingestion).
- [ ] Inspect `git diff --check`, the complete branch diff from the recorded
  comparison base, and all intended untracked files. Confirm no source mutation
  from packaging or local configuration entered the candidate.

## Inspect real disposable desktop evidence

The [desktop rehearsal](TESTING.md#hosted-component-reproduction) used
`jaromil/cairoshell` draft PR #1. That PR is closed. Its approval covered only
that test branch. A future live run needs a reviewed job and fresh authorization.
Do not run these scenarios on an operator desktop or a self-hosted runner.
Prepare reviewed production binaries and test-only fixtures, bind the job to its
immutable reviewed SHA and approved branch pair, and retain run/attempt/job IDs.
Invoke `scripts/HostedDesktop.ps1` through the guarded job with the appropriate
`-DisplayTransitions`, `-RecoveryScenarios`, `-SettingsUpdates`, `-Installer`
and component parameters documented in [TESTING](TESTING.md). The helper requires
explicit `-ReviewedSystemTest`, repository/PR/head/base arguments and reviewed
binary paths. Do not copy a command with unresolved placeholders into a live job.

The reviewed job recipe used for rehearsal run `50391343331`, attempt 1, is at
[draft source 467a5b1](https://github.com/jaromil/cairoshell/blob/467a5b184e02509e998352b7b124d01a4c695be0/.github/workflows/readiness-draft.yml).
Its source binding requires a pristine checkout of the event head, parent
`40e898dc0db4f1d81258bfec3841a802888641f6` and Git tree-list hash
`711eb165a53b740d5cde6b07acc0d19d59a184ba` after excluding that draft workflow.
These are that run's identities. A later candidate needs a new reviewed binding.
The link identifies the retained recipe and does not imply it is still active.

For each mode run a separate Low/Create job, followed by its separate High/Verify
job. The common invocation below is PowerShell in the guarded hosted job.
`$modeArguments` is the mode's argument array from the table. `REVIEWED_HEAD` is
set only after checking the event head, parent, source inventory and clean status.

```powershell
pwsh -NoProfile -NonInteractive -STA -File ./scripts/HostedDesktop.ps1 `
  -TrustedRepository jaromil/cairoshell -ReviewedHeadSha "$env:REVIEWED_HEAD" `
  -ApprovedPullRequest 1 -ApprovedHeadRef ci/readiness-windows-20261216 `
  -ApprovedBaseRef feat/sort-newest-first -ReviewedSystemTest `
  -Scale Low -Phase Create @modeArguments
```

Use `-Scale High -Phase Verify` for the second fresh job. All jobs first run
`Test-HostedDesktop.ps1` and the recipe's guarded `Test-DraftObstruction.ps1` to
identify runner overlays without choosing dialog responses or taking pictures.
The latter and `Build-DraftCandidate.ps1` / `Build-DraftComponents.ps1` are
draft-only helpers in the linked source. They are not local checkout entry points.

| Mode | Exact mode arguments | Required build inputs |
| --- | --- | --- |
| Recovery | `-RecoveryScenarios -AfterBin "$env:CAIRO_AFTER_BIN" -RecoveryFixture "$env:CAIRO_RECOVERY_FIXTURE"` | `Build-DraftCandidate.ps1` production build and locked Release x64 `CairoDesktop.RecoveryFixture` build |
| Installer | `-Installer "$env:CAIRO_INSTALLER"` | `./build.ps1 -Target Package -Profile x64 -ArtifactsDirectory artifacts/installer-input`, successful summary, existing installer with matching summary SHA256 |
| Display | `-DisplayTransitions -AfterBin "$env:CAIRO_AFTER_BIN"` | `Build-DraftCandidate.ps1` production build |
| Settings | `-SettingsUpdates -ComponentHost "$env:CAIRO_COMPONENT_HOST" -AfterBin "$env:CAIRO_AFTER_BIN"` | `Build-DraftCandidate.ps1` and component host linked against its binaries |
| Components | `-ComponentHost "$env:CAIRO_COMPONENT_HOST" -BeforeBin "$env:CAIRO_BEFORE_BIN" -ComponentLoadMode stable -IncludeCandidateCold -AfterBin "$env:CAIRO_AFTER_BIN"` | `Build-DraftComponents.ps1` reviewed before/after builds and component host linked against after binaries |

The fixture build command is
`dotnet build 'Cairo Desktop/Tests/CairoDesktop.RecoveryFixture/CairoDesktop.RecoveryFixture.csproj' -c Release -f net10.0-windows -p:Platform=x64 -r win-x64 -p:RestoreLockedMode=true --artifacts-path artifacts/recovery-fixture`.
Set `CAIRO_RECOVERY_FIXTURE` to the resulting DLL under
`artifacts/recovery-fixture/bin/CairoDesktop.RecoveryFixture/release_net10.0-windows_win-x64/`.
For the host, build
`Cairo Desktop/Tests/CairoDesktop.ComponentHost/CairoDesktop.ComponentHost.csproj`
with the same framework/platform/RID/lock arguments plus
`"-p:CairoComponentBin=$env:CAIRO_AFTER_BIN" --artifacts-path artifacts/component-host`.
Set `CAIRO_COMPONENT_HOST` to its DLL under
`artifacts/component-host/bin/CairoDesktop.ComponentHost/release_net10.0-windows_win-x64/`.
Require each output to exist, record its SHA256 and recheck clean source status.
The production-build helpers establish absolute `CAIRO_AFTER_BIN` and, for
components, `CAIRO_BEFORE_BIN` paths. Never substitute unreviewed binaries.

- [ ] Run Low/Create and High/Verify in separate fresh hosted Windows AMD64 jobs.
  Retain the isolation marker receipt showing the previous job's marker absent.
- [ ] Inspect component ordering, horizontal stacks rows, desktop layout,
  scrolling and input responsiveness. Keep cold-load and stable-component
  outcomes distinct, including any watchdog failures.
- [ ] Check normal startup, single-instance behavior, disabled update actions,
  bounded shutdown, failed relaunch and recovery controls. Confirm Explorer is
  usable after recovery and cleanup. Recovery fixture results do not prove a
  physical GPU failure was recovered.
- [ ] Check live DPI transitions and Explorer restart, expected bars per enabled
  screen, work area, accessible commands, clipping and stranded windows.
- [ ] Check installer first install, repeated upgrade, cancellation and removal,
  prior shell/startup state, later user changes, owning-user restrictions and
  preservation of unrelated sentinel files. Confirm a usable recovered desktop.
- [ ] Inspect real screenshots at both required pairs, 1366x768 with 100% display
  and text scale, and 1920x1080 with 150% display and 125% text scale. Retain
  component/scenario/resolution names, hashes, numeric receipts and cleanup
  outcomes. Failed cleanup keeps a scenario failed. Keep personal data out of
  screenshots and uploaded evidence.

## Candidate evidence record

This example records the 0.4 rehearsal. For a new candidate, start a fresh
record and fill it from the artifacts for that revision.

| Claim | Required retained result | Rehearsal status |
| --- | --- | --- |
| Clean checkout and input identity | Full revision, source inventory, clean initial status, toolchain | Hosted pristine checkout and reviewed source binding at `467a5b1`, SDK 10.0.405. Executable-input comparison matched 482 files exactly or after EOL normalization. Local documentation/CI and draft-only harness differences remain explicit. |
| Verify | Run/attempt/job IDs, commands, production build, named TRX counts, coverage reports | Run `50391343331/1`, Verify job `155470146227` succeeded. Production x64 build and 100 folder/persistence plus 61 application tests passed, zero failed/skipped. Merged line coverage 8.2%, branch 14.1%. All 15 scoped files passed the 80% floor, minimum 91.67%. |
| Package and failure contracts | Both package inventories, checks receipts, manifests and hashes | Same run. Windows guard/build/coverage/matrix contracts passed 68/12/20/8. Package checks 44, input checks 8, manifest checks 21 passed. Two manifests each inventory 581 files and 66 dependency entries. Both package schema checks passed. |
| Folder performance | Paired input identity, raw samples, medians/p95 and read counts | Same run, current seeded workload, 20 exact measurements per size. 1,000 files median 4.94005 ms, p95 7.8146 ms. 10,000 files median 54.38935 ms, p95 55.5838 ms. One metadata read per file per refresh, all measured orders checked. No new speedup claim. |
| Desktop, recovery and installer | Both scales, real screenshots, scenario receipts and cleanup | Run `50391343331/2` completed successfully with 12/12 selected jobs, combining seven successful jobs reused from attempt 1 with five fresh retries. Ten guest mode/scale receipts and 76 screenshots retained. See limitations below. |
| Complete source review | Base, candidate, tracked diff and untracked inventory | Structural scope inspection completed from `cb2249f03d1c1aeb41f0d062cdd4ac2b0fe5bac2` through local `3e2ed8af689870756100854dfb3d9a6d7dbd2358`, plus all current documentation changes and untracked deliverables. Independent review was still pending at this point. |

These recorded non-guest results belong to source
`467a5b184e02509e998352b7b124d01a4c695be0` and
[run 50391343331](https://github.com/jaromil/cairoshell/actions/runs/50391343331).
The Verify job completed on 2026-12-18 at 21:29:26 UTC. Its
`windows-draft-50391343331-1` artifact has SHA256
`1a92ddf68445b10db91813baa7371528fe22ad5bbd625bf8124e204e8717a7ac`.
It retains `runs/99eaffae86284ccdbf3f83bc22f2c570/` with summary, named TRX,
coverage and logs, `benchmarks/runs/37a0ebfe464b4f2397f38f4243a49e73/`, and
the package/input/manifest checks directories. The two package manifests bind
their source revision and hashes. Archive integrity, named test counts, measured
benchmark samples and package inventories were rechecked after retrieval.
Hosted artifact retention is seven days, so retain an authorized local copy for
later review.

Attempt 1 had runner-overlay preflight failures in recovery Low, settings Low and
display High, with blocked dependent jobs. Those failed observations remain part
of the evidence. Attempt 2 reran only failed/dependent jobs on fresh guests with
the same tested source, completing at 2026-12-18 21:41:53 UTC. Successful installer,
components, display Low, build and contract jobs retain their original attempt-1
identities and observation times. Use each receipt's actual attempt and job ID
when retrieving evidence, rather than relabeling all artifacts as attempt 2.

The final evidence covers recovery controls and restored Explorer, installer
install/upgrade/cancellation/removal and different-user rejection, live DPI and
Explorer restart, disabled update controls, and desktop/stacks ordering at both
scale pairs. All ten mode/scale receipts passed numeric and cleanup checks.
PNG hashes and dimensions were rechecked for all 76 captures, and the supervisor
inspected the images, including the recovered desktops. Realized item indices
were compared with the seeded order. Component wheel movement met its separate
five-second criterion and cold readiness met its 90-second watchdog. These
bounded criteria do not establish uniformly responsive input during refresh.

In particular, DesktopIcons stable-refresh maximum input gaps at Low/High were
**2492.51/2104.1 ms**, against paired reference **2416.79/2263.05 ms**. Preserve
these pauses separately from wheel and readiness results. Local sort benchmark
timings do not erase visible refresh latency. The guest evidence establishes
the listed functional and bounded checks, with the deferrals below still open.

Separate local Linux checks on a clean L12 checkout with spaces reported 16
workflow contracts, 68 desktop guards and 21 manifest contracts passing. See
[CI](CI.md) for the exact offline Node command and pinned action inputs. Local
build fixtures require Windows `pwsh.exe`, so their Windows result above supplies
that gate. Linux contracts do not establish WPF or desktop behavior.

ARM64, RDP, real docking, physical monitor disconnect/reconnect, reboot and fresh
interactive sign-in are deferred and **unverified**. The retired .NET 6 test host
was unavailable in the historical baseline and is not part of the maintained
matrix. Do not install it or reinterpret synthetic checks as real desktop results.
Retain unavailable scenarios explicitly alongside passing results.

## Separate public release prerequisites

The NSIS packages above remain development-only. For unsigned Inno Setup releases follow [RELEASING](RELEASING.md). Review third-party licenses and the
source of native binaries. For signed releases, approve the update channel, signing provider and credentials.
Apply trusted Authenticode verification and regenerate final hashes after signing,
then rerun the gates on that exact revision. Preserve rollback evidence and the
isolated user profiles described in [RECOVERY](RECOVERY.md) and
[development-profile](development-profile.md).

The rehearsal above used the 0.4 line. The fork switched to the 1.0 development
line after independent whole-branch acceptance. Verify each new candidate
separately. This checklist grants no merge, tag, publication, WinGet submission,
signing, remote change or upstream synchronization authority.
