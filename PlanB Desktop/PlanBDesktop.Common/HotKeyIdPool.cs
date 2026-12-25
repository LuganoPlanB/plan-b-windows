// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Common
{
    // Application IDs are independent of virtual keys/modifiers. Ownership
    // survives failed native removal. Allocation rotates before reusing IDs.
    internal sealed class HotKeyIdPool
    {
        internal const int MaximumApplicationId = 0xBFFF;
        private readonly int maximum;
        private int next = 1;
        private readonly Dictionary<int, Lease> leases = new();
        private sealed record Lease(object Owner, int Key, uint Modifiers);
        internal HotKeyIdPool(int maximum = MaximumApplicationId)
        {
            if (maximum is < 1 or > MaximumApplicationId) throw new ArgumentOutOfRangeException(nameof(maximum));
            this.maximum = maximum;
        }
        internal bool TryAcquire(object owner, int key, uint modifiers, Func<int, bool> register, out int id)
        {
            id = 0;
            if (owner == null || key is < 1 or > 255 || (modifiers & ~0x400fu) != 0) return false;
            lock (leases)
            {
                if (leases.Values.Any(value => ReferenceEquals(value.Owner, owner) || value.Key == key && value.Modifiers == (modifiers & 0xf))) return false;
                for (int attempt = 0; attempt < maximum; attempt++)
                {
                    int candidate = next; next = next == maximum ? 1 : next + 1;
                    if (leases.ContainsKey(candidate)) continue;
                    leases.Add(candidate, new(owner, key, modifiers & 0xf));
                    bool acquired = false;
                    try
                    {
                        if (!register(candidate)) return false;
                        acquired = true; id = candidate; return true;
                    }
                    finally { if (!acquired) leases.Remove(candidate); }
                }
                return false;
            }
        }
        internal bool Release(object owner, int id, Func<int, bool> unregister)
        {
            lock (leases)
            {
                if (!leases.TryGetValue(id, out var lease) || !ReferenceEquals(lease.Owner, owner)) return false;
                if (!unregister(id)) return false;
                leases.Remove(id); return true;
            }
        }
        // A queued notification for a retired ID cannot dispatch a different
        // chord after that ID is reused. MOD_NOREPEAT is registration behavior.
        internal static bool MatchesMessage(int key, uint modifiers, long parameter) =>
            ((parameter >> 16) & 0xffff) == key && ((uint)parameter & 0xf) == (modifiers & 0xf);
    }
}
