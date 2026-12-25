<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# External widget source API 1

Trusted in-process code has full user privileges. Review code and dependencies
before copying a DLL. There is no sandbox, download or installation service.
The contract is source compatible for API 1; rebuild against the host's public
`PlanBDesktop.Application` assembly and .NET 10 Windows x64 when updating.
Private Infrastructure, MenuBar, Taskbar and executable types are unsupported.

Implement `IExternalWidget`, export it using MEF `Export(typeof(IExternalWidget))`
and integer `ExportMetadata("ApiVersion", 1)`. Missing/unsupported versions are
rejected before constructing the export. Use a unique `external-` ID. API 1
supports `MenuBar`, `PerMonitor`, and no required host-private services.
`WidgetDescriptor` defines settings (bool, int, string), defaults and minimum
size. The host validates settings before `Create`/`Update`. `WidgetContext`
contains stable bar/monitor identity and immutable validated settings.

A definition must acquire no timers, subscriptions or native resources. Return
a fresh instance with a fresh unparented WPF FrameworkElement for every Create.
Acquire resources in OnAttach and release them in OnDetach/OnDispose, including
partial startup. Attach, update, detach and disposal occur on the host UI thread;
cleanup is idempotent and a failure cannot prevent other widgets being cleaned.
Factories that throw before returning must free their own partial allocations.
Do not block the UI thread. The host owns the returned instance and view.

Build the public-only developer sample separately from the solution:

```powershell
dotnet build samples/TrustedWidget/TrustedWidget.csproj -c Release
```

The sample is not a solution project and has no production project reference.
Tests build it and copy only its DLL into an isolated test-output directory,
including when Verify selects an artifacts path. Publish and installer inputs
exclude the sample.
Its `widget.json` is data-only authoring metadata, readable without loading code;
it is never an execution directive. Offline `widgets list` continues to list
the shipped catalog without loading external DLLs. To inspect an explicit
sidecar, including its setting types/defaults, run:

```powershell
PlanB.Cli.exe widgets list --metadata C:\ReviewedWidget\widget.json --json
```

This command reads only the bounded JSON sidecar and never inspects adjacent
DLLs. It works without the sample DLL, a desktop instance or execution opt-in.
The leaf must be exactly `widget.json`; devices, alternate streams, redirects,
unknown fields and path/URI defaults are rejected. A sidecar cannot grant trust.

To activate reviewed code, manually copy only `PlanB.SampleWidget.dll` into
`%LOCALAPPDATA%/plan-b-windows/Extensions/TrustedWidgets`, then explicitly launch
`PlanBDesktop.exe /trustedwidgets=true`. The host also recognizes
the local `Extensions/TrustedWidgets` directory beside its executable. It never
recurses from the legacy extension directory into this directory. The old
top-level extension discovery and registration contract remains unchanged.
Do not copy host framework assemblies or the whole sample output folder.

The launch argument grants execution for this process only. Desktop/profile
configuration, a shared profile, a DLL or sidecar alone cannot opt in.
The profile's `compatibility` menu-bar slot controls presentation independently:
removing it hides external/legacy widgets but does not revoke execution trust.
API 1 supplies schema defaults. To override them, place this independent
data-only file at
`%LOCALAPPDATA%/plan-b-windows/Extensions/TrustedWidgets/config/desktop.toml`:

```toml
schema = 1
[widget.external-sample]
enabled = true
label = "Lugano"
offset-minutes = 60
format = "HH:mm:ss"
```

The sample is a local UTC-offset clock; it does not fetch external data or
implement daylight-saving zone rules. Offsets range from -840 to 840 minutes;
formats are `HH:mm` or `HH:mm:ss`. Each instance owns and stops its timer.
The TOML file uses the host's bounded grammar and safe local-file reader. Its
scope is separate from the shared desktop profile. Unknown IDs, wrong types
and invalid files leave the previous validated snapshot intact without writes.
Omitting/removing the file restores schema defaults. `enabled = false` removes
the view but does not revoke execution trust. Exit and restart the desktop to
apply file changes; `config reload` retains its existing shared-profile scope.
The component authoring harness also exercises explicit settings application
and live refresh through the same production validator and widget host.

With several menu bars on one monitor, the first compatible host
owns the external instance; later bars retain their built-ins without duplicating
that instance. Omit the launch argument to disable discovery, remove the DLL
after exiting to uninstall, and restart to enable again. `/recovery=true`
always bypasses external discovery, even with the trust argument present.

Initialization/version/assembly diagnostics are recorded by lifecycle recovery
without echoing plugin exception text. Incompatible/failing code is isolated
from built-in bars. View initialization and cleanup failures use the existing
widget registry diagnostic sink, deduplicated and bounded to 64 messages for
the session. Use recovery mode to remove a broken DLL.

The guarded physical `WidgetSdkSample` scenario requires independently reviewed
sample DLL/sidecar bytes in the component host's isolated `sdk-sample` folder.
It lists metadata before loading code, checks opt-out/recovery, applies settings,
disables/re-enables and removes views twice, observes timer ticks stop, restarts
Explorer in the approved test session, and preserves synthetic profile bytes.
It captures `widget-sdk-sample-{Low,High}.png` with matching UIA, plus restart
captures. It uses production discovery, settings validation, menu hosting and
the horizontal layout surface; it makes no installer or fresh-guest claim.
