# Original build and test results

For current builds, follow [Build and run](BUILDING.md). These notes record
the checkout on 2026-12-16 at `cb2249f03d1c1aeb41f0d062cdd4ac2b0fe5bac2`, before
the test dependencies and solution changed. These checks ran without launching
or installing the desktop.

## Environment

- Windows x64, OS version 10.0.26300; .NET SDK 10.0.401, MSBuild 18.9.11.
- Installed SDKs: 9.0.318, 10.0.116 and 10.0.401. The checkout had no global.json.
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

## Historical results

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
the cache from the repository root, then repeat test discovery.

```powershell
dotnet restore 'Cairo Desktop/Cairo Desktop/Cairo Desktop.csproj' --source https://api.nuget.org/v3/index.json
dotnet restore 'Cairo Desktop/Tests/CairoDesktop.FolderView.Tests/CairoDesktop.FolderView.Tests.csproj' --source https://api.nuget.org/v3/index.json
```

Never disable certificate validation to restore packages. No missing package was
reported in this baseline run.
