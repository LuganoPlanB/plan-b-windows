// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Linq;
using System.Threading;

namespace PlanBDesktop.Common
{
    // Application-lifetime presentation snapshot. Startup and the UI configuration
    // coordinator are the writers. Identity and expensive metadata never change.
    public static class ApplicationAliases
    {
        private sealed record Snapshot(AppNameAliases Aliases, long Revision);
        private static Snapshot current = new(AppNameAliases.Empty, 0);
        public static AppNameAliases Current => Volatile.Read(ref current).Aliases;
        internal static long Revision => Volatile.Read(ref current).Revision;
        public static event EventHandler Changed;

        internal static void Publish(AppNameAliases aliases)
        {
            if (Stage(aliases)) Notify();
        }

        internal static bool Stage(AppNameAliases aliases)
        {
            aliases ??= AppNameAliases.Empty;
            var previous = Current;
            if (Same(previous, aliases)) return false;
            Volatile.Write(ref current, new(aliases, Revision + 1));
            return true;
        }

        internal static void Notify()
        {
            // These are presentation notifications, after the configuration
            // transaction committed. One failed view must not strand other views.
            foreach (EventHandler handler in Changed?.GetInvocationList() ?? Array.Empty<Delegate>())
                try { handler(null, EventArgs.Empty); } catch { }
        }

        private static bool Same(AppNameAliases left, AppNameAliases right) =>
            left.Aumids.Count == right.Aumids.Count && left.Executables.Count == right.Executables.Count &&
            left.Aumids.All(p => right.Aumids.TryGetValue(p.Key, out var value) && value == p.Value) &&
            left.Executables.All(p => right.Executables.TryGetValue(p.Key, out var value) && value == p.Value);
    }
}
