# Technical names and retained provenance

Owned source uses `PlanBDesktop` namespaces and assemblies under `PlanB Desktop`.
The GUI command is `PlanBDesktop.exe`. Product branding remains **Plan-B Windows**;
application identity, mutex/startup registration and profile roots remain
`PlanB.Windows`. Rebuild extensions and update custom XAML assembly/resource
references before loading them. Stable declarative action IDs remain unchanged;
the internal command names listed in [commands](commands.md) use the new names.

The detached Explorer prototype was absent from the solution and all external
build/runtime consumers. Its 21 source/resource files were removed. The unused
lettered splash artwork and the welcome screenshot showing the retired desktop
overlay were removed too. Surviving inherited icons contain no former product
wording; their source artwork and attribution remain intact.

The following retained material describes external or historical identities,
rather than a current runtime alias:

| Location | Reason |
| --- | --- |
| `LICENSE`, `Installer/License.txt`, executable/installer copyright metadata | Verbatim upstream legal attribution. |
| `PlanBDesktop.Common/Localization/Language.cs` under the source root | Verbatim localized About credits for the inherited work. |
| Released-profile fixture `settings.json`, `options.json` and README | Byte-pinned v0.1.0 serializer data and explicit one-time operator selections. |
| `DesktopRetirementProfileTests.cs` | Historical serialized keys used to prove removed preferences remain inactive. |
| [Profile migration](development-profile.md) | Explicit source filenames and field selections; no embedded runtime map. |
| Standalone `PlanBDesktop.DesktopBaselineHost/Program.cs` | One explicit original assembly-prefix datum for loading reviewed v0.1.0 binaries outside the shipping app. The shared comparison workload receives that datum only from this isolated host. |
| [Original build results](build-baseline.md), historical table in [testing](TESTING.md), recorded evidence in [candidate checklist](CANDIDATE-CHECKLIST.md) | Original measured identities and external run/commit references remain accurate. |
| `scripts/HostedInstaller.psm1`, `scripts/HostedInstaller.Alternate.ps1` | Exact approved external repository identity in existing authorization guards. |
| `Installer/UpgradeInputs/v0.1.0.release-manifest.json` | Verbatim published v0.1.0 manifest, SHA256 `78501107d27a2bcc983c0a509ea962936de95ff715853ee191876b0f48bad96c`. Each original path and digest identifies an authenticated released file for bounded validation, backup, recovery and stale payload removal. The generated installer catalog carries this historical ownership data; it creates no legacy executable or identifier alias. |

No old assembly, executable, namespace or XML-filename alias is shipped. The
profile importer validates only explicitly selected files and retains originals.

## Release metadata compatibility delta

Owned SBOM license-file property names now use the `planb:` vendor prefix. The
license filenames, SHA256 algorithm and digest meaning are unchanged; producers
and validation consumers change together. Consumers of the former vendor
property names must update their lookups. No duplicate legacy property is emitted.
This is an explicit metadata compatibility delta for the release-parity gate.
Manifest schema versions, artifact names, version calculation, signing decisions,
manual publication and release/WinGet workflow policies retain their contracts.
