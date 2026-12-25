// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Infrastructure.ObjectModel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PlanBDesktop.Infrastructure.Services
{
    /// <summary>Session singleton; built after extension startup, shared by every menu bar.</summary>
    public sealed class MenuBarWidgetService : IDisposable
    {
        private readonly IPlanBApplication _application;
        private readonly ExternalWidgetRegistry _external;
        private readonly HashSet<string> _externalIds = new(StringComparer.Ordinal);
        private readonly HashSet<WidgetInstance> _externalInstances = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<FrameworkElement> _externalViews = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<UserControlMenuBarExtension, string> _ids = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<IMenuBar, Host> _hosts = new(ReferenceEqualityComparer.Instance);
        private WidgetHostService _widgets;
        private bool _disposed;
        private int _compatibility;
        private System.Windows.Threading.Dispatcher _dispatcher;
        internal int TrackedViewCount => _hosts.Values.Sum(host => host.TrackedViewCount);
        public MenuBarWidgetService(IPlanBApplication application) : this(application, null) { }
        public MenuBarWidgetService(IPlanBApplication application, ExternalWidgetRegistry external)
        { _application = application; _external = external; }

        public IReadOnlyList<(string InstanceId, Exception Error)> Refresh(IMenuBar bar, Grid panel, string monitorId) => Refresh(bar, panel, monitorId, null);
        public IReadOnlyList<(string InstanceId, Exception Error)> Refresh(IMenuBar bar, Grid panel, string monitorId, HorizontalRegionHost surface)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            panel.Dispatcher.VerifyAccess();
            _dispatcher ??= panel.Dispatcher;
            var extensions = _application.MenuBarExtensions.OfType<UserControlMenuBarExtension>().ToArray();
            if (_widgets == null)
            {
                _ids.Clear();
                _externalIds.Clear();
                var registrations = new List<WidgetRegistration>();
                _compatibility = 0;
                foreach (var extension in extensions)
                {
                    var descriptor = extension.WidgetDescriptor ?? new WidgetDescriptor("compat-" + ++_compatibility, new[] { WidgetLocation.MenuBar });
                    _ids.Add(extension, descriptor.Id);
                    registrations.Add(Registration(extension, descriptor));
                }
                foreach (var registration in _external?.Registrations ?? Array.Empty<WidgetRegistration>())
                {
                    if (registrations.Any(r => r.Descriptor.Id == registration.Descriptor.Id))
                    { _external.Report("External widget ID conflicts with a legacy extension; choose another external- ID."); continue; }
                    _externalIds.Add(registration.Descriptor.Id);
                    registrations.Add(new(registration.Descriptor, context =>
                    {
                        var instance = registration.Create(context);
                        if (instance != null && !_externalInstances.Add(instance))
                            throw new InvalidOperationException("External factory reused an owned instance.");
                        FrameworkElement acquiredView = null;
                        bool mayDispose = true;
                        try
                        {
                            if (instance != null)
                            {
                                var view = instance.View as FrameworkElement ?? throw new InvalidOperationException("External widget requires a WPF view.");
                                if (_externalViews.Contains(view) || !context.Host.CanAttach(view))
                                { mayDispose = false; throw new InvalidOperationException("External factory reused a parented or owned view."); }
                                _externalViews.Add(view); acquiredView = view;
                                view.MinWidth = Math.Max(view.MinWidth, registration.Descriptor.MinimumWidth);
                                view.MinHeight = Math.Max(view.MinHeight, registration.Descriptor.MinimumHeight);
                                ((Host)context.Host).Remember(view, registration.Descriptor.Id, true);
                                return new ExternalInstance(instance, view, (Host)context.Host, _external,
                                    () => { _externalInstances.Remove(instance); _externalViews.Remove(view); });
                            }
                        }
                        catch
                        {
                            _externalInstances.Remove(instance);
                            if (acquiredView != null) _externalViews.Remove(acquiredView);
                            if (mayDispose) instance?.Dispose();
                            throw;
                        }
                        return instance;
                    }));
                }
                _widgets = new WidgetHostService(registrations);
            }
            // Removing an extension retires its views on every bar before its stable ID
            // can be claimed by a replacement definition. Do not retain removed plugins.
            var current = new HashSet<UserControlMenuBarExtension>(extensions, ReferenceEqualityComparer.Instance);
            foreach (var stale in _ids.Keys.Where(extension => !current.Contains(extension)).ToArray())
            {
                _widgets.RetireRegistration(_ids[stale]);
                _ids.Remove(stale);
            }
            if (!_hosts.TryGetValue(bar, out var host))
            {
                host = new Host(bar, panel, monitorId, surface, _external); _hosts.Add(bar, host);
            }
            var failures = new List<(string, Exception)>();
            var placements = new List<WidgetPlacement>();
            // Unconfigured third-party controls remain in their original registration slot.
            foreach (var extension in extensions)
            {
                if (!_ids.TryGetValue(extension, out string id))
                {
                    var descriptor = extension.WidgetDescriptor ?? new WidgetDescriptor("compat-" + ++_compatibility, new[] { WidgetLocation.MenuBar });
                    if (_externalIds.Remove(descriptor.Id))
                    {
                        _widgets.RetireRegistration(descriptor.Id);
                        _external.Report("External widget ID conflicts with a late legacy extension; external definition disabled until restart.");
                    }
                    _widgets.Register(Registration(extension, descriptor));
                    id = descriptor.Id; _ids.Add(extension, id);
                }
                try { if ((surface == null || surface.Includes(LogicalId(id))) && extension.IsEnabled(bar)) placements.Add(new(id, id)); }
                catch (Exception error) { failures.Add((id, error)); }
            }
            if (surface == null || surface.Includes("compatibility"))
                foreach (var id in _externalIds)
                    if (!_hosts.Values.Any(other => !ReferenceEquals(other, host) && other.MonitorId == monitorId && other.ActiveExternal.Contains(id)) &&
                        _external.Placement(id) is { } placement) placements.Add(placement);
            foreach (var failure in _widgets.ReconcileWidgets(host, placements))
                if (_externalIds.Contains(failure.InstanceId))
                    _external.Report("External widget view failed; remove its trusted DLL and restart or use /recovery=true.");
                else failures.Add(failure);
            var views = _widgets.Views(host.BarId);
            panel.ColumnDefinitions.Clear();
            for (int i = 0; i < views.Count; i++)
            {
                if (surface == null)
                {
                    panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Grid.SetColumn((UIElement)views[i], i); // Ordering never reparents a retained view.
                }
            }
            return failures.AsReadOnly();
        }
        private static string LogicalId(string id) => id.StartsWith("compat-", StringComparison.Ordinal) || id.StartsWith("external-", StringComparison.Ordinal) ? "compatibility" : id;
        private static WidgetRegistration Registration(UserControlMenuBarExtension extension, WidgetDescriptor descriptor) => new(descriptor, context =>
        {
            var host = (Host)context.Host;
            var instance = new Instance(extension, host.Bar, descriptor);
            host.Remember(instance.View, descriptor.Id); return instance;
        });

        public void Remove(IMenuBar bar)
        {
            if (_hosts.Remove(bar, out var host)) _widgets?.Unmount(host.BarId);
        }
        public void Reset()
        {
            if (_dispatcher != null && !_dispatcher.CheckAccess()) { _dispatcher.Invoke(Reset); return; }
            try { _widgets?.Dispose(); }
            finally { _widgets = null; _hosts.Clear(); _ids.Clear(); }
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Reset();
        }
        private sealed class Host : IWidgetHost
        {
            internal readonly IMenuBar Bar;
            private readonly Grid _panel;
            private readonly HorizontalRegionHost surface;
            private sealed record Id(string Value, bool External);
            private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Id> ids = new();
            private readonly ExternalWidgetRegistry external;
            internal readonly HashSet<string> ActiveExternal = new(StringComparer.Ordinal);
            internal int TrackedViewCount => ids.Count();
            public string BarId { get; } = Guid.NewGuid().ToString("N");
            public string MonitorId { get; }
            public WidgetLocation Location => WidgetLocation.MenuBar;
            internal Host(IMenuBar bar, Grid panel, string monitorId, HorizontalRegionHost surface, ExternalWidgetRegistry external)
            { Bar = bar; _panel = panel; MonitorId = monitorId; this.surface = surface; this.external = external; }
            internal void Remember(object view, string id, bool isExternal = false) => ids.AddOrUpdate(view, new Id(id, isExternal));
            internal void Forget(object view) => ids.Remove(view);
            public bool HasService(Type type) => type == typeof(IMenuBar);
            public bool CanAttach(object view) => view is FrameworkElement element && element.Parent == null && VisualTreeHelper.GetParent(element) == null;
            public void Attach(object view)
            {
                if (!ids.TryGetValue(view, out var id)) throw new InvalidOperationException("Unknown widget view.");
                if (surface == null) _panel.Children.Add((UIElement)view);
                else surface.Attach(BarId + id.Value, LogicalId(id.Value), (FrameworkElement)view);
                if (id.External) ActiveExternal.Add(id.Value);
            }
            public void Detach(object view)
            {
                ids.TryGetValue(view, out var id);
                try
                {
                    if (surface != null && id != null) surface.Detach(BarId + id.Value);
                    if (_panel.Children.Contains((UIElement)view)) _panel.Children.Remove((UIElement)view);
                }
                catch when (id?.External == true)
                { external?.Report("External widget presentation cleanup failed; restart in recovery mode."); }
                finally { ids.Remove(view); if (id != null) ActiveExternal.Remove(id.Value); }
            }
        }
        private sealed class ExternalInstance(WidgetInstance inner, FrameworkElement view, Host host, ExternalWidgetRegistry registry, Action release) : WidgetInstance
        {
            public override object View => view;
            protected override void OnAttach(WidgetContext context) => inner.Attach(context);
            protected override void OnUpdate(WidgetContext context) => inner.Update(context);
            protected override void OnDetach()
            { try { inner.Detach(); } catch { registry.Report("External widget detach failed; restart in recovery mode."); } }
            protected override void OnDispose()
            {
                try { inner.Dispose(); }
                catch { registry.Report("External widget cleanup failed; restart in recovery mode."); }
                finally { host.Forget(view); release(); }
            }
        }
        private sealed class Instance : WidgetInstance
        {
            private readonly UserControlMenuBarExtension _extension;
            private readonly IMenuBar _bar;
            private readonly UserControl _view;
            internal Instance(UserControlMenuBarExtension extension, IMenuBar bar, WidgetDescriptor descriptor)
            {
                _extension = extension; _bar = bar;
                _view = extension.StartControl(bar) ?? throw new InvalidOperationException("Widget unavailable.");
                _view.MinWidth = Math.Max(_view.MinWidth, descriptor.MinimumWidth);
                _view.MinHeight = Math.Max(_view.MinHeight, descriptor.MinimumHeight);
            }
            public override object View => _view;
            protected override void OnAttach(WidgetContext context) { }
            protected override void OnUpdate(WidgetContext context) { }
            protected override void OnDetach() { }
            protected override void OnDispose() => _extension.StopControl(_bar, _view);
        }
    }
}
