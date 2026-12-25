// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Threading;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    // Shared names/timer resources stay lazy, survive native transaction
    // compensation, and retire only after the last task presentation releases.
    internal sealed class TaskNameLifetime<T>(Func<T> create, Action<T> destroy, Func<bool> legacyNeedsNames) : IDisposable where T : class
    {
        private T current;
        private bool disposed;
        internal int Users { get; private set; }
        internal int Holds { get; private set; }
        internal T Current => current;
        internal T Ensure()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return current ??= create() ?? throw new InvalidOperationException("Task name owner required.");
        }
        internal Lease Acquire()
        {
            var value = Ensure(); Users++;
            return new Lease(value, () => { Users--; Trim(); });
        }
        internal IDisposable Hold()
        {
            ObjectDisposedException.ThrowIf(disposed, this); Holds++;
            return new Lease(null, () => { Holds--; Trim(); });
        }
        internal void Trim()
        {
            if (disposed || current == null || Users != 0 || Holds != 0 || legacyNeedsNames()) return;
            var old = current; current = null; destroy(old);
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            var old = current; current = null;
            if (old != null) destroy(old);
        }
        internal sealed class Lease(T value, Action release) : IDisposable
        {
            private Action release = release;
            internal T Value => value;
            public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
        }
    }
}
