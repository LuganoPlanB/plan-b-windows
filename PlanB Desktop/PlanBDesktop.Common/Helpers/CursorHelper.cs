// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System.Drawing;
using ManagedShell.AppBar;
using System.Windows.Forms;

namespace PlanBDesktop.Common.Helpers
{
    public static class CursorHelper
    {
        public static bool IsCursorOnScreen(Screen screen)
        {
            return IsCursorInRectangle(screen.Bounds);
        }

        public static bool IsCursorOnScreen(AppBarScreen screen)
        {
            return IsCursorInRectangle(screen.Bounds);
        }

        private static bool IsCursorInRectangle(Rectangle bounds)
        {
            var cursorPos = Cursor.Position;

            if (cursorPos.X >= bounds.Left && cursorPos.X <= bounds.Right &&
                cursorPos.Y >= bounds.Top && cursorPos.Y <= bounds.Bottom)
            {
                return true;
            }

            return false;
        }
    }
}
