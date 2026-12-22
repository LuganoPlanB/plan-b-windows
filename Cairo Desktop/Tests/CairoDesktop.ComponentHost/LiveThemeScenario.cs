// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.AppGrabber;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.MenuBar;
using CairoDesktop.MenuBarExtensions;
using CairoDesktop.Taskbar;
using CairoDesktop.Tests.Fixtures;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ApplicationIdentity = CairoDesktop.Common.ApplicationIdentity;

namespace CairoDesktop.Testing
{
    // Private input files only. Actual navigation/task widgets, clock, region
    // layout, watcher, transaction, compiled styles and dispatcher runtime.
    internal static class LiveThemeScenario
    {
        [StructLayout(LayoutKind.Sequential)] private struct Contrast { internal uint Size, Flags; internal IntPtr Scheme; }
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { internal int X, Y; }
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint parameter, ref Contrast value, uint flags);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetDpiAwarenessContextForProcess(IntPtr process);
        [DllImport("user32.dll")] private static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool AreDpiAwarenessContextsEqual(IntPtr left, IntPtr right);
        internal static int Run(Dictionary<string, string> options)
        {
            if (!PhysicalDesktopAuthorization.IsPhysical) throw new InvalidOperationException("physical-live-theme-authorization");
            string output = options["output-directory"], parent = Path.GetDirectoryName(output);
            Directory.CreateDirectory(output);
            string input = Path.Combine(output, "input"), config = Path.Combine(input, "config"), scale = options["resolution"] == "1366x768" ? "Low" : "High";
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "LiveTheme" };
            var checks = new List<string>(); var states = new List<object>(); var cleanup = new List<string>();
            string active = "setup", lastSuccessful = "none";
            void Require(bool good, string id) { active = id; if (!good) throw new InvalidOperationException(id); checks.Add(id); lastSuccessful = id; }
            System.Windows.Application app = null;
            IntPtr previousDpiContext = IntPtr.Zero;
            Window window = null; AppearanceRuntime appearance = null; DesktopConfigurationWatch watch = null;
            AppGrabberService stored = null; NavigationBarPresentation navigation = null; TaskbarWidgets tasks = null; Clock clock = null;
            TaskWidgetRuntime widgets = null; HorizontalRegionHost navigationHost = null, taskHost = null;
            var prior = AppearanceConfigurationState.Current;
            var originalContrast = new Contrast { Size = (uint)Marshal.SizeOf<Contrast>() }; bool contrastRead = false;
            int[] beforeArea = null; int layouts = 0, dpiEvents = 0; ConfigurationDiagnostic diagnostic = null;
            string stage = "setup";
            bool surfacesCleaned = false;
            void Cleanup(string id, Action action) { try { action(); } catch { cleanup.Add(id); } }
            void CleanupSurfaces()
            {
                if (surfacesCleaned) return;
                surfacesCleaned = true;
                // WPF resource/view disposal precedes dispatcher shutdown. One
                // failure must not mask another cleanup or the scenario report.
                Cleanup("watch-dispose", () => watch?.Dispose());
                Cleanup("clock-stop", () => clock?.Stop());
                Cleanup("task-dispose", () => tasks?.Dispose());
                Cleanup("widget-dispose", () => widgets?.Dispose());
                Cleanup("navigation-dispose", () => navigation?.Dispose());
                Cleanup("navigation-host-dispose", () => navigationHost?.Dispose());
                Cleanup("task-host-dispose", () => taskHost?.Dispose());
                Cleanup("appearance-dispose", () => appearance?.Dispose());
                Cleanup("catalog-dispose", () => stored?.Dispose());
                Cleanup("appearance-state-restore", () => AppearanceConfigurationState.Stage(prior));
            }
            Action failureState = () => { };
            void Failure(Exception error)
            {
                try { failureState(); } catch { report["stateCaptureFailed"] = true; }
                report["failure"] = new { stage, active, lastSuccessful, type = error.GetType().Name, hresult = error.HResult };
            }
            void Persist()
            {
                if (cleanup.Count != 0) report["status"] = "failed";
                report["stage"] = stage; report["activeAssertion"] = active; report["lastSuccessfulAssertion"] = lastSuccessful;
                report["checks"] = checks; report["states"] = states; report["cleanupFailures"] = cleanup;
                report["limits"] = "Actual production component controls on approved physical console; no appbar registration or guest isolation claim.";
                File.WriteAllText(Path.Combine(output, "LiveTheme-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report));
            }
            try
            {
                previousDpiContext = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
                Require(previousDpiContext != IntPtr.Zero && AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), new IntPtr(-4)), "dispatcher-per-monitor-v2-before-wpf");
                report["processAwarenessBeforeWpf"] = GetAwarenessFromDpiAwarenessContext(GetDpiAwarenessContextForProcess(IntPtr.Zero));
                app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                beforeArea = HostedDesktopNative.WorkArea();
                Require(!Directory.Exists(ApplicationIdentity.Profile.LocalDirectory) && !Directory.Exists(ApplicationIdentity.Profile.RoamingDirectory), "canonical-profile-absent");
                Directory.CreateDirectory(Path.Combine(config, "themes"));
                var settings = new Settings { Language = "en_US", EnableDesktop = false, EnableSysTray = false, EnablePlacesMenu = false, EnableDynamicDesktop = false,
                    EnableMenuBarShadow = false, EnableMenuBarBlur = false, EnableTaskbarThumbnails = false, TimeFormat = "HH:mm", DateFormat = "ddd dd MMM" };
                SyntheticSettings.Publish(settings);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                string catalogPath = Path.Combine(input, "catalog.xml");
                File.WriteAllText(catalogPath, "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'/><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'/></CategoryList>");
                stored = new AppGrabberService(catalogPath);
                var catalog = DispatchProxy.Create<IAppGrabber, TaskWidgetsScenario.Catalog>(); ((TaskWidgetsScenario.Catalog)(object)catalog).Stored = stored;
                var commands = new ScenarioCommands(); var facade = new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher);
                var body = new StackPanel { Margin = new Thickness(12) }; body.SetResourceReference(Panel.BackgroundProperty, "MenuBarBackground");
                var heading = new TextBlock { Text = "Appearance · 制作", Margin = new Thickness(0, 0, 0, 12) };
                heading.SetResourceReference(TextBlock.ForegroundProperty, "MenuHeaderForeground"); heading.SetResourceReference(TextBlock.FontSizeProperty, "MediumFontSize"); body.Children.Add(heading);
                window = new Window { Title = "Owned theme fixture", Left = 20, Top = 30, Width = 800, Height = 180, Content = body,
                    ShowInTaskbar = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize };
                void PositionBetweenProbeRows()
                {
                    var mode = HostedDesktopNative.Current();
                    double dpi = HostedDesktopNative.GetDpiForWindow(new WindowInteropHelper(window).Handle) / 96d;
                    window.Left = 20 / dpi; window.Top = ((int)mode.h / 8 + 8) / dpi;
                }
                bool BetweenProbeRows()
                {
                    var mode = HostedDesktopNative.Current();
                    int[] bounds = HostedDesktopNative.WindowBounds(new WindowInteropHelper(window).Handle);
                    return bounds[0] >= 0 && bounds[2] <= mode.w && bounds[1] > (int)mode.h / 8 && bounds[3] < (int)mode.h / 2;
                }
                void ParkPointerOnOwnedFixture()
                {
                    IntPtr previous = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
                    Require(previous != IntPtr.Zero, "pointer-park-physical-coordinates");
                    try
                    {
                        IntPtr handle = new WindowInteropHelper(window).Handle;
                        int[] bounds = HostedDesktopNative.WindowBounds(handle);
                        var point = new NativePoint { X = bounds[0] + 30, Y = bounds[1] + 24 };
                        Require(HostedDesktopNative.WindowProcessId(handle) == Environment.ProcessId && HostedDesktopNative.IsWindowVisible(handle) &&
                            HostedDesktopNative.WindowUnoccluded(handle) && point.X < bounds[2] && point.Y < bounds[3] &&
                            GetAncestor(WindowFromPoint(point), 2) == handle, "pointer-park-owned-window-hit-test");
                        Require(SetCursorPos(point.X, point.Y) && GetAncestor(WindowFromPoint(point), 2) == handle, "pointer-park-owned-fixture");
                    }
                    finally { HostedDesktopNative.SetThreadDpiAwarenessContext(previous); }
                }
                window.DpiChanged += (_, _) => { dpiEvents++; app.Dispatcher.BeginInvoke(new Action(() => { if (!surfacesCleaned) PositionBetweenProbeRows(); })); };
                navigationHost = new HorizontalRegionHost(); navigationHost.SetResourceReference(FrameworkElement.HeightProperty, "AppearanceMenuHeight");
                navigationHost.Configure(new[] { "plan-b", "programs" }, Array.Empty<string>(), new[] { "clock" });
                var context = new NavigationContext(catalog, commands, settings, null, () => 400, () => false, () => navigation.Open(true), (_, _) => throw new InvalidOperationException("Launch refused"));
                navigation = new NavigationBarPresentation(navigationHost, context, facade, null, null, null);
                clock = new Clock(new ClockHost(window), commands, settings); navigationHost.Attach("clock", "clock", clock); body.Children.Add(navigationHost);
                taskHost = new HorizontalRegionHost { Height = 44 }; taskHost.Configure(Array.Empty<string>(), new[] { "windows" }, new[] { "task-list" });
                tasks = new TaskbarWidgets(); widgets = new TaskWidgetRuntime();
                var taskContext = new TaskWidgetContext(settings, catalog, null, null, window, "theme", Array.Empty<object>(), Array.Empty<object>(), widgets.Geometry,
                    () => new Rect(0, 0, window.ActualWidth, window.ActualHeight), () => 120, () => false,
                    () => window.Activate(), () => { }, () => { }, open => tasks.Popup.IsOpen = open, _ => { });
                tasks.ConfigureLayout(taskHost, new[] { "windows", "task-list" }); tasks.Mount(widgets, taskContext);
                tasks.ListButton.SetResourceReference(Control.StyleProperty, TaskbarLayout.StylePrefix(true, true) + "ButtonList");
                body.Children.Add(taskHost);
                body.SetResourceReference(UIElement.OpacityProperty, "AppearanceOpacity"); navigationHost.SetResourceReference(FrameworkElement.MarginProperty, "AppearanceSpacing");
                appearance = new AppearanceRuntime(app.Resources, app.Dispatcher, () => { layouts++; navigationHost.InvalidateMeasure(); taskHost.InvalidateMeasure(); window.InvalidateMeasure(); });
                appearance.Refresh();
                string desktop = Path.Combine(config, "desktop.toml"), palette = Path.Combine(config, "themes", "test.toml");
                File.WriteAllText(palette, "schema=1\nappearance.background='#123456'");
                settings.Configuration.Transition = new SettingsTransition();
                string observedDesktopIdentity = null;
                watch = new DesktopConfigurationWatch(config, async (set, lease) =>
                {
                    ConfigurationDiagnostic result = null;
                    await app.Dispatcher.InvokeAsync(() => lease.TryPublish(() =>
                    {
                        var candidate = DesktopConfigurationCompiler.Compile(set.Files, settings.Configuration);
                        result = candidate.Diagnostic;
                        if (result == null && !candidate.Apply(settings.Configuration).Applied) result = new("desktop.toml", 1, 1, "$", "configuration-apply-failed");
                        diagnostic = result; observedDesktopIdentity = set.Files["desktop.toml"].ContentIdentity; return result;
                    }, out _));
                    return result;
                }, (error, lease) => app.Dispatcher.BeginInvoke(new Action(() => lease.TryPublish(() => { diagnostic = error; return null; }, out _))));
                async Task Until(Func<bool> ready, string id, int timeoutSeconds = 35)
                {
                    active = id;
                    var end = DateTime.UtcNow.AddSeconds(timeoutSeconds);
                    while (true)
                    {
                        string abort = Path.Combine(parent, "live-theme-abort.json");
                        if (File.Exists(abort))
                        {
                            Physical.PhysicalDesktopPolicy.RejectLinks(abort);
                            if (new FileInfo(abort).Length >= 2048) throw new Physical.PhysicalGuardException("wrapper-abort-size");
                            using var request = JsonDocument.Parse(File.ReadAllBytes(abort));
                            using var process = Process.GetCurrentProcess();
                            if (request.RootElement.GetProperty("reviewDigest").GetString() != options["physical-review-sha256"] ||
                                request.RootElement.GetProperty("pid").GetInt32() != process.Id || request.RootElement.GetProperty("startTicksUtc").GetInt64() != process.StartTime.ToUniversalTime().Ticks)
                                throw new Physical.PhysicalGuardException("wrapper-abort-identity");
                            report["wrapperAbort"] = true;
                            throw new Physical.PhysicalGuardException("physical-wrapper-aborted");
                        }
                        if (ready()) break;
                        if (DateTime.UtcNow >= end) throw new TimeoutException(id);
                        await Task.Delay(50);
                    }
                    checks.Add(id); lastSuccessful = id;
                }
                async Task Reload(string value)
                {
                    File.WriteAllText(desktop, "schema=1\n" + value);
                    string identity = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("schema=1\n" + value)));
                    await watch.ReloadAsync();
                    // A real FSW notification can invalidate the explicit lease.
                    // Await adoption of these exact bytes, not just its task.
                    await Until(() => observedDesktopIdentity == identity, "exact-desktop-bytes-observed");
                }
                void Observe(string name) => states.Add(new { name, pid = Environment.ProcessId, dpi = HostedDesktopNative.GetDpiForWindow(new WindowInteropHelper(window).Handle),
                    window = HostedDesktopNative.WindowBounds(new WindowInteropHelper(window).Handle), layouts, timers = clock.ActiveTimerCount,
                    fontSize = app.Resources["MediumFontSize"], contrast = SystemParameters.HighContrast, diagnostic = diagnostic?.Code,
                    observedAt = DateTime.UtcNow.ToString("o"), dpiEvents, wpfDpi = VisualTreeHelper.GetDpi(window).DpiScaleX * 96,
                    processAwareness = GetAwarenessFromDpiAwarenessContext(GetDpiAwarenessContextForProcess(IntPtr.Zero)),
                    explorerDpi = HostedDesktopNative.GetDpiForWindow(HostedDesktopNative.ExplorerTaskbar()), resourceTextScale = app.Resources["AppearanceTextScale"],
                    dispatcherPmV2 = AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), new IntPtr(-4)),
                    windowPmV2 = AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(new WindowInteropHelper(window).Handle), new IntPtr(-4)),
                    betweenProbeRows = BetweenProbeRows(), desktopUnoccluded = HostedDesktopNative.DesktopUnoccluded() });
                failureState = () => Observe("failure");
                void Marker(string name)
                {
                    using var process = Process.GetCurrentProcess();
                    File.WriteAllText(Path.Combine(parent, name + ".json"), JsonSerializer.Serialize(new { reviewDigest = options["physical-review-sha256"], pid = process.Id, startTicksUtc = process.StartTime.ToUniversalTime().Ticks }));
                }
                app.Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        window.Show(); window.Activate(); await Until(() => clock.ActiveTimerCount == 1 && tasks.ListButton.IsLoaded, "actual-production-controls-loaded");
                        Require(AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(new WindowInteropHelper(window).Handle), new IntPtr(-4)), "actual-window-per-monitor-v2");
                        PositionBetweenProbeRows(); await Until(BetweenProbeRows, "initial-native-bounds-between-probe-rows");
                        var menus = typeof(NavigationBarPresentation).GetField("menus", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(navigation);
                        var programs = (ProgramsMenu)menus.GetType().GetField("programsMenuControl", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(menus);
                        var programsRoot = (MenuItem)menus.GetType().GetField("ProgramsMenu", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(menus);
                        var categories = (TabControl)programs.FindName("categorizedProgramsList");
                        navigation.Open(true); await Until(() => programs.IsLoaded, "actual-programs-menu-loaded");
                        categories.SelectedIndex = categories.Items.Count - 1;
                        int selectedCategory = categories.SelectedIndex;
                        Require(selectedCategory >= 0 && categories.Items.Count > 0, "actual-category-selection-nonempty");
                        navigation.Open(true);
                        var calendar = (System.Windows.Controls.Calendar)clock.FindName("monthCalendar"); calendar.SelectedDate = new DateTime(2026, 12, 22);
                        stage = "reload";
                        await Reload("appearance={palette='test',font='Segoe UI',font_size=14,opacity=0.9,spacing=2}\nclock.format='HH:mm:ss'\nclock.date='ddd dd MMM WW'");
                        Require(diagnostic == null && AppearanceConfigurationState.Current.ClockFormat == "HH:mm:ss", "complete-live-candidate");
                        var clockText = (TextBlock)clock.FindName("dateText");
                        report["clock"] = new { formatSeparators = clockText.Text.Count(c => c == ':'), fontSize = clockText.FontSize, expectedFontSize = app.Resources["LargeFontSize"] };
                        await Until(() => clockText.Text.Count(c => c == ':') == 2 && clockText.FontSize == (double)app.Resources["LargeFontSize"], "actual-clock-visible-format-and-font");
                        report["clock"] = new { formatSeparators = clockText.Text.Count(c => c == ':'), fontSize = clockText.FontSize, expectedFontSize = app.Resources["LargeFontSize"] };
                        var known = appearance.Overlay; int count = layouts;
                        File.WriteAllText(palette, "schema=1\nappearance.background='#334455'");
                        await Until(() => AppearanceConfigurationState.Current.Background == 0xff334455, "selected-palette-notification-live");
                        Require(layouts == count && clock.ActiveTimerCount == 1, "color-edit-no-layout-or-timer-restart");
                        await Reload("appearance={palette='test',font_size=18,opacity=0.9,spacing=3}\nclock.format='WW'\nclock.date='ddd dd MMM'");
                        Require(diagnostic == null && layouts == count + 1 && clock.ActiveTimerCount == 1, "metric-edit-refreshes-layout-once");
                        known = appearance.Overlay;
                        await Reload("appearance={background='#ffffff',font_size=99}\nclock.format='ss'");
                        Require(diagnostic != null && ReferenceEquals(known, appearance.Overlay) && AppearanceConfigurationState.Current.ClockFormat == "WW", "bad-last-token-preserves-resources-and-clock");
                        Require(categories.SelectedIndex == selectedCategory && calendar.SelectedDate == new DateTime(2026, 12, 22), "actual-menu-selection-and-calendar-retained");
                        await Reload("appearance={palette='test',font_size=18,spacing=3}\nclock.format='HH:mm'\nclock.date='ddd dd MMM'");
                        stage = "compensation";
                        EventHandler reject = (_, _) => { if (AppearanceConfigurationState.Current.FontSize == 20) throw new InvalidOperationException("owned fault"); };
                        AppearanceConfigurationState.Changed += reject;
                        try { await Reload("appearance.font_size=20\nclock.format='ss'"); Require(diagnostic != null && AppearanceConfigurationState.Current.FontSize == 18 && clock.ActiveTimerCount == 1, "live-participant-compensation"); }
                        finally { AppearanceConfigurationState.Changed -= reject; }
                        await Reload("appearance={palette='test',font_size=18,spacing=3}\nclock.format='HH:mm'\nclock.date='ddd dd MMM'");
                        stage = "live-dpi"; PositionBetweenProbeRows();
                        await Until(() => BetweenProbeRows() && HostedDesktopNative.DesktopUnoccluded(), "entry-desktop-probes-unoccluded");
                        ParkPointerOnOwnedFixture();
                        Observe("before-dpi"); Marker("live-theme-ready");
                        int expected = int.Parse(options["expected-dpi"]), away = expected == 96 ? 120 : 96;
                        await Until(() => File.Exists(Path.Combine(parent, "live-theme-away.json")) && HostedDesktopNative.GetDpiForWindow(new WindowInteropHelper(window).Handle) == away &&
                            Math.Abs(VisualTreeHelper.GetDpi(window).DpiScaleX * 96 - away) < 0.1, "actual-same-process-dpi-away", 120);
                        double awayTextScale = expected == 96 ? 1.25 : 1;
                        await Until(() => Math.Abs((double)app.Resources["MediumFontSize"] - 18 * awayTextScale) < 0.01, "actual-system-text-scale-away");
                        PositionBetweenProbeRows(); await Until(() => BetweenProbeRows() && HostedDesktopNative.DesktopUnoccluded(), "away-desktop-probes-unoccluded");
                        await Until(() => HostedDesktopNative.WindowUnoccluded(new WindowInteropHelper(window).Handle), "away-owned-fixture-unoccluded");
                        ManagedShell.Interop.NativeMethods.SetForegroundWindow(new WindowInteropHelper(window).Handle); window.Activate();
                        await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Input);
                        if (!PhysicalInputFixture.IsForeground(window)) await PhysicalInputFixture.Acquire(window, checks, states);
                        await Until(() => PhysicalInputFixture.IsForeground(window), "away-focus-handoff-to-owned-fixture");
                        ParkPointerOnOwnedFixture();
                        Observe("away-dpi"); Marker("live-theme-return-ready");
                        await Until(() => File.Exists(Path.Combine(parent, "live-theme-restored.json")) && HostedDesktopNative.GetDpiForWindow(new WindowInteropHelper(window).Handle) == expected &&
                            Math.Abs(VisualTreeHelper.GetDpi(window).DpiScaleX * 96 - expected) < 0.1, "actual-same-process-dpi-restored", 120);
                        await Until(() => Math.Abs((double)app.Resources["MediumFontSize"] - 18 * (expected == 96 ? 1 : 1.25)) < 0.01, "actual-system-text-scale-restored");
                        PositionBetweenProbeRows(); await Until(() => BetweenProbeRows() && HostedDesktopNative.DesktopUnoccluded(), "restored-desktop-probes-unoccluded"); Observe("restored-dpi");
                        await Until(() => HostedDesktopNative.WindowUnoccluded(new WindowInteropHelper(window).Handle), "restored-owned-fixture-unoccluded");
                        ManagedShell.Interop.NativeMethods.SetForegroundWindow(new WindowInteropHelper(window).Handle); window.Activate();
                        await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Input);
                        if (!PhysicalInputFixture.IsForeground(window)) await PhysicalInputFixture.Acquire(window, checks, states);
                        await Until(() => PhysicalInputFixture.IsForeground(window), "restored-focus-handoff-to-owned-fixture");
                        ParkPointerOnOwnedFixture();
                        // Keep the native contrast checks after the same-process
                        // DPI cycle so Explorer theme redraws cannot contaminate
                        // its pre-scale admission with a stale taskbar popup.
                        stage = "high-contrast";
                        Require(SystemParametersInfo(0x42, originalContrast.Size, ref originalContrast, 0), "read-native-high-contrast"); contrastRead = true;
                        var enabled = originalContrast; enabled.Flags |= 1;
                        if (enabled.Flags != originalContrast.Flags) Require(SystemParametersInfo(0x43, enabled.Size, ref enabled, 2), "enable-native-high-contrast");
                        await Until(() => SystemParameters.HighContrast && ReferenceEquals(app.Resources["MenuItemForeground"], SystemColors.WindowTextBrush), "system-high-contrast-event-applied");
                        if (enabled.Flags != originalContrast.Flags) Require(SystemParametersInfo(0x43, originalContrast.Size, ref originalContrast, 2), "restore-native-high-contrast");
                        await Until(() => SystemParameters.HighContrast == ((originalContrast.Flags & 1) != 0) &&
                            ((originalContrast.Flags & 1) != 0 || app.Resources["MenuBarBackground"] is SolidColorBrush restored && restored.Color == Color.FromRgb(0x33, 0x44, 0x55)), "original-high-contrast-restored");
                        stage = "usability";
                        Require(clock.ActiveTimerCount == 1 && navigation.HasRoot(true), "production-menu-clock-survive");
                        navigation.Open(true); await Task.Delay(150); navigation.Open(true);
                        navigationHost.Width = 100; navigationHost.UpdateLayout();
                        var overflow = Descendants<ToggleButton>(navigationHost).First(button => Equals(button.Content, "\u2026"));
                        Require(overflow.Visibility == Visibility.Visible, "actual-region-overflow-after-theme");
                        overflow.IsChecked = true; await Until(() => navigationHost.IsOverflowOpen, "actual-region-overflow-opens");
                        navigationHost.CloseOverflow(); navigationHost.Width = double.NaN; navigationHost.UpdateLayout();
                        tasks.ListButton.IsChecked = true; tasks.ListButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        await Until(() => tasks.Popup.IsOpen, "actual-task-list-opens-after-failures");
                        tasks.ListButton.IsChecked = false; tasks.Popup.IsOpen = false;
                        ManagedShell.Interop.NativeMethods.SetForegroundWindow(new WindowInteropHelper(window).Handle); window.Activate();
                        Require(tasks.ListButton.Focus(), "actual-task-list-keyboard-focus"); await ComponentScenario.Present(window);
                        Require(clock.ActiveTimerCount == 1, "one-clock-timer-after-overflow-remount");
                        var programsText = Descendants<TextBlock>(programsRoot).First(value => value.Text == CairoDesktop.Common.Localization.DisplayString.sProgramsMenu);
                        programsRoot.Height = 22; window.UpdateLayout();
                        Require(!RenderedAppearanceProbe.Text(programsText, window).Fits, "rendered-text-guard-detects-legacy-header-clip");
                        programsRoot.ClearValue(FrameworkElement.HeightProperty); window.UpdateLayout(); await ComponentScenario.Present(window);
                        var programRender = RenderedAppearanceProbe.Text(programsText, window);
                        var clockRender = RenderedAppearanceProbe.Text(clockText, window);
                        report["renderedText"] = new { programs = programRender, clock = clockRender, menuHeight = app.Resources["AppearanceMenuHeight"], headerHeight = app.Resources["AppearanceMenuHeaderHeight"] };
                        Require(programsText.IsVisible && clockText.IsVisible && programRender.Fits && clockRender.Fits, "actual-programs-clock-glyphs-fully-unclipped");
                        var cue = tasks.ListButton.Template?.FindName("KeyboardFocusCue", tasks.ListButton) as FrameworkElement;
                        var icon = tasks.ListButton.Content as Image;
                        object VisualState(FrameworkElement element)
                        {
                            if (element == null) return null;
                            var visible = RenderedAppearanceProbe.VisibleBounds(element, window);
                            var bounds = element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
                            double? Declared(double value) => double.IsFinite(value) ? value : null;
                            var dpi = VisualTreeHelper.GetDpi(element);
                            return new { type = element.GetType().FullName, element.IsLoaded, element.IsVisible, visibility = element.Visibility.ToString(),
                                element.IsEnabled, element.Focusable, element.IsKeyboardFocused, element.IsKeyboardFocusWithin,
                                declaredWidth = Declared(element.Width), declaredHeight = Declared(element.Height), element.ActualWidth, element.ActualHeight,
                                dpiX = dpi.DpiScaleX, dpiY = dpi.DpiScaleY, bounds, visible = visible.IsEmpty ? (Rect?)null : visible,
                                inkPixels = RenderedAppearanceProbe.InkPixels(element) };
                        }
                        var focused = Keyboard.FocusedElement as DependencyObject;
                        bool ownedFocus = focused != null && Window.GetWindow(focused) == window;
                        string styleKey = TaskbarLayout.StylePrefix(true, true) + "ButtonList";
                        var iconFit = RenderedAppearanceProbe.UniformImageFit(icon);
                        report["focusCue"] = new { button = VisualState(tasks.ListButton), cue = VisualState(cue), icon = VisualState(icon),
                            focusedType = ownedFocus ? focused.GetType().FullName : "outside-owned-window", ownedFocus,
                            templatePresent = tasks.ListButton.Template != null, templateTarget = tasks.ListButton.Template?.TargetType.FullName,
                            styleKey, productionStyle = ReferenceEquals(tasks.ListButton.Style, app.TryFindResource(styleKey)),
                            iconSourcePresent = icon?.Source != null, iconSourceType = icon?.Source?.GetType().FullName,
                            expectedDeclaredIconWidth = 14, expectedDeclaredIconHeight = 12,
                            sourceWidth = icon?.Source is { } widthSource && double.IsFinite(widthSource.Width) ? (double?)widthSource.Width : null,
                            sourceHeight = icon?.Source is { } heightSource && double.IsFinite(heightSource.Height) ? (double?)heightSource.Height : null,
                            stretch = icon?.Stretch.ToString(), stretchDirection = icon?.StretchDirection.ToString(), expectedUniformFit = iconFit };
                        // Capture only through the existing ownership/occlusion/
                        // opaque-backdrop guards, before a visibility assertion can fail.
                        active = "capture-owned-focus-surface";
                        report["capture"] = await TaskSurfaceCapture.Capture(window, body, false, output, "live-theme-" + scale + ".png", options);
                        var iconDpi = icon == null ? default : VisualTreeHelper.GetDpi(icon);
                        Require(cue?.IsVisible == true && tasks.ListButton.IsKeyboardFocused && cue.ActualWidth > 8 && cue.ActualHeight > 8 &&
                            RenderedAppearanceProbe.VisibleBounds(cue, window).Width >= cue.ActualWidth - 0.5 &&
                            RenderedAppearanceProbe.VisibleBounds(cue, window).Height >= cue.ActualHeight - 0.5 && RenderedAppearanceProbe.InkPixels(cue) > 0 &&
                            icon?.Source != null && icon.IsVisible && icon.Width == 14 && icon.Height == 12 && iconFit is { } fit &&
                            Math.Abs(icon.ActualWidth - fit.Width) * iconDpi.DpiScaleX <= 1 &&
                            Math.Abs(icon.ActualHeight - fit.Height) * iconDpi.DpiScaleY <= 1 &&
                            RenderedAppearanceProbe.VisibleBounds(icon, window).Width >= icon.ActualWidth - 0.5 &&
                            RenderedAppearanceProbe.VisibleBounds(icon, window).Height >= icon.ActualHeight - 0.5 && RenderedAppearanceProbe.InkPixels(icon) > 0,
                            "actual-task-list-icon-and-painted-focus-cue-visible");
                        var uia = await ProgramsRecoveryScenario.Uia(window);
                        Require(uia.Any(row => row.Focused && !row.Offscreen), "real-focused-uia");
                        await Until(() => HostedDesktopNative.WorkArea().SequenceEqual(beforeArea), "no-native-work-area-change");
                        Require(!Directory.Exists(ApplicationIdentity.Profile.LocalDirectory) && !Directory.Exists(ApplicationIdentity.Profile.RoamingDirectory), "canonical-profiles-remain-absent");
                        File.WriteAllText(Path.Combine(output, "live-theme-" + scale + ".uia.json"), JsonSerializer.Serialize(uia));
                        report["status"] = "passed";
                    }
                    catch (Exception error) { Failure(error); }
                    finally
                    {
                        Cleanup("high-contrast-cleanup", () => { if (contrastRead)
                        {
                            var current = new Contrast { Size = originalContrast.Size };
                            if (!SystemParametersInfo(0x42, current.Size, ref current, 0)) cleanup.Add("high-contrast-observe");
                            else if (current.Flags != originalContrast.Flags && !SystemParametersInfo(0x43, originalContrast.Size, ref originalContrast, 2)) cleanup.Add("high-contrast-restore");
                            current = new Contrast { Size = originalContrast.Size };
                            if (!SystemParametersInfo(0x42, current.Size, ref current, 0) || current.Flags != originalContrast.Flags) cleanup.Add("high-contrast-not-restored");
                        } });
                        Cleanup("watch-dispose", () => watch?.Dispose()); if (watch != null) { try { await watch.Completion; } catch { cleanup.Add("watch-stop"); } }
                        CleanupSurfaces();
                        Cleanup("window-close", () => window.Close());
                        Cleanup("private-input-cleanup", () => { if (Directory.Exists(input)) Directory.Delete(input, true); });
                        try { Persist(); }
                        finally { app.Shutdown(); }
                    }
                }));
                app.Run();
            }
            catch (Exception error) { Failure(error); }
            finally
            {
                CleanupSurfaces();
                Cleanup("private-input-cleanup", () => { if (Directory.Exists(input)) Directory.Delete(input, true); });
                if (previousDpiContext != IntPtr.Zero) Cleanup("dispatcher-dpi-restore", () =>
                {
                    HostedDesktopNative.SetThreadDpiAwarenessContext(previousDpiContext);
                    report["dispatcherContextRestored"] = AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), previousDpiContext);
                    if (!(bool)report["dispatcherContextRestored"]) throw new Physical.PhysicalGuardException("dispatcher-dpi-restore");
                });
                Persist();
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        { if (root is T value) yield return value; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child; }
        private sealed class ClockHost(Window window) : IMenuBar
        {
            public IntPtr GetHandle() => new WindowInteropHelper(window).Handle;
            public bool GetIsPrimaryDisplay() => true;
            public MenuBarDimensions GetDimensions() => new() { Height = window.ActualHeight, Width = window.ActualWidth, DpiScale = VisualTreeHelper.GetDpi(window).DpiScaleX };
            public void PeekDuringAutoHide(int msToPeek = 1000) { }
        }
        private sealed class ScenarioCommands : ICommandService
        {
            public IReadOnlyCollection<ICairoCommandInfo> Commands => Array.Empty<ICairoCommandInfo>();
            public event EventHandler<CommandInvokedEventArgs> CommandInvoked { add { } remove { } }
            public void Start() { } public void Dispose() { }
            public bool InvokeCommand(string identifier, params (string name, object value)[] parameters) => false;
        }
    }
}
