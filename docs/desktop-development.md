<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Work on the menu bar and taskbar

## Run from source on Windows 11

Use x64 PowerShell 7 and the [pinned .NET 10 SDK](BUILDING.md). Keep Explorer
running. Close Plan B Windows with **Exit Plan B Windows** before rebuilding.
From the repository root, publish a Debug build and start it explicitly:

```powershell
dotnet publish 'PlanB Desktop/PlanB Desktop/PlanB Desktop.csproj' -c Debug -f net10.0-windows -p:Platform=x64 -p:RestoreLockedMode=true --no-self-contained -o artifacts/companion-debug
./artifacts/companion-debug/PlanBDesktop.exe
```

After editing C# or XAML, exit, rebuild, and start again. A failed build leaves
the app closed; check the compiler output before starting the next build. The
app uses your regular `plan-b-windows` profile. Back up [your profile](development-profile.md)
before experimenting with storage changes. Keep startup registration off for
temporary builds. Explorer owns the desktop throughout this loop.

Startup waits up to five seconds for Explorer in the current session. If it is
missing, the app exits with diagnostics; start `%WINDIR%\explorer.exe` from Task
Manager before retrying. See [desktop recovery](RECOVERY.md).

## Where to make a change

For [data-only customization](customization.md), save files under
`%APPDATA%\plan-b-windows\config` and validate with `PlanB.Cli.exe`.
The live coordinator keeps the process and unaffected controls; invalid saves
keep the last good complete generation. Appearance changes swap validated
resources, respecting high contrast. Source changes require the manual rebuild and restart described above.

Paths below start in `PlanB Desktop/`.

| Change | Start here | Keep in mind |
| --- | --- | --- |
| Main menu commands and groups | `PlanBDesktop.MenuBar/MainMenuLayout.cs` | Entries are registered command IDs. Empty entries separate groups. Extension items follow Windows Settings. |
| Main menu and Places controls | `PlanBDesktop.MenuBar/MenuBar.Menus.cs` | The first open creates controls. Availability changes can hide items after that. Detach handlers when the window closes. |
| Programs, stacks and extras | `PlanBDesktop.MenuBar/MenuBar.xaml`, `ProgramsMenu.xaml.cs`, `StacksContainer.xaml` | App Grabber owns saved groups and Quick Launch. Stacks fill the remaining width. Extras start and stop per window. |
| Which windows appear on which screen | `PlanBDesktop.Taskbar/TaskbarFilter.cs` | The primary bar picks up windows whose monitor disappeared. The popup task list has a separate, unfiltered source. |
| Grouping, button widths and styles | `PlanBDesktop.Taskbar/TaskbarLayout.cs` and `Taskbar.xaml` | Style 0 uses Programs categories. Style 2 uses one button per group. An exact fit uses the condensed appearance. |
| Clicks, previews and drag targets | `PlanBDesktop.Taskbar/TaskButton.xaml.cs` and `QuickLaunchButton.xaml.cs` | Running windows and pinned shortcuts handle input separately. |
| Edge, auto-hide or reserved space | `PlanBDesktop.Common/BarPlacement.cs` and `Settings.cs` | Saved mode numbers are part of existing profiles. Changing a setting can change another one before listeners run. |

## How the bars interact

See [command registration](commands.md) for stable IDs, compatibility aliases,
extension collision rules and the command service lifecycle.

`Program.cs` registers the menu bar service before the taskbar service.
`WindowManager` and `AppBarWindowService` create, refresh and close windows
for the available screens. Explorer restarts can recreate both bars. Keep
display changes, work-area updates and native window calls on the UI thread.

Enabling menu auto-hide on an edge occupied by an auto-hidden taskbar moves
the taskbar to the other edge first. Moving an already auto-hidden bar onto
the other one disables menu auto-hide. The order matters because settings
listeners run synchronously. When Explorer owns the desktop, the taskbar may
also need to register again so Windows places the bars in the right order.

The menu bar sends mouse entry and exit events through `AppBarEventService`.
`TaskbarWindowService` checks the screen and edge before keeping an auto-hidden
taskbar visible. The taskbar also checks its own popup state. For changes to
hover behavior, test moving the pointer between the two bars and into a popup.

## Check a change

`Tests/PlanB Desktop.Tests/BarBehaviorTests.cs` records the current menu order,
display modes, button sizes and settings notifications. Run the focused tests
from the repository root.

```powershell
dotnet test 'PlanB Desktop/Tests/PlanB Desktop.Tests/PlanB Desktop.Tests.csproj' -c Release -f net10.0-windows --filter FullyQualifiedName~BarBehaviorTests
```

The fixture uses a PowerShell child so it can exercise shutdown, failed edits
and restarts without changing your desktop. For the full checks, run
`./build.ps1 -Target Verify`. Reserve live DPI and Explorer restart tests for
the [disposable Windows procedure](TESTING.md#hosted-display-transitions).

## Application rules

Create an optional `%APPDATA%/plan-b-windows/config/rules.toml`:

```toml
schema = 1
[[rules]]
match.executable = ["Code.exe", "devenv.exe"]
group = "Editors"
previews = false
```

Rules match exact executable leaves (case insensitive) or opaque AUMIDs (case
sensitive). Use `match.aumid = ["Exact.Application!Id"]` for a hosted app;
shared host executables cannot identify their children. Lists use OR; supplying
both identity fields requires both to match. Titles, tabs, aliases, wildcards,
commands and scripts are unsupported. For each of `category`, `group`, `taskbar`
and `previews`, the first matching assignment wins. A category must name an
existing catalog category exactly. Unassigned properties retain explicit catalog
associations and safe defaults. Rules never rename apps or save catalog changes.

`taskbar = false` removes the task from running buttons and their thumbnail
groups. The task list button still opens the independent complete running list;
keyboard users can focus that button, press Space, then select the task.
`previews = false` prevents DWM thumbnails and Peek before image acquisition.
Unresolved identity stays closed when privacy rules could apply. A valid
restrictive reload also revokes active images while popup-dependent publication
waits for the popup to close. Global preview-off remains dominant. Removing the
rules file restores defaults after the configuration watcher confirms removal.
