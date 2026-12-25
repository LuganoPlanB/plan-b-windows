<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Optional scripting: capability criteria

This developer study evaluates a conditional local clock label. It adds no
interpreter, startup hook, executable configuration or release dependency.
Product adoption requires separate user direction. The compiled example lives
only in `ScriptFeasibilityTests`, using public API 1 widget contracts; it is not
an installed extension. No Lua expression has been executed or tested.

## Concrete gap and alternatives

The requested output is `Work HH:mm` during 09:00 inclusive to 17:00 exclusive,
and `Off HH:mm` otherwise, from a supplied minute of day and UTC offset.
For example, minute 539 gives `Off 08:59`, 540 gives `Work 09:00`, and 1020 gives
`Off 17:00`. Crossing midnight wraps within the same 1,440-minute domain.
Inputs are synthetic and contain no application identity or private desktop data.

| Path | Existing ability | Missing ability / cost |
| --- | --- | --- |
| TOML | Literal typed widget settings, enablement, placement, clock formats and registered actions | No variable binding, arithmetic or conditional clock label; literal snapshots require an external edit |
| Public compiled widget | Compute a label when a trusted caller supplies time; existing sample already formats a local UTC-offset clock | Trusted in-process code has full user privileges; it is not expression isolation |
| Illustrative Lua 5.4 | Express a conditional result compactly | Needs a reviewed binding, constrained data boundary and enforceable process isolation; all remain unverified |

The existing L20 sample accepts `label`, `offset-minutes` (-840..840) and
`format` (`HH:mm` or `HH:mm:ss`). It renders the UTC clock plus an offset;
it does not implement conditional text or daylight-saving zone rules. Its static
label and format are already sufficient for a conventional second clock.
The fixed corpus uses the same setting names in a test-only API-1 fixture with
a supplied minute source instead of wall time; the existing real sample
authoring regression separately exercises its actual DLL and timer lifetime.

Materialized TOML for the 09:00 row (data, not a time expression):

```toml
schema = 1
[widget.external-gap]
label = "Work 09:00"
offset-minutes = 0
format = "HH:mm"
```

The compiled example's public `IExternalWidget` creates an owned
`WidgetInstance`, derives a bounded label on refresh, and clears it on detach.
`StaticTomlCannotReactToChangedTimeButCompiledWidgetCan` changes the supplied
minute from 539 to 540 without editing TOML and proves the difference.
Eight literal expected corpus rows include both work-hour boundaries, midnight
and offsets crossing the date boundary. Expected strings do not come from the
compiled calculation. Production `DesktopTomlReader`, `TrustedWidgetSettings`,
`ExternalWidgetRegistry` and `WidgetHostService` perform parsing and hosting.

Illustrative Lua 5.4 only, assuming validated integer `minute` and `offset`:

```lua
local m = (minute + offset) % 1440
local period = (m >= 540 and m < 1020) and "Work" or "Off"
return string.format("%s %02d:%02d", period, m // 60, m % 60)
```

L6 actions already permit registered IDs, bounded typed parameters and explicit
catalog/window references. They do not provide eval, arbitrary process paths,
reflection or free-form shell commands. Scripting must not bypass that boundary.
The focused checks include the existing configurable-action negative cases.

## Measurable interpreter admission criteria

These are proposed requirements, not measured interpreter guarantees:

- Input: immutable integer minute 0..1439 and offset -840..840 only. No clock,
  culture, environment, filesystem, network, process, reflection, CLR object or
  unrestricted host capability. Output: one UTF-8 string at most 64 bytes;
  reject control characters and invalid encoding before publication.
- Source at most 4 KiB, 10,000 VM instructions, 1 MiB allocator budget including
  libraries, and 50 ms wall time per evaluation. At most one outstanding request;
  no queue growth. Fixed fixtures only, never user files in this evaluation.
- Cancellation, timeout, malformed output and stale generation discard the
  result; use a fixed safe fallback, never exception or expression text. A
  separately killable disposable worker must exit within 250 ms on cancellation.
- A worker crash or allocation failure must not terminate or stall the shell.
  Require enforceable Windows CPU/memory/process limits and denied filesystem,
  network and process access before considering execution. A Lua instruction
  hook or omitted standard library alone does not establish OS isolation.
- Lua 5.4 uses the MIT license. If copied/distributed, preserve its copyright and
  permission notice in copies or substantial portions. No Lua runtime or dependency
  is distributed here. License suitability is separate from binding/isolation
  suitability. See the [official license](https://www.lua.org/license.html) and
  [5.4 manual](https://www.lua.org/manual/5.4/manual.html#lua_sethook).
  Count hooks apply during Lua functions; `lua_newstate` exposes allocation
  control, but neither proves a particular binding's memory or native-call limits.

Current automated evidence covers declarative type rejection, forbidden fields
with zero widget constructions, parser limits (65,536 bytes, depth 16, 512
items), semantic range failures before view publication, 128 fixed refreshes,
cooperative cancellation and idempotent removal. It does not execute exhaustion
loops or denied operations in an interpreter. The compiled fixture has no timer
or asynchronous work; its cancellation check does not prove preemption.

## Decision: no-go for interpreter execution or adoption

The conditional label is a real missing declarative capability, but it does not
justify running an unisolated interpreter. No approved Lua binding or disposable
Windows expression worker is present in the repository's central package list,
locked dependency graphs or production startup. The existing trusted widget API
executes in process with full user privileges. It cannot provide the proposed
isolation. No dependency was selected, downloaded, installed or executed for this
study. An operator's installed Lua executable is not a verified Windows harness.

| Admission control | Current evidence | Decision |
| --- | --- | --- |
| Reviewed dependency / binding and license inventory | Lua 5.4's upstream MIT terms are suitable in principle; no approved binding or binary in the locked graph | Unmet dependency gate |
| Denied filesystem, network, process and unrestricted host access | No worker token/capability boundary or denial tests; API 1 widgets remain fully trusted | Unmet isolation gate |
| 10,000 instructions / 1 MiB allocation / 50 ms deadline | No integrated hook, allocator or external watchdog; none measured | Unmet resource gate |
| Cancellation within 250 ms, one pending request and stale-result rejection | Only cooperative compiled-fixture cancellation tested; no worker protocol or kill observation | Unmet containment gate |
| Crash and allocation-failure isolation | No disposable worker or crash tests; an in-process extension can terminate the desktop | Unmet failure gate |
| Pure bounded output / determinism | Fixed declarative/compiled corpus tested; Lua syntax, output validation and repeatability unmeasured | Interpreter remains untested |

Windows supplies [Job Objects](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects)
and [AppContainer isolation](https://learn.microsoft.com/en-us/windows/win32/secauthz/appcontainer-isolation).
Their availability does not establish an integrated harness: each required limit,
token/capability restriction and denied operation would need independent proof.
A Job Object alone is not a general filesystem/network security boundary.

This is a no-go due to the absent reviewed dependency and enforceable harness,
not a claim that Lua can never be isolated. Interpreter instruction accounting,
native calls, memory overhead, timeout latency, crash containment and denied OS
operations are all unmeasured. No interpreter exhaustion or malicious expression
was run. Future reconsideration requires separate direction, an approved design
and evidence satisfying every admission row before any execution.

## Reproducible declarative equivalent

[The checked-in data example](../samples/ScriptingFeasibility/desktop.toml)
sets the existing sample's label to `Work`, UTC offset to zero and format to
`HH:mm`. It displays `Work HH:mm` using the existing clock. Manually change
`label = "Work"` to `label = "Off"` for the other period. This reproduces the
desired label at a chosen state; it does not automatically switch at 09:00 or
17:00. The fixed-time test-only corpus above specifies the automatic behavior.

After separately reviewing the existing trusted sample, use the public build
and opt-in procedure in [widget-sdk.md](widget-sdk.md). Put only these TOML bytes
in that procedure's independent `TrustedWidgets/config/desktop.toml`. No
configuration value grants execution trust. Exit and restart to apply a manual
file change; removing the file restores defaults, and removing the explicit
trust launch argument disables discovery. No activation is performed by this
study or required to inspect the example.

`CheckedInEquivalentUsesTheRealSampleAndCannotActivateIt` copies the exact
checked-in fixture into an owned temporary directory and runs the production
local-file reader, validator and host with the actual L20 sample DLL. It checks
opt-out/recovery rejection, exact settings, clock output across a possible minute
rollover, no file rewrite, retained view after manual Work→Off replacement,
disable and stopped timer ticks. The fixture is copied only to test output;
there are no production project, startup, CLI, sample-DLL or release-target edits.
The focused Windows runner additionally packages twice and checks actual package
input lists, release inventories, SBOM components and published dependency files
for exclusion. Those checks establish exclusion for their exact candidate only.
