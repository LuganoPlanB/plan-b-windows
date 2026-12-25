<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026-2027 Denis Roio, Plan B foundation -->

# Appearance configuration

The appearance compiler accepts optional `[appearance]` and `[clock]` values in
`%APPDATA%/plan-b-windows/config/desktop.toml`. Unspecified values retain the
compiled theme and saved clock preferences. Valid edits replace one resource
overlay on the dispatcher without replacing controls or restarting the clock.

```toml
schema = 1
[appearance]
palette = "evening"
font = "Segoe UI"
font_size = 14
opacity = 0.9
spacing = 4
[clock]
format = "HH:mm"
date = "ddd dd MMM WW"
```

The optional palette is `config/themes/evening.toml`, with `schema = 1` and
`[appearance]` color, font and metric keys. Desktop values override palette
values. Both layers must validate completely, including shadowed tokens. Missing
selected palettes are errors; an absent unselected themes directory is normal.
Names contain 1–48 ASCII letters, digits, hyphens or underscores; Windows device
names are rejected. Only the selected file is read. Every ancestor, the themes
directory and the file use the existing pinned, local, non-reparse handle boundary.
Files retain the 64 KiB, depth and item bounds of the shared TOML reader. Stable
configuration identity includes selected palette bytes or its missing state.
The selected palette has its own safely attached watcher; periodic reattachment
also discovers missing/replaced directories. Deleting a selected file retains
the previous palette and reports an error. Removing its selection restores the
compiled theme after normal stable-set validation.

| Token | Accepted value |
| --- | --- |
| background, foreground, accent | Opaque `#RRGGBB` colors |
| font | Installed family name, 1–80 letters/digits/spaces/hyphens |
| font_size | 8–32 device independent units |
| opacity | Finite number from 0.4 to 1 |
| spacing | 0–24 device independent units |
| clock.format, clock.date | .NET format, up to 128 characters and 256 rendered characters; ISO week W/WW supported |

Clock validation exercises invariant, German, Arabic and Japanese cultures and
representative dates. Controls and invalid format syntax fail with a located key.
System high contrast replaces custom background, foreground and accent with
system brushes and forces full opacity. Legacy highlighted controls share their
normal foreground, so their background uses the matching Window/WindowText
pair in high contrast. Font metrics incorporate the current Windows text scale;
native horizontal bars grow above their configured minimum when needed and
return to that minimum on reset. Display DPI still scales device independent
units normally. Actual-culture clock output is bounded again on every tick.
No XAML, URI fonts, includes,
remote resources, scripts or object type names are accepted by this layer.

# Existing resource inventory

The compiled dictionary is `PlanB Desktop/PlanB Desktop/Themes/PlanB.xaml`.
Shipped overlays are Fade.xaml, Flat Accent.xaml, Flat.xaml, MiniMeow.xaml and
White.xaml. Current tracked XAML uses DynamicResource for the following mapped
colors and font values; styles, templates and icons continue to use their
existing keys. Inventory counts depend on whether test and generated XAML are
included and are not a compatibility contract.
The compiled PlanB dictionary remains the fallback; custom tokens overlay only
these approved existing keys:

| Token | Existing keys |
| --- | --- |
| background | MenuBarBackground, MenuBackgroundGradient, TaskbarTopBackground, TaskbarBottomBackground |
| foreground | MenuHeaderForeground, MenuItemForeground, TaskbarItemForeground |
| accent | MenuItemHoverGradient, MenuHeaderPressedGradient, TaskbarItemActiveBackground |
| font | GlobalFontFamily, DialogFontFamily, DesktopFontFamily, MenuBarFontFamily |
| font_size | MediumFontSize, SmallFontSize, LargeFontSize, preserving their 12:10:14 ratio |

The menu bar captions, Settings, and About use the Windows message font by
default. A configured `appearance.font` supplies the default family for these
surfaces. A font chosen in Settings previews on the menu bar. **Apply font**
saves the choice for the menu bar, Settings, and About.

The Appearance tab also lets you set text and background colors separately for
the menu bar and dock. Theme default uses the original theme brushes. The
combined gradient layers a horizontal tint over the full-width vertical
gradient. Windows high contrast takes precedence over custom bar colors.

All mapped keys have current DynamicResource consumers. Clock text inherits the
menu header foreground. `AppearanceOpacity` and `AppearanceSpacing` are consumed
by original menu/task bars and configured bar surfaces. Existing styles, templates,
icons, booleans and legacy keys are retained. The data-only palette reader never
loads a legacy executable XAML theme or changes its compatibility loader.

Scaled top-level captions use `AppearanceMenuHeaderHeight`; native bar minimums
and configured presentation hosts share `AppearanceMenuHeight`. Both retain
the shipped 22/23 defaults without a metric override or system text scaling.
When metrics are active, sizing includes the larger caption font and template
insets. The task-list template supplies a painted keyboard focus cue.
