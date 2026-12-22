# Work on the menu bar and taskbar

## Run from source on Windows 11

Use x64 PowerShell 7 and the [pinned .NET 10 SDK](BUILDING.md). Close any
other copy of Plan-B Windows. Keep Explorer running. From the repository root,
run

```powershell
./scripts/Watch-Desktop.ps1
```

Edit a C# or XAML file and save it. For a first check, change the width of
`MenuIcon` in `Cairo Desktop/CairoDesktop.MenuBar/MenuBar.xaml`. After the
desktop restarts, look at the left end of the bar. Undo the edit and save again.

The watcher waits for a pause in editing, then builds a Debug copy in a new
folder under `artifacts/watch/`. It reuses compiler output between saves.
If the build fails, the current desktop stays open. Fix the error and save.
After a successful build, the watcher asks the old process to exit and waits
for it to finish before starting the new one. Edits made during a build still
trigger another pass.

**This restarts the app.** Open menus, hover state and unsaved dialogs close.
The app uses your regular `PlanB.Windows` profile, so saved settings, Programs
categories and stacks carry over. Back up [your profile](development-profile.md)
before experimenting with storage changes. Keep startup and shell registration
off for these temporary builds. The watcher passes `/noshell=true`. The app
can still hide the Explorer taskbar while its own taskbar is enabled.

- Use **Exit Plan-B Windows** or press Ctrl+C in the terminal to stop watching.
  If the app won't exit within 15 seconds, the watcher stops without killing
  it or launching a second copy. See [desktop recovery](RECOVERY.md).
- A compile error leaves the previous app running. A startup error after a
  successful compile can still leave you without the preview. Check the
  terminal and profile logs before starting again.
- The watcher checks filenames, sizes and modification times. It ignores
  generated `bin` and `obj` trees, linked folders, tests and the archived
  Explorer project. Restart the watcher after changing the watcher itself.
- Run `./scripts/Watch-Desktop.ps1 -BuildOnly` to compile without launching.
  After all previews have closed, old `artifacts/watch/` sessions can be removed.

## Where to make a change

For [data-only customization](customization.md), save files under
`%APPDATA%\PlanB.Windows\config` and validate with `PlanB.Cli.exe`.
The live coordinator keeps the process and unaffected controls; invalid saves
keep the last good complete generation. Appearance changes swap validated
resources, respecting high contrast. Neither path invokes this source watcher.
`Watch-Desktop.ps1` restarts for C#/XAML changes; it is not config reload.

Paths below start in `Cairo Desktop/`.

| Change | Start here | Keep in mind |
| --- | --- | --- |
| Main menu commands and groups | `CairoDesktop.MenuBar/MainMenuLayout.cs` | Entries are registered command IDs. Empty entries separate groups. Extension items follow Windows Settings. |
| Main menu and Places controls | `CairoDesktop.MenuBar/MenuBar.Menus.cs` | The first open creates controls. Availability changes can hide items after that. Detach handlers when the window closes. |
| Programs, stacks and extras | `CairoDesktop.MenuBar/MenuBar.xaml`, `ProgramsMenu.xaml.cs`, `StacksContainer.xaml` | App Grabber owns saved groups and Quick Launch. Stacks fill the remaining width. Extras start and stop per window. |
| Which windows appear on which screen | `CairoDesktop.Taskbar/TaskbarFilter.cs` | The primary bar picks up windows whose monitor disappeared. The popup task list has a separate, unfiltered source. |
| Grouping, button widths and styles | `CairoDesktop.Taskbar/TaskbarLayout.cs` and `Taskbar.xaml` | Style 0 uses Programs categories. Style 2 uses one button per group. An exact fit uses the condensed appearance. |
| Clicks, previews and drag targets | `CairoDesktop.Taskbar/TaskButton.xaml.cs` and `QuickLaunchButton.xaml.cs` | Running windows and pinned shortcuts handle input separately. |
| Edge, auto-hide or reserved space | `CairoDesktop.Common/BarPlacement.cs` and `Settings.cs` | Saved mode numbers are part of existing profiles. Changing a setting can change another one before listeners run. |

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

`Tests/Cairo Desktop.Tests/BarBehaviorTests.cs` records the current menu order,
display modes, button sizes and settings notifications. Run the focused tests
and the watcher fixture from the repository root.

```powershell
dotnet test 'Cairo Desktop/Tests/Cairo Desktop.Tests/Cairo Desktop.Tests.csproj' -c Release -f net10.0-windows --filter FullyQualifiedName~BarBehaviorTests
./.github/scripts/Test-DesktopWatch.ps1
```

The fixture uses a PowerShell child so it can exercise shutdown, failed edits
and restarts without changing your desktop. For the full checks, run
`./build.ps1 -Target Verify`. Reserve live DPI and Explorer restart tests for
the [disposable Windows procedure](TESTING.md#hosted-display-transitions).

## Application rules

Create an optional `%APPDATA%/PlanB.Windows/config/rules.toml`:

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
