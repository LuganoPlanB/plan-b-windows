// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Structs;
using System;
using System.Collections.Generic;

namespace PlanBDesktop.Application.Interfaces
{
    /// <summary>Per-bar adapter with stable identity/location. Lifecycle calls run on the owning UI thread.
    /// Detach removes only this host's parent and must tolerate a failed Attach.</summary>
    public interface IWidgetHost
    {
        string BarId { get; }
        string MonitorId { get; }
        WidgetLocation Location { get; }
        bool HasService(Type service);
        bool CanAttach(object view);
        void Attach(object view);
        void Detach(object view);
    }

    public sealed record WidgetContext(IWidgetHost Host, IReadOnlyDictionary<string, object> Settings);

    /// <summary>
    /// Creates a fresh, unparented instance. A throwing factory must release its own partial
    /// allocations; resource acquisition should normally occur in OnAttach after ownership transfers.
    /// </summary>
    public sealed record WidgetRegistration(WidgetDescriptor Descriptor, Func<WidgetContext, WidgetInstance> Create);
    public sealed record WidgetPlacement(string InstanceId, string WidgetId, IReadOnlyDictionary<string, object> Settings = null);

    /// <summary>One view lifetime, owned exclusively by WidgetHostService after creation.</summary>
    public abstract class WidgetInstance : IDisposable
    {
        private bool _attached;
        private bool _disposed;
        public abstract object View { get; }
        public void Attach(WidgetContext context)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_attached) return;
            _attached = true; // Detach must compensate even a partially failed OnAttach.
            OnAttach(context);
        }
        public void Update(WidgetContext context)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_attached) throw new InvalidOperationException("Widget is detached.");
            OnUpdate(context);
        }
        public void Detach()
        {
            if (!_attached) return;
            _attached = false;
            OnDetach();
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { Detach(); }
            finally { OnDispose(); }
        }
        protected abstract void OnAttach(WidgetContext context);
        protected abstract void OnUpdate(WidgetContext context);
        protected abstract void OnDetach();
        protected virtual void OnDispose() { }
    }
}
