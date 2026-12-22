// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.AppGrabber;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.MenuBar;
using CairoDesktop.MenuBar.Services;
using CairoDesktop.Taskbar;
using CairoDesktop.Taskbar.Services;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Interop;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CairoDesktop
{
    internal sealed class HorizontalBarWindow : CairoAppBarWindow, IMenuBar
    {
        internal BarPlacementPlan Placement { get; private set; }
        internal readonly HorizontalRegionHost Surface = new();
        private readonly IHost host;
        private readonly Settings settings;
        private readonly MenuBarWidgetService extras;
        private readonly TaskbarWindowService tasks;
        private readonly Func<System.Collections.Generic.IReadOnlyList<string>> windowMonitors;
        private readonly Grid extensionDispatcher = new();
        private readonly ShellManager shell;
        private NavigationBarPresentation navigation;
        private TaskBarPresentation task;
        private DispatcherTimer delayed;
        private bool popupOpen;
        public override bool IsConfigurationMenuBar => true;
        public override bool IsConfigurationPopupOpen => popupOpen || Surface.IsOverflowOpen || OwnedWindows.Cast<Window>().Any(w => w.IsVisible) || base.IsConfigurationPopupOpen;
        internal HorizontalBarWindow(ICairoApplication app, ShellManager shell, IWindowManager manager, IHost host, Settings settings,
            MenuBarWidgetService extras, TaskbarWindowService tasks, AppBarScreen screen, BarPlacementPlan placement,
            Func<System.Collections.Generic.IReadOnlyList<string>> windowMonitors)
            : base(app, shell, manager, screen, placement.Position, AppBarMode.None, placement.Size)
        {
            this.host = host; this.settings = settings; this.extras = extras; this.tasks = tasks; this.windowMonitors = windowMonitors; this.shell = shell;
            Placement = placement;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false;
            Content = Surface; AutoHideElement = Surface; AutoHideShowDelayMs = settings.AutoHideShowDelayMs;
            Surface.SetResourceReference(OpacityProperty, "AppearanceOpacity");
            Surface.SetResourceReference(MarginProperty, "AppearanceSpacing");
            SetResourceReference(BackgroundProperty, "MenuBarBackground");
            SetDimensions(placement);
            Surface.Configure(placement.Start, placement.Center, placement.End); Surface.SetEdge(placement.Position);
            Surface.SetWidgetFlow(HorizontalBarWindowService.IsRightToLeft(settings.Language) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
        }
        internal void Configure(BarPlacementPlan placement)
        {
            delayed?.Stop(); delayed = null;
            Placement = placement; Screen = _windowManager.ScreenState.FirstOrDefault(s => s.DeviceName == placement.Monitor) ?? Screen;
            AppBarEdge = placement.Position; SetDimensions(placement);
            RequiresScreenEdge = placement.AutoHide;
            AutoHideShowDelayMs = settings.AutoHideShowDelayMs;
            Surface.Configure(placement.Start, placement.Center, placement.End); Surface.SetEdge(placement.Position);
            Surface.SetWidgetFlow(HorizontalBarWindowService.IsRightToLeft(settings.Language) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
            RefreshWidgets();
        }
        private void SetDimensions(BarPlacementPlan placement)
        {
            bool active = AppearanceConfigurationState.Current.FontSize != null || AppearanceConfigurationState.Current.Font != null || TryFindResource("AppearanceTextScale") is double scale && scale > 1;
            double size = BarGeometry.IsVertical(placement.Position) ? placement.Size : AppearanceConfiguration.MinimumBarHeight(placement.Size, TryFindResource("MediumFontSize") is double font ? font : 12, active);
            if (!BarGeometry.IsVertical(placement.Position) && active && TryFindResource("AppearanceMenuHeight") is double menuHeight) size = Math.Max(placement.Size, menuHeight);
            DesiredHeight = DesiredWidth = size;
            var bounds = Screen.Bounds;
            var frame = BarGeometry.Frame(new(bounds.Left, bounds.Top, bounds.Width, bounds.Height), placement.Position, size, DpiScale);
            Width = frame.Width / DpiScale; Height = frame.Height / DpiScale;
        }
        public override void ApplyAppearanceMetrics() { SetDimensions(Placement); UpdatePosition(); }
        internal void ReleaseRemovedWidgets(BarPlacementPlan next)
        {
            var previous = Placement.Start.Concat(Placement.Center).Concat(Placement.End).ToHashSet(StringComparer.Ordinal);
            Configure(next with
            {
                Start = next.Start.Where(previous.Contains).ToArray(), Center = next.Center.Where(previous.Contains).ToArray(), End = next.End.Where(previous.Contains).ToArray()
            });
        }
        internal void RestorePlacementMetadata(BarPlacementPlan placement) => Placement = placement;
        internal void RefreshWidgets()
        {
            var ids = Placement.Start.Concat(Placement.Center).Concat(Placement.End).ToArray();
            if (ids.Any(id => NavigationWidgetHost.Ids.Contains(id)))
            {
                if (navigation == null)
                {
                    var catalog = host.Services.GetRequiredService<IAppGrabber>();
                    var commands = host.Services.GetRequiredService<ICommandService>();
                    var context = new NavigationContext(catalog, commands, settings, StacksManager.Instance,
                        () => ActualWidth, () => host.Services.GetRequiredService<IDesktopManager>().IsEnabled,
                        () => ToggleNavigation(true), (source, app) => host.Services.GetRequiredService<MenuConfigurationIntegration>().LaunchProgram(source, app), Screen.DeviceName);
                    navigation = new NavigationBarPresentation(Surface, context, _cairoApplication,
                        host.Services.GetService<IConfigurableActionService>(), host.Services.GetService<IConfigurableActionTargets>(),
                        shell.Tasks.GroupedWindows as System.Collections.Specialized.INotifyCollectionChanged);
                }
                else navigation.Refresh();
            }
            else { navigation?.Dispose(); navigation = null; }
            if (ids.Any(id => TaskWidgetRuntime.Ids.Contains(id)))
            {
                if (task == null) task = tasks.CreatePresentation(this, Surface, ids, windowMonitors, open => popupOpen = open);
                else task.Configure(ids);
            }
            else { task?.Dispose(); task = null; }
            var failures = extras.Refresh(this, extensionDispatcher, Screen.DeviceName, Surface);
            if (failures.Count > 0) throw new AggregateException(failures.Select(f => f.Error));
            Surface.Refresh();
        }
        public override void SuspendConfigurationPresentation(bool suspended)
        {
            delayed?.Stop(); delayed = null; Surface.CloseOverflow();
            if (!suspended) { RefreshWidgets(); return; }
            var errors = new System.Collections.Generic.List<Exception>();
            try { navigation?.Dispose(); } catch (Exception error) { errors.Add(error); } finally { navigation = null; }
            try { task?.Dispose(); } catch (Exception error) { errors.Add(error); } finally { task = null; popupOpen = false; }
            try { extras.Remove(this); } catch (Exception error) { errors.Add(error); }
            if (errors.Count > 0) throw new AggregateException(errors);
        }
        public override bool ToggleNavigation(bool programs)
        {
            if (navigation?.HasRoot(programs) != true || IsClosing) return false;
            delayed?.Stop(); delayed = null;
            NativeMethods.SetForegroundWindow(Handle);
            if (AppBarMode != AppBarMode.AutoHide) return navigation.Open(programs);
            PeekDuringAutoHide();
            var timer = delayed = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1, AutoHideShowAnimationMs)) };
            timer.Tick += (_, _) => { timer.Stop(); if (!ReferenceEquals(delayed, timer) || IsClosing || !IsVisible) return; delayed = null; navigation?.Open(programs); };
            timer.Start(); return true;
        }
        protected override bool ShouldAllowAutoHide() => !IsConfigurationPopupOpen && base.ShouldAllowAutoHide();
        protected override void CustomClosing()
        {
            // A faulty extension must not cancel native owner retirement after
            // all independent resources have had their teardown attempt.
            try { SuspendConfigurationPresentation(true); }
            catch { LifecycleRecovery.Current?.Record("bar cleanup", "presentation-cleanup-failed"); }
            try { Surface.Dispose(); }
            catch { LifecycleRecovery.Current?.Record("bar cleanup", "surface-cleanup-failed"); }
            base.CustomClosing();
        }
        public IntPtr GetHandle() => Handle;
        public bool GetIsPrimaryDisplay() => Screen.Primary;
        public MenuBarDimensions GetDimensions() => new() { ScreenEdge = (int)AppBarEdge, DpiScale = DpiScale, Height = Height, Width = Width, Left = Left, Top = Top };
        void IMenuBar.PeekDuringAutoHide(int msToPeek) => PeekDuringAutoHide(msToPeek);
    }
}
