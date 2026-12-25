// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using ManagedShell.AppBar;

namespace PlanBDesktop.Common
{
    // Keep the numeric values in existing profiles independent of ManagedShell's enum order.
    internal static class BarPlacement
    {
        internal static AppBarMode TaskbarMode(int setting) => setting switch
        {
            1 => AppBarMode.None,
            2 => AppBarMode.AutoHide,
            _ => AppBarMode.Normal
        };

        internal static bool TaskbarAutoHides(int setting) => TaskbarMode(setting) == AppBarMode.AutoHide;

        internal static AppBarMode MenuMode(bool autoHide) =>
            autoHide ? AppBarMode.AutoHide : AppBarMode.Normal;

        // Recovery must retain Windows task access when preferences or layouts refresh.
        internal static bool ShouldHideExplorerTaskbar(bool replacementEnabled, bool recovery) =>
            replacementEnabled && !recovery;

        internal static bool AutoHideConflict(bool menuAutoHide, int taskbarMode,
            AppBarEdge menuEdge, AppBarEdge taskbarEdge) =>
            menuAutoHide && TaskbarAutoHides(taskbarMode) && menuEdge == taskbarEdge;

        // Explorer orders registered bars. A change to the menu edge requires
        // re-registration even when the bars no longer share the same edge.
        internal static bool ShouldReorderTaskbar(AppBarMode mode,
            bool menuEdgeChanged, bool sameEdge) =>
            mode == AppBarMode.Normal && (menuEdgeChanged || sameEdge);
    }
}
