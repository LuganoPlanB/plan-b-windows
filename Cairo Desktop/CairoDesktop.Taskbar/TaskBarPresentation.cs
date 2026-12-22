// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.AppGrabber;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Taskbar.SupportingClasses;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace CairoDesktop.Taskbar
{
    internal sealed class TaskBarPresentation : IDisposable
    {
        private readonly CairoAppBarWindow owner;
        private readonly HorizontalRegionHost surface;
        private readonly Settings settings;
        private readonly IWindowManager windows;
        private readonly ICollectionView running;
        private readonly TaskbarWidgets view = new();
        private readonly TaskWidgetContext context;
        private readonly Func<IReadOnlyList<string>> windowMonitors;
        private readonly IDesktopManager desktop;
        private bool disposed;
        private readonly Func<TaskNameLifetime<TaskDisplayNames>.Lease> acquireNames;
        private readonly Action<string> checkpoint;
        private TaskNameLifetime<TaskDisplayNames>.Lease namesLease;
        private TaskDisplayNames observedNames;
        private void ObserveRules(TaskDisplayNames names)
        {
            if (ReferenceEquals(observedNames, names)) return;
            if (observedNames != null) observedNames.RulePresentationChanged -= RulesChanged;
            observedNames = names;
            if (observedNames != null) observedNames.RulePresentationChanged += RulesChanged;
        }
        internal bool IsPopupOpen => view.Popup.IsOpen;
        internal TaskBarPresentation(CairoAppBarWindow owner, HorizontalRegionHost surface, Settings settings,
            IWindowManager windows, ShellManager shell, IDesktopManager desktop, IAppGrabber catalog, ICommandService commands,
            TaskCategoryNames categories, TaskWidgetRuntime widgets, IReadOnlyList<string> ids,
            Func<IReadOnlyList<string>> windowMonitors, Action<bool> popupState,
            Func<TaskNameLifetime<TaskDisplayNames>.Lease> acquireNames, Action<string> checkpoint)
        {
            this.owner = owner; this.surface = surface; this.settings = settings; this.windows = windows;
            this.windowMonitors = windowMonitors;
            this.desktop = desktop;
            this.acquireNames = acquireNames; this.checkpoint = checkpoint;
            try
            {
                if (NeedsNames(ids)) { namesLease = acquireNames(); checkpoint("names-acquired"); }
                running = shell.Tasks.CreateGroupedWindowsCollection(); running.Filter = Filter;
                ObserveRules(namesLease?.Value);
                context = new TaskWidgetContext(settings, catalog, namesLease?.Value, categories, owner, owner.Screen.DeviceName,
                    running, shell.Tasks.GroupedWindows, widgets.Geometry,
                    () => new Rect(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight), () => view.Windows.ButtonWidth,
                    () => true,
                    () => NativeMethods.SetForegroundWindow(owner.Handle), Resize, Anchor, popupState, id => commands.InvokeCommand(id));
                view.SetVertical(BarGeometry.IsVertical(owner.AppBarEdge)); view.ConfigureLayout(surface, ids); view.Mount(widgets, context); checkpoint("mounted");
                view.Desktop.DataContext = desktop; view.Desktop.Visibility = desktop.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
                string prefix = TaskbarLayout.StylePrefix(owner.AppBarEdge == AppBarEdge.Top, true);
                view.Desktop.SetResourceReference(System.Windows.Controls.Control.StyleProperty, prefix + "ButtonDesktopOverlay");
                view.ListButton.SetResourceReference(System.Windows.Controls.Control.StyleProperty, prefix + "ButtonList");
                SetTooltips();
                running.CollectionChanged += Changed; windows.ScreensChanged += ScreensChanged;
                settings.PropertyChanged += SettingChanged; surface.LayoutChanged += LayoutChanged;
                view.Windows.SizeChanged += RunningSizeChanged;
            }
            catch
            {
                try { ObserveRules(null); context?.Revoke(); view.Dispose(); if (running != null) running.Filter = null; }
                finally { try { context?.SetNames(null); } finally { namesLease?.Dispose(); namesLease = null; } }
                throw;
            }
        }
        private static bool NeedsNames(IReadOnlyList<string> ids) => ids.Any(id => id is "windows" or "task-list");
        internal void Configure(IReadOnlyList<string> ids)
        {
            var previous = namesLease;
            var next = NeedsNames(ids) ? previous ?? acquireNames() : null;
            try
            {
                context.InvalidateLayout(); context.SetNames(next?.Value); ObserveRules(next?.Value); view.RefreshNames();
                if (next != null && !ReferenceEquals(next, previous)) checkpoint("upgrading");
                view.SetVertical(BarGeometry.IsVertical(owner.AppBarEdge)); view.ConfigureLayout(surface, ids); running.Refresh();
                view.Desktop.Visibility = desktop.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
                string prefix = TaskbarLayout.StylePrefix(owner.AppBarEdge == AppBarEdge.Top, true);
                view.Desktop.SetResourceReference(System.Windows.Controls.Control.StyleProperty, prefix + "ButtonDesktopOverlay");
                view.ListButton.SetResourceReference(System.Windows.Controls.Control.StyleProperty, prefix + "ButtonList");
                SetTooltips(); Resize(); namesLease = next;
            }
            catch
            {
                try { context.SetNames(previous?.Value); ObserveRules(previous?.Value); view.RefreshNames(); }
                finally { if (!ReferenceEquals(next, previous)) next?.Dispose(); }
                throw;
            }
            if (!ReferenceEquals(previous, next)) previous?.Dispose();
        }
        private void SetTooltips()
        {
            var placement = surface.IsVertical ? surface.PopupPlacement : PlacementMode.Top;
            System.Windows.Controls.ToolTipService.SetPlacement(view.ListButton, placement);
            System.Windows.Controls.ToolTipService.SetPlacement(view.Desktop, placement);
        }
        private bool Filter(object value)
        {
            if (value is not ApplicationWindow window) return true;
            if (!window.ShowInTaskbar) return false;
            if (context?.Names?.ResolveRules(window).Taskbar.Value == false) return false;
            var hosts = windowMonitors();
            bool fallback = hosts.FirstOrDefault() == owner.Screen.DeviceName;
            IntPtr monitor = window.HMonitor;
            bool represented = windows.ScreenState.Any(s => s.HMonitor == monitor && hosts.Contains(s.DeviceName));
            return TaskbarFilter.ShowsConfigured(settings.TaskbarMultiMonMode, fallback, monitor == owner.Screen.HMonitor, represented);
        }
        private void Resize()
        {
            if (disposed || view.Windows.Items.Groups == null || view.Windows.ActualWidth <= 0) return;
            int preferred = (settings.ShowTaskbarLabels ? settings.TaskbarButtonWidth : settings.TaskbarButtonHeight) + TaskbarLayout.IconPadding(settings.TaskbarIconSize);
            var fit = TaskbarLayout.FitButtons(view.Windows.ActualWidth, 0, 5, 0, view.Windows.Items.Groups.Count,
                view.Windows.Items.Count, settings.TaskbarGroupingStyle, preferred);
            view.Windows.ButtonWidth = double.IsFinite(fit.Width) ? Math.Max(1, fit.Width) : preferred;
        }
        private void Anchor()
        {
            view.Popup.Placement = surface.PopupPlacement;
            if (BarGeometry.IsVertical(owner.AppBarEdge))
            {
                var screen = owner.Screen.Bounds;
                var room = BarGeometry.PopupRoom(new(screen.Left / owner.DpiScale, screen.Top / owner.DpiScale,
                    screen.Width / owner.DpiScale, screen.Height / owner.DpiScale),
                    new(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight), owner.AppBarEdge);
                view.PopupBorder.MaxWidth = room.Width; view.PopupBorder.MaxHeight = room.Height;
                view.PopupViewport.MaxHeight = Math.Max(1, room.Height - 12);
                view.PopupViewport.MaxWidth = Math.Max(1, room.Width - 2);
            }
            else
            {
                view.PopupBorder.ClearValue(FrameworkElement.MaxWidthProperty); view.PopupBorder.ClearValue(FrameworkElement.MaxHeightProperty);
            }
            view.Popup.HorizontalOffset = 0;
            view.PopupBorder.Margin = new Thickness(0);
        }
        private void Changed(object sender, NotifyCollectionChangedEventArgs args) { surface.Refresh(); Resize(); }
        private void LayoutChanged(object sender, EventArgs args) => Resize();
        private void RunningSizeChanged(object sender, SizeChangedEventArgs args) => Resize();
        private void ScreensChanged(object sender, WindowManagerEventArgs args) { if (args.DisplaysChanged) running.Refresh(); }
        private void RulesChanged(object sender, EventArgs args) { if (args is not TaskDisplayNames.RuleChanges { Layout: false }) running?.Refresh(); }
        private void SettingChanged(object sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(Settings.EnableTaskbarMultiMon) or nameof(Settings.TaskbarMultiMonMode)) running.Refresh();
            if (args.PropertyName is nameof(Settings.TaskbarIconSize) or nameof(Settings.ShowTaskbarLabels) or nameof(Settings.TaskbarGroupingStyle)) Resize();
            if (args.PropertyName == nameof(Settings.EnableDesktop)) view.Desktop.Visibility = desktop.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            settings.PropertyChanged -= SettingChanged; windows.ScreensChanged -= ScreensChanged; surface.LayoutChanged -= LayoutChanged;
            ObserveRules(null);
            view.Windows.SizeChanged -= RunningSizeChanged;
            running.CollectionChanged -= Changed; running.Filter = null;
            try { context.Revoke(); view.Dispose(); }
            finally { try { context.SetNames(null); } finally { namesLease?.Dispose(); namesLease = null; } }
        }
    }
}
