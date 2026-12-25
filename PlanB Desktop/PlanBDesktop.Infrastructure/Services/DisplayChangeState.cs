// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using PlanBDesktop.Infrastructure.ObjectModel;

namespace PlanBDesktop.Infrastructure.Services
{
    // Access only on the owning dispatcher. Each reason runs at most once per drain;
    // window actions can synchronously produce the notification being handled.
    internal sealed class DisplayChangeState
    {
        private readonly Queue<WindowManagerEventReason> pending = new Queue<WindowManagerEventReason>();
        private readonly HashSet<WindowManagerEventReason> seen = new HashSet<WindowManagerEventReason>();
        internal bool IsProcessing { get; private set; }
        internal int PendingCount => pending.Count;
        internal static bool ShouldRefresh(WindowManagerEventReason reason) => reason != WindowManagerEventReason.WorkArea;

        internal static void AddMissing<TService>(IEnumerable<TService> services, string deviceName,
            Func<TService, string, bool> hasWindow, Action<TService> add)
        {
            foreach (var service in services)
                if (!hasWindow(service, deviceName)) add(service);
        }

        internal void Request(WindowManagerEventReason reason, Action<bool> setState, Action<WindowManagerEventReason> apply)
        {
            if (IsProcessing && !seen.Add(reason)) return;
            if (!pending.Contains(reason)) pending.Enqueue(reason);
            if (IsProcessing) return;
            IsProcessing = true;
            seen.UnionWith(pending);
            try
            {
                setState(true);
                while (pending.Count > 0) apply(pending.Dequeue());
            }
            finally
            {
                // A failed callback is consumed. Other reasons survive for the next request.
                try { setState(false); }
                finally { IsProcessing = false; seen.Clear(); }
            }
        }
    }

    internal sealed class DisplayTopology
    {
        internal string DeviceName { get; }
        internal Rectangle Bounds { get; }
        internal bool Primary { get; }
        internal DisplayTopology(string deviceName, Rectangle bounds, bool primary)
        {
            DeviceName = deviceName;
            Bounds = bounds;
            Primary = primary;
        }

        internal static bool Matches(IEnumerable<DisplayTopology> previous, IEnumerable<DisplayTopology> current)
        {
            var left = previous.OrderBy(s => s.DeviceName, StringComparer.Ordinal).ToArray();
            var right = current.OrderBy(s => s.DeviceName, StringComparer.Ordinal).ToArray();
            return left.Length == right.Length && left.Zip(right, (a, b) =>
                a.DeviceName == b.DeviceName && a.Bounds == b.Bounds && a.Primary == b.Primary).All(same => same);
        }
    }

    internal static class ScreenCacheCompatibility
    {
        internal static bool TryReset(Type screenType)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var field = screenType.GetField("screens", flags) ?? screenType.GetField("s_screens", flags);
            if (field == null || field.IsInitOnly || !field.FieldType.IsArray) return false;
            try { field.SetValue(null, null); return true; }
            catch (MemberAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }
    }
}
