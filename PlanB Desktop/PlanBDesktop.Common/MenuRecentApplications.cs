// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Common
{
    // One session-local instance is shared by all bars. No document/window IDs,
    // paths or labels enter history and no disk writer exists. An epoch prevents
    // a launch admitted before clear/disable from repopulating the list later.
    internal sealed class MenuRecentApplications
    {
        internal static MenuRecentApplications Session { get; } = new();
        private readonly object gate = new();
        private readonly List<(string Id, DateTimeOffset At)> entries = new();
        private readonly Func<DateTimeOffset> clock;
        private bool enabled;
        private long epoch;
        internal event EventHandler Changed;
        internal MenuRecentApplications(Func<DateTimeOffset> clock = null) => this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        internal bool Enabled { get { lock (gate) return enabled; } }
        internal long Capture() { lock (gate) return enabled ? epoch : -1; }
        internal void Enable() { lock (gate) { if (enabled) return; enabled = true; epoch++; } Changed?.Invoke(this, EventArgs.Empty); }
        internal void Clear() { lock (gate) { entries.Clear(); epoch++; } Changed?.Invoke(this, EventArgs.Empty); }
        internal void Disable() { lock (gate) { enabled = false; entries.Clear(); epoch++; } Changed?.Invoke(this, EventArgs.Empty); }
        internal void Record(string id, long admittedEpoch)
        {
            lock (gate)
            {
                if (!enabled || admittedEpoch != epoch || !MenuSourceConfiguration.CatalogId(id)) return;
                entries.RemoveAll(e => e.Id == id); entries.Insert(0, (id, clock()));
                if (entries.Count > 20) entries.RemoveRange(20, entries.Count - 20);
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }
        internal IReadOnlyList<string> Read()
        { lock (gate) return enabled ? entries.Where(e => clock() - e.At <= TimeSpan.FromDays(7)).Select(e => e.Id).ToArray() : []; }
    }
}
