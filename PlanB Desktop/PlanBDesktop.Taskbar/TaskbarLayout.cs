// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using ManagedShell.Common.Enums;

namespace PlanBDesktop.Taskbar
{
    internal static class TaskbarLayout
    {
        // Other styles use the application as the category. Only style 2
        // also replaces the individual buttons with one per group in Taskbar.xaml.
        internal static bool UsesProgramCategories(int groupingStyle) => groupingStyle == 0;

        internal static int IconPadding(IconSize size) => size switch
        {
            IconSize.Large => 16,
            IconSize.Medium => 8,
            _ => 0
        };

        internal static (double Width, bool Condensed) FitButtons(
            double width, double quickLaunch, double leadingWidth, double taskList,
            int groups, int windows, int groupingStyle, int preferredWidth)
        {
            // Measurements are in WPF units. Keep the existing border overlap,
            // group spacing and outer margins for the measured leading region.
            double available = width - quickLaunch - (leadingWidth - 5) - taskList - (groups * 4 - 3) - 11;
            int buttons = groupingStyle == 2 ? groups : windows;
            double fit = Math.Floor(available / buttons);
            return fit > preferredWidth ? (preferredWidth, false) : (fit, true);
        }

        internal static string StylePrefix(bool top, bool fullWidth) =>
            "PlanBTaskbar" + (top ? "Top" : "") + (fullWidth ? "Full" : "");
    }
}
