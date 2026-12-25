// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.Linq;
using PlanBDesktop.Common;

namespace PlanBDesktop.MenuBar
{
    internal static class MainMenuLayout
    {
        // Identifiers are command registrations, never translated labels.
        // An empty slot separates groups. Hidden commands stay in their slots.
        private static readonly string[] Order = MenuDocument.Default.Menus[0].Items
            .Where(item => item.Kind != MenuReferenceKind.Extensions)
            .Select(item => item.Kind == MenuReferenceKind.Separator ? "" : item.Target).ToArray();

        internal static IReadOnlyList<string> Commands { get; } = Array.AsReadOnly(Order);
        internal static int ExtensionIndex => Array.IndexOf(Order, "OpenWindowsSettings") + 1;

        // The compatibility command API stays callable until all renderers have
        // migrated. The explicit slot is independent of skipped registrations.
        internal static MenuDocument Default => MenuDocument.Default;
    }
}
