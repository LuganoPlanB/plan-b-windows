// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.MenuBarExtensions;
using PlanBDesktop.Services;
using PlanBDesktop.Tests.Fixtures;
using ManagedShell.WindowsTray;

namespace PlanBDesktop.Testing
{
    // Program.Guard verifies the reviewed hosted guest/source before any native work.
    internal static class TraySettingsNamesScenario
    {
        private static readonly List<string> checks = new();
        private static string stage;
        private static void Require(bool value, string id) { checks.Add(id); if (!value) throw new InvalidOperationException(id); }
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"]; Directory.CreateDirectory(output);
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "TraySettingsNames" };
            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ShellManagerService shell = null; Window host = null, settingsWindow = null;
            WindowMetadataService metadata = null;
            List<ProgramsRecoveryScenario.UiaValue> lastTrayUia = null, lastSettingsUia = null;
            var native = new List<NativeIcon>();
            bool restarted = false;
            bool ran = false;
            try
            {
                var settings = new Settings { Language = "en_US", EnableSysTray = true };
                SyntheticSettings.Publish(settings);
                shell = new ShellManagerService(settings); // AutoStart flags remain false.
                var area = shell.ShellManager.NotificationArea;
                Require(area != null && area.Handle == IntPtr.Zero, "no-managed-tray-service-registration");
                metadata = new WindowMetadataService(new WindowIdentityLookup(), null);
                var aliases = new AppNameResolver(new AppNameAliases(aumids: new Dictionary<string, string> {
                    ["Example_abc!Pinned"] = "Code", ["Example_abc!Unpinned"] = "Firefox", ["Example_abc!Promoted"] = "Word" }));
                foreach (string role in new[] { "Pinned", "Unpinned", "Promoted" }) native.Add(new NativeIcon(role, (uint)native.Count + 1));
                foreach (var icon in native) Require(icon.Register(), "native-shell-notifyicon-registration-" + icon.Role);
                var pinned = new ObservableCollection<NotifyIcon>(); var unpinned = new ObservableCollection<NotifyIcon>();
                area.TrayIcons = new ObservableCollection<NotifyIcon>();
                area.PinnedIcons = CollectionViewSource.GetDefaultView(pinned); area.UnpinnedIcons = CollectionViewSource.GetDefaultView(unpinned);
                area.AllIcons = CollectionViewSource.GetDefaultView(area.TrayIcons);
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                var collapsed = new SystemTray(null, area, new Settings { EnableSysTray = false, SysTrayAlwaysExpanded = false });
                var expanded = new SystemTray(null, area, new Settings { EnableSysTray = false, SysTrayAlwaysExpanded = true });
                foreach (var pair in new[] { (collapsed, "collapsed"), (expanded, "expanded") })
                    foreach (string part in new[] { "PinnedItems", "UnpinnedItems", "PromotedItems" })
                        AutomationProperties.SetAutomationId((DependencyObject)pair.Item1.FindName(part), pair.Item2 + "-" + part);
                var panel = new StackPanel { Margin = new Thickness(12) };
                panel.Children.Add(new TextBlock { Text = "制作 — Pinned and promoted", Foreground = Brushes.White }); panel.Children.Add(collapsed);
                panel.Children.Add(new TextBlock { Text = "Pinned and expanded", Foreground = Brushes.White, Margin = new Thickness(0,16,0,0) }); panel.Children.Add(expanded);
                var surface = new Border { Background = Brushes.DimGray, Child = panel };
                var work = SystemParameters.WorkArea;
                host = new Window { Title = "Tray application names", Content = surface, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize, Left = work.Left + 20, Top = work.Top + 20, Width = 480, Height = 190 };
                TrayApplicationName.SetMetadata(host, metadata); TrayApplicationName.SetResolver(host, aliases);
                var service = new SettingsUIService(null, DispatchProxy.Create<IAppGrabber, SettingsUpdateScenario.CategoriesOnly>(), new SettingsUpdateScenario.CountingUpdater(),
                    shell, new SettingsUpdateScenario.Theme(), null, settings, metadata);
                void Populate()
                {
                    pinned.Clear(); unpinned.Clear(); area.TrayIcons.Clear(); collapsed.PromotedIcons.Clear(); expanded.PromotedIcons.Clear();
                    NotifyIcon Make(int index, bool isPinned = false) {
                        var icon = new NotifyIcon(area, index < 3 ? native[index].Handle : IntPtr.Zero) {
                            UID = (uint)index + 1, GUID = Guid.NewGuid(), Title = "Budget-private-2026.xlsx tab-CANARY 17.4.2", Path = @"C:\Private\Docs\untrusted.exe" };
                        var image = new DrawingImage(new GeometryDrawing(Brushes.DodgerBlue, new Pen(Brushes.White, 1), new RectangleGeometry(new Rect(1,1,14,14)))); image.Freeze(); icon.Icon = image;
                        typeof(NotifyIcon).GetField("_isPinned", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(icon, isPinned);
                        area.TrayIcons.Add(icon); return icon;
                    }
                    pinned.Add(Make(0, true)); unpinned.Add(Make(1)); unpinned.Add(Make(3));
                    var promoted = Make(2); collapsed.PromotedIcons.Add(promoted); expanded.PromotedIcons.Add(promoted);
                }
                Populate();
                (NotifyIcon Icon, string Name)[] PinnedRows() => new[] { (pinned[0], "Code") };
                (NotifyIcon Icon, string Name)[] UnpinnedRows() => new[] { (unpinned[0], "Firefox"), (unpinned[1], "Application") };
                bool TrayRowsReady() => RowsReady<SystemTrayIcon>((ItemsControl)collapsed.FindName("PinnedItems"), PinnedRows()) &&
                    RowsReady<SystemTrayIcon>((ItemsControl)collapsed.FindName("PromotedItems"), new[] { (collapsed.PromotedIcons[0], "Word") }) &&
                    RowsReady<SystemTrayIcon>((ItemsControl)expanded.FindName("PinnedItems"), PinnedRows()) &&
                    RowsReady<SystemTrayIcon>((ItemsControl)expanded.FindName("UnpinnedItems"), UnpinnedRows());
                bool SettingsRowsReady() => settingsWindow != null &&
                    RowsReady<TrayApplicationIcon>((ItemsControl)settingsWindow.FindName("PinnedIcons"), PinnedRows()) &&
                    RowsReady<TrayApplicationIcon>((ItemsControl)settingsWindow.FindName("UnpinnedIcons"), UnpinnedRows());
                host.Loaded += async (_, _) => {
                    if (ran) return; ran = true;
                    try
                    {
                        stage = "production-surfaces-before";
                        await Ready(host, TrayRowsReady, "initial-current-tray-objects-and-names");
                        service.Show(); settingsWindow = application.Windows.Cast<Window>().Single(w => !ReferenceEquals(w, host));
                        TrayApplicationName.SetResolver(settingsWindow, aliases);
                        AutomationProperties.SetAutomationId((DependencyObject)settingsWindow.FindName("PinnedIcons"), "settings-PinnedIcons");
                        AutomationProperties.SetAutomationId((DependencyObject)settingsWindow.FindName("UnpinnedIcons"), "settings-UnpinnedIcons");
                        var settingsPanel = (FrameworkElement)settingsWindow.FindName("pnlTraySettings");
                        var tab = Ancestor<TabItem>(settingsPanel); Require(tab != null, "actual-settings-notification-tab"); tab.IsSelected = true;
                        settingsPanel.BringIntoView(); await ComponentScenario.Present(settingsWindow);
                        stage = "settings-initial-geometry";
                        report["settingsInitialGeometry"] = await FitSettingsWindow(settingsWindow);
                        settingsWindow.Hide(); host.Activate(); await ComponentScenario.Present(host);
                        var first = Descendants<SystemTrayIcon>(host).First();
                        string safe = AutomationProperties.GetName(first);
                        AutomationProperties.SetName(first, "tab-CANARY"); await ComponentScenario.Present(host);
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(host)).Count > 0, "negative-tray-wpf-control");
                        Require(AppNamePrivacyFixtures.FindLeaks((await ProgramsRecoveryScenario.Uia(host)).Select(v => v.Name)).Count > 0, "negative-tray-uia-control");
                        first.ClearValue(AutomationProperties.NameProperty); first.SetBinding(AutomationProperties.NameProperty, new Binding { Path = new PropertyPath(TrayApplicationName.NameProperty), RelativeSource = new RelativeSource(RelativeSourceMode.Self) });
                        Require(safe.Length > 0, "negative-control-started-with-safe-name");
                        stage = "theme-file-validation";
                        string themePath = Path.GetFullPath(Path.Combine(options["binary-directory"], "Themes", "White.xaml"));
                        bool regularTheme = File.Exists(themePath);
                        for (string ancestor = themePath; regularTheme && !string.IsNullOrEmpty(ancestor); ancestor = Path.GetDirectoryName(ancestor))
                            regularTheme = (File.GetAttributes(ancestor) & FileAttributes.ReparsePoint) == 0;
                        Require(regularTheme, "reviewed-loose-theme-file");
                        string sourceTheme = Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE"), "PlanB Desktop", "PlanB Desktop", "Themes", "White.xaml");
                        string themeHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(themePath)));
                        Require(themeHash == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sourceTheme))), "theme-bytes-match-reviewed-source");
                        object oldResource = application.Resources["EnableInvertSystemNotifyIcons"];
                        stage = "theme-load";
                        var alternateTheme = new ResourceDictionary { Source = new Uri(themePath, UriKind.Absolute) };
                        application.Resources.MergedDictionaries.Add(alternateTheme); settings.Theme = "White";
                        stage = "theme-resource-check";
                        Require(oldResource is false && application.Resources["EnableInvertSystemNotifyIcons"] is true, "shipped-white-theme-resource-changed");
                        report["theme"] = new { source = "Themes/White.xaml", sha256 = themeHash, resource = "EnableInvertSystemNotifyIcons", resourceChanged = true };
                        stage = "theme-presentation";
                        await ComponentScenario.Present(host);
                        stage = "theme-uia";
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(host)).Count == 0 &&
                            (await ProgramsRecoveryScenario.Uia(host)).Any(v => v.Name == "Code" && !v.Offscreen), "alternate-theme-keeps-safe-real-tray-row");
                        stage = "theme-restore";
                        application.Resources.MergedDictionaries.Remove(alternateTheme); settings.Theme = "Default";
                        Require(Equals(oldResource, application.Resources["EnableInvertSystemNotifyIcons"]), "theme-resource-restored");
                        // Title notification precedes silent same-object owner mutation.
                        var changed = pinned[0]; changed.Title = "title-CANARY-L1"; changed.HWnd = native[1].Handle;
                        await Ready(host, () => Descendants<SystemTrayIcon>(host).Where(row => ReferenceEquals(row.DataContext, changed)).All(row => TrayApplicationName.GetName(row) == "Firefox"), "silent-owner-replaced");
                        Require(Descendants<SystemTrayIcon>(host).Any(row => ReferenceEquals(row.DataContext, changed)), "silent-owner-live-row-present");
                        changed.HWnd = native[0].Handle;
                        await Ready(host, () => Descendants<SystemTrayIcon>(host).Where(row => ReferenceEquals(row.DataContext, changed)).All(row => TrayApplicationName.GetName(row) == "Code"), "silent-owner-restored");
                        // Unload revokes its presentation and reloading starts neutral.
                        var detached = new SystemTrayIcon { DataContext = changed }; panel.Children.Add(detached);
                        await Ready(host, () => TrayApplicationName.GetName(detached) == "Code", "unload-positive-owner");
                        Require(TrayApplicationName.GetName(detached) == "Code", "unload-positive-resolved-owner");
                        panel.Children.Remove(detached); await ComponentScenario.Present(host);
                        Require(TrayApplicationName.GetName(detached) == "Application", "unload-clears-name-and-native-session");
                        string scale = options["resolution"] == "1366x768" ? "Low" : "High";
                        await CapturePair("", scale);
                        // Regression: reset actual collections while this same Settings
                        // window is hidden, then require real peers for new model objects.
                        stage = "settings-hidden-collection-reset";
                        var oldPinned = pinned[0]; settingsWindow.Hide(); Populate();
                        settingsWindow.Show(); settingsWindow.Activate(); settingsPanel.BringIntoView();
                        await FitSettingsWindow(settingsWindow);
                        await Ready(settingsWindow, SettingsRowsReady, "hidden-reset-current-settings-objects-and-names");
                        Require(!ReferenceEquals(oldPinned, pinned[0]), "hidden-reset-created-new-model-objects");
                        Require(SettingsRowsReady(), "hidden-reset-realized-only-current-objects-and-names");
                        var resetPinned = await ReadyUia(settingsWindow, "settings-PinnedIcons", new[] { "Code" }, "hidden-reset-pinned", rows => lastSettingsUia = rows);
                        var resetUnpinned = await ReadyUia(settingsWindow, "settings-UnpinnedIcons", new[] { "Firefox", "Application" }, "hidden-reset-unpinned", rows => lastSettingsUia = rows);
                        Require(resetPinned.Any(row => row.Name == "Code") && resetUnpinned.Any(row => row.Name == "Application"), "hidden-reset-current-rows-exposed-through-real-uia");
                        File.WriteAllText(Path.Combine(output, "tray-settings-reset-probe-" + scale + ".uia.json"), JsonSerializer.Serialize(new { pinned = resetPinned, unpinned = resetUnpinned }));
                        stage = "explorer-restart";
                        settingsWindow.Hide(); host.Hide();
                        report["restart"] = await RestartExplorer(); restarted = true;
                        await Ready(host, () => native.All(icon => icon.TaskbarCreatedCount > 0), "native-taskbarcreated-broadcast", false);
                        Require(native.All(icon => icon.TaskbarCreatedCount > 0), "native-taskbarcreated-observed-for-owned-windows");
                        foreach (var icon in native) Require(icon.Register(), "native-shell-notifyicon-reregistration-" + icon.Role);
                        Populate(); host.Show(); host.Activate();
                        await Ready(host, TrayRowsReady, "recreated-current-tray-objects-and-names");
                        await CapturePair("-restarted", scale);
                        Require(area.Handle == IntPtr.Zero, "managed-tray-ingestion-never-started");
                        report["status"] = "passed";

                        async Task CapturePair(string suffix, string scaleName)
                        {
                            stage = "tray-presentation" + suffix; settingsWindow.Hide(); host.Show(); host.Activate();
                            await Ready(host, TrayRowsReady, "all-current-visible-tray-objects-and-names" + suffix);
                            Require(TrayRowsReady(), "tray-realized-only-current-objects-and-names" + suffix);
                            var missingRow = Descendants<SystemTrayIcon>(host).Single(row => row.IsVisible && TrayApplicationName.GetName(row) == "Application");
                            missingRow.IsEnabled = false;
                            stage = "tray-uia" + suffix;
                            var trayUia = lastTrayUia = await ProgramsRecoveryScenario.Uia(host);
                            foreach (string name in new[] { "Code", "Firefox", "Word", "Application" }) Require(trayUia.Any(v => v.Name == name && v.Type == "ControlType.Custom" && !v.Offscreen), "visible-tray-row-" + name + suffix);
                            Require(AppNamePrivacyFixtures.FindLeaks(Text(host)).Count == 0 && AppNamePrivacyFixtures.FindLeaks(trayUia.Select(v => v.Name + " " + v.Help)).Count == 0, "tray-wpf-uia-safe" + suffix);
                            Require(trayUia.Any(v => v.Name == "Application" && !v.Enabled && !v.Offscreen), "disabled-missing-owner-row" + suffix);
                            foreach (var scoped in new[] { ("collapsed-PinnedItems", "Code"), ("collapsed-PromotedItems", "Word"), ("expanded-PinnedItems", "Code"), ("expanded-UnpinnedItems", "Firefox"), ("expanded-UnpinnedItems", "Application") })
                            {
                                stage = "tray-uia/" + scoped.Item1 + suffix;
                                var expected = scoped.Item1 == "expanded-UnpinnedItems" ? new[] { "Firefox", "Application" } : new[] { scoped.Item2 };
                                var rows = await ReadyUia(host, scoped.Item1, expected, scoped.Item1 + suffix, values => lastTrayUia = values);
                                Require(rows.Any(v => v.Name == scoped.Item2 && v.Type == "ControlType.Custom" && !v.Offscreen), "actual-scope-" + scoped.Item1 + "-" + scoped.Item2 + suffix);
                            }
                            string prefix = "tray-settings-names" + suffix + "-" + scaleName;
                            stage = "tray-uia-write" + suffix;
                            File.WriteAllText(Path.Combine(output, prefix + ".uia.json"), JsonSerializer.Serialize(trayUia));
                            stage = "tray-capture" + suffix;
                            report[prefix] = ProgramsRecoveryScenario.Capture(host, surface, output, prefix + ".png", options);
                            stage = "settings-presentation" + suffix;
                            host.Hide(); settingsWindow.Show(); settingsWindow.Activate(); settingsPanel.BringIntoView();
                            stage = "settings-geometry" + suffix;
                            report["settingsGeometry" + suffix] = await FitSettingsWindow(settingsWindow);
                            var frame = HostedDesktopNative.WindowBounds(new WindowInteropHelper(settingsWindow).Handle);
                            var workArea = HostedDesktopNative.WorkArea();
                            Require(frame[0] >= workArea[0] && frame[1] >= workArea[1] && frame[2] <= workArea[2] && frame[3] <= workArea[3], "settings-window-contained-in-work-area" + suffix);
                            settingsPanel.BringIntoView();
                            await Ready(settingsWindow, SettingsRowsReady, "all-current-settings-objects-and-names" + suffix);
                            Require(SettingsRowsReady(), "settings-realized-only-current-objects-and-names" + suffix);
                            stage = "settings-keyboard" + suffix;
                            var focus = (RadioButton)settingsWindow.FindName("radTrayMode0");
                            Require(focus.Focus() && focus.IsKeyboardFocused, "settings-keyboard-focus" + suffix);
                            Require(focus.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next)) && settingsWindow.IsKeyboardFocusWithin, "settings-keyboard-traversal" + suffix);
                            Require(focus.Focus(), "restore-settings-focus" + suffix);
                            await ComponentScenario.Present(settingsWindow);
                            foreach (var scoped in new[] { ("settings-PinnedIcons", new[] { "Code" }), ("settings-UnpinnedIcons", new[] { "Firefox", "Application" }) })
                            {
                                var current = await ReadyUia(settingsWindow, scoped.Item1, scoped.Item2, scoped.Item1 + suffix, rows => lastSettingsUia = rows);
                                Require(current.Count(row => row.Type == "ControlType.Custom" && !row.Offscreen) == scoped.Item2.Length, "actual-scope-" + scoped.Item1 + suffix);
                            }
                            stage = "settings-uia" + suffix;
                            var settingsUia = lastSettingsUia = await ProgramsRecoveryScenario.Uia(settingsWindow);
                            foreach (string name in new[] { "Code", "Firefox", "Application" }) Require(settingsUia.Any(v => v.Name == name && !v.Offscreen && v.Type == "ControlType.Custom"), "visible-settings-row-" + name + suffix);
                            Require(AppNamePrivacyFixtures.FindLeaks(Text(settingsWindow)).Count == 0 && AppNamePrivacyFixtures.FindLeaks(settingsUia.Select(v => v.Name + " " + v.Help)).Count == 0, "settings-wpf-uia-safe" + suffix);
                            Require(settingsUia.Any(v => v.Focused && !v.Offscreen), "actual-settings-focus-uia" + suffix);
                            prefix = "tray-settings-rows" + suffix + "-" + scaleName;
                            stage = "settings-uia-write" + suffix;
                            File.WriteAllText(Path.Combine(output, prefix + ".uia.json"), JsonSerializer.Serialize(settingsUia));
                            stage = "settings-capture" + suffix;
                            report[prefix] = ProgramsRecoveryScenario.Capture(settingsWindow, (FrameworkElement)settingsWindow.Content, output, prefix + ".png", options);
                        }
                    }
                    catch (Exception ex) {
                        var capture = ex as ProgramsRecoveryScenario.CaptureFailure;
                        report["failure"] = new { stage, check = capture?.CheckId ?? checks.LastOrDefault(), type = ex.GetType().FullName, hresult = ex.HResult, captureMetrics = capture?.Metrics };
                        var allowedModels = pinned.Select(icon => (Icon: icon, Name: "Code"))
                            .Concat(unpinned.Select((icon, index) => (Icon: icon, Name: index == 0 ? "Firefox" : "Application")))
                            .Concat(collapsed.PromotedIcons.Select(icon => (Icon: icon, Name: "Word"))).ToArray();
                        report["trayWpfDiagnostic"] = DescribeRows<SystemTrayIcon>(host, allowedModels);
                        if (settingsWindow != null) report["settingsWpfDiagnostic"] = DescribeRows<TrayApplicationIcon>(settingsWindow, allowedModels);
                        report["trayUiaDiagnostic"] = DescribeUia(lastTrayUia);
                        report["settingsUiaDiagnostic"] = DescribeUia(lastSettingsUia);
                    }
                    finally { metadata?.Dispose(); CleanupNative(); settingsWindow?.Close(); settingsWindow = null; host.Close(); application.Shutdown(); }
                };
                host.Show(); application.Run();
            }
            catch (Exception ex) { report["failure"] = new { stage, type = ex.GetType().FullName, hresult = ex.HResult }; }
            finally
            {
                settingsWindow?.Close(); host?.Close(); metadata?.Dispose();
                CleanupNative();
                shell?.Dispose();
                if (restarted && HostedDesktopNative.GetShellWindow() == IntPtr.Zero) { report["status"] = "failed"; report["explorerRecoveryFailed"] = true; }
                report["checks"] = checks; report["assertions"] = checks.Count;
                report["nativeIcons"] = native.Select(icon => new { icon.Role, icon.Registrations, icon.TaskbarCreatedCount, icon.Disposed }).ToArray();
                report["profileUnchanged"] = !File.Exists(Program.ProfileSettingsPath());
                if (File.Exists(Program.ProfileSettingsPath())) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "TraySettingsNames-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;

            void CleanupNative()
            {
                foreach (var icon in native)
                {
                    if (icon.Disposed) continue;
                    try { if (!icon.Remove()) { report["status"] = "failed"; report["nativeCleanupFailed"] = true; } }
                    catch { report["status"] = "failed"; report["nativeCleanupFailed"] = true; }
                    finally { try { icon.Dispose(); } catch { report["status"] = "failed"; report["ownerCleanupFailed"] = true; } }
                }
            }
        }
        private static async Task Ready(Window window, Func<bool> predicate, string operation, bool present = true)
        {
            var clock = Stopwatch.StartNew();
            do {
                stage = "presentation/" + operation;
                if (present) await ComponentScenario.Present(window); else await Task.Delay(50);
                stage = "readiness/" + operation;
                if (predicate()) return;
            } while (clock.Elapsed < TimeSpan.FromSeconds(20));
            throw new TimeoutException("Synthetic owner/row readiness");
        }
        private static bool RowsReady<T>(ItemsControl list, (NotifyIcon Icon, string Name)[] expected) where T : FrameworkElement
        {
            var rows = Descendants<T>(list).Where(row => row.IsVisible).ToArray();
            if (list.Items.Count != expected.Length || rows.Length != expected.Length) return false;
            for (int i = 0; i < expected.Length; i++)
            {
                if (!ReferenceEquals(list.Items[i], expected[i].Icon) ||
                    rows.Count(row => row.IsLoaded && ReferenceEquals(row.DataContext, expected[i].Icon) && TrayApplicationName.GetName(row) == expected[i].Name) != 1) return false;
            }
            return true;
        }
        private static async Task<List<ProgramsRecoveryScenario.UiaValue>> ReadyUia(Window window, string scope, string[] expected, string operation,
            Action<List<ProgramsRecoveryScenario.UiaValue>> observed)
        {
            var clock = Stopwatch.StartNew();
            do
            {
                stage = "uia-presentation/" + operation; await ComponentScenario.Present(window);
                stage = "uia-readiness/" + operation;
                var rows = await ProgramsRecoveryScenario.Uia(window, scope, true); observed(rows);
                // A privacy failure is never retried into a passing observation.
                if (AppNamePrivacyFixtures.FindLeaks(rows.Select(row => row.Name + " " + row.Help)).Count > 0) throw new InvalidOperationException("Private text in UIA readiness");
                var current = rows.Where(row => row.Type == "ControlType.Custom").ToArray();
                if (current.Length == expected.Length && current.All(row => !row.Offscreen) &&
                    expected.All(name => current.Count(row => row.Name == name) == 1)) return rows;
            } while (clock.Elapsed < TimeSpan.FromSeconds(20));
            throw new TimeoutException("Current UIA rows did not become ready");
        }
        private static string AllowedName(string value) => value is "Code" or "Firefox" or "Word" or "Application" ? value : "other";
        private static object DescribeRows<T>(DependencyObject root, (NotifyIcon Icon, string Name)[] expected) where T : FrameworkElement
        {
            var rows = Descendants<T>(root).ToArray();
            return new { total = rows.Length, visible = rows.Count(row => row.IsVisible), rows = rows.Take(16).Select(row => new {
                current = expected.Any(item => ReferenceEquals(item.Icon, row.DataContext)),
                expectedName = expected.FirstOrDefault(item => ReferenceEquals(item.Icon, row.DataContext)).Name ?? "stale-or-foreign",
                safeName = AllowedName(TrayApplicationName.GetName(row)), visible = row.IsVisible, loaded = row.IsLoaded
            }).ToArray() };
        }
        private static object DescribeUia(List<ProgramsRecoveryScenario.UiaValue> rows) => rows == null ? null : new {
            total = rows.Count, custom = rows.Count(row => row.Type == "ControlType.Custom"),
            leakKinds = AppNamePrivacyFixtures.FindLeaks(rows.Select(row => row.Name + " " + row.Help)),
            rows = rows.Where(row => row.Type == "ControlType.Custom" || row.Type == "ControlType.List").Take(16)
                .Select(row => new { safeName = AllowedName(row.Name), row.Type, row.Enabled, row.Offscreen, row.Focused }).ToArray()
        };
        internal static async Task<object> FitSettingsWindow(Window window)
        {
            // A tab changes SizeToContent after the original centering. Freeze the
            // measured layout and center the real HWND within physical work bounds.
            await ComponentScenario.Present(window);
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (awareness == IntPtr.Zero) throw new InvalidOperationException("Settings geometry awareness unavailable");
            int[] work;
            double scale;
            try
            {
                work = HostedDesktopNative.WorkArea();
                scale = HostedDesktopNative.GetDpiForWindow(new WindowInteropHelper(window).Handle) / 96.0;
                const double marginPixels = 16;
                double availableWidth = (work[2] - work[0] - 2 * marginPixels) / scale;
                double availableHeight = (work[3] - work[1] - 2 * marginPixels) / scale;
                double width = Math.Min(window.ActualWidth, availableWidth), height = Math.Min(window.ActualHeight, availableHeight);
                window.SizeToContent = SizeToContent.Manual; window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.MaxWidth = availableWidth; window.MaxHeight = availableHeight;
                window.Width = width; window.Height = height;
                window.Left = work[0] / scale + ((work[2] - work[0]) / scale - width) / 2;
                window.Top = work[1] / scale + ((work[3] - work[1]) / scale - height) / 2;
                window.UpdateLayout();
            }
            finally { HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); }
            await ComponentScenario.Present(window);
            return new { workArea = work, scale, window.Left, window.Top, window.Width, window.Height,
                bounds = HostedDesktopNative.WindowBounds(new WindowInteropHelper(window).Handle), marginPixels = 16 };
        }
        internal static async Task<object> RestartExplorer(Action<object> observed=null,Func<Task> settleOwnedPresentation=null)
        {
            int session=Process.GetCurrentProcess().SessionId;
            string path=Path.Combine(Environment.GetEnvironmentVariable("SystemRoot"),"explorer.exe"),active="initial-identity";
            var elapsed=Stopwatch.StartNew();bool killed=false,fallbackStarted=false;int oldPid=0;
            (int Count,int[] Verified,int Inaccessible,IntPtr Shell,int ShellPid) Read()
            {
                var verified=new List<int>();int count=0,inaccessible=0;
                foreach(var process in Process.GetProcessesByName("explorer"))using(process)
                {
                    bool counted=false;try{if(process.SessionId!=session)continue;count++;counted=true;if(string.Equals(process.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))verified.Add(process.Id);}
                    catch{if(!counted)count++;inaccessible++;}
                }
                IntPtr shell=HostedDesktopNative.GetShellWindow();return(count,verified.ToArray(),inaccessible,shell,shell==IntPtr.Zero?0:(int)HostedDesktopNative.WindowProcessId(shell));
            }
            void Emit(string name,string failedCheck=null)
            {
                try
                {
                    var state=Read();IntPtr bar=HostedDesktopNative.ExplorerTaskbar();
                    observed?.Invoke(new{stage=name,failedCheck,elapsedMs=elapsed.ElapsedMilliseconds,oldPid,processCount=state.Count,verifiedPids=state.Verified,inaccessibleCount=state.Inaccessible,
                        shellPresent=state.Shell!=IntPtr.Zero,shellPid=state.ShellPid,taskbarPresent=bar!=IntPtr.Zero,taskbarPid=bar==IntPtr.Zero?0:(int)HostedDesktopNative.WindowProcessId(bar),
                        taskbarVisible=bar!=IntPtr.Zero && HostedDesktopNative.IsWindowVisible(bar),taskbarUnoccluded=HostedDesktopNative.TaskbarUnoccluded(),fallbackStarted});
                }catch{}
            }
            void Check(bool good,string id){active=id;if(!good)Emit("failed",id);Require(good,id);}
            var initial=Read();Emit("before-identity");
            Check(initial.Count==1 && initial.Verified.Length==1 && initial.Shell!=IntPtr.Zero && initial.ShellPid==initial.Verified[0],"verified-current-session-explorer");
            oldPid=initial.Verified[0];using var before=Process.GetProcessById(oldPid);
            Check(before.SessionId==session && string.Equals(before.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase) &&
                HostedDesktopNative.WindowProcessId(HostedDesktopNative.GetShellWindow())==oldPid,"verified-current-session-explorer");
            try
            {
                active="kill-verified-explorer";before.Kill();killed=true;await before.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));Emit("original-exited");
                // Explorer can auto-restart concurrently. Wait for one protected
                // replacement shell owner; a shell HWND alone is not convergence.
                var recovery=Stopwatch.StartNew();int stable=0,next=0;
                while(recovery.Elapsed<TimeSpan.FromSeconds(30))
                {
                    var state=Read();bool ready=state.Count==1 && state.Verified.Length==1 && state.Shell!=IntPtr.Zero && state.ShellPid==state.Verified[0] && state.ShellPid!=oldPid;
                    stable=ready?(next==state.ShellPid?stable+1:1):0;if(ready)next=state.ShellPid;
                    if(stable>=3)break;
                    if(!fallbackStarted && recovery.Elapsed>=TimeSpan.FromSeconds(10) && state.Count==0 && state.Shell==IntPtr.Zero)
                    {fallbackStarted=true;Process.Start(new ProcessStartInfo(path){UseShellExecute=true})?.Dispose();Emit("manual-fallback-started");}
                    await Task.Delay(100);
                }
                var replacement=Read();Check(stable>=3 && replacement.Count==1 && replacement.Verified.Length==1 && replacement.Shell!=IntPtr.Zero && replacement.ShellPid==next && next!=oldPid,"explorer-native-replacement-recovered");Emit("replacement-owner-settled");
                if(settleOwnedPresentation!=null){active="owned-presentation-converged";await settleOwnedPresentation();Emit("owned-presentation-converged");}
                var taskbarClock=Stopwatch.StartNew();IntPtr bar=IntPtr.Zero;
                do
                {
                    bar=HostedDesktopNative.ExplorerTaskbar();
                    if(bar!=IntPtr.Zero)HostedDesktopNative.ShowWindow(bar,5);
                    if(bar!=IntPtr.Zero && HostedDesktopNative.WindowProcessId(bar)==next && HostedDesktopNative.IsWindowVisible(bar) && HostedDesktopNative.TaskbarUnoccluded())break;
                    await Task.Delay(100);
                }while(taskbarClock.Elapsed<TimeSpan.FromSeconds(20));
                Check(bar!=IntPtr.Zero && HostedDesktopNative.WindowProcessId(bar)==next && HostedDesktopNative.IsWindowVisible(bar) && HostedDesktopNative.TaskbarUnoccluded(),"explorer-taskbar-recovered");Emit("taskbar-recovered");
                return new{before=oldPid,after=next,fallbackStarted,elapsedMs=elapsed.ElapsedMilliseconds};
            }
            catch{Emit("restart-exception",active);throw;}
            finally
            {
                if(killed)
                {
                    if(!HasExplorer(session))Process.Start(new ProcessStartInfo(path){UseShellExecute=true})?.Dispose();
                    var recovery=Stopwatch.StartNew();while(HostedDesktopNative.GetShellWindow()==IntPtr.Zero && recovery.Elapsed<TimeSpan.FromSeconds(20))await Task.Delay(100);
                    Check(HostedDesktopNative.GetShellWindow()!=IntPtr.Zero,"explorer-cleanup-shell-recovered");Emit("cleanup-shell-present");
                }
            }
        }
        private static bool HasExplorer(int session)
        {
            var processes = Process.GetProcessesByName("explorer");
            try { return processes.Any(p => p.SessionId == session); }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        private static T Ancestor<T>(DependencyObject child) where T : DependencyObject
        { for (var node = child; node != null; node = LogicalTreeHelper.GetParent(node) ?? VisualTreeHelper.GetParent(node)) if (node is T result) return result; return null; }
        private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
        { if (node is T value) yield return value; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(node, i))) yield return child; }
        private static IEnumerable<string> Text(DependencyObject node)
        {
            if (node is TextBlock block) yield return block.Text;
            if (node is FrameworkElement element) { yield return element.ToolTip as string; yield return AutomationProperties.GetName(element); yield return AutomationProperties.GetHelpText(element); }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) foreach (string child in Text(VisualTreeHelper.GetChild(node, i))) yield return child;
        }
        internal sealed class NativeIcon : IDisposable
        {
            private readonly HwndSource source; private readonly uint uid;
            private readonly uint recreated = RegisterWindowMessage("TaskbarCreated");
            internal string Role { get; }
            internal int TaskbarCreatedCount;
            internal int Registrations;
            internal int ReregistrationFailures;
            internal int ReregistrationAttempts;
            internal bool Disposed;
            private bool registered;
            internal IntPtr Handle => source.Handle;
            internal NativeIcon(string role, uint id, bool registerOnTaskbarCreated = false)
            {
                Role = role; uid = id;
                source = new HwndSource(new HwndSourceParameters("synthetic-tray-owner") { Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000) });
                try
                {
                    if (recreated == 0) throw new InvalidOperationException("TaskbarCreated registration unavailable");
                    TaskbarNamesScenario.SetId(Handle, "Example_abc!" + role);
                    source.AddHook((IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled) => {
                        if ((uint)message == recreated) {
                            TaskbarCreatedCount++;
                            if (registerOnTaskbarCreated && registered && !Disposed)
                                source.Dispatcher.BeginInvoke(new Action(() => {
                                    if (!Disposed && registered) {
                                        ReregistrationAttempts++;
                                        if (!Register() && !Modify()) ReregistrationFailures++;
                                    }
                                }));
                        }
                        return IntPtr.Zero;
                    });
                }
                catch { source.Dispose(); throw; }
            }
            internal bool Register() { var data = Data(); bool result = Shell_NotifyIcon(0, ref data); if (result) { registered = true; Registrations++; } return result; }
            internal bool Modify() { if (!registered || Disposed) return false; var data = Data(); return Shell_NotifyIcon(1, ref data); }
            internal bool Remove() { if (!registered) return true; var data = Data(); bool result = Shell_NotifyIcon(2, ref data); if (result) registered = false; return result; }
            private IconData Data() => new IconData { Size = (uint)Marshal.SizeOf<IconData>(), Window = Handle, Id = uid, Flags = 7, Callback = 0x8000 + 42, Icon = LoadIcon(IntPtr.Zero, new IntPtr(32512)), Tip = "Budget-private-2026.xlsx tab-CANARY 17.4.2" };
            public void Dispose() { if (Disposed) return; Disposed = true; try { TaskbarNamesScenario.SetId(Handle, null); } finally { source.Dispose(); } }
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct IconData
        {
            public uint Size; public IntPtr Window; public uint Id, Flags, Callback; public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
            public uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
            public uint Timeout;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
            public uint InfoFlags; public Guid Guid; public IntPtr BalloonIcon;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint command, ref IconData data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
        [DllImport("user32.dll")] private static extern IntPtr LoadIcon(IntPtr instance, IntPtr icon);
    }
}
