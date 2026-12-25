// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

namespace PlanBDesktop.Taskbar
{
    // Persisted mode 0 mirrors all windows, 1 filters by screen and 2 mirrors
    // only on primary. A disconnected window remains reachable on primary.
    internal static class TaskbarFilter
    {
        internal static bool TracksDisplays(bool multipleBars, int mode) => multipleBars && mode != 0;

        internal static bool ShowsAll(bool multipleBars, int mode, bool primary) =>
            !TracksDisplays(multipleBars, mode) || (mode == 2 && primary);

        // Mirrored buttons must not compete for the minimize animation target.
        internal static bool ReportsButtonBounds(bool primary, int mode) => primary || mode == 1;

        internal static bool MatchesScreen(bool primary, bool sameMonitor, bool validMonitor) =>
            sameMonitor || (primary && !validMonitor);
        // Configured layouts can put windows on a secondary display while the
        // primary has only a popup. Reachability follows actual widget hosts.
        internal static bool ShowsConfigured(int mode, bool fallback, bool sameMonitor, bool represented) =>
            mode == 0 || mode == 2 && fallback || sameMonitor || fallback && !represented;
    }
}
