// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Threading;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using ManagedShell.AppBar;
using ManagedShell.Interop;
using Microsoft.Extensions.Logging;

namespace PlanBDesktop.Infrastructure.Services
{
    public sealed class WindowManager : IWindowManager, IDisposable
    {
        private bool configurationApplying;
        private bool taskbarCreatedPending;
        private readonly HashSet<WindowManagerEventReason> configurationReasons = new();
        public IReadOnlyList<PlanBAppBarWindow> ConfigurationWindows => _windowServices.SelectMany(s => s.Windows).ToArray();

        internal ISettingsTransitionBoundary BeginConfigurationChange(FeatureSettings before, FeatureSettings after)
        {
            dispatcher.VerifyAccess();
            if (configurationApplying || IsSettingDisplays) throw new InvalidOperationException("Display transition busy.");
            var boundary = new ConfigurationBoundary(this,
                before.Bars != after.Bars || before.Tasks != after.Tasks || before.Appearance != after.Appearance);
            configurationApplying = true;
            try
            {
                if (before.Bars.MenuAutoHide && (before.Bars.MenuEdge != after.Bars.MenuEdge || before.Bars.TaskbarEdge != after.Bars.TaskbarEdge))
                    foreach (var window in ConfigurationWindows.Where(w => w.IsConfigurationMenuBar)) window.AppBarMode = AppBarMode.Normal;
                return boundary;
            }
            catch
            {
                try { boundary.Dispose(); }
                catch { throw new SettingsRollbackException(); }
                throw;
            }
        }

        private sealed class ConfigurationBoundary : ISettingsTransitionBoundary
        {
            private WindowManager owner;
            private readonly (PlanBAppBarWindow Window, AppBarEdge Edge, AppBarMode Mode)[] native;
            private readonly PlanBAppBarWindow[] normalOrder;
            private readonly bool restoreGeometry;
            private bool committed;
            internal ConfigurationBoundary(WindowManager owner, bool restoreGeometry)
            {
                this.owner = owner;
                this.restoreGeometry = restoreGeometry;
                var windows = owner.ConfigurationWindows;
                // AppBars contains Normal registrations only. AutoHide and None
                // use separate registrations and must be captured before preflight
                // disables a menu, even if staging later fails before listeners.
                native = windows.Select(w => (w, w.AppBarEdge, w.AppBarMode)).ToArray();
                normalOrder = owner._appBarManager.AppBars.OfType<PlanBAppBarWindow>().Where(w => windows.Contains(w)).ToArray();
            }
            public void Commit() => committed = true;
            private static bool MembershipMatches(WindowManager target, PlanBAppBarWindow window, AppBarMode mode) =>
                target._appBarManager.AppBars.Count(w => ReferenceEquals(w, window)) == (mode == AppBarMode.Normal ? 1 : 0) &&
                target._appBarManager.AutoHideBars.Count(w => ReferenceEquals(w, window)) == (mode == AppBarMode.AutoHide ? 1 : 0) &&
                target._appBarManager.OverlappingBars.Count(w => ReferenceEquals(w, window)) == (mode == AppBarMode.None ? 1 : 0);
            public void Dispose()
            {
                var target = owner;
                if (target == null) return;
                owner = null;
                bool failed = false;
                if (!committed && restoreGeometry)
                {
                    // Listener compensation often restored the native mode/edge
                    // already. Do not gratuitously tear those registrations down.
                    foreach (var state in native.Reverse())
                    {
                        try
                        {
                            if (state.Window.Handle == IntPtr.Zero) { failed = true; continue; }
                            if (state.Window.AppBarEdge != state.Edge || state.Window.AppBarMode != state.Mode || !MembershipMatches(target, state.Window, state.Mode))
                            {
                                state.Window.AppBarMode = state.Window.AppBarMode == AppBarMode.None ? AppBarMode.Normal : AppBarMode.None;
                                state.Window.AppBarEdge = state.Edge;
                                state.Window.AppBarMode = state.Mode;
                            }
                            state.Window.UpdatePosition();
                            if (!MembershipMatches(target, state.Window, state.Mode)) failed = true;
                        }
                        catch { failed = true; }
                    }
                    var currentOrder = target._appBarManager.AppBars.OfType<PlanBAppBarWindow>()
                        .Where(w => native.Any(s => ReferenceEquals(s.Window, w))).ToArray();
                    if (!normalOrder.SequenceEqual(currentOrder))
                    {
                        foreach (var window in normalOrder.Reverse())
                            try { if (window.Handle != IntPtr.Zero) window.AppBarMode = AppBarMode.None; }
                            catch { failed = true; }
                        foreach (var window in normalOrder)
                            try { if (window.Handle != IntPtr.Zero) { window.AppBarMode = AppBarMode.Normal; window.UpdatePosition(); } }
                            catch { failed = true; }
                    }
                    if (native.Any(s => s.Window.Handle == IntPtr.Zero || !MembershipMatches(target, s.Window, s.Mode))) failed = true;
                }
                target.configurationApplying = false;
                var reasons = target.configurationReasons.ToArray();
                target.configurationReasons.Clear();
                foreach (var reason in reasons)
                    try { target.NotifyDisplayChange(reason); }
                    catch { target.requiresReconciliation = true; }
                if (target.taskbarCreatedPending)
                {
                    target.taskbarCreatedPending = false;
                    try { target.PublishTaskbarCreated(target); }
                    catch { target.requiresReconciliation = true; }
                }
                if (failed) throw new SettingsRollbackException();
            }
        }

        private void PublishTaskbarCreated(object sender)
        {
            if (configurationApplying) { taskbarCreatedPending = true; return; }
            foreach (var callback in TaskbarCreated?.GetInvocationList() ?? Array.Empty<Delegate>())
            {
                try { ((EventHandler<EventArgs>)callback)(sender, EventArgs.Empty); }
                catch (Exception error)
                {
                    requiresReconciliation = true;
                    try { _logger.LogWarning(error, "Explorer notification failed; the next display notification will reconcile windows"); }
                    catch { /* Diagnostics cannot invalidate an already committed generation. */ }
                }
            }
        }
        private bool _isSettingDisplays;
        private bool hasCompletedInitialDisplaySetup;
        private readonly DisplayChangeState displayChanges = new DisplayChangeState();
        private readonly Dispatcher dispatcher;
        private bool requiresReconciliation;
        private TaskbarCreatedMonitor _taskbarCreatedMonitor;

        private readonly IPlanBApplication _app;
        private readonly List<IWindowService> _windowServices = new List<IWindowService>();
        private readonly AppBarManager _appBarManager;
        private readonly ILogger<WindowManager> _logger;

        public event EventHandler<WindowManagerEventArgs> DwmChanged;
        public event EventHandler<WindowManagerEventArgs> ScreensChanged;
        public event EventHandler<EventArgs> TaskbarCreated;

        public bool IsSettingDisplays
        {
            get => _isSettingDisplays;
            set
            {
                if (value != _isSettingDisplays)
                {
                    _isSettingDisplays = value;

                    // when setting displays, flip AllowClose to true on AppBars so they will close if their screen goes away
                    if (_isSettingDisplays)
                    {
                        _appBarManager.SignalGracefulShutdown();
                    }
                    else
                    {
                        foreach (AppBarWindow window in _appBarManager.AppBars)
                        {
                            window.AllowClose = false;
                        }
                    }
                }
            }
        }

        public List<AppBarScreen> ScreenState { get; set; }

        public WindowManager(IPlanBApplication app, ILogger<WindowManager> logger, ShellManagerService shellManagerService)
        {
            ScreenState = new List<AppBarScreen>();

            _app = app;
            _appBarManager = shellManagerService.ShellManager.AppBarManager;
            _logger = logger;

            dispatcher = System.Windows.Application.Current.Dispatcher;

        }

        public void RegisterWindowService(IWindowService service)
        {
            _windowServices.Add(service);
        }

        public void InitialSetup()
        {
            dispatcher.VerifyAccess();
            displayChanges.Request(WindowManagerEventReason.FirstRun, value => IsSettingDisplays = value, ProcessDisplayChanges);
        }

        public void NotifyDisplayChange(WindowManagerEventReason reason)
        {
            if (!dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(() => NotifyDisplayChange(reason)));
                return;
            }

            if (configurationApplying) { configurationReasons.Add(reason); return; }
            try
            {
                displayChanges.Request(reason, value => IsSettingDisplays = value, ProcessDisplayChanges);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Display change failed; a later notification can retry");
            }
        }

        private bool HaveDisplaysChanged()
        {
            if (!ScreenCacheCompatibility.TryReset(typeof(Screen)))
                _logger.LogDebug("Private screen cache reset unavailable; using framework enumeration");
            return !DisplayTopology.Matches(
                ScreenState.Select(s => new DisplayTopology(s.DeviceName, s.Bounds, s.Primary)),
                Screen.AllScreens.Select(s => new DisplayTopology(s.DeviceName, s.Bounds, s.Primary)));
        }

        private void ProcessDisplayChanges(WindowManagerEventReason reason)
        {
            dispatcher.VerifyAccess();
            if (reason == WindowManagerEventReason.DwmChange)
            {
                DwmChanged?.Invoke(this, new WindowManagerEventArgs());
                return;
            }
            var previous = ScreenState;
            try
            {
                if (!hasCompletedInitialDisplaySetup)
                {
                    DisplaySetup(WindowManagerEventReason.FirstRun);
                    _taskbarCreatedMonitor = new TaskbarCreatedMonitor(this);
                    hasCompletedInitialDisplaySetup = true;
                    return;
                }
                if (HaveDisplaysChanged() || requiresReconciliation)
                {
                    DisplaySetup(reason);
                }
                else if (DisplayChangeState.ShouldRefresh(reason))
                {
                    RefreshWindows(new WindowManagerEventArgs
                    {
                        DisplaysChanged = false, IsFastSetup = false, Reason = reason
                    });
                }
            }
            catch
            {
                ScreenState = previous;
                requiresReconciliation = true;
                throw;
            }
        }

        /// <summary>
        /// Compares the system screen list to the screens associated with desktop windows, then creates or destroys windows as necessary.
        /// Runs at startup and when a WM_DEVICECHANGE, WM_DISPLAYCHANGE, or WM_DPICHANGED message is received by the MenuBar window on the primary display.
        /// </summary>
        private void DisplaySetup(WindowManagerEventReason reason)
        {
            if (reason != WindowManagerEventReason.FirstRun && !hasCompletedInitialDisplaySetup)
            {
                _logger.LogDebug("Display setup ran before startup completed, aborting");
                return;
            }

            _logger.LogDebug("Beginning display setup");

            List<string> sysScreens = new List<string>();
            List<string> openScreens = new List<string>();
            List<string> addedScreens = new List<string>();
            List<string> removedScreens = new List<string>();

            // update our knowledge of the displays present
            var current = AppBarScreen.FromAllScreens();
            if (current.Count == 0) return; // Retain the last usable topology during disconnect.
            ScreenState = current;

            // enumerate screens based on currently open windows
            openScreens = GetOpenScreens();

            sysScreens = GetScreenDeviceNames();

            // if we have 1 display before and after, skip setup and just refresh with new primary screen information
            if (!requiresReconciliation && openScreens.Count == 1 && sysScreens.Count == 1)
            {
                RefreshWindows(new WindowManagerEventArgs
                {
                    DisplaysChanged = true,
                    IsFastSetup = true,
                    Reason = reason
                });

                _logger.LogDebug("Completed fast display setup");
                return;
            }

            // figure out which screens have been added
            foreach (string name in sysScreens)
            {
                if (!openScreens.Contains(name))
                {
                    addedScreens.Add(name);
                }
            }

            if (reason != WindowManagerEventReason.FirstRun)
            {
                // figure out which screens have been removed
                foreach (string name in openScreens)
                {
                    if (!sysScreens.Contains(name))
                    {
                        removedScreens.Add(name);
                    }
                }

                // abort if we have no screens or if we are removing all screens without adding new ones
                if (sysScreens.Count == 0 || (removedScreens.Count >= openScreens.Count && addedScreens.Count == 0))
                {
                    _logger.LogDebug("Aborted due to no displays present");
                    return;
                }

                // close windows associated with removed screens
                ProcessRemovedScreens(removedScreens);

                // refresh existing window screen properties with updated screen information
                RefreshWindows(new WindowManagerEventArgs
                {
                    DisplaysChanged = true,
                    IsFastSetup = false,
                    Reason = reason
                });
            }

            // open windows on newly added screens
            ProcessAddedScreens(sysScreens);
            requiresReconciliation = false;

            _logger.LogDebug("Completed display setup");
        }

        #region Display setup helpers
        private List<string> GetOpenScreens()
        {
            List<string> openScreens = new List<string>();

            foreach (var windowService in _windowServices)
            {
                foreach (var window in windowService.Windows)
                {
                    if (window.Screen != null && !openScreens.Contains(window.Screen.DeviceName))
                    {
                        openScreens.Add(window.Screen.DeviceName);
                    }
                }
            }

            return openScreens;
        }

        private List<string> GetScreenDeviceNames()
        {
            List<string> sysScreens = new List<string>();

            foreach (var screen in ScreenState)
            {
                _logger.LogDebug($"{screen.DeviceName} found at {screen.Bounds} with area {screen.WorkingArea}; primary? {screen.Primary}");
                sysScreens.Add(screen.DeviceName);
            }

            return sysScreens;
        }

        private void ProcessRemovedScreens(List<string> removedScreens)
        {
            foreach (string name in removedScreens)
            {
                _logger.LogDebug("Removing windows associated with screen " + name);

                foreach (var windowService in _windowServices)
                {
                    windowService.HandleScreenRemoved(name);
                }
            }
        }

        private void RefreshWindows(WindowManagerEventArgs args)
        {
            _logger.LogDebug("Refreshing screen information for existing windows");

            foreach (var windowService in _windowServices)
            {
                windowService.RefreshWindows(args);
            }

            ScreensChanged?.Invoke(this, args);
        }

        private void ProcessAddedScreens(List<string> addedScreens)
        {
            foreach (var screen in ScreenState)
            {
                if (addedScreens.Contains(screen.DeviceName))
                {
                    _logger.LogDebug("Opening windows on screen " + screen.DeviceName);

                    DisplayChangeState.AddMissing(_windowServices, screen.DeviceName,
                        (service, name) => service.Windows.Any(window => window.Screen?.DeviceName == name),
                        service => service.HandleScreenAdded(screen));
                }
            }
        }

        public T GetScreenWindow<T>(List<T> windowList, AppBarScreen screen) where T : AppBarWindow
        {
            foreach (AppBarWindow window in windowList)
            {
                if (window.Screen?.DeviceName == screen.DeviceName)
                {
                    return (T)window;
                }
            }

            return null;
        }
        #endregion

        #region TaskbarCreatedMonitor
        private class TaskbarCreatedMonitor : NativeWindow, IDisposable
        {
            private readonly WindowManager _windowManagerRef;
            private static readonly int WM_TASKBARCREATEDMESSAGE = NativeMethods.RegisterWindowMessage("TaskbarCreated");

            public TaskbarCreatedMonitor(WindowManager windowManagerRef)
            {
                _windowManagerRef = windowManagerRef;
                CreateHandle(new CreateParams());
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_TASKBARCREATEDMESSAGE)
                {
                    _windowManagerRef._app.Dispatch(() => {
                        try
                        {
                            _windowManagerRef._logger.LogDebug("TaskbarCreated message received, informing handlers");
                            _windowManagerRef.PublishTaskbarCreated(this);
                        }
                        catch (Exception ex)
                        {
                            _windowManagerRef._logger.LogWarning($"Error handling TaskbarCreated message on TaskbarCreatedMonitor: {ex.Message}");
                        }
                    });
                }

                base.WndProc(ref m); // Call the base class to process other messages so we dont accidentally cause crashes or bugs.
            }

            public void Dispose()
            {
                DestroyHandle();
            }
        }

        #endregion

        public void Dispose()
        {
            _taskbarCreatedMonitor?.Dispose();
        }
    }
}
