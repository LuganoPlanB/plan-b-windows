// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.AppGrabber;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.MenuBar.Services;
using CairoDesktop.MenuBarExtensions;
using CairoDesktop.Taskbar.Services;
using CairoDesktop.Tests.Fixtures;
using ManagedShell.AppBar;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ApplicationIdentity = CairoDesktop.Common.ApplicationIdentity;
using CairoDesktop.Taskbar;
using ManagedShell.WindowsTasks;
using System.ComponentModel;
using System.Windows.Interop;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using Native = ManagedShell.Interop.NativeMethods;
using System.Runtime.InteropServices;

namespace CairoDesktop.Testing
{
    // The separate physical authorization runs before any native action.
    // Real DI, native owners, parser, watcher, transaction, widgets and Explorer;
    // only catalog/task inventories and installed/system dispatch are synthetic.
    internal static class VerticalLauncherScenario
    {
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        private const string LeftLayout = "schema=1\ntaskbar.left=['show-desktop']\ntaskbar.right=[]\n[[bar]]\nid='launcher'\nposition='left'\nsize=64\nleft=['quicklaunch']\nright=['task-list']\n";
        private static string RightLayout => LeftLayout.Replace("position='left'", "position='right'");
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"]; Directory.CreateDirectory(output);
            string scale = options["resolution"] == "1366x768" ? "Low" : "High";
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "VerticalLauncher" };
            var checks = new List<string>(); var snapshots = new List<object>(); var cleanup = new List<string>();

            string stage = "setup", active = "setup", requestedLayout = null, lastWait = null;
            void Require(bool good, string id) { active = id; checks.Add(id); if (!good) throw new InvalidOperationException(id); }
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var profile = ApplicationIdentity.Profile;
            IHost host = null; MenuBarExtensionsShellExtension extension = null; bool ownsProfile = false;
            DesktopConfigurationService coordinator = null; HorizontalBarWindowService layout = null; WindowManager manager = null; ShellManagerService shell = null;
            AppGrabberService stored = null;
            var targets = new List<Window>(); var members = new List<ApplicationWindow>();
            int process = Environment.ProcessId; var initialArea = HostedDesktopNative.WorkArea();
            GetCursorPos(out var initialCursor);
            try
            {
                Require(!Directory.Exists(profile.LocalDirectory) && !Directory.Exists(profile.RoamingDirectory), "fresh-profile");
                profile.EnsureDirectories(); ownsProfile = true;
                File.WriteAllText(profile.StacksFile, "<ArrayOfString />");
                const string catalogXml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'><Application><Name>Budget-private-2026.xlsx</Name><Path>C:\\Synthetic\\Code.exe</Path><Target>C:\\Synthetic\\Code.exe</Target></Application><Application><Name>tab-CANARY</Name><Path>C:\\Synthetic\\Notes.exe</Path><Target>C:\\Synthetic\\Notes.exe</Target></Application></Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/></CategoryList>";
                File.WriteAllText(profile.AppGrabberFile, catalogXml); File.WriteAllText(profile.AppGrabberFile + ".bak", catalogXml);
                var settings = new Settings { Language = "en_US", EnableMenuBar = true, EnableTaskbar = true,
                    EnableDesktop = false, EnableSysTray = false, EnableMenuExtraClock = true, EnableMenuExtraVolume = false,
                    EnableMenuExtraSearch = false, EnableMenuExtraActionCenter = false, EnablePlacesMenu = false,
                    EnableMenuBarShadow = false, EnableMenuBarBlur = false, EnableTaskbarThumbnails = false, FullWidthTaskBar = true,
                    EnableMenuBarMultiMon = false, EnableTaskbarMultiMon = false, TaskbarGroupingStyle = 1 };
                SyntheticSettings.Publish(settings);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher);
                string config = Path.Combine(profile.RoamingDirectory, "config"); Directory.CreateDirectory(config);
                string desktop = Path.Combine(config, "desktop.toml");
                File.WriteAllText(Path.Combine(config, "aliases.toml"), "schema=1\n[aliases.aumid]\n'PlanB.Vertical.Code'='Code'\n");
                stored = new AppGrabberService(profile.AppGrabberFile);
                var catalog = DispatchProxy.Create<IAppGrabber, TaskWidgetsScenario.Catalog>(); ((TaskWidgetsScenario.Catalog)(object)catalog).Stored = stored;
                host = new HostBuilder().ConfigureServices((_, services) =>
                {
                    services.AddSingleton(settings); services.AddSingleton<ICairoApplication>(facade);
                    services.AddSingleton<ICommandService>(_ => new ScenarioCommands()); services.AddSingleton<ISettingsUIService>(_ => new NoSettings());
                    services.AddSingleton<IDesktopManager>(_ => new Desktop()); services.AddSingleton<IApplicationUpdateService>(new SettingsUpdateScenario.CountingUpdater());
                    services.AddSingleton<IAppGrabber>(catalog);
                    services.AddSingleton<ShellManagerService>();
                    services.AddSingleton<WindowManager>(s => new(facade, NullLogger<WindowManager>.Instance, s.GetRequiredService<ShellManagerService>()));
                    services.AddSingleton<IWindowManager>(s => s.GetRequiredService<WindowManager>());
                    services.AddSingleton<AppBarEventService>(); services.AddSingleton<MenuBarWidgetService>();
                    services.AddSingleton<TaskWidgetRuntime>();
                    services.AddSingleton<WindowMetadataService>(_ => new(new WindowIdentityLookup(), null));
                    services.AddSingleton<DesktopConfigurationService>(s => new(settings, s.GetRequiredService<IWindowManager>(), config));
                    services.AddSingleton<MenuConfigurationIntegration>(s => new(s.GetRequiredService<ICommandService>(), s.GetRequiredService<IAppGrabber>(), null, null, s.GetRequiredService<DesktopConfigurationService>()));
                    services.AddSingleton<MenuBarWindowService>();
                    services.AddSingleton<TaskbarWindowService>(s => new(facade, s.GetRequiredService<AppBarEventService>(), s.GetRequiredService<ShellManagerService>(), s.GetRequiredService<IWindowManager>(), s.GetRequiredService<IDesktopManager>(), s.GetRequiredService<IAppGrabber>(), s.GetRequiredService<ICommandService>(), settings, s.GetRequiredService<WindowMetadataService>(), initializeTaskInventory: false, widgets: s.GetRequiredService<TaskWidgetRuntime>()));
                    services.AddSingleton<HorizontalBarWindowService>();
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<MenuBarWindowService>());
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<TaskbarWindowService>());
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<HorizontalBarWindowService>());
                }).Build();
                layout = host.Services.GetRequiredService<HorizontalBarWindowService>();
                Require(ReferenceEquals(layout, host.Services.GetServices<IWindowService>().Single(s => s is HorizontalBarWindowService)), "actual-di-single-layout-owner");
                shell = host.Services.GetRequiredService<ShellManagerService>(); manager = host.Services.GetRequiredService<WindowManager>();
                coordinator = host.Services.GetRequiredService<DesktopConfigurationService>();
                extension = new(facade, shell, host.Services.GetRequiredService<ICommandService>(), settings, null, host.Services.GetRequiredService<MenuBarWidgetService>()); extension.Start();
                host.Services.GetRequiredService<MenuConfigurationIntegration>().Bind();
                Require(!shell.ShellManager.Tasks.GroupedWindows.Cast<object>().Any(), "no-native-task-ingestion");
                var inventory = (System.Collections.IList)((ICollectionView)shell.ShellManager.Tasks.GroupedWindows).SourceCollection;
                Require(!inventory.IsReadOnly && inventory.Count == 0, "owned-synthetic-inventory-source");
                for (int i = 0; i < 2; i++)
                {
                    var target = new Window { Title = i == 0 ? "Budget-private-2026.xlsx" : "tab-CANARY", Width = 120, Height = 80,
                        WindowStyle = WindowStyle.None, ShowInTaskbar = false, Left = 900, Top = 500, Content = new TextBlock { Text = "Owned synthetic task" } };
                    IntPtr hwnd = new WindowInteropHelper(target).EnsureHandle(); TaskbarNamesScenario.SetId(hwnd, "PlanB.Vertical.Code");
                    var member = TaskbarNamesScenario.ManagedWindow(hwnd, target.Title, "Code"); inventory.Add(member); targets.Add(target); members.Add(member);
                }
                foreach (var service in host.Services.GetServices<IWindowService>()) service.Register();
                manager.InitialSetup();
                Require(manager.ConfigurationWindows.Count == 2, "real-legacy-startup-before-late-apply");
                coordinator.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                object Observe(string name)
                {
                    var value = new { name, at = DateTime.UtcNow.ToString("o"), area = HostedDesktopNative.WorkArea(),
                        requestedLayout, actualLayout = File.Exists(desktop) ? File.ReadAllText(desktop) : null,
                        currentIdentity = BarConfigurationState.Current?.ContentIdentity, waitId = lastWait, diagnostic = coordinator.Diagnostic?.Code,
                        bars = manager.ConfigurationWindows.Where(w => !w.IsClosing).Select(w => new { handle = w.Handle.ToInt64(), edge = (int)w.AppBarEdge,
                            mode = (int)w.AppBarMode, bounds = HostedDesktopNative.WindowBounds(w.Handle), w.IsVisible, popup = w.IsConfigurationPopupOpen,
                            overflow = w is HorizontalBarWindow bar && bar.Surface.IsOverflowOpen, input = PhysicalInputFixture.Observe(w) }).ToArray(),
                        normal = shell.ShellManager.AppBarManager.AppBars.Select(w => w.Handle.ToInt64()).ToArray(),
                        hidden = shell.ShellManager.AppBarManager.AutoHideBars.Count, overlap = shell.ShellManager.AppBarManager.OverlappingBars.Count,
                        explorerHidden = shell.ShellManager.ExplorerHelper.HideExplorerTaskbar,
                        geometryTargets = host.Services.GetRequiredService<TaskWidgetRuntime>().Geometry.TargetCount,
                        subscribers = members.Select(TaskWidgetsScenario.BoundsSubscriberCount).ToArray() };
                    snapshots.Add(value); return value;
                }
                async Task Until(Func<bool> ready, string id)
                {
                    active = lastWait = id; var deadline = DateTime.UtcNow.AddSeconds(15);
                    while (!ready())
                    {
                        if (DateTime.UtcNow >= deadline) { Observe("wait-timeout"); throw new TimeoutException(id); }
                        await Task.Delay(50);
                    }
                    checks.Add(id);
                }
                bool ReservationsSettled()
                {
                    var bars = shell.ShellManager.AppBarManager.AppBars.OfType<CairoAppBarWindow>().Where(w => !w.IsClosing).ToArray();
                    if (bars.Length == 0) return HostedDesktopNative.WorkArea().SequenceEqual(initialArea);
                    var screen = bars[0].Screen.Bounds;
                    int[] expected = shell.ShellManager.ExplorerHelper.HideExplorerTaskbar ? new[] { screen.Left, screen.Top, screen.Right, screen.Bottom } : initialArea.ToArray();
                    foreach (var bar in bars)
                    {
                        int[] b = HostedDesktopNative.WindowBounds(bar.Handle);
                        if (!bar.IsVisible || bar.AppBarMode != AppBarMode.Normal || b[2] <= b[0] || b[3] <= b[1]) return false;
                        switch (bar.AppBarEdge)
                        {
                            case AppBarEdge.Left: expected[0] = Math.Max(expected[0], b[2]); break;
                            case AppBarEdge.Top: expected[1] = Math.Max(expected[1], b[3]); break;
                            case AppBarEdge.Right: expected[2] = Math.Min(expected[2], b[0]); break;
                            case AppBarEdge.Bottom: expected[3] = Math.Min(expected[3], b[1]); break;
                        }
                    }
                    return HostedDesktopNative.WorkArea().SequenceEqual(expected);
                }
                async Task Settled(string id)
                {
                    int stable = 0; await Until(() => { stable = ReservationsSettled() ? stable + 1 : 0; return stable >= 3; }, id); Observe(id);
                }
                DesktopConfigurationCandidate Candidate(string text) => DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult>
                { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes(text)) }, settings.Configuration);
                async Task Reload(string text)
                {
                    requestedLayout = text; File.WriteAllText(desktop, text);
                    var reload = coordinator.ReloadAsync(); await Until(() => reload.IsCompleted, "reload-completed"); await reload;
                    string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
                    await Until(() => coordinator.Diagnostic == null && BarConfigurationState.Current?.ContentIdentity == digest, "reviewed-document-applied");
                    await Settled("exact-reservations-after-reload");
                }
                void NonOverlap(string id)
                {
                    var bounds = manager.ConfigurationWindows.Where(w => w.IsVisible).Select(w => HostedDesktopNative.WindowBounds(w.Handle)).ToArray();
                    Require(bounds.SelectMany((a, i) => bounds.Skip(i + 1).Select(b => Math.Max(a[0], b[0]) < Math.Min(a[2], b[2]) && Math.Max(a[1], b[1]) < Math.Min(a[3], b[3]))).All(overlap => !overlap), id);
                }
                async Task PopupClosed(Popup popup, string id)
                {
                    await Until(() => !popup.IsOpen && (PresentationSource.FromVisual(popup.Child) is not HwndSource source || !HostedDesktopNative.IsWindowVisible(source.Handle)), id);
                }
                void PopupInside(Popup popup, string id)
                {
                    var source = (HwndSource)PresentationSource.FromVisual(popup.Child);
                    int[] b = HostedDesktopNative.WindowBounds(source.Handle), area = HostedDesktopNative.WorkArea();
                    Require(b[0] >= area[0] - 1 && b[1] >= area[1] - 1 && b[2] <= area[2] + 1 && b[3] <= area[3] + 1, id);
                }
                var inputStates = new List<object>(); report["inputStates"] = inputStates;
                void Key(byte key, CairoAppBarWindow owner, FrameworkElement target)
                {
                    var source = PresentationSource.FromVisual(target) as HwndSource;
                    IntPtr foreground = GetForegroundWindow();
                    GetWindowThreadProcessId(foreground, out uint foregroundProcess);
                    GetWindowThreadProcessId(source?.Handle ?? IntPtr.Zero, out uint targetProcess);
                    bool ownedForeground = foregroundProcess == Environment.ProcessId && (foreground == owner.Handle || foreground == source?.Handle);
                    bool ready = source != null && targetProcess == Environment.ProcessId && HostedDesktopNative.IsWindowVisible(source.Handle) &&
                        target.IsLoaded && target.IsVisible && target.IsEnabled && target.ActualWidth > 0 && target.ActualHeight > 0 && target.IsKeyboardFocusWithin;
                    inputStates.Add(new { stage = "keyboard-dispatch", key, ownedForeground, ready });
                    Require(ownedForeground && ready, "owned-native-keyboard-target-ready-" + key);
                    keybd_event(key, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 2, UIntPtr.Zero);
                }
                app.Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        stage = "default-baseline"; await Settled("initial-exact-horizontal-area");
                        var originalArea = HostedDesktopNative.WorkArea();
                        Require(manager.ConfigurationWindows.All(w => w.AppBarEdge is AppBarEdge.Top or AppBarEdge.Bottom), "original-saved-modes-unchanged");
                        await PhysicalInputFixture.Acquire(manager.ConfigurationWindows.First(), checks, inputStates);
                        stage = "left-launcher"; await Reload(LeftLayout);
                        var bar = layout.Windows.OfType<HorizontalBarWindow>().Single(w => w.Placement.Id == "launcher");
                        var handle = bar.Handle; var surface = bar.Surface;
                        await ComponentScenario.Present(bar);
                        await Until(() => Descendants<QuickLaunchButton>(surface).Count(b => b.IsLoaded && b.IsVisible && b.ActualHeight > 0) == 2, "two-real-pinned-controls-loaded");
                        var pins = Descendants<QuickLaunchButton>(surface).Where(b => b.IsVisible).OrderBy(b => b.PointToScreen(new Point()).Y).ToArray();
                        var list = Descendants<ToggleButton>(surface).Single(b => TaskbarWidgets.GetPresentationContext(b)?.Owner == bar);
                        // The task-list root is a Grid containing the toggle and popup.
                        var taskPopup = Descendants<Popup>(surface).Single(p => p.Name == "CairoTaskbarTaskList");
                        Require(surface.IsVertical && surface.PopupPlacement == PlacementMode.Right, "left-launcher-opens-inward");
                        Require(pins[0].PointToScreen(new Point(pins[0].ActualWidth, pins[0].ActualHeight)).Y <= pins[1].PointToScreen(new Point()).Y + 1, "pins-are-vertical-and-do-not-overlap");
                        Require(pins.All(pin => ReferenceEquals(pin.Context?.Owner, bar)), "pins-use-real-side-owner");
                        Require(manager.ConfigurationWindows.Count == 3 && shell.ShellManager.AppBarManager.AppBars.Count == 3, "launcher-coexists-with-two-original-bars");
                        NonOverlap("native-bars-do-not-overlap-left");
                        await Until(() => host.Services.GetRequiredService<TaskWidgetRuntime>().Geometry.TargetCount == 2 &&
                            members.All(m => TaskWidgetsScenario.BoundsSubscriberCount(m) == 1) &&
                            members.All(m => { var b = TaskWidgetsScenario.Query(m); return b.Right > b.Left && b.Bottom > b.Top; }), "running-view-and-native-bounds-realized");
                        Require(host.Services.GetRequiredService<TaskWidgetRuntime>().Geometry.TargetCount == 2 && members.All(m => TaskWidgetsScenario.BoundsSubscriberCount(m) == 1), "original-running-view-retains-sole-native-bounds-ownership");
                        Require(members.All(m => { var b = TaskWidgetsScenario.Query(m); return b.Right > b.Left && b.Bottom > b.Top; }), "task-bounds-remain-accessible");
                        stage = "vertical-keyboard";
                        Native.SetForegroundWindow(bar.Handle); bar.Activate();
                        var pinButtons = pins.Select(pin => Descendants<ButtonBase>(pin).Single()).ToArray();
                        await Until(() => PhysicalInputFixture.IsForeground(bar) && pinButtons[0].IsLoaded && pinButtons[0].IsEnabled, "owned-side-input-ready");
                        Require(pinButtons[0].Focus(), "first-pin-acquires-keyboard-focus"); await Until(() => pinButtons[0].IsKeyboardFocused, "first-pin-actual-focus");
                        Key(0x28, bar, pinButtons[0]); await Until(() => pinButtons[1].IsKeyboardFocused, "down-enters-second-pin");
                        Key(0x28, bar, pinButtons[1]); await Until(() => list.IsKeyboardFocused, "down-enters-task-list");
                        Key(0x26, bar, list); await Until(() => pinButtons[1].IsKeyboardFocused, "up-returns-to-pin");
                        Key(0x28, bar, pinButtons[1]); await Until(() => list.IsKeyboardFocused, "task-list-focus-before-dispatch");
                        Require(PhysicalInputFixture.IsForeground(bar), "native-foreground-at-popup-dispatch");
                        Key(0x20, bar, list);
                        await Until(() => taskPopup.IsOpen && taskPopup.Child.IsVisible && PresentationSource.FromVisual(taskPopup.Child) is HwndSource, "keyboard-opens-real-task-popup");
                        Key(0x28, bar, list);
                        await Until(() => taskPopup.Child.IsKeyboardFocusWithin, "keyboard-enters-real-task-popup");
                        PopupInside(taskPopup, "left-task-popup-within-usable-work-area");
                        Require(Descendants<ScrollViewer>(taskPopup.Child).Any(viewport => viewport.IsVisible && viewport.ViewportWidth > 0 && viewport.ViewportHeight > 0 &&
                            viewport.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto && viewport.VerticalScrollBarVisibility == ScrollBarVisibility.Auto), "side-task-popup-has-real-accessible-scroll-viewport");
                        var taskUia = await PopupUia(taskPopup);
                        Require(taskUia.Any(row => row.Name.Contains("Code") && !row.Offscreen) && AppNamePrivacyFixtures.FindLeaks(taskUia.Select(row => row.Name + " " + row.Help)).Count == 0, "task-popup-has-real-safe-actions");
                        Key(0x1b, bar, (FrameworkElement)taskPopup.Child); await PopupClosed(taskPopup, "task-popup-closed-before-reload");
                        await Until(() => list.IsKeyboardFocused, "escape-restores-task-list-focus");
                        stage = "retained-right-launcher";
                        Native.SetForegroundWindow(bar.Handle); Require(pinButtons[0].Focus(), "owned-focus-before-edge-change");
                        await Until(() => pinButtons[0].IsKeyboardFocused, "owned-focus-baseline");
                        await Reload(RightLayout);
                        Require(bar.Handle == handle && ReferenceEquals(surface, bar.Surface) && pins.All(pin => pin.IsDescendantOf(surface)), "edge-change-retains-hwnd-surface-and-pins");
                        Require(pinButtons[0].IsKeyboardFocused, "edge-change-preserves-owned-keyboard-focus");
                        Require(surface.PopupPlacement == PlacementMode.Left && bar.AppBarEdge == AppBarEdge.Right, "right-launcher-opens-inward");
                        Require(ReferenceEquals(list, Descendants<ToggleButton>(surface).Single(b => TaskbarWidgets.GetPresentationContext(b)?.Owner == bar)), "edge-change-retains-task-list-toggle");
                        NonOverlap("native-bars-do-not-overlap-right");
                        list.Focus(); list.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                        list.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        await Until(() => taskPopup.IsOpen && taskPopup.Child.IsVisible && PresentationSource.FromVisual(taskPopup.Child) is HwndSource, "right-real-task-popup-loaded");
                        Require(taskPopup.Placement == PlacementMode.Left, "right-task-popup-direction"); PopupInside(taskPopup, "right-task-popup-within-usable-work-area");
                        list.SetCurrentValue(ToggleButton.IsCheckedProperty, false); await PopupClosed(taskPopup, "right-task-popup-closed");
                        stage = "validation-and-rollback";
                        var stableArea = HostedDesktopNative.WorkArea();
                        foreach (var invalid in new[] { RightLayout.Replace("left=['quicklaunch']", "left=['windows']"), RightLayout + "autohide=true\n", RightLayout.Replace("taskbar.right=[]", "taskbar.right=[]\ntaskbar.autohide=true") })
                        {
                            var candidate = Candidate(invalid); Require(!candidate.Success || candidate.BindingDiagnostic != null, "unsupported-layout-rejected-before-native-registration");
                            Require(bar.Handle == handle && HostedDesktopNative.WorkArea().SequenceEqual(stableArea), "validation-preserves-native-layout");
                        }
                        int faultHits = 0;
                        layout.Checkpoint = id => { if (id == "registered-launcher" && !BarConfigurationState.IsRestoring) { faultHits++; throw new InvalidOperationException("synthetic-side-registration"); } };
                        var failed = Candidate(LeftLayout).Apply(settings.Configuration); layout.Checkpoint = _ => { };
                        Require(!failed.Applied && faultHits == 1, "real-side-registration-fault-hook-fired");
                        await Settled("rollback-restores-exact-reservations");
                        Require(bar.Handle == handle && bar.AppBarEdge == AppBarEdge.Right && HostedDesktopNative.WorkArea().SequenceEqual(stableArea), "failed-side-switch-restores-previous-layout");
                        stage = "tiny-screen-overflow"; surface.MaxHeight = 64; await ComponentScenario.Present(bar);
                        var overflowButton = Descendants<ToggleButton>(surface).Single(b => Equals(b.Content, "\u2026"));
                        await Until(() => overflowButton.IsVisible, "tiny-height-exposes-accessible-overflow");
                        Native.SetForegroundWindow(bar.Handle);
                        Require(overflowButton.Focus(), "overflow-acquires-keyboard-focus");
                        await Until(() => PhysicalInputFixture.IsForeground(bar) && overflowButton.IsKeyboardFocused, "overflow-native-input-ready");
                        Key(0x0d, bar, overflowButton);
                        await Until(() => surface.IsOverflowOpen, "vertical-keyboard-opens-overflow");
                        var overflowPopup = (Popup)typeof(HorizontalRegionHost).GetField("popup", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(surface);
                        await Until(() => overflowPopup.Child.IsVisible && PresentationSource.FromVisual(overflowPopup.Child) is HwndSource, "vertical-overflow-provider-ready");
                        Key(0x28, bar, overflowPopup.Child.IsKeyboardFocusWithin ? (FrameworkElement)overflowPopup.Child : overflowButton);
                        await Until(() => overflowPopup.Child.IsKeyboardFocusWithin, "vertical-overflow-is-keyboard-reachable");
                        var overflowUia = await PopupUia(overflowPopup);
                        Require(AppNamePrivacyFixtures.FindLeaks(overflowUia.Select(row => row.Name + " " + row.Help)).Count == 0 && overflowUia.Any(row => row.Name.Contains("Code") && !row.Offscreen), "vertical-overflow-keeps-real-safe-pins");
                        PopupInside(overflowPopup, "vertical-overflow-within-usable-space");
                        surface.CloseOverflow(); await PopupClosed(overflowPopup, "vertical-overflow-native-closed");
                        surface.MaxHeight = double.PositiveInfinity; await ComponentScenario.Present(bar);
                        stage = "remove-launcher"; requestedLayout = null; File.Delete(desktop);
                        var removal = coordinator.ReloadAsync(); await Until(() => removal.IsCompleted, "remove-request-completed"); await removal;
                        await Until(() => !BarConfigurationState.IsExplicit && layout.Windows.Count == 0 && manager.ConfigurationWindows.Count == 2, "launcher-unregistered-on-removal");
                        await Settled("default-area-settled-after-side-removal");
                        Require(HostedDesktopNative.WorkArea().SequenceEqual(originalArea) && shell.ShellManager.AppBarManager.AppBars.Count == 2, "removal-restores-identical-default-work-area");
                        stage = "capture"; await Reload(LeftLayout); bar = layout.Windows.OfType<HorizontalBarWindow>().Single(w => w.Placement.Id == "launcher");
                        settings.EnableTaskbar = false;
                        await Until(() => !shell.ShellManager.ExplorerHelper.HideExplorerTaskbar && HostedDesktopNative.IsWindowVisible(HostedDesktopNative.ExplorerTaskbar()) && manager.ConfigurationWindows.Count == 2, "disable-restores-explorer-with-launcher-present");
                        await Settled("capture-exact-reservations"); await ComponentScenario.Present(bar);
                        await Until(() => Descendants<QuickLaunchButton>(bar.Surface).Count(pin => pin.IsVisible) == 2, "capture-real-pins-visible");
                        var capturePins = Descendants<QuickLaunchButton>(bar.Surface).Where(pin => pin.IsVisible).OrderBy(pin => pin.PointToScreen(new Point()).Y).ToArray();
                        var captureButtons = capturePins.Select(pin => Descendants<ButtonBase>(pin).Single()).ToArray();
                        var captureList = Descendants<ToggleButton>(bar.Surface).Single(button => TaskbarWidgets.GetPresentationContext(button)?.Owner == bar);
                        Native.SetForegroundWindow(bar.Handle); Require(captureButtons[0].Focus(), "capture-owned-focus-acquired");
                        await Until(() => PhysicalInputFixture.IsForeground(bar) && captureButtons[0].IsKeyboardFocused, "capture-native-input-ready");
                        Key(0x28, bar, captureButtons[0]); await Until(() => captureButtons[1].IsKeyboardFocused, "capture-keyboard-enters-second-pin");
                        Key(0x28, bar, captureButtons[1]);
                        await Until(() => captureList.IsKeyboardFocused &&
                            (System.Windows.Documents.AdornerLayer.GetAdornerLayer(captureList)?.GetAdorners(captureList)?.Any(adorner => adorner.IsVisible && adorner.ActualWidth > 0 && adorner.ActualHeight > 0) == true), "capture-has-visible-real-keyboard-focus");
                        await ComponentScenario.Present(bar);
                        var uia = await ProgramsRecoveryScenario.Uia(bar);
                        Require(uia.Any(row => row.Focused && !row.Offscreen && row.Name == CairoDesktop.Common.Localization.DisplayString.sTaskbar_TaskListToolTip), "capture-real-task-list-name-and-focused-uia");
                        Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(row => row.Name + " " + row.Help)).Count == 0 && uia.Any(row => row.Name.Contains("Code") && !row.Offscreen), "vertical-uia-is-safe-and-real");
                        File.WriteAllText(Path.Combine(output, "vertical-launcher-" + scale + ".uia.json"), JsonSerializer.Serialize(uia));
                        report["capture"] = await TaskSurfaceCapture.Capture(bar, bar.Surface, false, output, "vertical-launcher-" + scale + ".png", options);
                        Require(File.ReadAllText(profile.AppGrabberFile) == catalogXml && File.ReadAllText(profile.AppGrabberFile + ".bak") == catalogXml, "synthetic-catalog-and-backup-unchanged");
                        Require(Environment.ProcessId == process, "same-process-through-both-edges"); report["status"] = "passed";
                    }
                    catch (Exception error) { report["captureFailure"] = ProgramsRecoveryScenario.CaptureFailure.PublicEvidence(error); report["failure"] = new { stage, active, detail = ComponentFailure.Describe(error) }; Observe("failure"); }
                    finally
                    {
                        layout.Checkpoint = _ => { };
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        try { await coordinator.StopAsync(timeout.Token); } catch { cleanup.Add("coordinator-stop"); }
                        foreach (var window in manager.ConfigurationWindows.ToArray()) { try { window.AllowClose = true; window.Close(); } catch { cleanup.Add("native-close"); } }
                        foreach (var target in targets) target.Close();
                        try { await Until(() => host.Services.GetRequiredService<TaskWidgetRuntime>().Geometry.TargetCount == 0 && members.All(member => TaskWidgetsScenario.BoundsSubscriberCount(member) == 0), "geometry-and-native-handlers-released"); } catch { cleanup.Add("geometry-cleanup"); }
                        shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false;
                        try { await Until(() => HostedDesktopNative.WorkArea().SequenceEqual(initialArea), "cleanup-restores-initial-work-area"); } catch { cleanup.Add("work-area-restore"); }
                        Observe("cleanup"); app.Shutdown();
                    }
                }));
                app.Run();
            }
            catch (Exception error) { report["captureFailure"] = ProgramsRecoveryScenario.CaptureFailure.PublicEvidence(error); report["failure"] = new { stage, active, detail = ComponentFailure.Describe(error) }; }
            finally
            {
                SetCursorPos(initialCursor.X, initialCursor.Y);
                try { extension?.Stop(); } catch { cleanup.Add("extension-stop"); }
                try { host?.Dispose(); } catch { cleanup.Add("host-dispose"); }
                try { stored?.Dispose(); } catch { cleanup.Add("catalog-dispose"); }
                if (ownsProfile)
                {
                    try { var lazy = (Lazy<StacksManager>)typeof(StacksManager).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null); if (lazy.IsValueCreated) lazy.Value.Dispose(); } catch { cleanup.Add("stacks"); }
                    try { Directory.Delete(profile.LocalDirectory, true); Directory.Delete(profile.RoamingDirectory, true); } catch { cleanup.Add("profile-cleanup"); }
                }
                if (cleanup.Count > 0) report["status"] = "failed";
                report["checks"] = checks; report["nativeStates"] = snapshots; report["cleanupFailures"] = cleanup;
                report["limits"] = "Approved physical console; fresh synthetic application state, no guest isolation. Negative origins and mixed DPI are production geometry fixtures. No docking, connector transitions, reboot or installed-delivery claim.";
                File.WriteAllText(Path.Combine(output, "VerticalLauncher-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        { if (root is T value) yield return value; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child; }
        private static async Task<List<ProgramsRecoveryScenario.UiaValue>> PopupUia(Popup popup)
        {
            var handle = ((HwndSource)PresentationSource.FromVisual(popup.Child)).Handle;
            return await Task.Run(() =>
            {
                var result = new List<ProgramsRecoveryScenario.UiaValue>();
                var root = AutomationElement.FromHandle(handle);
                foreach (AutomationElement element in root.FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition))
                {
                    var value = element.Current;
                    if (value.ProcessId != Environment.ProcessId) throw new InvalidOperationException("Foreign overflow provider");
                    result.Add(new(value.Name, value.HelpText, value.AutomationId, value.ControlType.ProgrammaticName, value.IsEnabled, value.IsOffscreen, value.HasKeyboardFocus));
                }
                return result;
            }).WaitAsync(TimeSpan.FromSeconds(15));
        }
        private sealed class ScenarioCommands : ICommandService
        {
            public IReadOnlyCollection<ICairoCommandInfo> Commands => Array.Empty<ICairoCommandInfo>();
            public event EventHandler<CommandInvokedEventArgs> CommandInvoked { add { } remove { } }
            public void Start() { } public void Dispose() { }
            public bool InvokeCommand(string name, params (string name, object value)[] args) => false;
        }
        private sealed class NoSettings : ISettingsUIService { public void Show() => throw new InvalidOperationException("Disabled system action"); public void Show(string tab) => Show(); }
        private sealed class Desktop : IDesktopManager
        {
            public bool IsOverlayOpen { get; set; } public bool IsEnabled => false;
            public void Initialize() { } public void ResetPosition(bool changed) { }
            public void SetPath(string path) => throw new InvalidOperationException("Disabled system action");
            public void ToggleOverlay() => throw new InvalidOperationException("Disabled system action");
        }
    }
}
