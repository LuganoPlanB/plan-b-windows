<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Application label surfaces

Application presentation uses `AppNameResolver`. An exact registered AUMID wins
over process metadata; titles, status, documents, shortcut text and cached tray
paths never enter that resolver. Names never select, deduplicate or launch an app.
Stored menus and pin identifiers keep their original format and values.

| Surface | Presentation source | Preserved identity or unrelated content |
| --- | --- | --- |
| Taskbar buttons, grouped lists, captions and tooltips | L2 window sessions through TaskDisplayNames and TaskNameBinding | Original window membership, HWND selection, category names and icons |
| Programs and Programs search | ApplicationInfo.DisplayName/AccessibleName; verified target metadata | Original shortcut path, arguments, stored Name and categories; search deduplicates action paths |
| Quick Launch | Same application projection; live pin-category collision ordinals | Original shortcut actions, order, custom icons and stored names |
| App Grabber | Same projection; neutral duplicate-action secondary text | Draft and saved menu data; authored folders, commands and category labels |
| ApplicationInfo implicit text | DisplayName | Persistence explicitly writes stored Name/Path/Target |
| Running task previews | Safe captions, separate acquisition suppression | Live image content can remain private; naming does not redact pixels |
| Tray pinned, unpinned and promoted icons | TrayApplicationName/TrayOwnerName, from current NotifyIcon.HWnd through L2 | Original NotifyIcon object, native callback, GUID, pin order and icon image |
| Settings pinned and collapsible icon rows | Same owner pipeline; explicit safe tooltip, UIA Name and HelpText | Border-compatible drag/drop still passes the original NotifyIcon object |
| Empty notification fallback | Localized neutral Application | Never uses NotifyIcon.Title, Path or Identifier |
| Notification inline text and popup | Actual notification Info/Title | This is notification content, not an application label; it remains visible as content |
| Native notification context actions | Original NotifyIcon callback | Third-party menus and system-owned dialogs remain owned by their applications |
| File search results, file properties, folders and explicit command entries | Existing file/content or authored non-app labels | Real file browsing and system dialogs preserve their actual content |
| Settings file manager and log locations | Existing configuration values | These are deliberate configuration/content surfaces, not app-name fallbacks |

Installed packaged applications use `WindowIdentityLookup.ReadPackageAsync`, which
shares L2's exact verified WinRT registration and revision checks. Invalid or
unmapped registrations retain only the opaque identity for alias lookup. ManagedShell's
global StoreAppHelper cache remains available for existing icon behavior, never
for the launcher display metadata path.

ManagedShell's current NotifyIcon.HWnd setter does not notify and can run after a
Title notification. The UI adapter defers and coalesces callbacks, checks the
current handle before publishing, polls silent owner changes and periodically
revalidates unchanged handles through L2. A new owner starts neutral; ordinary
unchanged-owner revalidation preserves its safe name. Unloading or rebinding
disposes the session, stops its timer, clears balloon state and detaches listeners.
Shutdown cancels native requests through the shared L2 service.
The tray list's production automation peer invalidates its realized children on
collection changes, container generation, loading and visibility changes. This
keeps Settings and tray peers current after collections reset while hidden.

The scoped regression guard includes PlanB, White, Flat, Flat Accent, Fade and
MiniMeow templates. It first detects deliberately unsafe tooltip, UIA and empty
balloon projections. It then verifies production sources without rejecting actual
notification content or unrelated file/configuration bindings. Arbitrary external
user themes are outside this source inventory.

The hosted tray scenario uses actual production tray and Settings controls with
synthetic NotifyIcon collections and real owned HWND metadata. Native synthetic
icons register with Explorer, observe TaskbarCreated after a verified current-session
Explorer restart, re-register, and are deleted before HWNDs and the dispatcher are
disposed. The fixture then reconstructs its synthetic icon collections. ManagedShell
tray-service ingestion, startup registration, profiles, reboot, sign-in and installed
application execution are outside this scenario. Every captured row must be present
in real UIA before a privacy assertion can pass.
