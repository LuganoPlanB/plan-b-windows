<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Task and shortcut input

`TaskInputPolicy` accepts value snapshots and returns a typed action and popup
effect. It reads no settings, native objects or labels and creates no windows.
The WPF adapters remain responsible for target resolution, thread ownership,
capture and timers.

The characterization baseline is commit `96d369a09113b0184416350be2140657169fc6e4`.
The existing shell/menu hotkey services dispatch their registered commands and
need no new keyboard hook for these button gestures.

| Input | Existing decision |
| --- | --- |
| Single task or thumbnail activation, Enter/Space | Shift launches another instance. Otherwise minimize an active minimizable window, or activate it, then close navigation. Shift launch keeps navigation open. |
| Group task activation | Open group navigation before checking Shift. Keyboard activation also focuses a caption. List mode does not open navigation. |
| Task middle release, saved mode 0 | Launch first window. Shift closes the whole group. |
| Task middle release, saved mode 1 | Close the whole group. Shift launches first window. |
| Task middle release, any other saved mode | Launch first window regardless of Shift. |
| Thumbnail middle release or close button | Close only that window. Close popup only when the group has at most one member. |
| Hover delay | System hover time plus auto-hide show delay. Navigation is available for groups even with images disabled. Empty targets, list mode, pointer leave and invalidated hover prevent opening. |
| Incoming drag delay | Activate first window, including a group. Ignore Shift. Stop timer after the tick or drag leave. |
| Pin | Pin first window if it exists and is not already pinned. UWP identity remains the launch/pin target. It does not change the gesture. |
| Shortcut activation | Launch the original catalog action. Keyboard activation works independently of the pointer drag. Middle release has no shortcut action. |
| Shortcut drag | Require pressed left button, a stored start point, both Y coordinates at most the control height and displacement strictly greater than either system threshold. WPF owns capture and suppresses click after a drag. Release clears the start point. |

Control, Alt and Windows modifiers do not invert these actions. Missing windows
cannot launch, minimize or activate. Empty group close returns no executable intent
to preserve the original absence of effects. Adapters must
reject work after unload/disposal and revalidate current target membership at
dispatch. A pure policy result alone grants no authority to execute an action.

Each loaded control owns a `TaskInputSession`. A press or queued automation call
captures the current object, native handle, validated identity revision and
membership. Shortcut snapshots also retain the original launch route. Sessions
reject another owner's ticket, reuse, reentrancy, duplicate members, changed
targets and work from a previous loaded lifetime. A group close visits only its
captured members and checks each again, allowing earlier closes to remove their
members synchronously. A new member never joins an existing close request.

The session consumes L6 `ActionDescriptor`, `ActionRequest` and parameter
validation. Each opaque request token resolves only to the exact target in its
single-use ticket. The validated descriptor ID selects the internal adapter
operation. These gesture descriptors do not extend the public configurable action
catalog. Existing catalog launch actions, including authored shortcuts and UWP
targets, retain their original adapters.

Raw pointer releases require a matching button press. Escape, lost capture,
leaving without capture, rebind and unload revoke pending input. Keyboard
activation ignores autorepeat and does not inherit a prior pointer drag.
`TaskActionButton` captures automation intent before queueing it. Native context
menus retain their original operations and validate their captured target.

The hosted `TaskInteractions` scenario exercises actual task, thumbnail and
shortcut controls with owned synthetic HWNDs. It replaces only final launch,
close and pin callbacks and asserts the exact actions and original target
references. It does not execute destructive commands or installed applications.
See [the hosted test procedure](TESTING.md#task-and-shortcut-interactions).
