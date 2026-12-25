# Build Plan-B Windows

## Build and run on Windows 11

Use an AMD64 (x64) PC with Git, PowerShell 7 and a stable .NET SDK in the
10.0.4xx band. [global.json](../global.json) selects the latest installed patch
starting at 10.0.401. You can check it with `dotnet --version` from the repository
root. You only need NSIS if you're building an installer.

Close any earlier desktop version first. From the repository root in PowerShell,
build a self-contained copy and open its folder.

```powershell
./build.ps1 -Target Publish -Profile x64
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
Set-Location '.\PlanB Desktop\PlanB Desktop\bin\Release\net10.0-windows\publish-x64'
```

If an earlier version starts at sign-in, turn that option off in the old version
before enabling it here. The installer uses a separate directory and leaves
earlier installations in place.

If you want your [old menu and settings](development-profile.md), import them
now. Otherwise the app starts with a fresh profile. Leave Explorer running
and start Plan-B Windows from this folder.

```powershell
.\PlanBDesktop.exe
```

The companion executable is `PlanBDesktop.exe`. This command runs the app without
registering a replacement shell. Choose **Exit Plan-B Windows** in the menu
to quit. Keep the whole publish folder together. If you lose the taskbar,
[restore Explorer](RECOVERY.md).

The folder also includes the [Plan-B configuration CLI](desktop-cli.md),
`PlanB.Cli.exe`, for offline validation, selected portable export and explicit
alias suggestions. It writes console output without starting a desktop.

## Publish profiles

| Profile | Runtime | Architecture / RID | Publish directory under `bin/Release` |
| --- | --- | --- | --- |
| x64 | .NET 10, self-contained | x64 / win-x64 | net10.0-windows/publish-x64 |

Use a [Windows release supported by .NET 10](https://learn.microsoft.com/en-us/dotnet/core/install/windows).
Only certain Windows 10 Enterprise and LTSC releases qualify. Windows 7, 8.1,
x86 and ARM64 are outside the build matrix. The solution excludes the old
Explorer prototype. The x64 profile enables `ENABLEFIRSTRUN` and uses
Nerdbank.GitVersioning.

## Build entry point

Run these commands from the repository root. Tests use the production
`PlanBDesktop.Common` assembly and its ManagedShell dependency.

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
project and require new TRX files. A failed native command, missing SDK, absent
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
The report counts production assemblies only. Test assemblies, generated
WPF markup, obj files and GeneratedCode attributed code are excluded. Authored
async and lambda code remains instrumented. This baseline covers the production
assemblies loaded by the tests. GUI and whole-shell coverage remain unmeasured.

For offline tool restore, set `PLANB_TOOL_NUGET_CONFIG` to an existing private
NuGet config file outside the artifact directory, with trusted package sources.
Tool restore does not consume MSBuild's `RestoreSources` override. Keep private
feed configuration and credentials outside uploaded artifacts. No source config
is generated or copied by the build script.

Publish requires the x64 profile in the table below. It stages a new
tree and, after successful publication, replaces only that profile's fixed NSIS
input directory. It refuses destinations with reparse points. It does not
install, sign, package or distribute the desktop. CI runs Verify and checks the failure cases before packaging.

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

From the repository root, restore the app and both test entry points:

```powershell
$projects = @(
    'PlanB Desktop/PlanB Desktop/PlanB Desktop.csproj',
    'PlanB Desktop/Tests/PlanBDesktop.FolderView.Tests/PlanBDesktop.FolderView.Tests.csproj',
    'PlanB Desktop/Tests/PlanB Desktop.Tests/PlanB Desktop.Tests.csproj'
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

## Build an unsigned installer

Use NSIS **3.10 or newer** on Windows. The build checks the compiler version and won't
install it for you. If PowerShell can't find it on PATH or in the usual Program
Files (x86) folder, pass the path explicitly.

```powershell
./build.ps1 -Target Package -Profile x64 -NsisPath 'C:/Program Files (x86)/NSIS/makensis.exe'
./.github/scripts/Test-Package.ps1 -ArtifactsDirectory artifacts/package-checks
```

Each package run starts with an empty staging directory. It checks hashes,
runtime configuration and PE headers before compiling. The apphost must be
AMD64. Architecture-neutral managed IL is fine. Reparse points, malformed PE
files, 32-bit binaries and compiler warnings fail the build.

Look in the run's `packages/` folder for `Plan-B-Windows-<version>-net10.0-win-x64.exe`,
`package.json` and `nsis.log`. NSIS reads the four-part version from the published
assembly. The package includes portable PDBs for diagnostics, the license notice
and both license texts. The installer supports English, French, Slovenian and
Norwegian.

The package test builds twice and checks for stale files, changed sources,
missing tools, incorrect version information and missing notices. It never
launches the desktop. See [Packaging and rollback](RELEASING.md) for the
manifest and checksum checks.

## Per-user installer ownership

The installer runs as the current user. It puts the app in
`%LOCALAPPDATA%\Programs\PlanB.Windows` and keeps [your profile](development-profile.md)
in separate folders. `/D` cannot redirect this destination. Registration
and uninstall records use HKCU. An installer or uninstaller running under a
different account from the local interactive session refuses before mutation;
the guard uses the Windows session account SID even when Explorer is absent.
An elevated token for the same interactive account is allowed. Existing
machine-wide installations are not adopted or removed.

Explorer remains responsible for sign-in. Setup has no replacement-shell choice
and never writes Winlogon `Shell`; old `/SHELL` arguments have no effect.
Optional per-user startup uses `/STARTUP` for silent setup. Values and longer
options such as `/STARTUP=0` or `/STARTUPextra` do not opt in.
Before upgrading an old NSIS preview, complete its
[login recovery](RECOVERY.md#remove-a-preview-shell-registration-before-upgrading).
Setup and removal refuse while legacy shell ownership metadata remains, while
the current shell command references the installed binary (including stale,
quoted, compound, environment-variable and short-path spellings), or while
the registration cannot be read safely. They preserve the old binary and
uninstaller for recovery and never guess a replacement for a user registration.
If Plan-B Windows is running, silent setup
or removal exits with code 1618. The first acquisition records absence or the exact prior
string and type. Upgrades keep that snapshot and respect later user
changes. Uninstall restores only a value that still matches what it wrote.
Unsupported or oversized values are left unchanged, and failed ownership
backup/restoration retains recovery state and reports failure. Missing live
values and user changes are distinguished from unreadable state; invalid saved
metadata or indeterminate reads stop removal with exit 5, retaining the app and
recovery metadata so removal can be retried after repair. Cleanup removes only
known installer registry values and leaves unrelated registry values intact.

The package generates a file allowlist and rejects unowned destination-file
collisions and reparse points. Uninstall deletes those files and only empty
directories, retaining unrelated files and user data. A pre-existing Start menu
shortcut is left alone; a created shortcut is removed only if its bytes still
match the installer's reference. Generated `PackageFiles.nsh` is package evidence.
The guarded hosted installer scenarios exercise real installation, repeated
upgrade, cancellation and removal at both scales. A usable existing desktop
after removal is observed separately from reboot/logon, which is not performed
on the job's own session and remains unverified without an independent fixture.

## Earlier builds

The [original build results](build-baseline.md) document test discovery and
dependencies before the switch to .NET 10. Those measurements apply only to
the recorded revision.
