// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using ManagedShell.AppBar;

namespace PlanBDesktop.Common
{
    internal readonly record struct BarRectangle(double Left, double Top, double Width, double Height)
    {
        internal double Right => Left + Width;
        internal double Bottom => Top + Height;
    }

    internal static class BarGeometry
    {
        internal static bool IsVertical(AppBarEdge edge) => edge is AppBarEdge.Left or AppBarEdge.Right;
        internal static bool LauncherWidget(string id) => id is "quicklaunch" or "task-list";
        private static bool Valid(BarRectangle rect) => double.IsFinite(rect.Left) && double.IsFinite(rect.Top) &&
            double.IsFinite(rect.Width) && double.IsFinite(rect.Height) && double.IsFinite(rect.Right) && double.IsFinite(rect.Bottom) && rect.Width > 0 && rect.Height > 0;

        // Screen/returned bounds are physical pixels; thickness/offset are DIP.
        // Match the native owner's rounding without assuming a zero origin.
        internal static BarRectangle Frame(BarRectangle screen, AppBarEdge edge, double thickness, double dpi, double offset = 0)
        {
            if (!Valid(screen) || !double.IsFinite(dpi) || dpi <= 0 || !double.IsFinite(thickness) || thickness <= 0 ||
                !double.IsFinite(offset) || offset < 0 || edge is not (AppBarEdge.Left or AppBarEdge.Right or AppBarEdge.Top or AppBarEdge.Bottom))
                throw new ArgumentException("Invalid bar geometry.");
            double size = Math.Round(thickness * dpi), inset = Math.Round(offset * dpi);
            if (size < 1 || size + inset > (IsVertical(edge) ? screen.Width : screen.Height)) throw new ArgumentException("Bar does not fit screen.");
            return edge switch
            {
                AppBarEdge.Left => new(screen.Left + inset, screen.Top, size, screen.Height),
                AppBarEdge.Right => new(screen.Right - inset - size, screen.Top, size, screen.Height),
                AppBarEdge.Top => new(screen.Left, screen.Top + inset, screen.Width, size),
                _ => new(screen.Left, screen.Bottom - inset - size, screen.Width, size)
            };
        }

        // Logical room facing the desktop. Native popup placement remains at
        // the platform adapter and may further constrain against the work area.
        internal static (double Width, double Height) PopupRoom(BarRectangle screen, BarRectangle owner, AppBarEdge edge)
        {
            if (!Valid(screen) || !Valid(owner) || edge is not (AppBarEdge.Left or AppBarEdge.Right or AppBarEdge.Top or AppBarEdge.Bottom) ||
                owner.Left < screen.Left - 0.01 || owner.Top < screen.Top - 0.01 || owner.Right > screen.Right + 0.01 || owner.Bottom > screen.Bottom + 0.01)
                throw new ArgumentException("Invalid popup geometry.");
            double width = edge == AppBarEdge.Left ? screen.Right - owner.Right : edge == AppBarEdge.Right ? owner.Left - screen.Left : screen.Width;
            double height = edge == AppBarEdge.Top ? screen.Bottom - owner.Bottom : edge == AppBarEdge.Bottom ? owner.Top - screen.Top : owner.Height;
            return (Math.Max(1, Math.Min(450, width)), Math.Max(1, Math.Min(400, height)));
        }
    }
}
