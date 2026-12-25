<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Command registration and invocation

`ICommandService.Start` resolves `IPlanBCommand` registrations from the host
after extensions and services are configured. Constructors may depend on the
command service. They are not resolved in its constructor. Start publishes one
ordered, read-only snapshot. A repeated Start does not resolve transient commands
again or refresh that snapshot. Register extensions before Start. This contract
does not provide runtime plugin loading.

Identifiers are ordinal and case-sensitive, with 1–128 ASCII letters, digits,
dots, underscores or hyphens. No trimming, translation or case folding occurs.
Missing metadata, invalid IDs, duplicate IDs, duplicate aliases and conflicting
aliases reject the entire registration, including all its aliases. For extension
IDs the first valid registration wins. The built-in alias names below are reserved
as primary IDs. Extension aliases cannot claim either side of the built-in map,
even when the extension registers first. Duplicate canonical registrations keep
the existing first-valid-registration rule.

The optional `IPlanBCommandAliases` interface on metadata declares additional
aliases. Both aliases and the original metadata reference are read at admission.
Changing a plugin's identifier, alias collection or returned metadata afterward
cannot change dispatch or the advertised identifier. Labels, descriptions,
parameters, availability, `INotifyPropertyChanged` subscriptions and the shell
item/folder command marker methods still use the admitted metadata object.
Enumeration contains one descriptor per accepted registration, in registration
order. Aliases do not produce duplicate menu entries.

All entry points use that accepted index. An unknown, rejected or unavailable
action does not execute or emit `CommandInvoked`. A completed execution emits
the published descriptor, original parameter array and result exactly once,
including a false result. Exceptions return false. As before, a subscriber
exception also makes InvokeCommand return false after execution. Diagnostics do
not include caller IDs, parameters or exception text. Disposal clears the active
index and event subscribers and permanently revokes invocation. The host DI
provider owns command disposal. Retained metadata snapshots are not capabilities.

These aliases only select registered commands. They grant no configurable
exposure, target authorization, confirmation bypass or elevation. Existing
caller IDs and MainMenuLayout order remain unchanged.

| Alias | Existing canonical ID |
| --- | --- |
| `shell.about` | `AboutPlanB` |
| `shell.check-for-updates` | `CheckForUpdates` |
| `shell.exit` | `ExitPlanB` |
| `shell.hibernate` | `Hibernate` |
| `shell.lock` | `Lock` |
| `shell.log-off` | `LogOff` |
| `shell.open-app-grabber` | `OpenAppGrabber` |
| `shell.open-settings` | `OpenPlanBSettings` |
| `shell.open-control-panel` | `OpenControlPanel` |
| `shell.open-windows-settings` | `OpenWindowsSettings` |
| `shell.restart` | `Restart` |
| `shell.show-file-properties` | `ShowFileProperties` |
| `shell.show-run-dialog` | `ShowRunDialog` |
| `shell.shut-down` | `ShutDown` |
| `shell.sleep` | `Sleep` |
| `shell.start-task-manager` | `StartTaskManager` |
| `shell.open-location` | `OpenLocation` |
| `shell.open-location-in-window` | `OpenLocationInWindow` |
| `shell.add-stack` | `AddStack` |
| `shell.remove-stack` | `RemoveStack` |
| `shell.copy-file` | `CopyFile` |
| `shell.delete-file` | `DeleteFile` |
| `shell.open-file` | `OpenFile` |
| `shell.open-date-time-control-panel` | `OpenDateTimeControlPanel` |
| `shell.open-display-control-panel` | `OpenDisplayControlPanel` |
| `shell.open-personalize-control-panel` | `OpenPersonalizeControlPanel` |
| `shell.open-programs-control-panel` | `OpenProgramsControlPanel` |
| `shell.task-view` | `TaskView` |
| `shell.add-to-programs` | `AddToPrograms` |
| `shell.add-to-quick-launch` | `AddToQuickLaunch` |
| `shell.toggle-menu` | `TogglePlanBMenu` |
| `shell.toggle-programs-menu` | `ToggleProgramsMenu` |
| `shell.toggle-calendar` | `ToggleCalendar` |
| `shell.toggle-search` | `ToggleSearch` |

## Configurable actions

`IConfigurableActionService` is a separate typed entry point. Its initial shell
actions are `shell.about`, `shell.open-settings`, `shell.shut-down`,
`shell.restart` and `shell.log-off`. The settings action accepts no arguments and
opens the default Settings view. Explicit arguments are rejected. The three
destructive actions dispatch their original confirmation handlers. No serialized
flag skips confirmation.
Other registered commands, including file actions and Exit, remain internal-only.

`DesktopActionRegistration` explicitly binds each exposed shell action to a
concrete implementation type. The accepted registry entry must have that exact
type. A plugin that wins a duplicate built-in ID retains existing internal
behavior but gains no configurable exposure from the ID or alias. Duplicate
exposure bindings fail closed.

Requests carry an action ID, an explicit shell/application/window context and
a list of named typed arguments. Context and arguments are required in the
bounded DTO codec. Shell contexts have no target. Application contexts contain
an explicit `catalog.<digest>` reference. Window contexts contain a separate
`window.<token>` reference. Neither context accepts a path, command string,
HWND, process ID, label or elevation flag.

Schemas permit booleans, bounded integers and explicit choices. They allow at
most eight arguments, integer bounds within ±1,000,000 and at most 32 choices
of 64 ASCII identifier characters each. Descriptors and incoming JSON must fit
4096 UTF-8 bytes at depth eight. Required fields, exact enum names, duplicate
JSON properties, unknown properties, duplicate arguments, missing required
arguments and wrong types are checked before dispatch. No implicit coercion,
free-form text argument, eval or shell command expansion is provided. Validation
can inspect availability and current target membership but never executes an
action or requests confirmation. Every exposed descriptor round-trips through
the same bounded codec. This is an action DTO contract, not a configuration file
format or persistence change.

`IConfigurableActionTargets` lists explicit current inventory references. Catalog
references hash the exact ordinal executable string using strict UTF-8. They
survive restart, renaming and reordering when that target is unchanged. Case-only
target replacement produces a different reference. A changed or removed target,
multiple distinct catalog objects claiming that target, malformed Unicode,
admin preference, script, command string, shortcut or packaged entry is rejected
by this initial configurable launch subset. Repeated appearances of the same
catalog object do not create ambiguity. The adapter only accepts matching Path
and Target values that pass the existing direct executable syntax policy.
No target path enters a descriptor or diagnostic.

The dedicated native launcher makes one CreateProcess-style attempt at the exact
approved image, with `UseShellExecute=false`, no arguments, shell verb, runas,
shortcut fallback or retry. It never writes admin preferences or the catalog.
An elevation-required executable fails through normal process creation.
Existing Programs and Quick Launch handlers retain their existing behavior.

Window references are temporary and belong to the current source object,
collection generation, HWND, PID and process-start identity. Collection changes
revoke captured contexts, including removal and re-addition between checks.
Selection checks the current bounded inventory and native identity again before
calling the original window's `BringToFront`. It never chooses by a caption.
The source probes at most 256 windows and reads at most 128 categories and
1024 catalog entries. Overflow, inaccessible native identity, stale references,
ambiguity, disposal and exceptions fail closed. Dispatch checks service admission
again after target resolution. Both native sources run on the owning UI thread
and do not initialize task tracking or application discovery.

The action service and target adapter are host singletons. The action service
consumes the target interface so deterministic tests can replace inventory and
dispatch. The internal catalog policy consumes a launcher interface whose native
implementation owns each process handle for the duration of one call. The native
window adapter consumes the generation policy and owns its collection
subscription until disposal. Existing command DI ownership remains unchanged.

The target adapter also exposes `IWindowActionInventory` for menu sources. It
returns the original admitted object/token relationships without titles or a
second identity index. Menus capture this bounded inventory before and after
asynchronous metadata, then dispatch through the existing configurable action
service. Catalogue availability and native window identity are rechecked at the
actual activation boundary. Opening or naming a source never executes an action.

Focused regression command (Windows AMD64, repository root):

```powershell
dotnet test 'PlanB Desktop/Tests/PlanB Desktop.Tests/PlanB Desktop.Tests.csproj' -c Release -f net10.0-windows -p:Platform=x64 -r win-x64 --filter 'FullyQualifiedName~CommandServiceTests|FullyQualifiedName~BarBehaviorTests|FullyQualifiedName~ConfigurableActionTests|FullyQualifiedName~DesktopActionTargetsTests|FullyQualifiedName~ImageMetadataLaunchGuardTests|FullyQualifiedName~CatalogApplicationNamesTests' --collect 'XPlat Code Coverage' --settings coverage.runsettings --logger trx --results-directory artifacts/commands/results --artifacts-path artifacts/commands/build
```

The service tests use the production infrastructure registration and actual host
service provider with controlled commands. No shell action or installed program
is started. The registry and service are registered at the unchanged 80% line
coverage floor. Full verification remains `./build.ps1 -Target Verify`.
