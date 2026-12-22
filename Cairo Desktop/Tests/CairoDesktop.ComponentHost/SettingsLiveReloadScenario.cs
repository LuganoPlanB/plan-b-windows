// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common;
using ApplicationIdentity = CairoDesktop.Common.ApplicationIdentity;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.MenuBar.Services;
using CairoDesktop.Services;
using CairoDesktop.Taskbar.Services;
using ManagedShell.AppBar;
using Microsoft.Extensions.Logging.Abstractions;

namespace CairoDesktop.Testing
{
    // Program.Guard and HostedDesktop.ps1 validate the exact guest/source first.
    // Actual bars, appbar manager, dispatcher, settings UI and coordinator run.
    // Only catalog data, task inventory and system command dispatch are isolated.
    internal static class SettingsLiveReloadScenario
    {
        private sealed record NativeBar(string Role, long Handle, AppBarEdge Edge, AppBarMode Mode, int[] Rect, int[] Screen, bool Visible, string Error);
        private sealed record NativeSnapshot(string At, int[] WorkArea, NativeBar[] Bars, long[] NormalHandles, long[] AutoHideHandles, long[] OverlapHandles,
            int ManagedWindows, int VisibleBars, string Diagnostic, string Error);
        private sealed record NativeMeasurement(string Phase, bool Stable, NativeSnapshot State);

        private static NativeSnapshot ReadNative(System.Windows.Application application, WindowManager manager,
            ShellManagerService shell, DesktopConfigurationService coordinator)
        {
            var bars = new List<NativeBar>();
            foreach (var window in manager?.ConfigurationWindows ?? Array.Empty<CairoAppBarWindow>())
            {
                string role = window.IsConfigurationMenuBar ? "menubar" : "taskbar";
                try
                {
                    var screen = window.Screen.Bounds;
                    bars.Add(new(role, window.Handle.ToInt64(), window.AppBarEdge, window.AppBarMode,
                        HostedDesktopNative.WindowBounds(window.Handle), new[] { screen.Left, screen.Top, screen.Right, screen.Bottom }, window.IsVisible, null));
                }
                catch (Exception error) { bars.Add(new(role, window.Handle.ToInt64(), window.AppBarEdge, window.AppBarMode, null, null, window.IsVisible, error.GetType().Name)); }
            }
            try
            {
                return new(DateTime.UtcNow.ToString("o"), HostedDesktopNative.WorkArea(), bars.ToArray(),
                    shell?.ShellManager.AppBarManager.AppBars.Select(w => w.Handle.ToInt64()).ToArray() ?? Array.Empty<long>(),
                    shell?.ShellManager.AppBarManager.AutoHideBars.Select(w => w.Handle.ToInt64()).ToArray() ?? Array.Empty<long>(),
                    shell?.ShellManager.AppBarManager.OverlappingBars.Select(w => w.Handle.ToInt64()).ToArray() ?? Array.Empty<long>(),
                    manager?.ConfigurationWindows.Count ?? 0, application.Windows.OfType<CairoAppBarWindow>().Count(w => w.IsVisible), coordinator?.Diagnostic?.Code, null);
            }
            catch (Exception error) { return new(DateTime.UtcNow.ToString("o"), null, bars.ToArray(), Array.Empty<long>(), Array.Empty<long>(), Array.Empty<long>(), manager?.ConfigurationWindows.Count ?? 0, -1, coordinator?.Diagnostic?.Code, error.GetType().Name); }
        }

        private static bool MembershipMatches(NativeSnapshot state) => state.Bars.All(bar =>
            state.NormalHandles.Count(h => h == bar.Handle) == (bar.Mode == AppBarMode.Normal ? 1 : 0) &&
            state.AutoHideHandles.Count(h => h == bar.Handle) == (bar.Mode == AppBarMode.AutoHide ? 1 : 0) &&
            state.OverlapHandles.Count(h => h == bar.Handle) == (bar.Mode == AppBarMode.None ? 1 : 0)) &&
            state.NormalHandles.Concat(state.AutoHideHandles).Concat(state.OverlapHandles).Count() == state.Bars.Length;

        private static bool ReservationSettled(NativeSnapshot state)
        {
            if (state.Error != null || state.WorkArea?.Length != 4 || state.Bars.Any(b => b.Error != null || b.Rect?.Length != 4)) return false;
            // Occupied edges must exclude exactly the observed normal bar bounds.
            // Auto-hide/overlap registrations deliberately reserve no space here.
            var normal = state.Bars.Where(b => b.Mode == AppBarMode.Normal).ToArray();
            foreach (var edge in new[] { AppBarEdge.Top, AppBarEdge.Bottom, AppBarEdge.Left, AppBarEdge.Right })
            {
                var matching = normal.Where(b => b.Edge == edge).ToArray();
                if (matching.Length == 0) continue;
                int expected = edge switch
                {
                    AppBarEdge.Top => matching.Max(b => b.Rect[3]), AppBarEdge.Bottom => matching.Min(b => b.Rect[1]),
                    AppBarEdge.Left => matching.Max(b => b.Rect[2]), _ => matching.Min(b => b.Rect[0])
                };
                int actual = state.WorkArea[edge switch { AppBarEdge.Left => 0, AppBarEdge.Top => 1, AppBarEdge.Right => 2, _ => 3 }];
                if (actual != expected) return false;
            }
            return true;
        }
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            string scratch = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "SettingsReload-" + Guid.NewGuid().ToString("N"));
            var profile = ApplicationIdentity.Profile;
            if (Directory.Exists(profile.LocalDirectory) || Directory.Exists(profile.RoamingDirectory))
                throw new InvalidOperationException("Fresh synthetic profile required.");
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "SettingsLiveReload" };
            var checks = new List<string>();
            void Require(bool value, string id) { checks.Add(id); if (!value) throw new InvalidOperationException(id); }
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var facade = new ApplicationFacade(app.Dispatcher);
            ShellManagerService shell = null;
            WindowManager manager = null;
            DesktopConfigurationService coordinator = null;
            MenuBarWindowService menuService = null;
            TaskbarWindowService taskService = null;
            DesktopBindingService menuKeys = null;
            AppGrabberService catalog = null;
            Window settingsWindow = null;
            bool ownsProfile = false;
            string stage = "setup";
            int process = Environment.ProcessId;
            report["process"] = process;
            var initialArea = HostedDesktopNative.WorkArea();
            var nativeMeasurements = new List<NativeMeasurement>();
            report["nativeStates"] = nativeMeasurements;
            nativeMeasurements.Add(new("initial-before-bars", true, ReadNative(app, manager, shell, coordinator)));
            try
            {
                Directory.CreateDirectory(scratch);
                profile.EnsureDirectories(); ownsProfile = true;
                File.WriteAllText(profile.StacksFile, "<ArrayOfString />");
                File.WriteAllText(profile.SettingsFile, "{\"ShowTaskbarLabels\":true}");
                var profileHashes = new[] { profile.SettingsFile, profile.StacksFile }.Select(p => SHA256.HashData(File.ReadAllBytes(p))).ToArray();
                var settings = new Settings { Language = "en_US", EnableSysTray = false, EnableDesktop = false,
                    EnableMenuBarShadow = false, EnableMenuBarBlur = false, EnableDynamicDesktop = false,
                    ShowStacksRemovableDrives = false, EnableTaskbarThumbnails = false, FullWidthTaskBar = true, DesktopDirectory = scratch };
                settings.CairoMenuHotKey = new[] { "Ctrl", "Alt", "J" };
                settings.EnableCairoMenuHotKey = false;
                settings.EnableWinKey = false;
                SyntheticSettings.Publish(settings);
                string path = Path.Combine(scratch, "catalog.xml");
                File.WriteAllText(path, "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'/><Category Name='Uncategorized' Type='2' ShowInMenu='False'/></CategoryList>");
                catalog = new AppGrabberService(path);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                shell = new ShellManagerService(settings);
                manager = new WindowManager(facade, NullLogger<WindowManager>.Instance, shell);
                string config = Path.Combine(scratch, "config"); Directory.CreateDirectory(config);
                string desktop = Path.Combine(config, "desktop.toml");
                coordinator = new DesktopConfigurationService(settings, manager, config);
                var ui = new SettingsUIService(facade, catalog, new SettingsUpdateScenario.CountingUpdater(), shell,
                    new SettingsUpdateScenario.Theme(), new ScenarioCommands(), settings, configuration: coordinator);
                menuService = new MenuBarWindowService(facade, null, new AppBarEventService(), shell, manager, catalog,
                    new SettingsUpdateScenario.CountingUpdater(), ui, new ScenarioCommands(), settings);
                taskService = new TaskbarWindowService(facade, new AppBarEventService(), shell, manager, new Desktop(),
                    catalog, new ScenarioCommands(), settings, null, initializeTaskInventory: false);
                menuService.Register(); taskService.Register(); manager.InitialSetup();
                Require(!shell.ShellManager.Tasks.GroupedWindows.Cast<object>().Any(), "no-task-inventory-ingestion");
                Require(shell.ShellManager.AppBarManager.AppBars.Count == 2, "native-two-registered-bars");
                var handles = manager.ConfigurationWindows.Select(w => w.Handle).ToArray();
                Require(handles.Distinct().Count() == 2 && handles.All(h => h != IntPtr.Zero), "distinct-native-bar-handles");
                coordinator.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                bool beforeHotkeyFault = false, afterHotkeyFault = false;
                settings.PropertyChanged += (_, e) =>
                {
                    if (beforeHotkeyFault && e.PropertyName == nameof(Settings.CairoMenuHotKey) && settings.CairoMenuHotKey[2] == "K")
                        throw new InvalidOperationException("synthetic before-hotkey fault");
                };
                menuKeys = new DesktopBindingService(settings, new ScenarioCommands(), new EmptyBindingActions(), new EmptyBindingTargets());
                menuKeys.Activate();
                settings.PropertyChanged += (_, e) =>
                {
                    if (afterHotkeyFault && e.PropertyName == nameof(Settings.CairoMenuHotKey) && settings.CairoMenuHotKey[2] == "K")
                        throw new InvalidOperationException("synthetic after-hotkey fault");
                };
                HotKey CurrentMenuKey() => BindingChord.TryParse(string.Join('+', settings.CairoMenuHotKey), out var chord) ? menuKeys.NativeKey(chord) : null;
                ui.Show(); settingsWindow = app.Windows.Cast<Window>().Single(w => w is CairoDesktop.SettingsUI);
                settingsWindow.Left = 80; settingsWindow.Top = 60;
                var reload = (Button)settingsWindow.FindName("btnReloadConfiguration");
                var labels = (CheckBox)settingsWindow.FindName("chkHideTaskbarLabels");
                var tab = (TabItem)settingsWindow.FindName("TabTaskbar");
                if (tab != null) tab.IsSelected = true;
                app.Dispatcher.InvokeAsync(async () =>
                {
                    NativeSnapshot Capture(string phase)
                    {
                        var value = ReadNative(app, manager, shell, coordinator);
                        nativeMeasurements.Add(new(phase, false, value));
                        return value;
                    }
                    bool NativeConfiguration(NativeSnapshot value, AppBarMode menuMode, AppBarMode taskMode, int normalCount)
                    {
                        return value.Error == null && value.ManagedWindows == 2 && value.VisibleBars == 2 &&
                            value.Bars.Count(b => b.Role == "menubar") == 1 && value.Bars.Count(b => b.Role == "taskbar") == 1 &&
                            value.Bars.Select(b => b.Handle).SequenceEqual(handles.Select(h => h.ToInt64())) &&
                            value.Bars.All(b => b.Handle != 0 && b.Error == null) &&
                            MembershipMatches(value) &&
                            value.Bars.Single(b => b.Role == "menubar").Mode == menuMode &&
                            value.Bars.Single(b => b.Role == "taskbar").Mode == taskMode &&
                            value.NormalHandles.Length == normalCount && value.NormalHandles.Distinct().Count() == normalCount;
                    }
                    async Task<(NativeSnapshot State, bool Stable)> Settle(string phase, Func<NativeSnapshot, bool> condition)
                    {
                        await ComponentScenario.Present(settingsWindow);
                        var deadline = DateTime.UtcNow.AddSeconds(15);
                        string previous = null;
                        int matching = 0;
                        NativeSnapshot current;
                        while (true)
                        {
                            current = ReadNative(app, manager, shell, coordinator);
                            string key = JsonSerializer.Serialize(new { current.WorkArea, current.Bars, current.NormalHandles, current.AutoHideHandles, current.OverlapHandles, current.ManagedWindows, current.VisibleBars });
                            matching = condition(current) ? (previous == key ? matching + 1 : 1) : 0;
                            previous = key;
                            // Six identical live observations across dispatcher
                            // turns establish settled reservation/layout, not a
                            // guessed sleep after a settings-property assignment.
                            if (matching >= 6 || DateTime.UtcNow >= deadline) break;
                            await Task.Delay(50);
                        }
                        bool stable = matching >= 6;
                        nativeMeasurements.Add(new(phase, stable, current));
                        return (current, stable);
                    }
                    async Task<FileStream> PauseFixtureReads()
                    {
                        var deadline = DateTime.UtcNow.AddSeconds(15);
                        while (true)
                        {
                            try { return File.Open(desktop, FileMode.Open, FileAccess.Read, FileShare.None); }
                            catch (IOException) { if (DateTime.UtcNow >= deadline) throw; await Task.Delay(50); }
                        }
                    }
                    void CheckBounds(string phase)
                    {
                        foreach (var bar in manager.ConfigurationWindows)
                        {
                            var bounds = HostedDesktopNative.WindowBounds(bar.Handle);
                            var screen = bar.Screen.Bounds;
                            int height = bounds[3] - bounds[1];
                            Require(bounds[2] > bounds[0] && height > 0 && bounds[0] >= screen.Left - 2 && bounds[2] <= screen.Right + 2,
                                phase + "-native-width-" + bar.IsConfigurationMenuBar);
                            int budget = (int)Math.Ceiling(manager.ConfigurationWindows.Sum(w => w.ActualHeight * HostedDesktopNative.GetDpiForWindow(w.Handle) / 96.0)) + 4;
                            bool edge = bar.AppBarEdge == AppBarEdge.Top
                                ? bounds[1] <= screen.Top + budget && bounds[3] >= screen.Top
                                : bounds[3] >= screen.Bottom - budget && bounds[1] <= screen.Bottom;
                            Require(edge, phase + "-native-edge-" + bar.IsConfigurationMenuBar);
                            if (bar.AppBarMode != AppBarMode.AutoHide)
                                Require(bounds[1] >= screen.Top - 2 && bounds[3] <= screen.Bottom + 2,
                                    phase + "-native-screen-containment-" + bar.IsConfigurationMenuBar);
                        }
                    }
                    async Task InvokeReload()
                    {
                        IntPtr handle = new WindowInteropHelper(settingsWindow).Handle;
                        await Task.Run(() =>
                        {
                            var element = AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,
                                new PropertyCondition(AutomationElement.AutomationIdProperty, "btnReloadConfiguration"));
                            ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                        }).WaitAsync(TimeSpan.FromSeconds(15));
                    }
                    try
                    {
                        await ComponentScenario.Present(settingsWindow);
                        var startup = await Settle("startup-reservation-settled", s => NativeConfiguration(s, AppBarMode.Normal, AppBarMode.Normal, 2) && ReservationSettled(s));
                        Require(startup.Stable, "startup-native-reservation-stable");
                        Require(reload.Focus() && ReferenceEquals(reload, Keyboard.FocusedElement), "initial-real-control-focus");
                        var focused = Keyboard.FocusedElement;
                        stage = "actual-hotkey-transaction";
                        settings.EnableCairoMenuHotKey = true;
                        var knownKey = CurrentMenuKey();
                        Require(knownKey?.IsRegistered == true && knownKey.Key == Key.J, "native-unused-hotkey-positive");
                        beforeHotkeyFault = true;
                        settings.CairoMenuHotKey = new[] { "Ctrl", "Alt", "K" };
                        beforeHotkeyFault = false;
                        Require(ReferenceEquals(knownKey, CurrentMenuKey()) && knownKey.IsRegistered && settings.CairoMenuHotKey[2] == "J", "before-participant-keeps-native-hotkey");
                        afterHotkeyFault = true;
                        settings.CairoMenuHotKey = new[] { "Ctrl", "Alt", "K" };
                        afterHotkeyFault = false;
                        Require(CurrentMenuKey()?.IsRegistered == true && CurrentMenuKey().Key == Key.J && settings.CairoMenuHotKey[2] == "J", "after-participant-restores-native-hotkey");
                        IntPtr settingsHandle = new WindowInteropHelper(settingsWindow).Handle;
                        const int blockerId = 9354;
                        var menuTab = (TabItem)settingsWindow.FindName("TabMenuBar");
                        var menuKeyControl = (ComboBox)settingsWindow.FindName("cboCairoMenuHotKeyKey");
                        var menuKeyBinding = BindingOperations.GetBindingExpression(menuKeyControl, ComboBox.SelectedValueProperty);
                        var desktopEditor = (TextBox)settingsWindow.FindName("txtDesktopHome");
                        ((TabItem)settingsWindow.FindName("TabDesktop")).IsSelected = true;
                        await ComponentScenario.Present(settingsWindow);
                        desktopEditor.SetCurrentValue(TextBox.TextProperty, ""); // existing blank-path validation, no filesystem access
                        menuTab.IsSelected = true;
                        await ComponentScenario.Present(settingsWindow);
                        await Until(() => Equals(menuKeyControl.SelectedValue, "J"));
                        Require(menuKeyControl.Focus() && Keyboard.FocusedElement != null && menuKeyControl.IsKeyboardFocusWithin,
                            "preference-editor-real-control-focus");
                        Require(RegisterHotKey(settingsHandle, blockerId, 3, 0x4B), "native-occupied-chord-control"); // Ctrl+Alt+K
                        try
                        {
                            var retained = CurrentMenuKey();
                            menuKeyControl.SetCurrentValue(ComboBox.SelectedValueProperty, "K"); // preserve the production one-way binding
                            await Until(() => Equals(menuKeyControl.SelectedValue, "J") && coordinator.HasPreferenceError);
                            Require(settings.CairoMenuHotKey[2] == "J" && ReferenceEquals(retained, CurrentMenuKey()) && retained.IsRegistered,
                                "native-refusal-preserves-old-registration");
                            Require(Equals(menuKeyControl.SelectedValue, "J") && menuKeyBinding?.Status == BindingStatus.Active &&
                                ReferenceEquals(menuKeyBinding, BindingOperations.GetBindingExpression(menuKeyControl, ComboBox.SelectedValueProperty)),
                                "rejected-preference-refreshes-actual-bound-editor");
                            Require(desktopEditor.Text.Length == 0 && Validation.GetHasError(desktopEditor),
                                "rejected-editor-refresh-preserves-unrelated-invalid-text");
                            desktopEditor.GetBindingExpression(TextBox.TextProperty).UpdateTarget();
                            Require(!File.Exists(desktop) && coordinator.Diagnostic == null && !coordinator.StatusText.Contains("desktop.toml"),
                                "preference-error-has-correct-source-with-no-file");
                            await coordinator.ReloadAsync(); await ComponentScenario.Present(settingsWindow);
                            Require(coordinator.HasPreferenceError && coordinator.Diagnostic == null,
                                "unrelated-noop-reload-retains-preference-error");
                            File.WriteAllText(desktop, "schema=1\ntaskbar.labels='invalid'");
                            await Until(() => coordinator.Diagnostic?.Line == 2);
                            Require(coordinator.HasPreferenceError && coordinator.StatusText.Contains("desktop.toml:2:"),
                                "file-and-preference-errors-visible-independently");
                        }
                        finally { Require(UnregisterHotKey(settingsHandle, blockerId), "owned-hotkey-blocker-cleanup"); }
                        menuKeyControl.SetCurrentValue(ComboBox.SelectedValueProperty, "K");
                        await Until(() => settings.CairoMenuHotKey[2] == "K" && Equals(menuKeyControl.SelectedValue, "K") && !coordinator.HasPreferenceError);
                        Require(CurrentMenuKey()?.IsRegistered == true && CurrentMenuKey().Key == Key.K && coordinator.Diagnostic?.Line == 2 &&
                            menuKeyBinding?.Status == BindingStatus.Active && ReferenceEquals(menuKeyBinding, BindingOperations.GetBindingExpression(menuKeyControl, ComboBox.SelectedValueProperty)),
                            "successful-control-edit-recovers-preference-only");
                        File.Delete(desktop); await coordinator.ReloadAsync();
                        await Until(() => coordinator.Diagnostic == null && coordinator.StatusText.Length == 0);
                        Require(!coordinator.HasPreferenceError, "file-repair-recovers-independent-error");
                        menuKeyControl.SetCurrentValue(ComboBox.SelectedValueProperty, "J");
                        await Until(() => settings.CairoMenuHotKey[2] == "J" && CurrentMenuKey()?.Key == Key.J);
                        if (tab != null) tab.IsSelected = true;
                        Require(reload.Focus() && ReferenceEquals(reload, Keyboard.FocusedElement), "recovered-real-control-focus");
                        stage = "valid-full";
                        const string valid = "schema=1\nmenubar.position='bottom'\nmenubar.autohide=false\ntaskbar.position='top'\ntaskbar.autohide=false\ntaskbar.labels=false\ntaskbar.icon_size=32\ntaskbar.grouping='collapsed-application'\ntaskbar.thumbnails=false";
                        File.WriteAllText(desktop, valid);
                        await Until(() => !settings.ShowTaskbarLabels && coordinator.Diagnostic == null);
                        Require(settings.Configuration.IsOwned(nameof(Settings.TaskbarIconSize)) && !labels.IsEnabled, "actual-settings-ownership-disabled");
                        Require(menuService.Windows.Single().AppBarEdge == AppBarEdge.Bottom && taskService.Windows.Single().AppBarEdge == AppBarEdge.Top,
                            "native-position-participants");
                        Require(settings.TaskbarIconSize == ManagedShell.Common.Enums.IconSize.Large && settings.TaskbarGroupingStyle == 2 && !settings.EnableTaskbarThumbnails,
                            "typed-task-participants");
                        Require(!shell.ShellManager.Tasks.GroupedWindows.Cast<object>().Any(), "grouping-does-not-start-inventory");
                        Require(ReferenceEquals(focused, Keyboard.FocusedElement) && ReferenceEquals(reload, settingsWindow.FindName("btnReloadConfiguration")),
                            "unchanged-control-and-focus");
                        Require(manager.ConfigurationWindows.Select(w => w.Handle).SequenceEqual(handles) && Environment.ProcessId == process,
                            "same-process-and-native-lifetimes");
                        Require(CurrentMenuKey()?.IsRegistered == true && CurrentMenuKey().Key == Key.J, "unrelated-file-edit-retains-hotkey");
                        await ComponentScenario.Present(settingsWindow); CheckBounds("valid");
                        stage = "popup-latest-generation";
                        var popup = new ContextMenu(); popup.Items.Add(new MenuItem { Header = "Synthetic menu", IsEnabled = false });
                        taskService.Windows.Single().ContextMenu = popup;
                        popup.PlacementTarget = taskService.Windows.Single(); popup.IsOpen = true;
                        await ComponentScenario.Present(settingsWindow);
                        Require(taskService.Windows.Single().IsConfigurationPopupOpen, "native-popup-open");
                        File.WriteAllText(desktop, valid.Replace("labels=false", "labels=true"));
                        await Until(() => coordinator.StatusText == CairoDesktop.Common.Localization.DisplayString.sSettings_ConfigurationPending);
                        Require(!settings.ShowTaskbarLabels, "popup-defers-unsafe-change");
                        bool staleIntermediate = false;
                        System.ComponentModel.PropertyChangedEventHandler observeLatest = (_, e) =>
                        { if (e.PropertyName == nameof(Settings.ShowTaskbarLabels) && settings.ShowTaskbarLabels) staleIntermediate = true; };
                        settings.PropertyChanged += observeLatest;
                        File.WriteAllText(desktop, valid); popup.IsOpen = false;
                        await Until(() => !settings.ShowTaskbarLabels && coordinator.StatusText.Length == 0);
                        settings.PropertyChanged -= observeLatest;
                        Require(!staleIntermediate, "no-stale-intermediate-publication");
                        stage = "autohide-and-display";
                        File.WriteAllText(desktop, valid.Replace("menubar.autohide=false", "menubar.autohide=true"));
                        await Until(() => settings.EnableMenuBarAutoHide);
                        Require(menuService.Windows.Single().AppBarMode == AppBarMode.AutoHide, "native-menubar-autohide");
                        await ComponentScenario.Present(settingsWindow); CheckBounds("menu-autohide");
                        File.WriteAllText(desktop, valid.Replace("taskbar.autohide=false", "taskbar.autohide=true"));
                        await Until(() => !settings.EnableMenuBarAutoHide && settings.TaskbarMode == 2);
                        Require(taskService.Windows.Single().AppBarMode == AppBarMode.AutoHide, "native-taskbar-autohide");
                        await ComponentScenario.Present(settingsWindow); CheckBounds("task-autohide");
                        File.WriteAllText(desktop, valid); await coordinator.ReloadAsync();
                        await Until(() => settings.TaskbarMode == 0 && coordinator.Diagnostic == null);
                        Capture("before-fault-immediate-after-autohide");
                        var known = await Settle("before-fault-reservation-settled", s =>
                            NativeConfiguration(s, AppBarMode.Normal, AppBarMode.Normal, 2) && ReservationSettled(s));
                        Require(known.Stable, "before-fault-native-reservation-stable");
                        var knownArea = known.State.WorkArea;
                        bool fault = true;
                        int faultAttempts = 0;
                        System.ComponentModel.PropertyChangedEventHandler fail = (_, e) =>
                        {
                            if (fault && e.PropertyName == nameof(Settings.TaskbarIconSize) && settings.TaskbarIconSize == ManagedShell.Common.Enums.IconSize.Small)
                            {
                                report["normalFaultAttempts"] = ++faultAttempts;
                                Capture("fault-after-native-participant");
                                manager.NotifyDisplayChange(WindowManagerEventReason.DpiChange);
                                manager.NotifyDisplayChange(WindowManagerEventReason.WorkArea);
                                throw new InvalidOperationException("synthetic participant after native mutation");
                            }
                        };
                        settings.PropertyChanged += fail;
                        stage = "native-rollback";
                        File.WriteAllText(desktop, valid.Replace("icon_size=32", "icon_size=16").Replace("position='top'", "position='bottom'"));
                        await Until(() => coordinator.Diagnostic != null);
                        Require(coordinator.Diagnostic.File == "desktop.toml" && coordinator.Diagnostic.Line == 7 &&
                            coordinator.Diagnostic.Key == "taskbar.icon_size", "apply-failure-keeps-actual-toml-location");
                        var immediate = Capture("compensation-return-immediate");
                        report["rollbackDiagnostic"] = immediate.Diagnostic;
                        Require(settings.TaskbarIconSize == ManagedShell.Common.Enums.IconSize.Large && settings.TaskbarEdge == AppBarEdge.Top,
                            "rollback-restores-settings");
                        // Hold only the synthetic file while observing native
                        // compensation. Periodic retries cannot reapply its still
                        // valid fault candidate and contaminate this measurement.
                        using (var paused = await PauseFixtureReads())
                        {
                            var settled = await Settle("compensation-native-settled", s =>
                                NativeConfiguration(s, AppBarMode.Normal, AppBarMode.Normal, 2) && ReservationSettled(s) &&
                                s.WorkArea.SequenceEqual(knownArea));
                            Require(settled.State.Bars.Single(b => b.Role == "taskbar").Edge == AppBarEdge.Top, "rollback-restores-native-task-edge");
                            Require(settled.State.Bars.Single(b => b.Role == "menubar").Edge == AppBarEdge.Bottom, "rollback-restores-native-menu-edge");
                            Require(settled.State.Bars.All(b => b.Mode == AppBarMode.Normal), "rollback-restores-native-modes");
                            Require(MembershipMatches(settled.State), "rollback-each-native-registration-membership");
                            Require(settled.State.NormalHandles.Length == 2 && settled.State.NormalHandles.Distinct().Count() == 2,
                                "rollback-retains-exact-native-registrations");
                            Require(settled.State.ManagedWindows == 2 && settled.State.VisibleBars == 2, "rollback-retains-one-visible-generation");
                            Require(settled.State.Bars.Select(b => b.Handle).SequenceEqual(handles.Select(h => h.ToInt64())), "rollback-retains-native-handles");
                            Require(settled.Stable && settled.State.WorkArea.SequenceEqual(knownArea), "rollback-restores-exact-stable-native-workarea");
                        }
                        var released = await Settle("compensation-after-read-lock-release", s =>
                            NativeConfiguration(s, AppBarMode.Normal, AppBarMode.Normal, 2) && ReservationSettled(s) && s.WorkArea.SequenceEqual(knownArea));
                        Require(released.Stable && MembershipMatches(released.State) && released.State.WorkArea.SequenceEqual(knownArea),
                            "rollback-remains-coherent-after-read-lock-release");
                        File.WriteAllText(desktop, valid); fault = false; settings.PropertyChanged -= fail;
                        await Until(() => coordinator.Diagnostic == null);
                        await ComponentScenario.Present(settingsWindow); CheckBounds("rollback");
                        stage = "autohidden-menu-prelistener-rollback";
                        string autoMenu = valid.Replace("menubar.autohide=false", "menubar.autohide=true");
                        File.WriteAllText(desktop, autoMenu);
                        await Until(() => settings.EnableMenuBarAutoHide && coordinator.Diagnostic == null);
                        var autoKnown = await Settle("autohidden-menu-before-fault-settled", s =>
                            NativeConfiguration(s, AppBarMode.AutoHide, AppBarMode.Normal, 1) && ReservationSettled(s));
                        Require(autoKnown.Stable, "autohidden-menu-initial-native-registration");
                        var transition = typeof(SettingsConfiguration).GetProperty("Transition", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(settings.Configuration);
                        var checkpoint = transition.GetType().GetProperty("Checkpoint", BindingFlags.NonPublic | BindingFlags.Instance);
                        var originalCheckpoint = checkpoint.GetValue(transition);
                        bool prelistenerFault = false;
                        int prelistenerAttempts = 0;
                        try
                        {
                            checkpoint.SetValue(transition, new Action<int, bool>((index, after) =>
                            {
                                if (index == 0 && !after)
                                {
                                    report["prelistenerFaultAttempts"] = ++prelistenerAttempts;
                                    prelistenerFault = true;
                                    Capture("autohidden-menu-after-predisable-before-listeners");
                                    throw new InvalidOperationException("synthetic first-listener fault");
                                }
                            }));
                            File.WriteAllText(desktop, autoMenu.Replace("menubar.position='bottom'", "menubar.position='top'").Replace("taskbar.position='top'", "taskbar.position='bottom'"));
                            await Until(() => coordinator.Diagnostic != null);
                            report["autohiddenRollbackDiagnostic"] = Capture("autohidden-menu-compensation-immediate").Diagnostic;
                            Require(prelistenerFault, "autohidden-menu-fault-precondition");
                            using (var paused = await PauseFixtureReads())
                            {
                                var recovered = await Settle("autohidden-menu-compensation-settled", s =>
                                    NativeConfiguration(s, AppBarMode.AutoHide, AppBarMode.Normal, 1) && ReservationSettled(s) &&
                                    s.WorkArea.SequenceEqual(autoKnown.State.WorkArea));
                                Require(recovered.State.Bars.Single(b => b.Role == "menubar").Mode == AppBarMode.AutoHide &&
                                    recovered.State.Bars.Single(b => b.Role == "menubar").Edge == AppBarEdge.Bottom, "autohidden-menu-native-mode-edge-restored");
                                Require(recovered.State.NormalHandles.SequenceEqual(autoKnown.State.NormalHandles), "autohidden-menu-normal-registration-order-restored");
                                Require(MembershipMatches(recovered.State) && recovered.State.AutoHideHandles.Length == 1 && recovered.State.OverlapHandles.Length == 0,
                                    "autohidden-menu-each-native-registration-membership");
                                Require(recovered.State.ManagedWindows == 2 && recovered.State.VisibleBars == 2, "autohidden-menu-single-visible-generation");
                                Require(recovered.Stable && recovered.State.WorkArea.SequenceEqual(autoKnown.State.WorkArea), "autohidden-menu-exact-stable-workarea-restored");
                            }
                            var releasedAuto = await Settle("autohidden-menu-after-read-lock-release", s =>
                                NativeConfiguration(s, AppBarMode.AutoHide, AppBarMode.Normal, 1) && ReservationSettled(s) && s.WorkArea.SequenceEqual(autoKnown.State.WorkArea));
                            Require(releasedAuto.Stable && MembershipMatches(releasedAuto.State) && releasedAuto.State.WorkArea.SequenceEqual(autoKnown.State.WorkArea),
                                "autohidden-menu-coherent-after-read-lock-release");
                        }
                        finally { checkpoint.SetValue(transition, originalCheckpoint); }
                        File.WriteAllText(desktop, valid);
                        await Until(() => !settings.EnableMenuBarAutoHide && coordinator.Diagnostic == null);
                        stage = "overlapping-task-prelistener-rollback";
                        string unownedMode = valid.Replace("taskbar.autohide=false\n", "");
                        File.WriteAllText(desktop, unownedMode);
                        await Until(() => !settings.Configuration.IsOwned(nameof(Settings.TaskbarMode)) && coordinator.Diagnostic == null);
                        settings.TaskbarMode = 1; // existing non-reserving preference, through the coordinator
                        var overlapKnown = await Settle("overlapping-task-before-fault-settled", s =>
                            NativeConfiguration(s, AppBarMode.Normal, AppBarMode.None, 1) && ReservationSettled(s));
                        Require(overlapKnown.Stable && overlapKnown.State.OverlapHandles.Length == 1, "overlapping-task-initial-native-registration");
                        bool overlapMutation = false;
                        int overlapAttempts = 0;
                        try
                        {
                            checkpoint.SetValue(transition, new Action<int, bool>((index, after) =>
                            {
                                if (index == 0 && !after)
                                {
                                    report["overlapFaultAttempts"] = ++overlapAttempts;
                                    var bar = taskService.Windows.Single();
                                    bar.AppBarEdge = AppBarEdge.Bottom;
                                    bar.AppBarMode = AppBarMode.Normal; // real native partial mutation, before a failing participant
                                    overlapMutation = bar.AppBarMode == AppBarMode.Normal && shell.ShellManager.AppBarManager.AppBars.Contains(bar);
                                    Capture("overlapping-task-partial-native-mutation");
                                    throw new InvalidOperationException("synthetic prelistener native mutation failure");
                                }
                            }));
                            File.WriteAllText(desktop, unownedMode.Replace("menubar.position='bottom'", "menubar.position='top'").Replace("taskbar.position='top'", "taskbar.position='bottom'"));
                            await Until(() => coordinator.Diagnostic != null);
                            report["overlapRollbackDiagnostic"] = Capture("overlapping-task-compensation-immediate").Diagnostic;
                            Require(overlapMutation, "overlapping-task-native-mutation-precondition");
                            using (var paused = await PauseFixtureReads())
                            {
                                var recovered = await Settle("overlapping-task-compensation-settled", s =>
                                    NativeConfiguration(s, AppBarMode.Normal, AppBarMode.None, 1) && ReservationSettled(s) && s.WorkArea.SequenceEqual(overlapKnown.State.WorkArea));
                                Require(recovered.Stable && MembershipMatches(recovered.State) && recovered.State.OverlapHandles.SequenceEqual(overlapKnown.State.OverlapHandles),
                                    "overlapping-task-membership-restored");
                                Require(recovered.State.Bars.Single(b => b.Role == "taskbar").Edge == AppBarEdge.Top &&
                                    recovered.State.ManagedWindows == 2 && recovered.State.VisibleBars == 2, "overlapping-task-edge-single-generation-restored");
                                Require(recovered.State.WorkArea.SequenceEqual(overlapKnown.State.WorkArea), "overlapping-task-exact-stable-workarea-restored");
                            }
                            var releasedOverlap = await Settle("overlapping-task-after-read-lock-release", s =>
                                NativeConfiguration(s, AppBarMode.Normal, AppBarMode.None, 1) && ReservationSettled(s) && s.WorkArea.SequenceEqual(overlapKnown.State.WorkArea));
                            Require(releasedOverlap.Stable && MembershipMatches(releasedOverlap.State), "overlapping-task-coherent-after-read-lock-release");
                        }
                        finally { checkpoint.SetValue(transition, originalCheckpoint); }
                        File.WriteAllText(desktop, unownedMode);
                        await Until(() => coordinator.Diagnostic == null);
                        settings.TaskbarMode = 0;
                        File.WriteAllText(desktop, valid);
                        await Until(() => settings.TaskbarMode == 0 && coordinator.Diagnostic == null);
                        stage = "invalid-recovery";
                        File.WriteAllText(desktop, "schema=1\ntaskbar.labels='Budget-private-2026.xlsx");
                        byte[] invalid = File.ReadAllBytes(desktop);
                        await coordinator.ReloadAsync(); await Until(() => coordinator.Diagnostic?.Line == 2);
                        Require(File.ReadAllBytes(desktop).SequenceEqual(invalid) && !settings.ShowTaskbarLabels, "invalid-file-and-last-good-preserved");
                        File.WriteAllText(desktop, valid);
                        await InvokeReload();
                        await Until(() => coordinator.Diagnostic == null && coordinator.StatusText.Length == 0);
                        Require(!settings.ShowTaskbarLabels && Environment.ProcessId == process, "live-uia-reload-repairs-invalid-file");
                        File.WriteAllBytes(desktop, invalid);
                        await Until(() => coordinator.Diagnostic?.Line == 2);
                        Require(new[] { profile.SettingsFile, profile.StacksFile }.Select((p, i) => SHA256.HashData(File.ReadAllBytes(p)).SequenceEqual(profileHashes[i])).All(v => v),
                            "synthetic-profile-bytes-preserved");
                        report["barBounds"] = manager.ConfigurationWindows.Select(w => HostedDesktopNative.WindowBounds(w.Handle)).ToArray();
                        report["nativeRegistrations"] = shell.ShellManager.AppBarManager.AppBars.Count;
                        report["sameProcess"] = Environment.ProcessId == process;
                        // Capture only Settings. Restore Explorer and native work
                        // areas before the existing unobstructed-crop checks.
                        foreach (var bar in manager.ConfigurationWindows) { bar.AllowClose = true; bar.Close(); }
                        taskService.Dispose(); menuService.Dispose();
                        taskService.Windows.Clear(); menuService.Windows.Clear();
                        await Until(() => HostedDesktopNative.TaskbarUnoccluded());
                        Require(shell.ShellManager.AppBarManager.AppBars.Count == 0 && shell.ShellManager.AppBarManager.AutoHideBars.Count == 0 &&
                            shell.ShellManager.AppBarManager.OverlappingBars.Count == 0, "native-registration-cleanup");
                        Require(HostedDesktopNative.WorkArea().SequenceEqual(initialArea), "initial-workarea-restored");
                        File.WriteAllText(desktop, valid); await InvokeReload();
                        await Until(() => coordinator.StatusText.Length == 0);
                        Require(settings.Configuration.IsOwned(nameof(Settings.ShowTaskbarLabels)), "recovery-action-remains-live-after-native-cleanup");
                        File.WriteAllBytes(desktop, invalid); await Until(() => coordinator.Diagnostic?.Line == 2);
                        settingsWindow.Activate(); reload.Focus(); await ComponentScenario.Present(settingsWindow);
                        string scale = options["resolution"] == "1366x768" ? "Low" : "High";
                        var uia = await ProgramsRecoveryScenario.Uia(settingsWindow);
                        Require(uia.Any(v => v.Id == "btnReloadConfiguration" && v.Enabled && !v.Offscreen), "real-uia-recovery-action");
                        Require(uia.Any(v => v.Id == "txtConfigurationStatus" && !v.Offscreen && v.Name.Contains("desktop.toml:2:")), "real-uia-located-nonmodal-error");
                        File.WriteAllText(Path.Combine(output, "settings-live-reload-" + scale + ".uia.json"), JsonSerializer.Serialize(uia));
                        report["capture"] = ProgramsRecoveryScenario.Capture(settingsWindow, (FrameworkElement)settingsWindow.Content, output,
                            "settings-live-reload-" + scale + ".png", options);
                        report["checks"] = checks; report["status"] = "passed";
                    }
                    catch (Exception error)
                    {
                        var failed = Capture("scenario-failure");
                        report["nativeRegistrationViolation"] = failed.Error == null && failed.Bars.All(b => b.Error == null && b.Handle != 0) && !MembershipMatches(failed);
                        report["nativeGenerationViolation"] = failed.VisibleBars > 2 || failed.ManagedWindows > 2 ||
                            failed.NormalHandles.Concat(failed.AutoHideHandles).Concat(failed.OverlapHandles).Distinct().Count() > 2;
                        report["failure"] = new { stage, detail = ComponentFailure.Describe(error) };
                    }
                    finally { settingsWindow?.Close(); settingsWindow = null; app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception error)
            {
                nativeMeasurements.Add(new("setup-failure", false, ReadNative(app, manager, shell, coordinator)));
                report["failure"] = new { stage, detail = ComponentFailure.Describe(error) };
            }
            finally
            {
                var cleanupFailures = new List<string>();
                void Cleanup(string id, Action action) { try { action(); } catch { cleanupFailures.Add(id); } }
                Cleanup("coordinator-stop", () => {
                    if (coordinator == null) return;
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    coordinator.StopAsync(timeout.Token).GetAwaiter().GetResult();
                });
                Cleanup("menu-hotkeys", () => menuKeys?.Dispose());
                if (menuKeys != null) Cleanup("native-chord-release", () =>
                {
                    var released = new HotKey(Key.J, HotKeyModifier.Ctrl | HotKeyModifier.Alt, _ => { }, false);
                    try { if (!released.Register()) throw new InvalidOperationException("Owned hotkey retained after cleanup."); }
                    finally { released.Unregister(); released.Dispose(); }
                });
                if (manager != null) foreach (var bar in manager.ConfigurationWindows.Where(w => w.IsVisible))
                    Cleanup("bar-close", () => { bar.AllowClose = true; bar.Close(); });
                Cleanup("task-service", () => taskService?.Dispose());
                Cleanup("menu-service", () => menuService?.Dispose());
                nativeMeasurements.Add(new("cleanup-owned-bars", false, ReadNative(app, manager, shell, coordinator)));
                Cleanup("window-manager", () => manager?.Dispose());
                Cleanup("shell", () => shell?.Dispose());
                Cleanup("catalog", () => catalog?.Dispose());
                if (ownsProfile)
                {
                    Cleanup("stacks", () => {
                        var lazy = (Lazy<StacksManager>)typeof(StacksManager).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                        if (lazy.IsValueCreated) lazy.Value.Dispose();
                    });
                    Cleanup("local-profile", () => Directory.Delete(profile.LocalDirectory, true));
                    Cleanup("roaming-profile", () => Directory.Delete(profile.RoamingDirectory, true));
                }
                Cleanup("scratch", () => { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); });
                report["cleanupFailures"] = cleanupFailures;
                if (cleanupFailures.Count != 0) report["status"] = "failed";
                report["checks"] = checks;
                File.WriteAllText(Path.Combine(output, "SettingsLiveReload-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }

        private static async Task Until(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!condition()) { if (DateTime.UtcNow >= deadline) throw new TimeoutException("reload condition"); await Task.Delay(50); }
        }
        internal sealed class ApplicationFacade : ICairoApplication
        {
            private readonly Dispatcher dispatcher;
            internal ApplicationFacade(Dispatcher dispatcher) => this.dispatcher = dispatcher;
            public List<IMenuItem> CairoMenu { get; } = new();
            public List<IShellExtension> Extensions { get; } = new();
            public List<IMenuBarExtension> MenuBarExtensions { get; } = new();
            public List<IMenuItem> Places { get; } = new();
            public string AppVersion => "Synthetic";
            public bool IsShuttingDown => false;
            public void Dispatch(Action action) => dispatcher.Invoke(action);
            public void ExitCairo() => throw new InvalidOperationException("Disabled system command");
            public void RestartCairo() => throw new InvalidOperationException("Disabled system command");
            public int Run() => throw new InvalidOperationException("Disabled application startup");
        }
        private sealed class Desktop : IDesktopManager
        {
            public bool IsOverlayOpen { get; set; }
            public bool IsEnabled => false;
            public void Initialize() { }
            public void SetPath(string path) => throw new InvalidOperationException("Disabled desktop navigation");
            public void ResetPosition(bool displayChanged) { }
            public void ToggleOverlay() => throw new InvalidOperationException("Disabled desktop action");
        }
        private sealed class ScenarioCommands : ICommandService
        {
            public IReadOnlyCollection<ICairoCommandInfo> Commands => Array.Empty<ICairoCommandInfo>();
            public event EventHandler<CommandInvokedEventArgs> CommandInvoked { add { } remove { } }
            public void Start() { }
            public void Dispose() { }
            public bool InvokeCommand(string name, params (string name, object value)[] args) => false;
        }
        private sealed class EmptyBindingActions : IConfigurableActionService
        {
            public IReadOnlyCollection<ActionDescriptor> Descriptors => Array.Empty<ActionDescriptor>();
            public bool Validate(ActionRequest request) => false;
            public bool Invoke(ActionRequest request) => false;
        }
        private sealed class EmptyBindingTargets : IConfigurableActionTargets
        {
            public IReadOnlyCollection<string> CatalogReferences => Array.Empty<string>();
            public IReadOnlyCollection<string> WindowReferences => Array.Empty<string>();
            public bool CanLaunch(string value) => false; public bool Launch(string value, Func<bool> admission) => false;
            public bool CanActivate(string value) => false; public bool Activate(string value, Func<bool> admission) => false;
        }
    }
}
