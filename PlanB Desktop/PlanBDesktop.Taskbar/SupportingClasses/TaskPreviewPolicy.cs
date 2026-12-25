// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    /// <summary>Per-window suppression seam for later identity rules. A display label
    /// never identifies a rule target. Owned by the same lifetime as TaskDisplayNames.</summary>
    public sealed class TaskPreviewPolicy : INotifyPropertyChanged, IDisposable
    {
        private readonly HashSet<object> suppressed = new HashSet<object>(ReferenceEqualityComparer.Instance);
        private bool disposed;
        internal const int MaximumThumbnails = 5;
        internal static bool CanShow(bool enabled, bool composition, int groupCount) =>
            enabled && composition && groupCount > 0 && groupCount <= MaximumThumbnails;
        internal bool Allows(object window, bool enabled, bool composition, int groupCount, bool currentMember, bool knownIdentity) =>
            CanShow(enabled, composition, groupCount) && currentMember && knownIdentity && !IsSuppressed(window);
        public event PropertyChangedEventHandler PropertyChanged;
        public bool IsSuppressed(object window) => disposed || window == null || suppressed.Contains(window);
        public void SetSuppressed(object window, bool value)
        {
            ArgumentNullException.ThrowIfNull(window);
            if (disposed) return;
            bool changed = value ? suppressed.Add(window) : suppressed.Remove(window);
            if (changed) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSuppressed)));
        }
        internal void Forget(object window) => suppressed.Remove(window);
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; suppressed.Clear();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSuppressed)));
        }
    }
}
