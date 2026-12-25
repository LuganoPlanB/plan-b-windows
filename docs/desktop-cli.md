<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Plan B Windows configuration CLI

The published folder includes `PlanB.Cli.exe`, a console companion. Invoke it
directly from PowerShell. It works while the desktop is closed or running and
never starts a desktop, imports a profile, loads plugins or executes commands.
Keep it beside the other published files. The existing `PlanBDesktop.exe`
startup arguments remain available.

```powershell
.\PlanB.Cli.exe commands list --json
.\PlanB.Cli.exe widgets list
.\PlanB.Cli.exe config validate --config 'C:\Synthetic profile\config' --json
.\PlanB.Cli.exe config export --config 'C:\Synthetic profile\config' --file aliases.toml --output '.\selected aliases.toml'
```

Configuration commands require an explicit absolute local directory. They read
the same bounded TOML set, selected palette and compiler as runtime startup.
An absent directory means defaults; it is never created. Validation checks
portable syntax and schema, not live OS hotkey availability, catalog references,
monitor topology or native resource application. The JSON success scope states
this boundary. A running desktop's current state is not read by offline commands.

`config export` requires one `--file`: desktop.toml, aliases.toml, menus.toml,
keybindings.toml, rules.toml or the selected themes/name.toml. It validates the
whole set first. Output contains that file's explicit declarative data, stripped
of comments and formatting. No PlanBSettings.json, catalog, launch paths, arguments,
window titles, imported data or implicit profile data are included. Menus with
machine specific folder, category or application references and layouts with
specific monitors require manual editing instead of portable export. Missing
files export `schema = 1`, except menus.toml: its absent-file runtime defaults
cannot be represented by an empty document, so that export returns `3`.
Embedded absolute local and UNC paths in free-form values are refused without
echoing their values; ordinary date separators remain supported. Output is
compiled again before emission.

`aliases suggest` requires explicit `--image` paths (up to 64) and only reads
their application metadata. It shares the discovery and naming services with
the Settings editor. It never scans disks, reads a personal inventory file or
enumerates active window titles. Suggestions include safe alias keys, labels,
source, opaque selection IDs and collision/unresolved counts. No private image
path is returned. Use `--json` to inspect collisions, then repeat the same
inventory with one or more `--select` IDs to generate mergeable aliases.toml.
Review basename collisions before adopting them; selection is always explicit.

```powershell
.\PlanB.Cli.exe aliases suggest --image 'C:\Synthetic apps\DistinctTool.exe' --json
# Substitute a returned opaque Identity after reviewing the suggestion:
.\PlanB.Cli.exe aliases suggest --image 'C:\Synthetic apps\DistinctTool.exe' --select '<Identity>' --output '.\proposed aliases.toml'
```

Without `--output`, results go to stdout. JSON exports wrap TOML in a `toml`
property. With `--output`, only raw mergeable TOML is written to a new file;
existing destinations are refused. No overwrite switch is provided. Invalid
configuration never creates an output file. `--json` affects stdout and stderr;
diagnostics contain relative source locations and fixed codes, never input
values or exception messages. IDs and ordering are stable; localized metadata
can vary by installed image and culture.

Exit codes: `0` success, `2` usage/unsupported input, `3` invalid configuration,
nonportable export or invalid selection, `4` refused file access or destination.
Read stdout and stderr separately.

`PlanB.Cli.exe config reload --json` requests only a reload of the running
desktop's own configuration. No profile, path or command argument is accepted.
The desktop explicitly owns a local named pipe after its configuration service
starts. Its protected user DACL, pipe owner check, kernel session checks,
remote-client rejection and first-instance ownership restrict both directions.
The client uses anonymous impersonation level; the endpoint cannot impersonate
the client to perform other work. Constructing a configuration service in a test
or component host does not open the production endpoint.

Reload returns `0` with a 64-digit revision only after the shared coordinator
acknowledges publication, including a confirmed unchanged current revision.
The revision fingerprints approved configuration bytes, not personal paths.
Invalid configuration returns `3`; no instance `5`; identity/session denial `6`;
timeout `7`; apply/channel failure `8`; superseded/deferred work `9`; shutdown
`10`; malformed protocol `11`. Failure output never claims an applied revision.
Validation and apply failures include the coordinator's fixed diagnostic code.

Requests use one fixed operation and bounded message frames. Connection waits
at most three seconds, each server request four seconds, and the complete client
operation eight seconds. Disconnection or cancellation revokes queued publication;
completed or canceled leases cannot later publish. A lost reply after an atomic
commit can leave the outcome unknown: retry to observe the current revision.
Both direct application exit and hosted shutdown close the endpoint before
disposing its coordinator. Direct exit settles only the transport's canceled
I/O on the UI thread; the later host-stop dispatcher pump drains canceled
coordinator work. IPC startup
failure leaves the existing settings UI and automatic reload available.
