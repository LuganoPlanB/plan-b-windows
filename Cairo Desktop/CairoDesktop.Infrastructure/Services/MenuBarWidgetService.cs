// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Infrastructure.ObjectModel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CairoDesktop.Infrastructure.Services
{
    /// <summary>Session singleton; built after extension startup, shared by every menu bar.</summary>
    public sealed class MenuBarWidgetService : IDisposable
    {
        private readonly ICairoApplication _application;
        private readonly Dictionary<UserControlMenuBarExtension, string> _ids = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<IMenuBar, Host> _hosts = new(ReferenceEqualityComparer.Instance);
        private WidgetHostService _widgets;
        private bool _disposed;
        private int _compatibility;
        private System.Windows.Threading.Dispatcher _dispatcher;
        public MenuBarWidgetService(ICairoApplication application) => _application = application;

        public IReadOnlyList<(string InstanceId, Exception Error)> Refresh(IMenuBar bar, Grid panel, string monitorId)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            panel.Dispatcher.VerifyAccess();
            _dispatcher ??= panel.Dispatcher;
            var extensions = _application.MenuBarExtensions.OfType<UserControlMenuBarExtension>().ToArray();
            if (_widgets == null)
            {
                _ids.Clear();
                var registrations = new List<WidgetRegistration>();
                _compatibility = 0;
                foreach (var extension in extensions)
                {
                    var descriptor = extension.WidgetDescriptor ?? new WidgetDescriptor("compat-" + ++_compatibility, new[] { WidgetLocation.MenuBar });
                    _ids.Add(extension, descriptor.Id);
                    registrations.Add(new(descriptor, context => new Instance(extension, ((Host)context.Host).Bar, descriptor)));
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
                host = new Host(bar, panel, monitorId); _hosts.Add(bar, host);
            }
            var failures = new List<(string, Exception)>();
            var placements = new List<WidgetPlacement>();
            // Unconfigured third-party controls remain in their original registration slot.
            foreach (var extension in extensions)
            {
                if (!_ids.TryGetValue(extension, out string id))
                {
                    var descriptor = extension.WidgetDescriptor ?? new WidgetDescriptor("compat-" + ++_compatibility, new[] { WidgetLocation.MenuBar });
                    _widgets.Register(new(descriptor, context => new Instance(extension, ((Host)context.Host).Bar, descriptor)));
                    id = descriptor.Id; _ids.Add(extension, id);
                }
                try { if (extension.IsEnabled(bar)) placements.Add(new(id, id)); }
                catch (Exception error) { failures.Add((id, error)); }
            }
            failures.AddRange(_widgets.ReconcileWidgets(host, placements));
            var views = _widgets.Views(host.BarId);
            panel.ColumnDefinitions.Clear();
            for (int i = 0; i < views.Count; i++)
            {
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn((UIElement)views[i], i); // Ordering never reparents a retained view.
            }
            return failures.AsReadOnly();
        }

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
            public string BarId { get; } = Guid.NewGuid().ToString("N");
            public string MonitorId { get; }
            public WidgetLocation Location => WidgetLocation.MenuBar;
            internal Host(IMenuBar bar, Grid panel, string monitorId) { Bar = bar; _panel = panel; MonitorId = monitorId; }
            public bool HasService(Type type) => type == typeof(IMenuBar);
            public bool CanAttach(object view) => view is FrameworkElement element && element.Parent == null && VisualTreeHelper.GetParent(element) == null;
            public void Attach(object view) => _panel.Children.Add((UIElement)view);
            public void Detach(object view) { if (_panel.Children.Contains((UIElement)view)) _panel.Children.Remove((UIElement)view); }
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
