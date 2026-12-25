// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.MenuBar.Services;
using PlanBDesktop.Taskbar.Services;
using ManagedShell;
using ManagedShell.AppBar;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Globalization;
using ManagedShell.Common.Helpers;

namespace PlanBDesktop
{
    // Exactly one native reconciliation owner; unlike the legacy base service,
    // identities are (bar, screen), never a single window per screen.
    internal sealed class HorizontalBarWindowService : IWindowService
    {
        public List<PlanBAppBarWindow> Windows { get; } = new();
        private readonly IPlanBApplication app;
        private readonly IHost host;
        private readonly ShellManager shell;
        private readonly IWindowManager manager;
        private readonly Settings settings;
        private readonly MenuBarWindowService menus;
        private readonly TaskbarWindowService tasks;
        private readonly MenuBarWidgetService extras;
        private readonly IDisposable binding;
        private BarLayoutDocument current;
        private Frame frame;
        private bool registered, disposed, busy;
        private IReadOnlyList<string> windowMonitors = Array.Empty<string>();
        internal Action<string> Checkpoint { get; set; } = _ => { };
        internal Action<Exception> ApplyFailureCheckpoint { get; set; } = _ => { };
        public HorizontalBarWindowService(IPlanBApplication app, IHost host, ShellManagerService shell, IWindowManager manager,
            Settings settings, MenuBarWindowService menus, TaskbarWindowService tasks, MenuBarWidgetService extras)
        {
            this.app = app; this.host = host; this.shell = shell.ShellManager; this.manager = manager;
            this.settings = settings; this.menus = menus; this.tasks = tasks; this.extras = extras;
            binding = BarConfigurationState.BindProjected(Validate, Apply, Begin);
            settings.PropertyChanged += SettingChanged; manager.TaskbarCreated += ExplorerRestarted;
        }
        public void Register() { registered = true; manager.RegisterWindowService(this); }
        private BarLayoutPlan Plan(BarLayoutDocument document, FeatureSettings proposed = null)
        {
            if (document?.Explicit != true) return new(Array.Empty<BarPlacementPlan>());
            var effective = proposed ?? FeatureSettings.Capture(settings);
            document = BarLayoutPolicy.Project(document, effective);
            var screens = manager.ScreenState.Count == 0 ? AppBarScreen.FromAllScreens() : manager.ScreenState;
            return BarLayoutPolicy.Plan(document, screens.Select(screen =>
            {
                double dpi = Windows.Concat(menus.Windows).Concat(tasks.Windows).FirstOrDefault(w => w.Screen.DeviceName == screen.DeviceName && w.Handle != IntPtr.Zero)?.DpiScale ?? 1;
                return new BarScreen(screen.DeviceName, screen.Primary, screen.Bounds.Width / dpi, screen.Bounds.Height / dpi);
            }).ToArray(), IsRightToLeft(effective.Appearance.Language), !effective.Bars.TaskbarEnabled);
        }
        internal static bool IsRightToLeft(string language)
        {
            try { return CultureInfo.GetCultureInfo(language.Replace('_', '-')).TextInfo.IsRightToLeft; }
            catch (Exception error) when (error is CultureNotFoundException or NullReferenceException) { return CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft; }
        }
        private ConfigurationDiagnostic Validate(BarLayoutDocument document, FeatureSettings proposed) => Plan(document, proposed).Diagnostic;
        private ISettingsTransitionBoundary Begin()
        {
            if (frame != null) throw new InvalidOperationException("Bar transaction already active.");
            return frame = new Frame(this);
        }
        private void Apply(BarLayoutDocument document)
        {
            if (disposed) throw new ObjectDisposedException(nameof(HorizontalBarWindowService));
            if (!registered) { current = document; return; }
            if (frame != null)
            {
                if (BarConfigurationState.IsRestoring) frame.Restore();
                else frame.Apply(document);
                return;
            }
            using var transaction = new Frame(this);
            transaction.Apply(document); transaction.Commit();
        }
        public void HandleScreenAdded(AppBarScreen screen) => Reconcile();
        public void HandleScreenRemoved(string name) => Reconcile();
        public void RefreshWindows(WindowManagerEventArgs args) => Reconcile();
        private void Reconcile()
        {
            if (!registered || disposed || busy || !BarConfigurationState.IsExplicit) return;
            Apply(BarConfigurationState.Current);
        }
        private void ExplorerRestarted(object sender, EventArgs args)
        {
            // Re-register the same owners; do not toggle the whole service or
            // construct a second metadata/tray owner on TaskbarCreated.
            if (!BarConfigurationState.IsExplicit) return;
            Checkpoint("explorer-restart-received");
            foreach (var window in Windows.Concat(menus.Windows).Concat(tasks.Windows).Distinct())
            {
                string id = window is HorizontalBarWindow configured ? configured.Placement.Id : menus.Windows.Contains(window) ? "menubar" : "taskbar";
                Checkpoint("explorer-renewal-before-" + id);
                var mode = window.AppBarMode; window.AppBarMode = AppBarMode.None; window.AppBarMode = mode; window.UpdatePosition();
                Checkpoint("explorer-renewal-after-" + id);
            }
            Reconcile();
            Checkpoint("explorer-reconciled");
        }
        private void SettingChanged(object sender, PropertyChangedEventArgs args)
        {
            if (registered && !disposed && BarConfigurationState.IsExplicit) Apply(BarConfigurationState.Current);
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            settings.PropertyChanged -= SettingChanged; manager.TaskbarCreated -= ExplorerRestarted; binding.Dispose();
            foreach (var window in Windows.ToArray()) Close(window); Windows.Clear();
            shell.ExplorerHelper.HideExplorerTaskbar = false;
        }
        private static void Close(PlanBAppBarWindow window)
        { if (!window.IsClosing) { window.AllowClose = true; window.Close(); } }
        private sealed class Frame : ISettingsTransitionBoundary
        {
            private readonly HorizontalBarWindowService owner;
            private readonly IDisposable taskResources;
            private readonly BarLayoutDocument before;
            private readonly (PlanBAppBarWindow Window, AppBarEdge Edge, AppBarMode Mode, bool Visible)[] old;
            private readonly Dictionary<HorizontalBarWindow, BarPlacementPlan> placements;
            private readonly List<PlanBAppBarWindow> additions = new();
            private readonly List<PlanBAppBarWindow> desired = new();
            private readonly bool explorerHidden;
            private readonly IReadOnlyList<string> previousMonitors;
            private readonly PlanBAppBarWindow[] nativeOrder;
            private readonly HashSet<PlanBAppBarWindow> suspended = new();
            private readonly HashSet<HorizontalBarWindow> retainedReconfigured = new();
            private bool nativeTouched;
            private bool applied, committed, restored, disposed;
            internal Frame(HorizontalBarWindowService owner)
            {
                this.owner = owner; before = owner.current;
                old = owner.menus.Windows.Concat(owner.tasks.Windows).Concat(owner.Windows)
                    .Select(w => (w, w.AppBarEdge, w.AppBarMode, w.IsVisible)).ToArray();
                placements = owner.Windows.OfType<HorizontalBarWindow>().ToDictionary(w => w, w => w.Placement);
                previousMonitors = owner.windowMonitors;
                explorerHidden = owner.shell.ExplorerHelper.HideExplorerTaskbar;
                nativeOrder = owner.shell.AppBarManager.AppBars.OfType<PlanBAppBarWindow>().Where(w => old.Any(s => ReferenceEquals(s.Window, w))).ToArray();
                taskResources = owner.tasks.HoldLayoutResources();
            }
            private static bool UsesLegacy(BarLayoutDocument document, string id)
            {
                if (id is not ("menubar" or "taskbar")) return false;
                var original = document.Originals?.FirstOrDefault(bar => bar.Id == id);
                return original != null && original.Screens.Count == 0 && !original.Sources.Keys.Any(BarLayoutCompiler.Fields.Contains);
            }
            private PlanBAppBarWindow Legacy(string id, string monitor) => (id == "menubar" ? owner.menus.Windows : owner.tasks.Windows)
                .FirstOrDefault(window => window.Screen.DeviceName == monitor && !window.IsClosing);
            private PlanBAppBarWindow Desired(BarPlacementPlan placement) => desired.Single(window => window.Screen.DeviceName == placement.Monitor &&
                (window is HorizontalBarWindow configured ? configured.Placement.Id == placement.Id : placement.Id == "menubar" ? owner.menus.Windows.Contains(window) : placement.Id == "taskbar" && owner.tasks.Windows.Contains(window)));
            internal void Apply(BarLayoutDocument document)
            {
                if (applied) return; // All staged settings are already coherent.
                owner.busy = true;
                try
                {
                    var plan = owner.Plan(document);
                    if (!plan.Success) throw new InvalidOperationException(plan.Diagnostic.Code);
                    owner.Checkpoint("preflight");
                    owner.current = document;
                    if (document?.Explicit != true) { applied = true; return; }
                    // Resolve real per-window DPI with overlap-only, empty
                    // owners while all previous reservations and views remain
                    // intact. Reject measured topology before native changes.
                    foreach (var placement in plan.Bars)
                    {
                        if (UsesLegacy(document, placement.Id) && Legacy(placement.Id, placement.Monitor) != null) continue;
                        if (old.Select(s => s.Window).OfType<HorizontalBarWindow>().Any(w => w.Placement.Id == placement.Id && w.Screen.DeviceName == placement.Monitor)) continue;
                        var screen = owner.manager.ScreenState.Single(s => s.DeviceName == placement.Monitor);
                        var provisional = new HorizontalBarWindow(owner.app, owner.shell, owner.manager, owner.host, owner.settings, owner.extras, owner.tasks,
                            screen, placement, () => owner.windowMonitors);
                        additions.Add(provisional); owner.Windows.Add(provisional); provisional.Show();
                    }
                    plan = owner.Plan(document);
                    if (!plan.Success) throw new InvalidOperationException(plan.Diagnostic.Code);
                    owner.Checkpoint("measured-preflight");
                    var primary = owner.manager.ScreenState.FirstOrDefault(s => s.Primary)?.DeviceName;
                    owner.windowMonitors = plan.Bars.Where(p => p.Start.Concat(p.Center).Concat(p.End).Contains("windows"))
                        .Select(p => p.Monitor).Distinct().OrderBy(id => id == primary ? 0 : 1).ToArray();
                    // Release old widget claims before moving a widget between
                    // bars on the same display. HWNDs remain owned for rollback.
                    foreach (var state in old)
                    {
                        if (plan.Bars.Any(p => UsesLegacy(document, p.Id) && ReferenceEquals(Legacy(p.Id, p.Monitor), state.Window))) continue;
                        if (state.Window is HorizontalBarWindow retained)
                        {
                            var next = plan.Bars.FirstOrDefault(p => p.Id == retained.Placement.Id && p.Monitor == retained.Screen.DeviceName);
                            if (next != null && !UsesLegacy(document, next.Id))
                            {
                                if (!Same(retained.Placement, next))
                                {
                                    suspended.Add(state.Window); retainedReconfigured.Add(retained); nativeTouched = true;
                                    state.Window.AppBarMode = AppBarMode.None;
                                    retained.ReleaseRemovedWidgets(next);
                                }
                                continue;
                            }
                        }
                        suspended.Add(state.Window); nativeTouched = true;
                        state.Window.SuspendConfigurationPresentation(true);
                        state.Window.AppBarMode = AppBarMode.None; state.Window.Hide();
                    }
                    foreach (var pair in new[] { (Id: "menubar", Service: (AppBarWindowService)owner.menus), (Id: "taskbar", Service: (AppBarWindowService)owner.tasks) })
                    {
                        if (!plan.Bars.Any(p => p.Id == pair.Id && UsesLegacy(document, p.Id))) continue;
                        var previous = pair.Service.Windows.ToArray();
                        foreach (var window in pair.Service.PrepareLegacyPresentation())
                            if (!previous.Contains(window)) { additions.Add(window); nativeTouched = true; }
                    }
                    foreach (var placement in plan.Bars)
                    {
                        PlanBAppBarWindow window = UsesLegacy(document, placement.Id) ? Legacy(placement.Id, placement.Monitor) :
                            owner.Windows.OfType<HorizontalBarWindow>().Single(w => w.Placement.Id == placement.Id && w.Screen.DeviceName == placement.Monitor);
                        nativeTouched = true;
                        if (window is HorizontalBarWindow configured) { configured.Configure(placement); if (!configured.IsVisible) configured.Show(); }
                        else
                        {
                            window.ApplyConfigurationGeometry(owner.manager.ScreenState.Single(s => s.DeviceName == placement.Monitor), placement.Position, placement.Size);
                            if (suspended.Contains(window)) { window.SuspendConfigurationPresentation(false); if (!window.IsVisible) window.Show(); }
                        }
                        desired.Add(window);
                        owner.Checkpoint("prepared-" + placement.Id);
                    }
                    var measuredPlan = owner.Plan(document);
                    if (!measuredPlan.Success) throw new InvalidOperationException(measuredPlan.Diagnostic.Code);
                    var desiredNormal = measuredPlan.Bars.Where(p => p.Reserve && !p.AutoHide)
                        .Select(Desired).ToArray();
                    var actualNormal = owner.shell.AppBarManager.AppBars.OfType<PlanBAppBarWindow>().Where(desired.Contains).ToArray();
                    if (!desiredNormal.SequenceEqual(actualNormal))
                    {
                        nativeTouched = true;
                        foreach (var window in actualNormal.Reverse()) window.AppBarMode = AppBarMode.None;
                    }
                    foreach (var placement in measuredPlan.Bars)
                    {
                        var window = Desired(placement);
                        nativeTouched = true;
                        window.AppBarMode = placement.AutoHide ? AppBarMode.AutoHide : placement.Reserve ? AppBarMode.Normal : AppBarMode.None;
                        window.UpdatePosition(); owner.Checkpoint("registered-" + placement.Id);
                    }
                    owner.shell.ExplorerHelper.HideExplorerTaskbar = BarPlacement.ShouldHideExplorerTaskbar(owner.settings.EnableTaskbar && plan.Bars.Any(p => p.Monitor == primary && p.Start.Concat(p.Center).Concat(p.End).Any(id => id is "windows" or "task-list")), LifecycleRecovery.Current?.IsRecovery == true);
                    applied = true;
                }
                catch (Exception error)
                {
                    // A test observer must never prevent native compensation.
                    try { owner.ApplyFailureCheckpoint(error); } catch { }
                    Restore(); throw;
                }
                finally { owner.busy = false; }
            }
            private static bool Same(BarPlacementPlan a, BarPlacementPlan b) => a.Id == b.Id && a.Monitor == b.Monitor && a.Position == b.Position && a.Size == b.Size && a.AutoHide == b.AutoHide && a.Reserve == b.Reserve &&
                a.Start.SequenceEqual(b.Start) && a.Center.SequenceEqual(b.Center) && a.End.SequenceEqual(b.End);
            public void Commit()
            {
                if (owner.current?.Explicit != true)
                {
                    foreach (var state in old.Where(s => s.Window is HorizontalBarWindow))
                    { suspended.Add(state.Window); nativeTouched = true; state.Window.SuspendConfigurationPresentation(true); state.Window.AppBarMode = AppBarMode.None; state.Window.Hide(); }
                    foreach (var service in new AppBarWindowService[] { owner.menus, owner.tasks })
                    {
                        var previous = service.Windows.ToArray();
                        foreach (var window in service.PrepareLegacyPresentation())
                        {
                            if (!previous.Contains(window)) { additions.Add(window); nativeTouched = true; }
                            desired.Add(window);
                            if (suspended.Contains(window)) window.SuspendConfigurationPresentation(false);
                            if (suspended.Contains(window) && !window.IsVisible) window.Show();
                        }
                    }
                    owner.shell.ExplorerHelper.HideExplorerTaskbar = BarPlacement.ShouldHideExplorerTaskbar(desired.Any(w => owner.tasks.Windows.Contains(w)), LifecycleRecovery.Current?.IsRecovery == true);
                }
                committed = true;
            }
            internal void Restore()
            {
                if (restored) return; restored = true;
                owner.current = before; owner.windowMonitors = previousMonitors;
                var newOwners = owner.Windows.Concat(owner.menus.Windows).Concat(owner.tasks.Windows).Where(w => !old.Any(s => ReferenceEquals(s.Window, w))).Concat(additions).Distinct().ToArray();
                // Drop new claims across every retained owner before restoring
                // any previous placement. Common controls keep their contexts,
                // native owner and focus; fully suspended owners remain empty.
                foreach (var window in suspended)
                    if (window is HorizontalBarWindow retained && retainedReconfigured.Contains(retained))
                        retained.ReleaseRemovedWidgets(placements[retained]);
                    else window.SuspendConfigurationPresentation(true);
                foreach (var window in newOwners.Reverse())
                { window.SuspendConfigurationPresentation(true); window.AppBarMode = AppBarMode.None; Close(window); owner.Windows.Remove(window); owner.menus.Windows.Remove(window); owner.tasks.Windows.Remove(window); }
                if (!nativeTouched) return;
                foreach (var state in old) state.Window.AppBarMode = AppBarMode.None;
                foreach (var state in old.OrderBy(state => Array.IndexOf(nativeOrder, state.Window) < 0 ? int.MaxValue : Array.IndexOf(nativeOrder, state.Window)))
                {
                    if (state.Window is HorizontalBarWindow custom && suspended.Contains(custom)) custom.Configure(placements[custom]);
                    else if (state.Window is HorizontalBarWindow retained) retained.RestorePlacementMetadata(placements[retained]);
                    else if (suspended.Contains(state.Window)) state.Window.SuspendConfigurationPresentation(false);
                    state.Window.AppBarEdge = state.Edge; state.Window.AppBarMode = state.Mode;
                    if (state.Visible && !state.Window.IsVisible) state.Window.Show(); else if (!state.Visible && state.Window.IsVisible) state.Window.Hide(); state.Window.UpdatePosition();
                }
                owner.shell.ExplorerHelper.HideExplorerTaskbar = BarPlacement.ShouldHideExplorerTaskbar(explorerHidden && old.Any(s => s.Visible && (owner.tasks.Windows.Contains(s.Window) || s.Window is HorizontalBarWindow)), LifecycleRecovery.Current?.IsRecovery == true);
            }
            public void Dispose()
            {
                if (disposed) return; disposed = true;
                try
                {
                    if (!committed) Restore();
                    else
                    {
                        foreach (var window in old.Select(state => state.Window).Concat(additions).Distinct().Where(window => !desired.Contains(window)))
                        { Close(window); owner.Windows.Remove(window); owner.menus.Windows.Remove(window); owner.tasks.Windows.Remove(window); }
                    }
                }
                finally { if (ReferenceEquals(owner.frame, this)) owner.frame = null; taskResources.Dispose(); }
            }
        }
    }
}
