// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Taskbar
{
    /// <summary>One eligible presentation reports bounds for each live window identity.</summary>
    public sealed class TaskGeometryOwners
    {
        private readonly Dictionary<object, List<Lease>> owners = new(ReferenceEqualityComparer.Instance);
        internal int TargetCount => owners.Count;
        internal int ClaimCount => owners.Values.Sum(claims => claims.Count);
        public IDisposable Track(object target, object presenter, Func<bool> eligible)
        {
            ArgumentNullException.ThrowIfNull(target); ArgumentNullException.ThrowIfNull(presenter); ArgumentNullException.ThrowIfNull(eligible);
            if (!owners.TryGetValue(target, out var claims)) owners.Add(target, claims = new());
            var lease = new Lease(this, target, presenter, eligible); claims.Add(lease); return lease;
        }
        public bool IsOwner(object target, object presenter) => target != null && owners.TryGetValue(target, out var claims) &&
            ReferenceEquals(claims.FirstOrDefault(claim => claim.Eligible())?.Presenter, presenter);
        private sealed class Lease(TaskGeometryOwners registry, object target, object presenter, Func<bool> eligible) : IDisposable
        {
            internal object Presenter => presenter;
            internal bool Eligible() => eligible();
            private bool disposed;
            public void Dispose()
            {
                if (disposed) return; disposed = true;
                var claims = registry.owners[target]; claims.Remove(this);
                if (claims.Count == 0) registry.owners.Remove(target);
            }
        }
    }
}
