// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PlanBDesktop.Infrastructure.ObjectModel;

namespace PlanBDesktop.MenuBar
{
    /// <summary>Per-surface adapter: shared definitions, privately owned WPF parents.</summary>
    internal sealed class NavigationWidgetHost : IWidgetHost, IDisposable
    {
        private WidgetHostService widgets;
        private IReadOnlyList<(string Token, string Id, object View, Action Release)> current = Array.Empty<(string, string, object, Action)>();
        private readonly ItemsControl items;
        private readonly Panel panel;
        private readonly HorizontalRegionHost surface;
        private readonly Dictionary<object, string> mounted = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, string> widgetIds = new();
        private readonly Dictionary<string, (object View, Action Release)> pending = new();
        internal static readonly string[] Ids = { "plan-b", "programs", "places", "menu", "stacks" };
        public string BarId { get; } = Guid.NewGuid().ToString("N");
        public string MonitorId { get; }
        public WidgetLocation Location => WidgetLocation.MenuBar;
        internal NavigationWidgetHost(ItemsControl items, Panel panel, string monitor, HorizontalRegionHost surface = null)
        {
            this.items = items; this.panel = panel; MonitorId = monitor; this.surface = surface;
            widgets = CreateService();
        }
        private WidgetHostService CreateService() => new(Ids.Select(id => new WidgetRegistration(
                new WidgetDescriptor(id, new[] { WidgetLocation.MenuBar }, settings: new Dictionary<string, WidgetSetting>
                { ["view"] = new(typeof(string), "") }), context => new Instance(pending[(string)context.Settings["view"]]))));
        internal void Reconcile(IReadOnlyList<(string Token, string Id, object View, Action Release)> views)
        {
            var retained = widgets.Views(BarId);
            if (views.Any(view => !retained.Contains(view.View) && !CanAttach(view.View)))
                throw new InvalidOperationException("Navigation view already has a parent.");
            foreach (var view in views) { pending[view.Token] = (view.View, view.Release); widgetIds[view.Token] = view.Id; }
            var previous = current;
            try
            {
                var failures = widgets.ReconcileWidgets(this, views.Select(view => new WidgetPlacement(view.Token, view.Id,
                    new Dictionary<string, object> { ["view"] = view.Token })).ToArray());
                if (failures.Count != 0) throw new AggregateException(failures.Select(failure => failure.Error));
                if (items != null && surface == null)
                    for (int i = 0; i < views.Count; i++)
                    {
                        if (ReferenceEquals(items.Items[i], views[i].View)) continue;
                        items.Items.Remove(views[i].View); items.Items.Insert(i, views[i].View);
                    }
                current = views.ToArray();
            }
            catch
            {
                // Root owners are retired by the renderer only after presentation commits.
                // Recreate host bookkeeping as well as the WPF parents on rollback.
                widgets.Dispose(); widgets = CreateService();
                foreach (var view in current) pending[view.Token] = (view.View, view.Release);
                var restored = widgets.ReconcileWidgets(this, current.Select(view => new WidgetPlacement(view.Token, view.Id,
                    new Dictionary<string, object> { ["view"] = view.Token })).ToArray());
                if (restored.Count != 0) throw new AggregateException(restored.Select(failure => failure.Error));
                throw;
            }
            finally
            {
                pending.Clear();
                var retainedTokens = current.Select(view => view.Token).ToHashSet(StringComparer.Ordinal);
                foreach (string token in widgetIds.Keys.Where(token => !retainedTokens.Contains(token)).ToArray()) widgetIds.Remove(token);
            }
            foreach (var old in previous.Where(old => !views.Any(view => view.Token == old.Token))) old.Release?.Invoke();
        }
        public bool HasService(Type type) => false;
        public bool CanAttach(object view) => view is FrameworkElement element && element.Parent == null && VisualTreeHelper.GetParent(element) == null;
        public void Attach(object view)
        {
            if (surface != null)
            {
                string token = pending.First(pair => ReferenceEquals(pair.Value.View, view)).Key;
                mounted[view] = token; surface.Attach(token, widgetIds[token], (FrameworkElement)view);
            }
            else if (items != null) items.Items.Add(view); else panel.Children.Add((UIElement)view);
        }
        public void Detach(object view)
        {
            if (view is MenuItem root) root.IsSubmenuOpen = false;
            if (surface != null && mounted.Remove(view, out var token)) surface.Detach(token);
            else if (items != null) items.Items.Remove(view); else panel.Children.Remove((UIElement)view);
        }
        public void Dispose()
        {
            widgets.Dispose(); var previous = current; current = Array.Empty<(string, string, object, Action)>();
            foreach (var view in previous) view.Release?.Invoke();
        }
        private sealed class Instance((object View, Action Release) entry) : WidgetInstance
        {
            public override object View => entry.View;
            protected override void OnAttach(WidgetContext context) { }
            protected override void OnUpdate(WidgetContext context) { }
            protected override void OnDetach() { }
        }
    }
}
