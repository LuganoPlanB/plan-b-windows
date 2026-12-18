# Windows builds and tests

## Current test discovery

Both test projects reference the production CairoDesktop.Common assembly and
inherit its ManagedShell dependency (0.0.379). The solution includes both suites.
Run the same PowerShell 7 entry point as CI from the repository root:

```powershell
./build.ps1 -Target Verify
```

The entry point requires successful execution and a fresh TRX with the expected
minimum count, no failures and no skips. Each invocation uses a unique result
directory. The folder suite preserves the ten cases listed below. The common
suite checks command-line parsing against production code. Active SDK projects
share `net10.0-windows` through `CairoTargetFrameworks` in
Directory.Build.props. The Cairo Explorer prototype is excluded from the supported solution.
.NET Framework and .NET 6 targets are retired.

global.json selects the .NET 10.0.4xx SDK feature band, starting at 10.0.401,
and accepts the latest installed patch in that band (`latestPatch`), without
prerelease SDKs. CI test setup reads the same file. The measured local SDK is
10.0.401. Active projects require no .NET Framework targeting packs.

## Build entry point

Packaging uses NSIS **3.10** (the Windows 2022 hosted runner toolchain),
PowerShell 7 and the pinned .NET SDK. The compiler version must match exactly;
the build never downloads or installs a compiler. NSIS 3.13 from the historical
operator machine is outside this package pin. Supply an explicit path when
NSIS is absent from PATH and the standard Program Files (x86) location:

```powershell
./build.ps1 -Target Package -Profile x64 -NsisPath 'C:/Program Files (x86)/NSIS/makensis.exe'
./.github/scripts/Test-Package.ps1 -ArtifactsDirectory artifacts/package-checks
```

Package performs locked publishing into a new per-run directory and compiles
only that directory, ignoring the previous fixed publish tree. It inventories
and hashes all inputs, rejects reparse points, malformed PE files, native x86
and 32-bit managed assemblies, and requires an AMD64 apphost and .NET 10
runtime configuration. Architecture-neutral managed IL is permitted.
The published assembly's four-part file version is passed to NSIS with input
and output paths as command-line defines; tracked installer sources are never
rewritten. The unsigned installer is named
`CairoShell.Dev-<version>-net10.0-win-x64.exe` under the run's `packages/`
directory, alongside `package.json` and `nsis.log`. The package check publishes
twice, seeds stale files, checks version resources, architecture inventory,
missing tooling and unchanged source. It never installs or launches the product.
Compiler warnings fail packaging. The installer version resources include the
development product name, description, file/product version and original Cairo
Development Team copyright attribution. Existing Norwegian translations are
registered as their own installer language.

Portable PDBs emitted by the self-contained Development profile are intended
package inputs for crash and diagnostic source mapping. Package preserves them
and records their hashes; these unsigned development packages are for isolated
testing and are not a public release profile. The package check explicitly
requires the application's PDB to prevent accidental loss of diagnostics.

## Per-user installer ownership

The Development installer runs without requesting elevation and installs only
under `%LOCALAPPDATA%/Programs/CairoShell.Dev`, separately from the user's
settings/data directories. `/D` cannot redirect this destination. Registration
and uninstall records use HKCU. An installer or uninstaller running under a
different account from the local interactive session refuses before mutation;
the guard uses the Windows session account SID even when Explorer is absent.
An elevated token for the same interactive account is allowed. Existing
machine-wide installations are not adopted or removed.

Shell replacement and startup registration are optional. Silent installs use
`/SHELL` or `/STARTUP` to opt in; shell replacement suppresses duplicate fork
startup registration. Values and longer options such as `/SHELL=0` or
`/STARTUPextra` do not opt in. A silent install or uninstall worker refuses a
running fork with exit 1618, without prompting. The first acquisition records absence or the exact prior
string and type. Repeated upgrades retain that snapshot and respect later user
changes. Uninstall restores only an exactly matching fork-owned string.
Unsupported or oversized values are left unchanged, and failed ownership
backup/restoration retains recovery state and reports failure. Missing live
values and user changes are distinguished from unreadable state; invalid saved
metadata or indeterminate reads stop removal with exit 5, retaining the app and
recovery metadata so removal can be retried after repair. Cleanup removes only
known installer registry values and leaves unrelated fork-key values intact.

The package generates a file allowlist and rejects unowned destination-file
collisions and reparse points. Uninstall deletes those files and only empty
directories, retaining unrelated files and user data. A pre-existing Start menu
shortcut is left alone; a created shortcut is removed only if its bytes still
match the installer's reference. Generated `PackageFiles.nsh` is package evidence.
The guarded hosted installer scenarios exercise real installation, repeated
upgrade, cancellation and removal at both scales. A usable existing desktop
after removal is observed separately from reboot/logon, which is not performed
on the job's own session and remains unverified without an independent fixture.

Use PowerShell 7 on Windows with the SDK selected by global.json. No shell
installation or guest session is needed to compile and run deterministic tests.
Run commands from the repository root (paths containing spaces are supported):

```powershell
./build.ps1 -Target Restore                  # locked matrix and both suites
./build.ps1 -Target Build                    # the Release x64 production configuration
./build.ps1 -Target Build -Profile x64       # one production configuration
./build.ps1 -Target Test                     # both suites on .NET 10
./build.ps1 -Target Verify                   # full matrix, analyzers and tests
./build.ps1 -Target Publish -Profile x64     # one local NSIS input tree
./.github/scripts/Test-Build.ps1              # isolated negative fixtures
./.github/scripts/Test-RuntimeMatrix.ps1      # shipping targets and lock fixtures
```

Build, Test and Publish restore their exact inputs in locked mode first.
Verify rebuilds the x64 production configuration with analyzers enabled,
then compiles and executes both test projects on net10.0-windows.
Repeated runs reuse restore intermediates but still compile the production
matrix and require new TRX files. A failed native command, missing SDK, absent
TRX, zero discovery, failure or skipped case fails the script. SDK lock checking
also applies to direct dotnet commands. Only an intentional refresh may disable it.

The build contract fixture suite explicitly exits successfully only after every
case passes. This prevents an expected failing child's exit code from leaking
into PowerShell CI runners. Assertion failures still terminate unsuccessfully.

Intermediates are separated by production profile and test suite under
`artifacts/`. Each invocation creates `artifacts/runs/<unique-id>/summary.json`,
command logs and fresh per-suite/framework TRX files. The summary records exit
codes, counts and test identities. Failure evidence is retained. Override the
intermediate/evidence root with `-ArtifactsDirectory <path>` if needed.
The archived Cairo Explorer prototype is excluded from the active solution.

Test and Verify restore the pinned local ReportGenerator tool and collect
Coverlet Cobertura attachments for each suite and framework. The production
Common assembly and its real FolderView source must be present in every report.
Folder regressions must record positive FolderView line hits. Missing coverage
fails verification. Exact duplicate VSTest attachment mirrors are collapsed by
SHA256. Divergent attachments fail. Reports from both suites merge by source
within each framework into `coverage/<framework>/index.html`, `Cobertura.xml`
and `Summary.json` beneath the unique run. Coverage is measured on the single maintained target.
HTML generation runs on failures when coverage was produced, and CI uploads
the run directory including TRX, raw coverage and HTML with `always()`.
Only Cairo production assemblies are included. Test assemblies, generated
WPF markup, obj files and GeneratedCode attributed code are excluded. Authored
async and lambda code remains instrumented. This baseline covers the production
assemblies loaded by the tests. GUI and whole-shell coverage remain unmeasured.

For offline tool restore, set `CAIRO_TOOL_NUGET_CONFIG` to an existing private
NuGet config file outside the artifact directory, with trusted package sources.
Tool restore does not consume MSBuild's `RestoreSources` override. Keep private
feed configuration and credentials outside uploaded artifacts. No source config
is generated or copied by the build script.

Publish requires the x64 profile in the table below. It stages a new
tree and, after successful publication, replaces only that profile's fixed NSIS
input directory. It refuses destinations with reparse points. It does not
install, sign, package or distribute the desktop. CI runs Verify and the negative
fixtures before invoking the same Publish command for each installer input.

## Dependency locks

SDK projects share exact package declarations in `Directory.Packages.props`.
Package references keep framework conditions and private asset metadata in their
own project files. Transitive pinning is deliberately disabled: this migration
preserves the resolved dependency graph with the existing package versions.
`packages.lock.json` is tracked for every SDK project, including libraries,
because project references also participate in locked restore validation.
The runtime and platform defaults are win-x64 and x64 for all maintained SDK
projects. Plain dotnet commands and the solution use these defaults. Explicit
unsupported platforms or RIDs fail before restore or compilation. The locked
graph contains the net10.0-windows target and its win-x64 group.

The inactive Cairo Explorer prototype is excluded from the active solution and
supported build matrix. Its archived source is preserved unchanged.

From the repository root, restore the app and both test entry points:

```powershell
$projects = @(
    'Cairo Desktop/Cairo Desktop/Cairo Desktop.csproj',
    'Cairo Desktop/Tests/CairoDesktop.FolderView.Tests/CairoDesktop.FolderView.Tests.csproj',
    'Cairo Desktop/Tests/Cairo Desktop.Tests/Cairo Desktop.Tests.csproj'
)
foreach ($project in $projects) {
    dotnet restore $project --locked-mode
    if ($LASTEXITCODE -ne 0) { throw "Locked restore failed: $project" }
}
```

For an intentional dependency change, edit the central declaration and repeat
the loop with `--force-evaluate -p:RestoreLockedMode=false` replacing `--locked-mode`. Inspect every
changed lock file and compare `dotnet list <project> package --include-transitive
--no-restore --framework <framework>` for net10.0-windows.
Then repeat locked restore, tests and the x64 publish profile before accepting
the update. Do not regenerate lock files automatically when validation fails.
NuGet source and cache overrides belong in the invoking environment, never in
committed paths or lock files.

## Publish profiles

The supported installer input is Windows AMD64 (x64). Run these same publish commands
as CI from the repository root after installing the SDK in global.json:

```powershell
./build.ps1 -Target Publish -Profile x64
```

| Profile | Runtime | Architecture / RID | Publish directory under `bin/Release` |
| --- | --- | --- | --- |
| x64 | .NET 10, self-contained | x64 / win-x64 | net10.0-windows/publish-x64 |

Modern outputs require Windows releases supported by .NET 10. Windows 10
support covers specific Enterprise/LTSC releases. See Microsoft's [Windows runtime support table](https://learn.microsoft.com/en-us/dotnet/core/install/windows).
These outputs do not provide Windows 7 or 8.1 compatibility. This matrix
describes build targets. Local validation
uses Windows x64 10.0.26300. AMD64 is the only supported architecture. ARM64 is deferred to a future session. No additional Windows support
is promised.
NSIS selects the matching framework and architecture directory from this table.
All profiles retain ENABLEFIRSTRUN and Nerdbank.GitVersioning. Publishing here
only produces local files. Shell installation and release distribution are separate operations.

## Historical baseline before dependency parity

Run commands from the repository root in PowerShell. This baseline was measured
on 2026-12-16 at `cb2249f03d1c1aeb41f0d062cdd4ac2b0fe5bac2`, before
changing test dependencies or solution discovery. It does not launch or install
the Cairo desktop.

### Environment

- Windows x64, OS version 10.0.26300; .NET SDK 10.0.401, MSBuild 18.9.11.
- Installed SDKs: 9.0.318, 10.0.116 and 10.0.401. No global.json is present.
- Installed Microsoft.NETCore.App: 8.0.31, 8.0.34, 9.0.20, 9.0.23,
  10.0.12 and 10.0.16. Installed Microsoft.WindowsDesktop.App: 8.0.31,
  9.0.20, 9.0.23, 10.0.12 and 10.0.16.
- .NET 10 reference packs: Microsoft.NETCore.App.Ref and
  Microsoft.WindowsDesktop.App.Ref 10.0.12 and 10.0.16. The restored graph
  supplies Microsoft.NETFramework.ReferenceAssemblies.net48 1.0.3 for net480;
  a separate machine-wide .NET 4.8 targeting pack is unnecessary for that graph.
- Registered sources: nuget.org (`https://api.nuget.org/v3/index.json`) and
  Microsoft Visual Studio Offline Packages. The measured restores used only
  the populated local NuGet cache. A separate probe reached the
  NuGet HTTPS index with HTTP 200 using MSYS2 OpenSSL curl, while system
  Schannel curl failed with exit 35. This is client-specific connectivity
  evidence, not a successful remote dotnet restore; an earlier environment
  encountered NU1301/TLS failures.

### Historical results

The following results describe the original baseline only. Retired runtime
commands are historical records in earlier revisions. Use Verify
for the current supported matrix.

Both restores exited zero. Both discovery commands exited zero and listed ten
cases. Each test run executed ten, passed ten, failed zero and skipped zero.
Compare the full names in discovery with TRX `UnitTestResult.testName`, not just
the exit code. The expected prefix is `CairoDesktop.Tests.FolderViewTests.`:

1. `FilesAndDirectoriesAreSortedByTimeBeforeName`
2. `EqualTimestampsAreSortedByName`
3. `RefreshReadsNewTimestampsInsteadOfCachedDates`
4. `ShellRefreshResortsEvenWhenTheNameIsUnchanged(workerThread: False)`
5. `ShellRefreshResortsEvenWhenTheNameIsUnchanged(workerThread: True)`
6. `MissingFilesSortLastAndRecreatedPathsUseTheirNewTimestamp`
7. `AddedAndResetItemsContinueToReceiveTimestampUpdates`
8. `ExistingFileWatcherResortsTheViewAfterAWrite`
9. `TwoViewsOfTheSameFolderHaveIndependentSorting`
10. `NullLocationProducesAnEmptyView`

At the baseline commit, the test project linked FolderView.cs and resolved ManagedShell
0.0.358, while production uses 0.0.379. These results establish the original
baseline, before the production reference replaced the linked source and pin.
No line coverage was measured. The old solution test project
and production build matrix are outside this focused baseline check.

The original project also targets net6.0-windows. Its test command was attempted
with the same Release/no-restore options and exited one: testhost requires
Microsoft.NETCore.App 6.0.0 (x64), which is absent. That target remains unverified.
Do not install an unsupported runtime or override roll-forward to make it pass.

After changing project inputs, restore again before using `--no-restore`.
At the original baseline, the default app restore selected win-x86 through
AnyCPU. Those assets provided no evidence for an x64 build. Current projects
default to x64 and win-x64.

If a cache restore reports a missing package, retain the exact package ID and
version from its diagnostic. On a normal user account with working TLS, populate
the cache using the following commands, then repeat discovery and tests:

```powershell
dotnet restore $app --source https://api.nuget.org/v3/index.json
dotnet restore $tests --source https://api.nuget.org/v3/index.json
```

Never disable certificate validation to restore packages. No missing package was
reported in this baseline run.
