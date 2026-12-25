// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.MenuBarExtensions;
using PlanBDesktop.MenuBarExtensions.Commands;
using PlanBDesktop.Tests.Fixtures;
using ManagedShell.WindowsTray;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;

namespace PlanBDesktop.Testing
{
    // Program.Guard admits only reviewed candidate code on fresh Windows AMD64 guests.
    // Real WPF adapters and the shared native tray owner run here; monitor identity is
    // a two-presentation fixture, not a physical docking or multi-monitor claim.
    internal static class MenuExtrasHostScenario
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static object Field(object value, string name) => value.GetType().GetField(name, Hidden)?.GetValue(value);
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"]; Directory.CreateDirectory(output);
            string scale = options["resolution"] == "1366x768" ? "Low" : "High";
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "MenuExtrasHost" };
            var checks = new List<string>();
            void Require(bool condition, string id) { checks.Add(id); if (!condition) { report["failedCheck"] = id; throw new InvalidOperationException(id); } }
            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ShellManagerService shell = null; MenuBarWidgetService widgets = null; MenuBarExtensionsShellExtension extension = null;
            WindowMetadataService metadata = null; Window window = null;
            TraySettingsNamesScenario.NativeIcon native = null;
            bool ran = false;
            bool cleaned = false;
            IntPtr nativeOwner = IntPtr.Zero;
            string stage = "setup";
            try
            {
                var settings = new Settings { Language = "en_US", EnableSysTray = true, EnableMenuExtraClock = true,
                    EnableMenuExtraSearch = true, EnableMenuExtraVolume = true, EnableMenuExtraActionCenter = true, EnableMenuBarMultiMon = false };
                SyntheticSettings.Publish(settings);
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(application.Dispatcher);
                shell = new(settings); metadata = new WindowMetadataService(new WindowIdentityLookup(), null);
                widgets = new(facade); extension = new(facade, shell, null, settings, metadata, widgets);
                extension.Start(); extension.Start(); Require(facade.MenuBarExtensions.Count == 5, "idempotent-extension-start");
                var legacy = new Extra(false); var failing = new Extra(true); facade.MenuBarExtensions.Add(legacy); facade.MenuBarExtensions.Add(failing);
                var first = new Grid(); var second = new Grid();
                var body = new StackPanel { Margin = new Thickness(16) };
                body.Children.Add(new TextBlock { Text = "制作 — Primary widgets", Foreground = Brushes.White }); body.Children.Add(first);
                body.Children.Add(new TextBlock { Text = "Secondary presentation", Foreground = Brushes.White, Margin = new Thickness(0, 20, 0, 0) }); body.Children.Add(second);
                var surface = new Border { Background = Brushes.DimGray, Child = body };
                var work = SystemParameters.WorkArea;
                window = new Window { Content = surface, Title = "Widget host", ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize, Left = work.Left + 20, Top = work.Top + 20, Width = 700, Height = 180 };
                var primary = new Bar(window, true); var secondary = new Bar(window, false);
                var resolver = new AppNameResolver(new AppNameAliases(aumids: new Dictionary<string, string> { ["Example_abc!Pinned"] = "Code" }));
                TrayApplicationName.SetResolver(surface, resolver);
                native = new TraySettingsNamesScenario.NativeIcon("Pinned", 21, registerOnTaskbarCreated: true);
                Require(native.Register(), "native-icon-register");
                Require(native.Modify(), "native-icon-registration-positive-control");
                int startupBroadcasts = native.TaskbarCreatedCount, startupAttempts = native.ReregistrationAttempts;
                // Start the production shared owner before constructing either presentation.
                shell.EnsureNotificationAreaStarted();
                var area = shell.ShellManager.NotificationArea; nativeOwner = area.Handle;
                report["nativeStartupTopology"] = NativeTopology();
                Require(nativeOwner != IntPtr.Zero, "one-native-tray-owner-started");
                var pinned = new ObservableCollection<NotifyIcon>();
                var unpinned = new ObservableCollection<NotifyIcon>();
                var synthetic = new { PinnedIcons = CollectionViewSource.GetDefaultView(pinned), UnpinnedIcons = CollectionViewSource.GetDefaultView(unpinned) };
                area.TrayIcons = new ObservableCollection<NotifyIcon>();
                area.PinnedIcons = synthetic.PinnedIcons;
                area.UnpinnedIcons = synthetic.UnpinnedIcons;
                area.AllIcons = CollectionViewSource.GetDefaultView(area.TrayIcons);
                void Populate()
                {
                    pinned.Clear(); area.TrayIcons.Clear();
                    var icon = new NotifyIcon(area, native.Handle) { UID = 21, GUID = Guid.NewGuid(), Title = "tab-CANARY", Path = @"C:\Private\Docs\untrusted.exe" };
                    var image = new DrawingImage(new GeometryDrawing(Brushes.DodgerBlue, new Pen(Brushes.White, 1), new RectangleGeometry(new Rect(1, 1, 14, 14)))); image.Freeze(); icon.Icon = image;
                    typeof(NotifyIcon).GetField("_isPinned", Hidden).SetValue(icon, true);
                    area.TrayIcons.Add(icon); pinned.Add(icon);
                }
                Populate();
                var firstFaults = widgets.Refresh(primary, first, "primary");
                var secondFaults = widgets.Refresh(secondary, second, "secondary");
                Require(firstFaults.Count == 1 && secondFaults.Count == 1, "failing-factory-isolated-on-both-presentations");
                void BindSynthetic()
                {
                    foreach (var tray in first.Children.OfType<SystemTray>().Concat(second.Children.OfType<SystemTray>()))
                        tray.DataContext = synthetic; // Fixed owned views; native inventory never enters screenshots.
                }
                void IsolateBalloonInput()
                {
                    foreach (var tray in first.Children.OfType<SystemTray>().Concat(second.Children.OfType<SystemTray>()))
                    {
                        var notification = typeof(NotificationArea).GetEvent("NotificationBalloonShown");
                        var handler = Delegate.CreateDelegate(notification.EventHandlerType, tray, typeof(SystemTray).GetMethod("NotificationArea_NotificationBalloonShown", Hidden));
                        notification.RemoveEventHandler(area, handler);
                        tray.PromotedIcons.Clear();
                    }
                }
                BindSynthetic();
                application.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        ran = true; window.Show(); window.Activate(); await ComponentScenario.Present(window); IsolateBalloonInput();
                        stage = "native-startup-registration";
                        await Until(() => native.TaskbarCreatedCount > startupBroadcasts && native.ReregistrationAttempts > startupAttempts && native.Modify(), "native-icon-valid-after-owner-startup");
                        Require(native.ReregistrationFailures == 0, "native-startup-reregistration-succeeded");
                        report["startupBroadcast"] = new { before = startupBroadcasts, after = native.TaskbarCreatedCount, native.ReregistrationAttempts, native.Registrations };
                        var original = first.Children.Cast<UserControl>().ToArray();
                        var originalClock = original.OfType<Clock>().Single(); var originalTray = original.OfType<SystemTray>().Single();
                        Require(first.Children.Cast<object>().All(view => !second.Children.Contains((UIElement)view)), "fresh-view-per-presentation");
                        Require(Field(originalClock, "_clock") != null, "clock-loaded-timer-positive-control");
                        settings.EnableMenuExtraClock = false; widgets.Refresh(primary, first, "primary"); widgets.Refresh(secondary, second, "secondary");
                        await ComponentScenario.Present(window);
                        Require(Field(originalClock, "_clock") == null && !originalClock.IsLoaded, "clock-only-toggle-releases-timer");
                        Require(original.Where(view => view is not Clock).All(view => first.Children.Contains(view)), "clock-only-toggle-retains-other-views");
                        settings.EnableMenuExtraClock = true; widgets.Refresh(primary, first, "primary"); widgets.Refresh(secondary, second, "secondary");
                        await ComponentScenario.Present(window);
                        var clock = first.Children.OfType<Clock>().Single(); Require(!ReferenceEquals(clock, originalClock), "clock-new-lifetime-after-enable");
                        facade.MenuBarExtensions.Reverse(); widgets.Refresh(primary, first, "primary");
                        Require(Grid.GetColumn(originalTray) > Grid.GetColumn(clock), "reorder-updates-columns-without-reparent");
                        Require(ReferenceEquals(originalTray, first.Children.OfType<SystemTray>().Single()), "tray-retained-on-reorder");
                        facade.MenuBarExtensions.Reverse(); widgets.Refresh(primary, first, "primary");
                        widgets.Remove(secondary); await ComponentScenario.Present(window);
                        var calendar = new ToggleCalendarCommand(new[] { extension }, settings);
                        Require(calendar.Execute(), "existing-calendar-command-route");
                        var clockMenu = (MenuItem)clock.FindName("ClockMenuItem"); Require(clockMenu.IsSubmenuOpen, "calendar-command-opens-real-popup");
                        foreach (var item in first.Children.OfType<Clock>().Concat(second.Children.OfType<Clock>()))
                            ((MenuItem)item.FindName("ClockMenuItem")).IsSubmenuOpen = false;
                        calendar.Dispose();
                        widgets.Refresh(secondary, second, "secondary"); BindSynthetic();
                        await ComponentScenario.Present(window); IsolateBalloonInput();
                        // Deliberately unsafe projection must first be visible to the real UIA client.
                        var unsafeText = new TextBlock { Text = "Budget-private-2026.xlsx tab-CANARY" }; body.Children.Add(unsafeText);
                        await ComponentScenario.Present(window);
                        Require(AppNamePrivacyFixtures.FindLeaks((await ProgramsRecoveryScenario.Uia(window)).Select(row => row.Name + " " + row.Help)).Count > 0, "uia-canary-positive-control");
                        body.Children.Remove(unsafeText);
                        clockMenu.Focus(); Require(clockMenu.IsKeyboardFocused, "real-clock-keyboard-focus");
                        await Capture("");
                        var secondClock = second.Children.OfType<Clock>().Single();
                        var secondTray = second.Children.OfType<SystemTray>().Single();
                        var promoted = new NotifyIcon(area, native.Handle) { UID = 99 };
                        typeof(SystemTray).GetMethod("Promote", Hidden).Invoke(secondTray, new object[] { promoted, 12000 });
                        Require(((IDictionary)Field(secondTray, "_promotions")).Count == 1, "promotion-timer-positive-control");
                        widgets.Remove(secondary); await ComponentScenario.Present(window);
                        Require(second.Children.Count == 0 && Field(secondClock, "_clock") == null, "monitor-unload-releases-views-and-timer");
                        Require(((IDictionary)Field(secondTray, "_promotions")).Count == 0 && secondTray.PromotedIcons.Count == 0, "monitor-unload-releases-promotion-timer");
                        Require(ReferenceEquals(originalTray, first.Children.OfType<SystemTray>().Single()) && area.Handle == nativeOwner, "monitor-unload-retains-primary-and-native-owner");
                        Require(widgets.Refresh(secondary, second, "secondary").Count == 1, "monitor-remount-isolates-factory-failure");
                        BindSynthetic(); await ComponentScenario.Present(window); IsolateBalloonInput();
                        stage = "explorer-restart";
                        int beforeRestartBroadcasts = native.TaskbarCreatedCount, beforeRestartAttempts = native.ReregistrationAttempts;
                        report["restartBroadcastBefore"] = beforeRestartBroadcasts;
                        report["restart"] = await TraySettingsNamesScenario.RestartExplorer();
                        await Until(() => native.TaskbarCreatedCount > beforeRestartBroadcasts && native.ReregistrationAttempts > beforeRestartAttempts && native.Modify(), "explorer-new-broadcast-and-valid-native-reregistration");
                        Require(native.ReregistrationFailures == 0, "native-restart-reregistration-succeeded");
                        report["restartBroadcast"] = new { before = beforeRestartBroadcasts, after = native.TaskbarCreatedCount, native.ReregistrationAttempts, native.Registrations };
                        Require(ReferenceEquals(area, shell.ShellManager.NotificationArea) && area.Handle != IntPtr.Zero, "same-shared-native-service-after-explorer-restart");
                        Populate(); await ComponentScenario.Present(window); clockMenu.Focus(); await Capture("-restarted");
                        extension.Stop(); extension.Stop(); await ComponentScenario.Present(window);
                        Require(first.Children.Count == 0 && second.Children.Count == 0, "repeated-stop-clears-all-presentations");
                        Require(Field(clock, "_clock") == null && Field(originalTray, "_isLoaded") is false &&
                            ((IDictionary)Field(originalTray, "_promotions")).Count == 0, "stopped-clock-tray-timers-and-subscriptions-baseline");
                        extension.Start(); extension.Start();
                        Require(facade.MenuBarExtensions.OfType<UserControlMenuBarExtension>().Count() == 7, "repeat-start-keeps-compatibility-slot");
                        widgets.Refresh(primary, first, "primary"); extension.Stop();
                        Require(native.Remove(), "native-icon-delete-before-owner-disposal");
                        report["status"] = "passed";
                    }
                    catch (Exception error) { DescribeFailure(error); }
                    finally { CleanupBeforeShutdown(); application.Shutdown(); }
                });
                application.Run();

                async Task Capture(string suffix)
                {
                    stage = "capture-readiness" + suffix;
                    BindSynthetic(); IsolateBalloonInput();
                    await ComponentScenario.Present(window);
                    var deadline = DateTime.UtcNow.AddSeconds(15);
                    List<ProgramsRecoveryScenario.UiaValue> uia;
                    do
                    {
                        uia = await ProgramsRecoveryScenario.Uia(window);
                        if (uia.Any(row => row.Name == "Code" && !row.Offscreen)) break;
                        if (DateTime.UtcNow >= deadline) throw new TimeoutException("Synthetic tray name readiness");
                        await Task.Delay(50);
                    } while (true);
                    var rows = Descendants<SystemTrayIcon>(surface).Where(row => row.IsVisible).ToArray();
                    Require(rows.Length == 2 && rows.All(row => pinned.Contains(row.DataContext as NotifyIcon)), "only-owned-synthetic-tray-rows" + suffix);
                    Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(row => row.Name + " " + row.Help)).Count == 0, "safe-uia" + suffix);
                    foreach (string scope in new[] { "synthetic-extra-primary", "synthetic-extra-secondary" })
                    {
                        var scoped = await ProgramsRecoveryScenario.Uia(window, scope);
                        var entries = scoped.Where(row => row.Type == "ControlType.MenuItem").ToArray();
                        Require(entries.Length == 1 && entries[0].Name == Extra.Label && !entries[0].Enabled && !entries[0].Offscreen,
                            "localized-disabled-entry-" + scope + suffix);
                    }
                    Require(uia.Any(row => row.Focused && !row.Offscreen), "visible-focused-control" + suffix);
                    string prefix = "menu-extras-host" + suffix + "-" + scale;
                    File.WriteAllText(Path.Combine(output, prefix + ".uia.json"), JsonSerializer.Serialize(uia));
                    var clear = Stopwatch.StartNew(); int observations = 0;
                    while (true)
                    {
                        await ComponentScenario.Present(window); observations++;
                        bool windowClear = HostedDesktopNative.WindowUnoccluded(new WindowInteropHelper(window).Handle);
                        bool taskbarClear = HostedDesktopNative.TaskbarUnoccluded();
                        if (windowClear && taskbarClear) break;
                        if (clear.Elapsed >= TimeSpan.FromSeconds(20))
                            throw new ProgramsRecoveryScenario.CaptureFailure("unobstructed-synthetic-window-readiness", new Dictionary<string, object> {
                                ["windowUnoccluded"] = windowClear, ["taskbarUnoccluded"] = taskbarClear,
                                ["observations"] = observations, ["elapsedMilliseconds"] = clear.ElapsedMilliseconds, ["nativeTopology"] = NativeTopology() });
                        await Task.Delay(100); // Poll the measured visibility/occlusion condition, bounded by the deadline.
                    }
                    report["captureReadiness" + suffix] = new { observations, elapsedMilliseconds = clear.ElapsedMilliseconds, topology = NativeTopology() };
                    stage = "physical-capture" + suffix;
                    report[prefix] = ProgramsRecoveryScenario.Capture(window, surface, output, prefix + ".png", options);
                }
                async Task Until(Func<bool> ready, string check)
                {
                    var timer = Stopwatch.StartNew();
                    while (!ready())
                    {
                        if (timer.Elapsed >= TimeSpan.FromSeconds(15)) { Require(false, check); }
                        await Task.Delay(50);
                    }
                    Require(true, check);
                }
            }
            catch (Exception error) { DescribeFailure(error); }
            finally
            {
                CleanupBeforeShutdown();
                if (!ran || File.Exists(Program.ProfileSettingsPath())) report["status"] = "failed";
                report["checks"] = checks; report["process"] = Environment.ProcessId;
                report["native"] = native == null ? null : new { native.Registrations, native.TaskbarCreatedCount, native.ReregistrationAttempts, native.ReregistrationFailures, native.Disposed };
                report["monitorCoverage"] = "two presentation fixtures; physical transitions unverified";
                File.WriteAllText(Path.Combine(output, "MenuExtrasHost-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;

            object NativeTopology()
            {
                var first = HostedDesktopNative.FindWindow("Shell_TrayWnd", null);
                var explorer = HostedDesktopNative.ExplorerTaskbar();
                int[] Bounds(IntPtr handle) { try { return handle == IntPtr.Zero ? null : HostedDesktopNative.WindowBounds(handle); } catch { return null; } }
                return new { first = first.ToInt64(), firstProcess = HostedDesktopNative.WindowProcessId(first),
                    firstVisible = HostedDesktopNative.IsWindowVisible(first), firstIsNativeOwner = first != IntPtr.Zero && first == nativeOwner,
                    nativeOwner = nativeOwner.ToInt64(), nativeOwnerBounds = Bounds(nativeOwner),
                    explorer = explorer.ToInt64(), explorerProcess = HostedDesktopNative.WindowProcessId(explorer),
                    explorerVisible = HostedDesktopNative.IsWindowVisible(explorer), explorerBounds = Bounds(explorer) };
            }
            void DescribeFailure(Exception error)
            {
                var capture = error as ProgramsRecoveryScenario.CaptureFailure;
                report["failure"] = new { stage, check = capture?.CheckId ?? checks.LastOrDefault(),
                    type = error.GetType().FullName, hresult = error.HResult, captureMetrics = capture?.Metrics, topology = NativeTopology() };
            }
            void CleanupBeforeShutdown()
            {
                if (cleaned) return;
                cleaned = true;
                report["cleanupBeforeDispatcherShutdown"] = !application.Dispatcher.HasShutdownStarted;
                if (application.Dispatcher.HasShutdownStarted) report["status"] = "failed";
                void Attempt(Action action, string key)
                {
                    try { action(); }
                    catch (Exception error) { report["status"] = "failed"; report[key] = new { type = error.GetType().FullName, hresult = error.HResult }; }
                }
                // HwndSource and native owner must still exist while NIM_DELETE runs.
                Attempt(() => {
                    if (native != null && !native.Disposed) {
                        try {
                            bool removed = native.Remove(); report["nativeDeleteSucceeded"] = removed;
                            if (!removed) { report["status"] = "failed"; report["nativeDeleteRefused"] = true; }
                        }
                        finally { native.Dispose(); }
                    }
                }, "nativeCleanupFailed");
                Attempt(() => extension?.Stop(), "extensionCleanupFailed");
                Attempt(() => widgets?.Dispose(), "widgetCleanupFailed");
                Attempt(() => window?.Close(), "viewCleanupFailed");
                Attempt(() => metadata?.Dispose(), "metadataCleanupFailed");
                Attempt(() => shell?.Dispose(), "shellCleanupFailed");
            }
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T value) yield return value;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        private sealed class Bar(Window window, bool primary) : IMenuBar
        {
            public IntPtr GetHandle() => new WindowInteropHelper(window).EnsureHandle();
            public bool GetIsPrimaryDisplay() => primary;
            public MenuBarDimensions GetDimensions() => new() { Height = 23, Width = window.Width, DpiScale = VisualTreeHelper.GetDpi(window).DpiScaleX };
            public void PeekDuringAutoHide(int msToPeek = 1000) { }
        }
        private sealed class Extra(bool failing) : UserControlMenuBarExtension
        {
            internal const string Label = "制作 — Unavailable extension";
            public override UserControl StartControl(IMenuBar host)
            {
                if (failing) throw new InvalidOperationException("Synthetic factory failure");
                var menu = new Menu { Background = Brushes.DimGray };
                AutomationProperties.SetAutomationId(menu, host.GetIsPrimaryDisplay() ? "synthetic-extra-primary" : "synthetic-extra-secondary");
                menu.Items.Add(new MenuItem { Header = new TextBlock { Text = Label }, IsEnabled = false });
                return new UserControl { Content = menu };
            }
        }
    }
}
