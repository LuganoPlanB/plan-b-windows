# Keybinding configuration

`config/keybindings.toml` uses the shared bounded TOML reader and `schema = 1`.
The binding schema is compiled independently of registration. Startup keeps a
candidate inert until the session owner and accepted command registry are ready.
Missing files preserve existing settings and
the existing gesture policy, including unknown saved middle-click modes.

```toml
schema = 1
[keybindings]
"Ctrl+Alt+F10" = "shell.about"

[taskbar.mouse]
"task.middle" = "window.activate"
"thumbnail.shift+middle" = "window.activate"
"group.middle" = "shell.about"
"shortcut.left" = "catalog.launch"
```

Bindings contain registered action IDs only. They cannot contain scripts,
process paths, command lines or confirmation bypass arguments. Validation uses
the accepted action descriptors without executing actions or consulting live
targets. Global keys require the application-wide action context called
`ActionScope.Shell` in the existing API. This does not select Windows desktop
ownership. Bare Windows keys and Ctrl+Escape are reserved for Explorer and
are rejected.

Chord names use WPF key names, including `D1`, `OemComma`, `OemPlus` and function
keys. Characters such as `é` and `,` are rejected because their native mapping
depends on the keyboard layout. Modifier order and case are immaterial;
Control/Ctrl, Windows/Win and LeftShift/RightShift/Shift normalize identically.
Side-specific Shift registration is unavailable in RegisterHotKey. A duplicate
normalized chord is rejected at the second source key. `Win+LWin` and
`Win+RWin` are recognized chord spellings but remain reserved for Explorer.
Modifier-only chords are rejected.

Mouse keys are quoted `<surface>.<gesture>` names. Surfaces are `task`, `group`,
`thumbnail` and `shortcut`; gestures are `left`, `middle`, `shift+left` and
`shift+middle`. Shortcuts support left activation only. Left/right Shift aliases
also normalize for mouse gestures. Window actions accept a task or thumbnail,
application actions accept a shortcut, and shell actions accept every surface.
A group cannot be treated as one window. Unspecified mouse entries retain the
legacy task input policy. Right-click native menus remain owned by their controls.

Existing enabled hotkeys take precedence: a conflicting explicit chord fails
at its source key. Disabled feature bindings reserve no chord. Removed
replacement-shell defaults are never registered or reserved. Saved menu and
desktop overlay hotkeys remain independent of declarative settings; configuration
validation does not rewrite either saved array.

Native owner inventory:

| Owner | Current behavior |
| --- | --- |
| DesktopBindingService | Enabled saved menu and overlay chords, Win+Alt+D for enabled clock, Win+S for enabled search, and accepted declarative global bindings |
| DesktopNavigationToolbar | Feature-local low-level keyboard listener; retains toolbar behavior |
| TaskInputSession and controls | Local mouse/keyboard intents; no global mouse hook |

Conflict projection mirrors the enabled feature guards. `DesktopBindingService`
owns production global registrations and feature lifetimes. DesktopManager's
injected owner prevents an earlier overlay registration. Explorer's bare Windows
keys and Ctrl+Escape are never registered by this owner.

Live changes acquire additions before removing retired chords. Retained chords
reuse their handles, including action swaps. Callbacks switch as one map after
all native changes succeed. A rejected candidate restores the previous map and
reports a located native conflict. Compensation retries a lost prior registration
twice. Persistent OS refusal reports rollback failure and keeps a repair route
for the next reload. Failed cleanup remains owned and dormant until a later apply
or shutdown retry succeeds. Shutdown suppresses dispatch before releasing keys.

Native IDs come from an owner-tracked pool in the documented application range,
independently of key modifiers. Failed native removal keeps its ID reserved.
IDs rotate before reuse; a queued WM_HOTKEY must match the current virtual key
and modifiers before dispatch. NoRepeat affects repetition, not chord identity.
See the [Windows RegisterHotKey contract](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey).

OS-denied legacy defaults at startup remain unavailable across unrelated reloads
and retry after their feature changes. Turning a feature off releases its
configured actions too. Configuration deletion restores defaults after confirmed
removal. Pointer overrides consume the existing L7 membership ticket and reject
tickets from older binding generations. Keyboard activation and UI Automation
preserve their existing semantics.

The approved physical `KeybindingFeedback` scenario uses synthetic actions and
test-owned F8/F9/F10/F11 chords, plus a native test-owned conflict blocker.
It probes availability through direct native registration with valid IDs before
pressing keys, switches to Ctrl+Shift+Alt for F8/F9/F10 only when the first set
is unavailable, and uses Ctrl+Shift+F11 for the saved feature chord. Every native
key press requires a current owned registration; unavailable keys are never sent.
It captures `keybinding-feedback-{Low,High}.png` and corresponding UIA JSON from
an owned surface displaying the production coordinator's status. Run through
`scripts/PhysicalDesktop.ps1 -Operation Run -ReviewFile <review.json>
-ReviewSha256 <digest>` after the reviewed-source, machine, console, profile,
toolchain and exact-scale gates. Hosted authorization remains unchanged.
