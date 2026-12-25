// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using ManagedShell.AppBar;

namespace PlanBDesktop.Common
{
    public enum BarSetting { MenuAutoHide, MenuEdge, TaskbarMode, TaskbarEdge }
    public readonly record struct BarSettingChange(BarSetting Setting, int Value);

    public static class BarSettingsPolicy
    {
        public static BarSettings Resolve(BarSettings desired, bool prioritizeMenuAutoHide)
        {
            ArgumentNullException.ThrowIfNull(desired);
            if (!BarPlacement.AutoHideConflict(desired.MenuAutoHide, desired.TaskbarMode.Raw, desired.MenuEdge, desired.TaskbarEdge))
                return desired;
            return prioritizeMenuAutoHide
                ? desired with { TaskbarEdge = desired.MenuEdge == AppBarEdge.Top ? AppBarEdge.Bottom : AppBarEdge.Top }
                : desired with { MenuAutoHide = false };
        }

        // The dependent change must be applied and notified before the requested
        // change. Existing listeners observe these intermediate states synchronously.
        public static IReadOnlyList<BarSettingChange> Change(BarSettings current, BarSetting setting, int value)
        {
            ArgumentNullException.ThrowIfNull(current);
            var changes = new List<BarSettingChange>();
            switch (setting)
            {
                case BarSetting.MenuAutoHide:
                    if (value is not (0 or 1) || current.MenuAutoHide == (value == 1)) break;
                    if (BarPlacement.AutoHideConflict(value == 1, current.TaskbarMode.Raw, current.MenuEdge, current.TaskbarEdge))
                        changes.Add(new(BarSetting.TaskbarEdge, (int)(current.MenuEdge == AppBarEdge.Top ? AppBarEdge.Bottom : AppBarEdge.Top)));
                    changes.Add(new(setting, value));
                    break;
                case BarSetting.TaskbarMode:
                    if (value == current.TaskbarMode.Raw) break;
                    if (BarPlacement.AutoHideConflict(current.MenuAutoHide, value, current.MenuEdge, current.TaskbarEdge))
                        changes.Add(new(BarSetting.MenuAutoHide, 0));
                    changes.Add(new(setting, value));
                    break;
                case BarSetting.MenuEdge:
                case BarSetting.TaskbarEdge:
                    if (value != (int)AppBarEdge.Top && value != (int)AppBarEdge.Bottom) break;
                    bool menu = setting == BarSetting.MenuEdge;
                    if ((AppBarEdge)value == (menu ? current.MenuEdge : current.TaskbarEdge)) break;
                    if (BarPlacement.AutoHideConflict(current.MenuAutoHide, current.TaskbarMode.Raw,
                        menu ? (AppBarEdge)value : current.MenuEdge, menu ? current.TaskbarEdge : (AppBarEdge)value))
                        changes.Add(new(BarSetting.MenuAutoHide, 0));
                    changes.Add(new(setting, value));
                    break;
            }
            return changes.AsReadOnly();
        }
    }
}
