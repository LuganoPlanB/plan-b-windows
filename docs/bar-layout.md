<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Bar layout schema

The schema compiler prepares immutable bar layouts without opening views
or changing work areas. The runtime binds the complete candidate after startup
has established the original bars. Startup and reload use the same settings,
menu and layout transaction. Failed validation or application preserves the
previous generation and reports a located diagnostic. An absent configuration
preserves the existing two bars.
An original bar with no authored layout fields keeps its existing native owner,
presentation and sizing. Authored originals and named bars share the region host.

`schema = 1` is required. `[menubar]` and `[taskbar]` accept `left`, `center`,
`right` arrays of widget IDs, integer `size`, and string `monitor`, in addition
to their existing settings. Omitted regions retain defaults; an empty array
explicitly removes that region. Dotted keys and inline tables have the same
meaning. Sizes are thicknesses in device independent pixels, from 23 through
128 inclusive. Original bar positions are `top` or `bottom`. Named bars also accept `left`
or `right` for the compatible launcher profile below. No implicit coercion or ignored fields are allowed.

The default menu order is Plan-B, Programs, Places; flexible Stacks; then tray,
volume, action center, clock, search and the legacy extension compatibility slot.
The default task order is Quick Launch; windows; then task-list.
Existing feature enablement still determines which controls are available.
Menu thickness is 23; task thickness follows the button height plus the existing
icon padding (0/8/16 for small/medium/large icons). Empty bars are rejected. Existing
per-monitor and unreserved taskbar preferences are retained.

`monitor = "primary"` selects the primary screen, `"all"` selects each screen,
and any other nonempty string selects an exact stable screen identity, falling
back to primary when absent. Multiple placements that converge on primary are
validated together, including after monitor removal. A topology needs exactly
one primary, unique nonempty IDs and finite positive dimensions of at least 48.
Screen dimensions and thicknesses use the same logical units.

Custom named profiles use `[[bar]]` with a unique lowercase kebab-case `id`.
Custom bars are additional by default. `replaces` explicitly removes either or
both original bars. Each original may be replaced once. Replacement never changes
the saved JSON preferences. Custom defaults are top, no auto-hide, primary, and
size at least 32 and at least the current task thickness. Regions default to empty.
Windows and Quick Launch require the current task thickness on each screen;
explicit smaller sizes fail validation. At most sixteen resulting bars are allowed.

```toml
schema = 1
[[bar]]
id = "unified"
replaces = ["menubar", "taskbar"]
position = "top"
size = 40
monitor = "all"
left = ["plan-b", "programs", "quicklaunch"]
center = ["windows", "stacks"]
right = ["tray", "clock", "task-list"]

[[bar.screen]]
monitor = "secondary-screen-id"
position = "bottom"
size = 40
```

`[[bar.screen]]` overrides the preceding custom bar on one exact screen ID.
`[[menubar.screen]]` and `[[taskbar.screen]]` override the original bars.
Overrides accept position, size, autohide and region arrays. They require a
unique exact `monitor`; `all` and `primary` are not screen override IDs. Missing
override fields inherit, missing screens keep the override dormant. Resulting
placements are validated before registration.

Built-in widget IDs are `plan-b`, `programs`, `places`, `menu`, `stacks`, `tray`,
`volume`, `action-center`, `clock`, `search`, `compatibility`, `quicklaunch`,
`windows`, `task-list`. `compatibility` preserves legacy menu
extras. The original taskbar admits task widgets; the original menu admits menu
widgets. Combined bars admit both. A widget may appear once per screen; repeated
tray presentations on distinct screens share the existing notification owner.
Two distinct task widgets can coexist, but two `windows` reporting owners on
one screen cannot. A configured profile must retain `windows` or `task-list` on
primary so task access remains available. Legacy disabled bars keep their
existing behavior when no layout fields are present.

Original bar definitions remain dormant when their enable preference is off;
enabling them restores their current inherited settings. Explicitly replaced
bars stay replaced. File fields retain precedence; omitted edge, auto-hide,
size and monitor fields follow preference changes. Turning off replacement
taskbar ownership restores Explorer. Explicit custom bars may still contain
task widgets alongside Explorer while that preference is off. Explorer can
provide primary task access only when it is available and the replacement
taskbar is disabled. Layout validation still requires an available task-access route.
Recovery keeps the Windows taskbar available while bars refresh or taskbar preferences change.

Bar order is original menu, custom bars in declaration order, original taskbar.
Bars on the same edge stack inward in that order. Auto-hide requires exclusive
ownership of its edge on that screen, including against reserved bars; conflicts
fail validation instead of moving a bar. Hidden bars reserve no work area.
Reserved bars reserve their thickness once. Horizontal bars retain at least 24
logical pixels of desktop height; side bars retain at least 32 of desktop width.
A bar cannot exceed half the corresponding screen dimension.

For horizontal bars, left and right are logical start and end regions. RTL
reverses each region and swaps start/end, preserving the center. For side bars,
left/center/right mean top/middle/bottom; RTL preserves that vertical order. Stacks flex into unused space. A region
set whose nominal 32-pixel widget affordances exceed screen width requires
overflow, with a retained task-access affordance. Native allocation, popup
behavior and actual rendered geometry require the live layout engine; the pure
plan alone does not establish desktop usability. The shared runtime panel keeps
unaffected views and their focus, uses real controls in a keyboard-accessible
overflow popup, and opens bottom-edge overflow toward the desktop. Native owners
are keyed by bar and screen. Reservations are applied in declared order; retired
owners remain available for compensation until the transaction commits.

`BarLayoutTests` golden-tests defaults and covers unified/additional profiles,
monitor fallback, overrides, stacking, RTL, tiny viewports, immutable collections,
bad IDs/types/units/placements, tray duplication, auto-hide conflicts and task
access. It also checks startup binding and file preservation. `HorizontalBarTests`
covers preference projection, combined proposed settings, region allocation,
transaction compensation and retained view visibility and focus. Run them with
configuration compiler, startup, settings transition and widget regressions on
Windows AMD64, retaining fresh TRX and coverage. The four pure policy and binding
files retain the standard 80% executed-line floor. The guarded `HorizontalBars`
host additionally exercises real reservations, reload/failure compensation,
Explorer recovery, delayed-action cancellation and keyboard overflow. Its Low
and High screenshots and UIA are required runtime evidence; cross-compilation
and source tests alone do not establish native behavior.

## Optional side launcher

This working profile moves Quick Launch and task-list from the default taskbar
onto a left launcher. The original taskbar keeps its running windows, so task
access remains available and no widget is duplicated. Use `right` to select the
other edge. Removing these layout fields restores the default two bars.

```toml
schema = 1
[taskbar]
left = []
center = ['windows']
right = []

[[bar]]
id = 'launcher'
position = 'left'
size = 64
left = ['quicklaunch']
center = []
right = ['task-list']
```

Side bars accept only `quicklaunch` and `task-list`. Menu roots,
running `windows`, Stacks, tray, and menu extras require horizontal bars. Width
is 32–128 DIP and must accommodate the configured task icon/button thickness.
Side bars reserve work area; side auto-hide is rejected before registration.
Horizontal auto-hide on a display with a side bar is also rejected, because its
reveal could cover launcher controls. Active monitor overrides and absent-monitor
fallback receive these same checks before native changes.

Controls remain upright. Up/Down moves through enabled visible controls; Tab
continues normal focus traversal. Space opens task-list, Down enters its real
items, and Escape closes it and restores the toggle's focus. Tiny available
heights move whole retained widgets into an inward-opening overflow; Enter on
its toggle opens it. Task-list, Quick Launch context menus, and overflow open
toward usable desktop space and are bounded to the monitor. Changing left to
right retains the native owner and widget instances. Native reservation uses the
existing work-area transaction and rollback; removing a side bar unregisters it.

Task inventory and name metadata stay lazy while a configured surface contains
only Quick Launch and the replacement taskbar is disabled. Adding
running windows or task-list to the same bar acquires shared names and updates
its existing context and bindings. Layout transactions retain these resources
through compensation; failed presentation construction releases its lease, and
the final disabled presentation releases the name timer/metadata. Native task
inventory remains the existing once-per-session shared owner after first demand.
