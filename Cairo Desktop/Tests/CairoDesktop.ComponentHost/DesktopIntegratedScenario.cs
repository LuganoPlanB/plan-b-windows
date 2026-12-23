// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.AppGrabber;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.MenuBarExtensions;
using CairoDesktop.Services;
using CairoDesktop.Taskbar;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Testing.Physical;
using CairoDesktop.Tests.Fixtures;
using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CairoDesktop.MenuBar;
using CairoDesktop.MenuBar.Services;
using ManagedShell.WindowsTray;
using Identity = CairoDesktop.Common.ApplicationIdentity;

namespace CairoDesktop.Testing
{
    // One guarded process, actual production services/native bars. Task inventory
    // and launch dispatch are synthetic. This does not claim CairoDesktop.exe startup.
    internal static class DesktopIntegratedScenario
    {
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        private const string Layout = "schema=1\n[[bar]]\nid='integrated'\nreplaces=['menubar','taskbar']\nsize=48\nleft=['programs','quicklaunch']\ncenter=['windows']\nright=['clock','task-list']\n";
        internal static int Run(Dictionary<string, string> options)
        {
            if (!PhysicalDesktopAuthorization.IsPhysical) throw new InvalidOperationException("physical-integrated-authorization");
            string output = options["output-directory"], scale = options["resolution"] == "1366x768" ? "Low" : "High";
            bool transitions = options["component"] == "DesktopTransitions";
            Directory.CreateDirectory(output);
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = options["component"],
                ["process"] = Environment.ProcessId, ["processScope"] = "ComponentHost owns production services, native bars and synthetic HWNDs; not CairoDesktop.exe startup" };
            var checks = new List<string>(); var cleanup = new List<string>(); var samples = new List<object>();
            var cleanupDetails = new List<object>(); var phases = new List<object>(); var ownershipSamples = new List<object>();
            var captureFailures = new List<object>(); var capturedSurfaces = new List<string>();
            string stage = "setup";
            Func<object> observe = () => null;
            void Observe(string phase)
            {
                try { phases.Add(new { phase, at = DateTime.UtcNow.ToString("o"), state = observe() }); }
                catch (Exception error) { phases.Add(new { phase, observationFailure = ComponentFailure.Describe(error) }); }
            }
            void Require(bool good, string id) { stage = id; if (!good) { Observe("failed-" + id); throw new InvalidOperationException(id); } checks.Add(id); }
            void Cleanup(string id, Action action)
            {
                try { action(); }
                catch (Exception error) { RecordCleanup(id, error); }
            }
            void RecordCleanup(string id, Exception error)
            {
                cleanup.Add(id);
                cleanupDetails.Add(new { id, type = error.GetType().FullName, error.HResult,
                    methods = (new StackTrace(error, false).GetFrames() ?? Array.Empty<StackFrame>()).Take(12).Select(f => f.GetMethod()?.DeclaringType?.FullName + "." + f.GetMethod()?.Name).ToArray(), detail = ComponentFailure.Describe(error) });
            }
            object Failure(Exception error) => new { stage, detail = ComponentFailure.Describe(error),
                locations = (new StackTrace(error, false).GetFrames() ?? Array.Empty<StackFrame>()).Take(12).Select(f => f.GetMethod()?.DeclaringType?.FullName + "." + f.GetMethod()?.Name).ToArray() };
            System.Windows.Application app=null;IntPtr previousDpiContext=IntPtr.Zero;
            var errors = new List<string>();
            var profile = Identity.Profile;
            int[] initialArea=null;
            IHost host = null; AppGrabberService stored = null; MenuBarExtensionsShellExtension extension = null;
            DesktopConfigurationService coordinator = null; WindowManager manager = null; ShellManagerService shell = null;
            HorizontalBarWindowService layout = null; Window settingsWindow = null, trayWindow = null; AppearanceRuntime appearance = null; bool profileOwned = false;
            var targets = new List<Window>(); var members = new List<ApplicationWindow>();
            var operationCounts = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
            int uiOperations = 0, uiThread = Environment.CurrentManagedThreadId; bool transitionNativeStopped=false;
            try
            {
                // dotnet-hosted ComponentHost does not inherit CairoDesktop.exe's
                // manifest. Match LiveTheme before any WPF Application/HWND exists.
                if(transitions)
                {
                    previousDpiContext=DesktopTransitionsScenario.EnterDpiContext();
                    report["awarenessBeforeWpf"]=DesktopTransitionsScenario.DpiAwareness();
                    checks.Add("transition-dispatcher-pmv2-before-wpf");
                }
                app=new System.Windows.Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                app.DispatcherUnhandledException+=(_,e)=>{errors.Add(e.Exception.GetType().Name);e.Handled=true;};
                initialArea=HostedDesktopNative.WorkArea();
                Require(!Directory.Exists(profile.LocalDirectory) && !Directory.Exists(profile.RoamingDirectory), "fresh-profile");
                profile.EnsureDirectories(); profileOwned = true;
                File.WriteAllText(profile.StacksFile, "<ArrayOfString />");
                // Every shipped executable mapping is also represented in the imported menu.
                var mappings = AppNameResolver.ShippedAliases.Executables.ToArray();
                string Entry(string exe) => "<Application><Name>Budget-private-2026.xlsx</Name><Path>C:\\Synthetic\\" + exe + "</Path><Target>C:\\Synthetic\\" + exe + "</Target></Application>";
                string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'>" + Entry("Code.exe") +
                    "</Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'>" +
                    string.Join("", mappings.Select(p => Entry(p.Key))) +
                    "<Application><Name>tab-CANARY</Name><Path>appx:PlanB.Integrated_abc!Draw</Path><Target>PlanB.Integrated_abc!Draw</Target></Application></Category></CategoryList>";
                string importLocal = Path.Combine(output, "import-local"), importRoaming = Path.Combine(output, "import-roaming");
                Directory.CreateDirectory(Path.Combine(importLocal, "Cairo Desktop")); Directory.CreateDirectory(importRoaming);
                File.WriteAllText(Path.Combine(importLocal, "Cairo Desktop", "settings.json"), "{}");
                File.WriteAllText(Path.Combine(importRoaming, "CairoStacksConfig.xml"), "<ArrayOfString />");
                File.WriteAllText(Path.Combine(importRoaming, "CairoAppConfig.xml"), xml);
                var imported = new ApplicationProfile(importLocal, importRoaming);
                Require(imported.ImportUpstream() == 3 && imported.ImportUpstream() == 0, "production-import-and-idempotence");
                foreach (var pair in new[] { (imported.SettingsFile, profile.SettingsFile), (imported.StacksFile, profile.StacksFile),
                    (imported.AppGrabberFile, profile.AppGrabberFile), (imported.AppGrabberFile + ".upstream-backup", profile.AppGrabberFile + ".upstream-backup") })
                    File.Copy(pair.Item1, pair.Item2, true);
                File.Copy(profile.AppGrabberFile, profile.AppGrabberFile + ".bak");
                var preserved = new[] { profile.AppGrabberFile, profile.AppGrabberFile + ".bak", profile.AppGrabberFile + ".upstream-backup", profile.StacksFile, imported.AppGrabberFile, imported.AppGrabberFile + ".upstream-backup" }.ToDictionary(p => p, File.ReadAllBytes);
                if (transitions) PhysicalOwnedProfile.Mark(PhysicalDesktopPolicy.ReadReview(options["physical-review"], options["physical-review-sha256"]));
                var settings = new Settings { Language = "en_US", EnableMenuBar = true, EnableTaskbar = true,
                    EnableDesktop = false, EnableDynamicDesktop = false, EnableSysTray = false, EnableMenuExtraClock = true,
                    EnableMenuExtraVolume = false, EnableMenuExtraSearch = false, EnableMenuExtraActionCenter = false,
                    EnablePlacesMenu = false, EnableMenuBarShadow = false, EnableMenuBarBlur = false,
                    EnableTaskbarThumbnails = false, ShowTaskbarLabels = true, FullWidthTaskBar = true,
                    EnableMenuBarMultiMon = false, EnableTaskbarMultiMon = false, TaskbarGroupingStyle = 1,
                    EnableCairoMenuHotKey = false, EnableWinKey = false, EnableDesktopOverlayHotKey = false };
                SyntheticSettings.Publish(settings);
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                appearance = new AppearanceRuntime(app.Resources, app.Dispatcher, () => manager?.ConfigurationWindows.ToList().ForEach(w => w.InvalidateMeasure()));
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher);
                string config = Path.Combine(profile.RoamingDirectory, "config"); Directory.CreateDirectory(config);
                string desktop = Path.Combine(config, "desktop.toml"), aliases = Path.Combine(config, "aliases.toml");
                File.WriteAllText(desktop, Layout);
                string Aliases(int generation) => "schema=1\n[aliases.aumid]\n'PlanB.Integrated_abc!Draw'='" + (generation % 2 == 0 ? "Draw" : "Sketch") + "'\n";
                File.WriteAllText(aliases, Aliases(0));
                File.WriteAllText(Path.Combine(config, "rules.toml"), "schema=1\n[[rules]]\nmatch.aumid=['PlanB.Integrated_abc!Draw']\ngroup='制作'\npreviews=false\n");
                stored = new AppGrabberService(profile.AppGrabberFile);
                var catalog = DispatchProxy.Create<IAppGrabber, TaskWidgetsScenario.Catalog>(); ((TaskWidgetsScenario.Catalog)(object)catalog).Stored = stored;
                var testCommand = new CountCommand();
                host = new HostBuilder().ConfigureServices((_, services) =>
                {
                    services.AddSingleton(settings); services.AddSingleton<ICairoApplication>(facade);
                    services.AddSingleton<ICairoCommand>(testCommand);
                    services.AddSingleton<ICommandService>(_ => new CommandService(NullLogger<CommandService>.Instance, host)); services.AddSingleton<ISettingsUIService>(new NoSettings());
                    services.AddSingleton<IDesktopManager>(new Desktop()); services.AddSingleton<IApplicationUpdateService>(new SettingsUpdateScenario.CountingUpdater());
                    services.AddSingleton<IAppGrabber>(catalog); services.AddSingleton<ShellManagerService>();
                    services.AddSingleton<WindowManager>(s => new(facade, NullLogger<WindowManager>.Instance, s.GetRequiredService<ShellManagerService>()));
                    services.AddSingleton<IWindowManager>(s => s.GetRequiredService<WindowManager>());
                    services.AddSingleton<AppBarEventService>(); services.AddSingleton<MenuBarWidgetService>(); services.AddSingleton<TaskWidgetRuntime>();
                    services.AddSingleton<WindowMetadataService>(_ => new(new WindowIdentityLookup(), null));
                    services.AddSingleton<DesktopConfigurationService>(s => new(settings, s.GetRequiredService<IWindowManager>(), config));
                    services.AddSingleton<MenuConfigurationIntegration>(s => new(s.GetRequiredService<ICommandService>(), catalog, null, null, s.GetRequiredService<DesktopConfigurationService>()));
                    services.AddSingleton<CairoDesktop.MenuBar.Services.MenuBarWindowService>();
                    services.AddSingleton<CairoDesktop.Taskbar.Services.TaskbarWindowService>(s => new(facade, s.GetRequiredService<AppBarEventService>(), s.GetRequiredService<ShellManagerService>(), s.GetRequiredService<IWindowManager>(), s.GetRequiredService<IDesktopManager>(), catalog, s.GetRequiredService<ICommandService>(), settings, s.GetRequiredService<WindowMetadataService>(), initializeTaskInventory: false, widgets: s.GetRequiredService<TaskWidgetRuntime>()));
                    services.AddSingleton<HorizontalBarWindowService>();
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<CairoDesktop.MenuBar.Services.MenuBarWindowService>());
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<CairoDesktop.Taskbar.Services.TaskbarWindowService>());
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<HorizontalBarWindowService>());
                }).Build();
                shell = host.Services.GetRequiredService<ShellManagerService>(); manager = host.Services.GetRequiredService<WindowManager>();
                layout = host.Services.GetRequiredService<HorizontalBarWindowService>(); coordinator = host.Services.GetRequiredService<DesktopConfigurationService>();
                var metadata = host.Services.GetRequiredService<WindowMetadataService>();
                typeof(WindowMetadataService).GetProperty("OperationObserved", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(metadata, new Action<string>(id =>
                { operationCounts.AddOrUpdate(id, 1, (_, old) => old + 1); if (Environment.CurrentManagedThreadId == uiThread) Interlocked.Increment(ref uiOperations); }));
                var commandService = host.Services.GetRequiredService<ICommandService>(); commandService.Start();
                extension = new(facade, shell, commandService, settings, null, host.Services.GetRequiredService<MenuBarWidgetService>()); extension.Start();
                host.Services.GetRequiredService<MenuConfigurationIntegration>().Bind();
                var inventory = (IList)((ICollectionView)shell.ShellManager.Tasks.GroupedWindows).SourceCollection;
                Require(inventory.Count == 0 && !inventory.IsReadOnly, "isolated-inventory");
                // Two unrelated titles for one exact packaged ID, plus an unavailable HWND.
                foreach (string title in new[] { "Budget-private-2026.xlsx", "tab-CANARY", "classic-one", "classic-two" })
                {
                    var target = new Window { Title = title, ShowInTaskbar = false, Width = 96, Height = 64, WindowStyle = WindowStyle.None };
                    IntPtr handle = new WindowInteropHelper(target).EnsureHandle();
                    if (!title.StartsWith("classic", StringComparison.Ordinal)) TaskbarNamesScenario.SetId(handle, "PlanB.Integrated_abc!Draw");
                    var member = TaskbarNamesScenario.ManagedWindow(handle, title, "制作"); inventory.Add(member); members.Add(member); targets.Add(target);
                }
                var missing = TaskbarNamesScenario.ManagedWindow(IntPtr.Zero, "title-CANARY-L1", "制作"); inventory.Add(missing); members.Add(missing);
                foreach (var service in host.Services.GetServices<IWindowService>()) service.Register();
                manager.InitialSetup(); coordinator.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false;
                var image = new DrawingImage(new GeometryDrawing(Brushes.DodgerBlue, new Pen(Brushes.White, 1), new RectangleGeometry(new Rect(1,1,14,14)))); image.Freeze();
                var icon = new NotifyIcon(shell.ShellManager.NotificationArea, members[0].Handle) { UID = 31, GUID = Guid.NewGuid(), Title = "tab-CANARY", Path = @"C:\Private\Docs\secret.exe", Icon = image };
                var pinned = new ObservableCollection<NotifyIcon> { icon }; var area = shell.ShellManager.NotificationArea;
                area.TrayIcons = new ObservableCollection<NotifyIcon> { icon }; area.PinnedIcons = CollectionViewSource.GetDefaultView(pinned);
                area.UnpinnedIcons = CollectionViewSource.GetDefaultView(new ObservableCollection<NotifyIcon>()); area.AllIcons = CollectionViewSource.GetDefaultView(area.TrayIcons);
                var tray = new SystemTrayIcon { DataContext = icon, Width = 38, Height = 36, IsEnabled = false };
                var traySurface = new Border { Background = Brushes.DimGray, Padding = new Thickness(12), Child = tray };
                trayWindow = new Window { Content = traySurface, Width = 90, Height = 70, Left = 80, Top = 160, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
                TrayApplicationName.SetMetadata(trayWindow, metadata);
                app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        async Task Until(Func<bool> ready, string id, Action invariant = null)
                        { stage = id; var end = DateTime.UtcNow.AddSeconds(15); while (true) { invariant?.Invoke(); if (ready()) break; if (DateTime.UtcNow >= end) { Observe("timeout-" + id); throw new TimeoutException(id); } await Task.Delay(30); } checks.Add(id); }
                        bool ExplorerVisible() { var explorer = HostedDesktopNative.ExplorerTaskbar(); return explorer != IntPtr.Zero && HostedDesktopNative.IsWindowVisible(explorer); }
                        async Task RestoreExplorerForCapture(string phase)
                        {
                            stage = phase + "-restore-explorer"; Observe(stage + "-before");
                            // Layout commits recompute replacement preference. Captures
                            // require Explorer visible under the approved physical contract.
                            shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false;
                            int stable = 0; int[] previous = null;
                            await Until(() => {
                                var current = HostedDesktopNative.WorkArea();
                                bool ready = !shell.ShellManager.ExplorerHelper.HideExplorerTaskbar && ExplorerVisible() && HostedDesktopNative.TaskbarUnoccluded();
                                stable = ready ? (previous?.SequenceEqual(current) == true ? stable + 1 : 1) : 0;
                                previous = current; return stable >= 3;
                            }, phase + "-visible-unoccluded-explorer-settled");
                            Observe(phase + "-explorer-restored");
                        }
                        async Task CaptureOwned(string key, Window owner, FrameworkElement surface, bool popup, string name)
                        {
                            string phase = "capture-" + key;
                            object SurfaceState()
                            {
                                var ownerHandle = new WindowInteropHelper(owner).Handle;
                                var surfaceHandle = (PresentationSource.FromVisual(surface) as HwndSource)?.Handle ?? IntPtr.Zero;
                                return new { surface.IsLoaded, surface.IsVisible, surface.IsMeasureValid, surface.IsArrangeValid, surface.ActualWidth, surface.ActualHeight,
                                    foreground = PhysicalInputFixture.IsForeground(owner), sourcePresent = surfaceHandle != IntPtr.Zero,
                                    sourceOwned = surfaceHandle != IntPtr.Zero && HostedDesktopNative.WindowProcessId(surfaceHandle) == Environment.ProcessId,
                                    sameProviderAsOwner = surfaceHandle == ownerHandle,
                                    nativeOwnerMatchesOwner = surfaceHandle != IntPtr.Zero && GetWindow(surfaceHandle, 4) == ownerHandle };
                            }
                            stage = phase + "-presentation"; Observe(stage);
                            try
                            {
                                await RestoreExplorerForCapture(phase);
                                await ComponentScenario.Present(owner);
                                int stable = 0; double[] previous = null;
                                stage = phase + "-settled-surface";
                                await Until(() => {
                                    double opacity = 1;
                                    for (DependencyObject node = surface; node != null; node = VisualTreeHelper.GetParent(node))
                                        if (node is UIElement element) opacity *= element.Opacity;
                                    bool presented = surface.IsLoaded && surface.IsVisible && surface.IsMeasureValid && surface.IsArrangeValid &&
                                        surface.ActualWidth > 0 && surface.ActualHeight > 0 && double.IsFinite(opacity) && opacity >= 0.999 && PhysicalInputFixture.IsForeground(owner);
                                    double[] current = null;
                                    if (presented)
                                    {
                                        var point = surface.PointToScreen(new Point());
                                        current = new[] { point.X, point.Y, surface.ActualWidth, surface.ActualHeight };
                                    }
                                    stable = presented ? (previous?.SequenceEqual(current) == true ? stable + 1 : 1) : 0;
                                    previous = current; return stable >= 3;
                                }, phase + "-settled-geometry-opacity-and-foreground");
                                stage = phase + "-guarded-physical-copy"; Observe(stage);
                                report[key + "SourceState"] = SurfaceState();
                                // Capture enforces exact provider/owner, hit tests, native
                                // containment and the verified owned opaque backdrop.
                                report[key] = await TaskSurfaceCapture.Capture(owner, surface, popup, output, name, options);
                                capturedSurfaces.Add(key); Observe(phase + "-passed");
                            }
                            catch (Exception error) when (error is ProgramsRecoveryScenario.CaptureFailure or TimeoutException)
                            {
                                captureFailures.Add(new { stage, type = error.GetType().FullName, sourceState = SurfaceState(), evidence = ProgramsRecoveryScenario.CaptureFailure.PublicEvidence(error), detail = ComponentFailure.Describe(error) });
                                Observe(phase + "-failed");
                                // A failed guard never captures pixels. Capture's finally
                                // destroys any owned backdrop before another surface runs.
                                // The caller must close/restore this surface independently.
                            }
                        }
                        await Until(() => layout.Windows.Count == 1, "startup-explicit-layout");
                        var bar = (HorizontalBarWindow)layout.Windows.Single();
                        var tasks = host.Services.GetRequiredService<CairoDesktop.Taskbar.Services.TaskbarWindowService>();
                        await Until(() => tasks.PresentationNames?.GetName(members[0])?.Name.Label == "Draw", "startup-shared-generation");
                        await tasks.PresentationNames.WhenIdle.WaitAsync(TimeSpan.FromSeconds(15));
                        await ComponentScenario.Present(bar);
                        var handle = bar.Handle; var runtime = host.Services.GetRequiredService<TaskWidgetRuntime>();
                        var presentation = typeof(HorizontalBarWindow).GetField("task", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(bar);
                        var taskView = (TaskbarWidgets)presentation.GetType().GetField("view", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(presentation);
                        var input = new List<object>(); await PhysicalInputFixture.Acquire(bar, checks, input); report["input"] = input;
                        var widgetRoots = runtime.Views(taskView.BarId).ToArray();
                        var initialClock = Descendants<Clock>(bar.Surface).Single();
                        var nameOwner = tasks.PresentationNames;
                        var previousButtons = Descendants<TaskButton>(bar.Surface).ToArray();
                        var reloadStatus = (DesktopConfigurationStatus)typeof(DesktopConfigurationService).GetField("status", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(coordinator);
                        int initialTaskRows = previousButtons.Length;
                        observe = () => new {
                            process = Environment.ProcessId, stage, diagnostic = coordinator.Diagnostic, coordinator.StatusText, reloadStatus.Deferred,
                            requestedDesktopSha256 = File.Exists(desktop) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(desktop))) : null,
                            appearanceOverlay = appearance?.Overlay == null ? 0 : RuntimeHelpers.GetHashCode(appearance.Overlay),
                            appearance = AppearanceConfigurationState.Current,
                            contentIdentity = BarConfigurationState.Current?.ContentIdentity,
                            windows = manager.ConfigurationWindows.Select(w => new { handle = w.Handle.ToInt64(), mode = (int)w.AppBarMode, edge = (int)w.AppBarEdge, w.IsVisible }).ToArray(),
                            normalHandles = shell.ShellManager.AppBarManager.AppBars.Select(w => w.Handle.ToInt64()).ToArray(),
                            autoHideHandles = shell.ShellManager.AppBarManager.AutoHideBars.Select(w => w.Handle.ToInt64()).ToArray(),
                            overlapHandles = shell.ShellManager.AppBarManager.OverlappingBars.Select(w => w.Handle.ToInt64()).ToArray(),
                            geometryTargets = runtime.Geometry.TargetCount, geometryClaims = runtime.Geometry.ClaimCount,
                            handlers = members.Select(TaskWidgetsScenario.BoundsSubscriberCount).ToArray(),
                            widgetRootIds = runtime.Views(taskView.BarId).Select(RuntimeHelpers.GetHashCode).ToArray(),
                            menuWidgetCount = host.Services.GetRequiredService<MenuBarWidgetService>().TrackedViewCount,
                            nameOwner = tasks.PresentationNames == null ? 0 : RuntimeHelpers.GetHashCode(tasks.PresentationNames),
                            resources = new { tasks.PresentationResources.Users, tasks.PresentationResources.Holds, tasks.PresentationResources.NamesLive, tasks.PresentationResources.TimerLive },
                            rowIds = Descendants<TaskButton>(bar.Surface).Select(RuntimeHelpers.GetHashCode).ToArray(),
                            taskPopup = new { taskView.Popup.IsOpen, taskView.PopupList.IsLoaded, rows = taskView.PopupList.Items.Count },
                            focusedType = Keyboard.FocusedElement?.GetType().Name,
                            previousRowsLoaded = previousButtons.Select(b => b.IsLoaded).ToArray(),
                            taskLabels = members.Select(m => tasks.PresentationNames?.GetName(m)?.Name.Label).ToArray(),
                            trayLabel = TrayApplicationName.GetName(tray), commands = testCommand.Executions,
                            metadata = operationCounts.ToDictionary(p => p.Key, p => p.Value), uiMetadata = uiOperations,
                            workArea = HostedDesktopNative.WorkArea(), explorerHidden = shell.ShellManager.ExplorerHelper.HideExplorerTaskbar,
                            explorerVisible = ExplorerVisible(), explorerUnoccluded = HostedDesktopNative.TaskbarUnoccluded(),
                            liveTrayHandleAbsent = shell.ShellManager.NotificationArea.Handle == IntPtr.Zero,
                            dispatcherShuttingDown = app.Dispatcher.HasShutdownStarted };
                        Observe("initial-widget-owners");
                        if (transitions)
                        {
                            await DesktopTransitionsScenario.Run(options, app, host, settings, shell, manager, coordinator, layout, members, preserved, config, report, checks);
                            report["status"] = "passed";
                            return;
                        }
                        var baselineHandlers = members.Select(TaskWidgetsScenario.BoundsSubscriberCount).ToArray();
                        int expectedTargets = runtime.Geometry.TargetCount, expectedClaims = runtime.Geometry.ClaimCount;
                        Require(expectedTargets > 0 && expectedClaims > 0 && baselineHandlers.Any(c => c > 0), "live-native-task-ownership");
                        Require(mappings.Length == 9 && mappings.All(pair => stored.CategoryList.FlatList.Any(item => item.Target.EndsWith("\\" + pair.Key, StringComparison.OrdinalIgnoreCase) && item.DisplayName == pair.Value)), "all-nine-imported-display-names");
                        trayWindow.Show(); await ComponentScenario.Present(trayWindow);
                        await Until(() => TrayApplicationName.GetName(tray) == "Draw", "tray-native-identity-shared-generation");
                        trayWindow.Hide();
                        report["coldMetadata"] = operationCounts.ToDictionary(p => p.Key, p => p.Value);
                        async Task Privacy(string name, bool save, string expectedLabel)
                        {
                            var uia = await ProgramsRecoveryScenario.Uia(bar);
                            var projections = uia.SelectMany(row => new[] { row.Name, row.Help }).Concat(Descendants<TextBlock>(bar.Surface).Select(t => t.Text)).Concat(Descendants<FrameworkElement>(bar.Surface).Select(e => e.ToolTip as string)).Where(t => t != null).ToArray();
                            Require(AppNamePrivacyFixtures.FindLeaks(projections).Count == 0 && !projections.Any(t => t.Contains("classic-one", StringComparison.OrdinalIgnoreCase) || t.Contains("classic-two", StringComparison.OrdinalIgnoreCase)), name + "-privacy");
                            var expectedRows = members.Take(2).Select(m => TaskNameBinding.Describe(m, tasks.PresentationNames, false).Accessible).ToArray();
                            string staleLabel = expectedLabel == "Draw" ? "Sketch" : "Draw";
                            Require(members.Take(2).All(m => tasks.PresentationNames.GetName(m).Name.Label == expectedLabel) &&
                                expectedRows.All(label => uia.Any(row => row.Name == label && !row.Offscreen)), name + "-current-generation-visible-uia");
                            Require(!projections.Any(t => t.Equals(staleLabel, StringComparison.Ordinal) || t.StartsWith(staleLabel + " ", StringComparison.Ordinal)), name + "-no-stale-generation-label");
                            if (save) File.WriteAllText(Path.Combine(output, name + ".uia.json"), JsonSerializer.Serialize(uia));
                        }
                        var positive = new TextBlock { Text = "Budget-private-2026.xlsx tab-CANARY classic-one classic-two" };
                        var positiveWindow = new Window { Content = positive, Width = 350, Height = 80, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
                        positiveWindow.Show(); await ComponentScenario.Present(positiveWindow);
                        Require(AppNamePrivacyFixtures.FindLeaks((await ProgramsRecoveryScenario.Uia(positiveWindow)).Select(r => r.Name)).Count > 0, "uia-positive-control");
                        var positiveUia = await ProgramsRecoveryScenario.Uia(positiveWindow);
                        Require(new[] { "classic-one", "classic-two" }.All(title => positiveUia.Any(r => r.Name.Contains(title, StringComparison.Ordinal))), "classic-title-uia-positive-control");
                        positiveWindow.Close();
                        await Privacy("initial", true, "Draw");
                        long privateStart; using (var process = Process.GetCurrentProcess()) { process.Refresh(); privateStart = process.PrivateMemorySize64; }
                        var latency = new List<double>(); var memory = new List<long>();
                        for (int generation = 1; generation <= 50; generation++)
                        {
                            stage = "generation-" + generation;
                            string text = Layout + "# generation " + generation + "\n";
                            File.WriteAllText(desktop, text); File.WriteAllText(aliases, Aliases(generation));
                            await coordinator.ReloadAsync();
                            string expected = generation % 2 == 0 ? "Draw" : "Sketch";
                            await Until(() => coordinator.Diagnostic == null && tasks.PresentationNames.GetName(members[0]).Name.Label == expected && tasks.PresentationNames.GetName(members[1]).Name.Label == expected, "generation-visible-" + generation);
                            await ComponentScenario.Present(bar);
                            var currentButtons = Descendants<TaskButton>(bar.Surface).ToArray();
                            ownershipSamples.Add(new { generation, at = DateTime.UtcNow.ToString("o"), expectedLabel = expected, state = observe(),
                                replacedRowIds = previousButtons.Except(currentButtons).Select(RuntimeHelpers.GetHashCode).ToArray(),
                                retainedRowIds = previousButtons.Intersect(currentButtons).Select(RuntimeHelpers.GetHashCode).ToArray() });
                            Require(BarConfigurationState.Current.ContentIdentity == Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))) &&
                                layout.Windows.Count == 1 && bar.Handle == handle && Environment.ProcessId == HostedDesktopNative.WindowProcessId(handle), "coherent-generation-" + generation);
                            Require(shell.ShellManager.AppBarManager.AppBars.Count == 1 && shell.ShellManager.AppBarManager.AutoHideBars.Count == 0 && shell.ShellManager.AppBarManager.OverlappingBars.Count == 0 &&
                                runtime.Geometry.TargetCount == expectedTargets && runtime.Geometry.ClaimCount == expectedClaims && members.Select(TaskWidgetsScenario.BoundsSubscriberCount).SequenceEqual(baselineHandlers), "bounded-registrations-" + generation);
                            Require(widgetRoots.SequenceEqual(runtime.Views(taskView.BarId)) && ReferenceEquals(nameOwner, tasks.PresentationNames) &&
                                ReferenceEquals(initialClock, Descendants<Clock>(bar.Surface).Single()), "retained-widget-owners-" + generation);
                            Require(currentButtons.Length == initialTaskRows && currentButtons.Length <= members.Count &&
                                previousButtons.Except(currentButtons).All(b => !b.IsLoaded), "bounded-regenerated-item-containers-" + generation);
                            previousButtons = currentButtons;
                            Require(TrayApplicationName.GetName(tray) == expected, "tray-generation-" + generation);
                            Require(commandService.InvokeCommand("fixture.count") && testCommand.Executions == generation, "one-command-dispatch-" + generation);
                            await Privacy("generation-" + generation, false, expected);
                            var watch = Stopwatch.StartNew(); await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input); latency.Add(watch.Elapsed.TotalMilliseconds);
                            if (generation % 10 == 0) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
                            using var process = Process.GetCurrentProcess(); process.Refresh(); memory.Add(process.PrivateMemorySize64);
                            samples.Add(new { generation, process = process.Id, privateBytes = process.PrivateMemorySize64, managedBytes = GC.GetTotalMemory(false),
                                dispatcherMs = latency[^1], geometryTargets = runtime.Geometry.TargetCount, geometryClaims = runtime.Geometry.ClaimCount,
                                handlers = members.Select(TaskWidgetsScenario.BoundsSubscriberCount).ToArray(), widgetRoots = widgetRoots.Length, itemContainers = currentButtons.Length,
                                metadata = operationCounts.ToDictionary(p => p.Key, p => p.Value), label = expected });
                        }
                        report["reloads"] = samples; report["privateBytesAtStart"] = privateStart;
                        report["warmMetadata"] = operationCounts.ToDictionary(p => p.Key, p => p.Value);
                        Require(uiOperations == 0 && operationCounts.GetValueOrDefault("metadata-read") > 0, "measured-worker-metadata-only");
                        Require(memory[^1] - memory[9] < 64L * 1024 * 1024, "bounded-post-warmup-private-memory");
                        Require(latency.Max() < 2000, "dispatcher-input-maximum-below-two-seconds");
                        // Invalid input is retained exactly; repaired input updates the same owner.
                        string GoodIdentity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Layout)));
                        var reloadReceipts = new List<object>(); report["reloadReceipts"] = reloadReceipts;
                        async Task RequestReload(string phase)
                        {
                            var result = await coordinator.ReloadRequestedAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15));
                            reloadReceipts.Add(new { phase, at = DateTime.UtcNow.ToString("o"), result });
                            Observe(phase + "-request-returned");
                        }
                        bool AtKnownGood() => bar.Handle == handle && layout.Windows.Count == 1 &&
                            BarConfigurationState.Current?.ContentIdentity == GoodIdentity && widgetRoots.SequenceEqual(runtime.Views(taskView.BarId)) &&
                            runtime.Geometry.TargetCount == expectedTargets && runtime.Geometry.ClaimCount == expectedClaims &&
                            members.Select(TaskWidgetsScenario.BoundsSubscriberCount).SequenceEqual(baselineHandlers);
                        Observe("before-invalid-save");
                        File.WriteAllText(desktop, "schema=1\n[[bar]]\nsize='bad'\n"); byte[] invalid = File.ReadAllBytes(desktop);
                        await RequestReload("invalid-save");
                        await Until(() => coordinator.Diagnostic?.Code == "invalid-or-duplicate-bar-id", "invalid-save-diagnostic-observed");
                        Require(coordinator.Diagnostic != null && File.ReadAllBytes(desktop).SequenceEqual(invalid) && bar.Handle == handle, "invalid-save-retains-owner-and-bytes");
                        Observe("invalid-save-retained");
                        File.WriteAllText(desktop, Layout); await RequestReload("repaired-save");
                        await Until(() => coordinator.Diagnostic == null && !reloadStatus.Deferred && AtKnownGood(), "repaired-save");
                        Observe("repaired-save");
                        var navigation = Descendants<MenuItem>(bar.Surface).First(item => item.Parent is Menu);
                        Require(navigation.Focus(), "keyboard-focus-navigation-root");
                        navigation.IsSubmenuOpen = true; await ComponentScenario.Present(bar);
                        File.WriteAllText(aliases, Aliases(51)); var deferred = coordinator.ReloadAsync();
                        await Until(() => reloadStatus.Deferred && bar.IsConfigurationPopupOpen, "coordinator-observed-open-popup-deferral", () => Require(tasks.PresentationNames.GetName(members[0]).Name.Label == "Draw", "popup-wait-retains-label"));
                        Require(tasks.PresentationNames.GetName(members[0]).Name.Label == "Draw", "open-popup-defers-generation");
                        Observe("popup-deferral");
                        navigation.IsSubmenuOpen = false; await deferred.WaitAsync(TimeSpan.FromSeconds(15));
                        await Until(() => tasks.PresentationNames.GetName(members[0]).Name.Label == "Sketch" && coordinator.Diagnostic == null && !reloadStatus.Deferred, "popup-close-publishes-latest");
                        Observe("popup-published");
                        var knownAppearance = appearance.Overlay;
                        string invalidTheme = Layout.Replace("schema=1\n", "schema=1\nappearance.font_size=99\n");
                        File.WriteAllText(desktop, invalidTheme); byte[] invalidThemeBytes = File.ReadAllBytes(desktop);
                        await RequestReload("invalid-theme");
                        await Until(() => coordinator.Diagnostic is { File: "desktop.toml", Key: "appearance.font_size", Code: "invalid-appearance-value", Line: 2 }, "invalid-theme-diagnostic-observed",
                            () => Require(ReferenceEquals(knownAppearance, appearance.Overlay) && AtKnownGood() && File.ReadAllBytes(desktop).SequenceEqual(invalidThemeBytes), "invalid-theme-wait-retains-generation-and-resources"));
                        Require(coordinator.Diagnostic != null && ReferenceEquals(knownAppearance, appearance.Overlay), "invalid-theme-keeps-resources");
                        Observe("invalid-theme-retained");
                        File.WriteAllText(desktop, Layout); await RequestReload("theme-repaired");
                        await Until(() => coordinator.Diagnostic == null && !reloadStatus.Deferred && AtKnownGood(), "theme-repair-observed");
                        int widgetFaults = 0;
                        layout.Checkpoint = point => { if (point == "prepared-failing") { widgetFaults++; throw new InvalidOperationException("synthetic widget mount failure"); } };
                        try
                        {
                            File.WriteAllText(desktop, Layout + "[[bar]]\nid='failing'\nleft=['show-desktop']\n"); await RequestReload("widget-mount-fault");
                            await Until(() => widgetFaults > 0 && coordinator.Diagnostic?.Code == "configuration-apply-failed" && AtKnownGood(), "widget-compensation-diagnostic-and-generation-observed");
                            Require(widgetFaults > 0 && coordinator.Diagnostic != null && layout.Windows.Count == 1 && bar.Handle == handle, "widget-mount-failure-compensates-live-owner");
                            Observe("widget-mount-compensated");
                        }
                        finally { layout.Checkpoint = _ => { }; report["widgetFaultAttempts"] = widgetFaults; }
                        File.WriteAllText(desktop, Layout); await RequestReload("widget-repaired");
                        await Until(() => coordinator.Diagnostic == null && !reloadStatus.Deferred && AtKnownGood(), "widget-repair-observed");
                        await RestoreExplorerForCapture("final-layout-compensation");
                        Require(preserved.All(p => File.ReadAllBytes(p.Key).SequenceEqual(p.Value)) && stored.QuickLaunch.Count == 1 && stored.CategoryList.FlatList.Count == mappings.Length + 1, "imported-menu-pins-and-backups-preserved");
                        Require(tasks.PresentationNames.ResolveRules(members[0]).Previews.Value == false && !settings.EnableTaskbarThumbnails, "rule-and-global-preview-suppression");
                        // Open the production task-list popup through its actual button.
                        Observe("before-native-task-list");
                        stage = "transition-open-native-task-list";
                        await PhysicalInputFixture.Acquire(bar, checks, input);
                        Require(taskView.ListButton.Focus(), "list-button-keyboard-focus");
                        Require(PhysicalInputFixture.IsForeground(bar) && taskView.ListButton.IsKeyboardFocused && new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 13 }.All(k => (GetAsyncKeyState(k) & 0x8000) == 0), "owned-keyboard-input-ready");
                        try { keybd_event(13, 0, 0, UIntPtr.Zero); }
                        finally { keybd_event(13, 0, 2, UIntPtr.Zero); }
                        await Until(() => taskView.Popup.IsOpen && taskView.PopupList.IsLoaded, "actual-task-list-open");
                        var popupButton = Descendants<TaskButton>(taskView.PopupList).First(b => b.IsVisible);
                        Require(((Button)popupButton.FindName("btn")).Focus(), "popup-row-keyboard-focus");
                        await ComponentScenario.Present(bar);
                        var popupHandle = ((HwndSource)PresentationSource.FromVisual(taskView.Popup.Child)).Handle;
                        var popupUia = await Task.Run(() => {
                            var root = AutomationElement.FromHandle(popupHandle); var result = new List<ProgramsRecoveryScenario.UiaValue>();
                            foreach (AutomationElement element in root.FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition))
                            { var row = element.Current; if (row.ProcessId != Environment.ProcessId) throw new InvalidOperationException("foreign-popup-provider"); result.Add(new(row.Name, row.HelpText, row.AutomationId, row.ControlType.ProgrammaticName, row.IsEnabled, row.IsOffscreen, row.HasKeyboardFocus)); }
                            return result;
                        }).WaitAsync(TimeSpan.FromSeconds(15));
                        Require(AppNamePrivacyFixtures.FindLeaks(popupUia.Select(r => r.Name + " " + r.Help)).Count == 0 && popupUia.Any(r => r.Name.Contains("Sketch") && !r.Offscreen) && popupUia.Any(r => r.Focused && !r.Offscreen), "list-popup-safe-labels-and-focus");
                        Observe("task-list-uia-verified");
                        File.WriteAllText(Path.Combine(output, "desktop-integrated-list-" + scale + ".uia.json"), JsonSerializer.Serialize(popupUia));
                        await CaptureOwned("listCapture", bar, (FrameworkElement)taskView.Popup.Child, true, "desktop-integrated-list-" + scale + ".png");
                        stage = "transition-close-native-task-list";
                        taskView.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                        await Until(() => !taskView.Popup.IsOpen && !HostedDesktopNative.IsWindowVisible(popupHandle), "actual-list-closed");
                        stage = "transition-grouped-task-captions";
                        settings.TaskbarGroupingStyle = 2; await ComponentScenario.Present(bar);
                        var grouped = Descendants<TaskButton>(taskView.Windows).First(b => b.IsVisible && b.WindowGroup?.Count > 1);
                        await PhysicalInputFixture.Acquire(bar, checks, input);
                        Require(grouped.DispatchInput(TaskGesture.KeyboardActivate), "group-keyboard-caption-dispatch");
                        await Until(() => grouped.ThumbWindow?.IsVisible == true, "group-caption-popup-visible");
                        Require(!grouped.ThumbWindow.ShowThumbnails && ReferenceEquals(grouped.ThumbWindow.Owner, bar), "group-caption-suppresses-pixels-with-actual-owner");
                        var captionUia = await ProgramsRecoveryScenario.Uia(grouped.ThumbWindow);
                        Require(AppNamePrivacyFixtures.FindLeaks(captionUia.Select(r => r.Name + " " + r.Help)).Count == 0 && captionUia.Any(r => r.Name.Contains("Sketch")), "group-caption-uia-safe-positive-name");
                        Observe("group-caption-uia-verified");
                        File.WriteAllText(Path.Combine(output, "desktop-integrated-caption-" + scale + ".uia.json"), JsonSerializer.Serialize(captionUia));
                        stage = "transition-close-grouped-captions";
                        var captionHandle = new WindowInteropHelper(grouped.ThumbWindow).Handle;
                        grouped.ThumbWindow.Close(); grouped.ThumbWindow = null; settings.TaskbarGroupingStyle = 1;
                        await Until(() => !HostedDesktopNative.IsWindowVisible(captionHandle), "caption-native-window-closed-before-bar-capture");
                        await PhysicalInputFixture.Acquire(bar, checks, input);
                        Require(taskView.ListButton.Focus(), "bar-capture-native-focus");
                        await ComponentScenario.Present(bar);
                        await Privacy("desktop-integrated-" + scale, true, "Sketch");
                        await CaptureOwned("capture", bar, bar.Surface, false, "desktop-integrated-" + scale + ".png");
                        Observe("bar-captured");
                        stage = "transition-show-synthetic-tray";
                        trayWindow.Show(); await PhysicalInputFixture.Acquire(trayWindow, checks, input); await ComponentScenario.Present(trayWindow);
                        var trayUia = await ProgramsRecoveryScenario.Uia(trayWindow);
                        Require(AppNamePrivacyFixtures.FindLeaks(trayUia.Select(r => r.Name + " " + r.Help)).Count == 0 && TrayApplicationName.GetName(tray) == "Sketch", "tray-visual-tooltip-and-uia-safe");
                        File.WriteAllText(Path.Combine(output, "desktop-integrated-tray-" + scale + ".uia.json"), JsonSerializer.Serialize(trayUia));
                        await CaptureOwned("trayCapture", trayWindow, traySurface, false, "desktop-integrated-tray-" + scale + ".png");
                        Observe("tray-captured");
                        stage = "transition-hide-tray-show-settings"; trayWindow.Hide();
                        // Do not enable a live notification widget when enabling the
                        // actual Settings panel. Retire extras first, then supply a
                        // existing lazy owner with only this synthetic notification.
                        Require(shell.ShellManager.NotificationArea.Handle == IntPtr.Zero, "main-notification-owner-never-started");
                        stage = "transition-stop-extras-before-settings";
                        extension.Stop(); extension = null;
                        stage = "transition-enable-synthetic-settings-panel";
                        settings.EnableSysTray = true;
                        stage = "transition-reuse-existing-synthetic-tray-owner";
                        var settingsArea = shell.ShellManager.NotificationArea;
                        var settingsIcon = icon;
                        Require(ReferenceEquals(settingsArea, area) && settingsIcon.UID == 31 && settingsArea.TrayIcons.Count == 1 && ReferenceEquals(settingsArea.TrayIcons[0], settingsIcon) &&
                            settingsArea.PinnedIcons.Cast<NotifyIcon>().SequenceEqual(new[] { settingsIcon }), "settings-reuses-exact-synthetic-owner-icon-and-pin");
                        stage = "transition-mark-existing-icon-pinned";
                        typeof(NotifyIcon).GetField("_isPinned", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(settingsIcon, true);
                        Require(settingsArea.Handle == IntPtr.Zero && shell.ShellManager.NotificationArea.Handle == IntPtr.Zero, "isolated-synthetic-settings-tray-no-native-registration");
                        stage = "transition-construct-settings-ui-service";
                        var ui = new SettingsUIService(null, catalog, new SettingsUpdateScenario.CountingUpdater(), shell, new SettingsUpdateScenario.Theme(), null, settings, metadata, coordinator);
                        stage = "transition-show-settings-ui";
                        ui.Show(); settingsWindow = app.Windows.Cast<Window>().Single(w => w is CairoDesktop.SettingsUI);
                        stage = "transition-select-enabled-tray-tab";
                        var panel = (FrameworkElement)settingsWindow.FindName("pnlTraySettings"); DependencyObject ancestor = panel;
                        while (ancestor is not TabItem && ancestor != null) ancestor = LogicalTreeHelper.GetParent(ancestor) ?? VisualTreeHelper.GetParent(ancestor);
                        ((TabItem)ancestor).IsSelected = true; panel.BringIntoView(); await ComponentScenario.Present(settingsWindow);
                        stage = "transition-fit-settings-content";
                        await RestoreExplorerForCapture("settings-before-fit");
                        report["settingsGeometry"] = await TraySettingsNamesScenario.FitSettingsWindow(settingsWindow);
                        stage = "transition-settings-native-focus";
                        await PhysicalInputFixture.Acquire(settingsWindow, checks, input);
                        var focus = (RadioButton)settingsWindow.FindName("radTrayMode0"); settingsWindow.Activate();
                        Require(panel.IsVisible && panel.IsEnabled && focus.IsVisible && focus.IsEnabled, "enabled-visible-settings-tray-panel");
                        Require(focus.Focus() && focus.IsKeyboardFocused, "settings-keyboard-focus");
                        Require(focus.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) && settingsWindow.IsKeyboardFocusWithin, "settings-keyboard-navigation");
                        Require(focus.Focus(), "settings-keyboard-focus-restored"); await ComponentScenario.Present(settingsWindow);
                        stage = "transition-scroll-current-pinned-row-into-viewport";
                        var pinnedList = (ItemsControl)settingsWindow.FindName("PinnedIcons");
                        AutomationProperties.SetAutomationId(pinnedList, "integrated-settings-pinned");
                        await Until(() => Descendants<TrayApplicationIcon>(pinnedList).Count(row => ReferenceEquals(row.DataContext, settingsIcon) && TrayApplicationName.GetName(row) == "Sketch") == 1,
                            "settings-current-pinned-row-realized");
                        var settingsRow = Descendants<TrayApplicationIcon>(pinnedList).Single(row => ReferenceEquals(row.DataContext, settingsIcon));
                        var pinnedGroup = (Panel)VisualTreeHelper.GetParent(pinnedList);
                        var pinnedHeading = pinnedGroup.Children.OfType<TextBlock>().Single();
                        var viewport = VisualAncestor<ScrollContentPresenter>(settingsRow);
                        var scroll = VisualAncestor<ScrollViewer>(settingsRow);
                        Require(viewport != null && scroll != null, "settings-real-scroll-viewport-found");
                        pinnedGroup.BringIntoView(); await ComponentScenario.Present(settingsWindow);
                        double[] ScreenBounds(FrameworkElement element)
                        {
                            var top = element.PointToScreen(new Point()); var bottom = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
                            return new[] { top.X, top.Y, bottom.X, bottom.Y };
                        }
                        bool InsideCapture(FrameworkElement element)
                        {
                            var content = ScreenBounds((FrameworkElement)settingsWindow.Content); var bounds = ScreenBounds(element);
                            return bounds[0] >= Math.Ceiling(content[0]) && bounds[1] >= Math.Ceiling(content[1]) &&
                                bounds[2] <= Math.Floor(content[2]) && bounds[3] <= Math.Floor(content[3]);
                        }
                        object SettingsViewportState() => new {
                            rowScreen = ScreenBounds(settingsRow), headingScreen = ScreenBounds(pinnedHeading), focusScreen = ScreenBounds(focus),
                            viewportScreen = ScreenBounds(viewport), captureContentScreen = ScreenBounds((FrameworkElement)settingsWindow.Content),
                            scroll.HorizontalOffset, scroll.VerticalOffset,
                            rowInViewport = InsideViewport(settingsRow, viewport), headingInViewport = InsideViewport(pinnedHeading, viewport), focusInViewport = InsideViewport(focus, viewport),
                            rowInCapture = InsideCapture(settingsRow), headingInCapture = InsideCapture(pinnedHeading),
                            focusRetained = focus.IsKeyboardFocused, currentLabel = TrayApplicationName.GetName(settingsRow) };
                        report["settingsViewport-before-capture"] = SettingsViewportState();
                        Require(InsideViewport(settingsRow, viewport) && InsideViewport(pinnedHeading, viewport) && InsideCapture(settingsRow) && InsideCapture(pinnedHeading), "settings-row-and-heading-inside-viewport-and-crop");
                        Require(focus.IsKeyboardFocused && InsideViewport(focus, viewport) && InsideCapture(focus), "settings-retained-focus-inside-visible-viewport");
                        var pinnedUia = await ProgramsRecoveryScenario.Uia(settingsWindow, "integrated-settings-pinned", true);
                        Require(pinnedUia.Count(row => row.Type == "ControlType.Custom" && row.Name == "Sketch" && !row.Offscreen) == 1 &&
                            AppNamePrivacyFixtures.FindLeaks(pinnedUia.Select(row => row.Name + " " + row.Help)).Count == 0, "settings-visible-scoped-pinned-uia-row");
                        File.WriteAllText(Path.Combine(output, "desktop-integrated-settings-pinned-" + scale + ".uia.json"), JsonSerializer.Serialize(pinnedUia));
                        var settingsUia = await ProgramsRecoveryScenario.Uia(settingsWindow);
                        Require(AppNamePrivacyFixtures.FindLeaks(settingsUia.Select(r => r.Name + " " + r.Help)).Count == 0 && settingsUia.Any(r => r.Name.Contains("Sketch")), "settings-current-generation-uia-safe");
                        File.WriteAllText(Path.Combine(output, "desktop-integrated-settings-" + scale + ".uia.json"), JsonSerializer.Serialize(settingsUia));
                        report["settingsCaptureScope"] = "Actual WPF Settings content inside its native window; native nonclient chrome outside crop. Shared metadata/coordinator with isolated synthetic tray owner; no notification ingestion.";
                        await CaptureOwned("settingsCapture", settingsWindow, (FrameworkElement)settingsWindow.Content, false, "desktop-integrated-settings-" + scale + ".png");
                        report["settingsViewport-after-capture"] = SettingsViewportState();
                        Require(InsideViewport(settingsRow, viewport) && InsideViewport(pinnedHeading, viewport) && InsideCapture(settingsRow) && InsideCapture(pinnedHeading) &&
                            focus.IsKeyboardFocused && InsideViewport(focus, viewport), "settings-capture-retains-visible-row-heading-and-focus");
                        Require(settingsArea.Handle == IntPtr.Zero && shell.ShellManager.NotificationArea.Handle == IntPtr.Zero && settingsArea.TrayIcons.Count == 1 && ReferenceEquals(settingsArea.TrayIcons[0], settingsIcon), "settings-tray-remains-owned-synthetic-only");
                        Observe("settings-captured");
                        settingsWindow.Close(); settingsWindow = null;
                        report["commands"] = testCommand.Executions;
                        Require(testCommand.Executions == 50 && !commandService.InvokeCommand("unregistered.system-action"), "only-reviewed-command-dispatch");
                        Require(errors.Count == 0, "no-hidden-dispatcher-faults");
                        report["status"] = captureFailures.Count == 0 && capturedSurfaces.Count == 4 ? "passed" : "failed";
                    }
                    catch (Exception error) { Observe("scenario-exception-before-cleanup"); report["captureFailure"] = ProgramsRecoveryScenario.CaptureFailure.PublicEvidence(error); report["failure"] = Failure(error); }
                    finally
                    {
                        try
                        {
                        try { await coordinator.StopAsync(CancellationToken.None); } catch (Exception error) { RecordCleanup("coordinator-stop", error); }
                        foreach (var window in manager.ConfigurationWindows.ToArray()) Cleanup("native-close", () => { window.AllowClose = true; window.Close(); });
                        foreach (var target in targets) Cleanup("target-close", target.Close);
                        Cleanup("settings-close", () => settingsWindow?.Close()); Cleanup("tray-close", () => trayWindow?.Close());
                        Cleanup("explorer-restore", () => shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false);
                        var end = DateTime.UtcNow.AddSeconds(10);
                        while (!HostedDesktopNative.WorkArea().SequenceEqual(initialArea) && DateTime.UtcNow < end) await Task.Delay(50);
                        var resources = host.Services.GetRequiredService<TaskWidgetRuntime>();
                        if(transitions)report["transitionNativeCleanup"]=new{initialArea,currentArea=HostedDesktopNative.WorkArea(),explorerDpi=HostedDesktopNative.GetDpiForWindow(HostedDesktopNative.ExplorerTaskbar()),targetDpi=options["expected-dpi"],normal=shell.ShellManager.AppBarManager.AppBars.Count,autoHide=shell.ShellManager.AppBarManager.AutoHideBars.Count,overlap=shell.ShellManager.AppBarManager.OverlappingBars.Count,resources.Geometry.TargetCount,resources.Geometry.ClaimCount,handlers=members.Select(TaskWidgetsScenario.BoundsSubscriberCount).ToArray()};
                        if (!HostedDesktopNative.WorkArea().SequenceEqual(initialArea) || shell.ShellManager.AppBarManager.AppBars.Count != 0 ||
                            shell.ShellManager.AppBarManager.AutoHideBars.Count != 0 || shell.ShellManager.AppBarManager.OverlappingBars.Count != 0 ||
                            resources.Geometry.TargetCount != 0 || resources.Geometry.ClaimCount != 0 || members.Any(m => TaskWidgetsScenario.BoundsSubscriberCount(m) != 0)) cleanup.Add("native-resource-or-workarea-restore");
                        transitionNativeStopped=shell.ShellManager.AppBarManager.AppBars.Count==0 && shell.ShellManager.AppBarManager.AutoHideBars.Count==0 && shell.ShellManager.AppBarManager.OverlappingBars.Count==0 && resources.Geometry.TargetCount==0 && resources.Geometry.ClaimCount==0 && members.All(m=>TaskWidgetsScenario.BoundsSubscriberCount(m)==0);
                        Observe("native-cleanup-before-service-disposal");
                        }
                        catch (Exception error) { RecordCleanup("native-cleanup", error); }
                        finally
                        {
                        Cleanup("appearance-dispose-before-shutdown", () => { appearance?.Dispose(); appearance = null; });
                        Cleanup("extension-stop-before-shutdown", () => { extension?.Stop(); extension = null; });
                        // Dispose dispatcher-affine services while their dispatcher/resources
                        // are still alive. One failed cleanup must not skip the next owner.
                        Cleanup("host-dispose-before-shutdown", () => { host?.Dispose(); host = null; });
                        Cleanup("catalog-dispose-before-shutdown", () => { stored?.Dispose(); stored = null; });
                        observe = () => null;
                        app.Shutdown();
                        }
                    }
                });
                app.Run();
            }
            catch (Exception error) { report["captureFailure"] = ProgramsRecoveryScenario.CaptureFailure.PublicEvidence(error); report["failure"] = Failure(error); }
            finally
            {
                foreach (string input in new[] { "import-local", "import-roaming" })
                    Cleanup("owned-" + input + "-cleanup", () => { string path = Path.Combine(output, input); if (Directory.Exists(path)) Directory.Delete(path, true); });
                Cleanup("appearance-dispose-fallback", () => appearance?.Dispose());
                Cleanup("extension-stop-fallback", () => extension?.Stop());
                Cleanup("host-dispose-fallback", () => host?.Dispose());
                Cleanup("catalog-dispose-fallback", () => stored?.Dispose());
                if (profileOwned)
                {
                    Cleanup("stacks-dispose", () => { var lazy = (Lazy<StacksManager>)typeof(StacksManager).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null); if (lazy.IsValueCreated) lazy.Value.Dispose(); });
                    if(transitions)
                    {
                        report["ownedNativeStoppedBeforeProfileCleanup"]=transitionNativeStopped;
                        Cleanup("transition-owned-profile-verify-and-remove",()=>{PhysicalDesktopPolicy.Require(transitionNativeStopped,"transition-owned-writers-not-stopped");using var owner=Process.GetCurrentProcess();var review=PhysicalDesktopPolicy.ReadReview(options["physical-review"],options["physical-review-sha256"]);PhysicalOwnedProfile.DeleteVerified(review,owner.Id,owner.StartTime.ToUniversalTime().Ticks);});
                    }
                    else
                    {
                        Cleanup("local-profile-cleanup", () => Directory.Delete(profile.LocalDirectory, true));
                        Cleanup("roaming-profile-cleanup", () => Directory.Delete(profile.RoamingDirectory, true));
                    }
                }
                if(previousDpiContext!=IntPtr.Zero)Cleanup("transition-dispatcher-dpi-restore",()=>{DesktopTransitionsScenario.RestoreDpiContext(previousDpiContext);report["dispatcherContextRestored"]=true;});
                report["checks"] = checks; report["cleanupFailures"] = cleanup; report["dispatcherErrors"] = errors; report["uiMetadataOperations"] = uiOperations;
                report["metadataOperations"] = operationCounts.ToDictionary(p => p.Key, p => p.Value); report["reloads"] = samples;
                report["cleanupDetails"] = cleanupDetails; report["phaseStates"] = phases; report["ownershipSamples"] = ownershipSamples;
                report["captureFailures"] = captureFailures; report["capturedSurfaces"] = capturedSurfaces;
                report["limits"] = "Approved physical console, synthetic inventory/dispatch. No installer, sign-in or guest isolation claim.";
                if (cleanup.Count != 0) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, options["component"] + "-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        { if (root is T value) yield return value; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child; }
        private static T VisualAncestor<T>(DependencyObject node) where T : DependencyObject
        { for (; node != null; node = VisualTreeHelper.GetParent(node)) if (node is T result) return result; return null; }
        private static bool InsideViewport(FrameworkElement element, FrameworkElement viewport)
        {
            if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0) return false;
            var rect = element.TransformToAncestor(viewport).TransformBounds(new Rect(new Point(), element.RenderSize));
            return rect.Left >= -0.5 && rect.Top >= -0.5 && rect.Right <= viewport.ActualWidth + 0.5 && rect.Bottom <= viewport.ActualHeight + 0.5;
        }
        private sealed class CountCommand : ICairoCommand
        {
            public int Executions { get; private set; }
            public ICairoCommandInfo Info { get; } = new CountInfo();
            public bool Execute(params (string name, object value)[] parameters) { Executions++; return true; }
        }
        private sealed class CountInfo : ICairoCommandInfo
        {
            public string Identifier => "fixture.count"; public string Label => "Count"; public string Description => "Owned fixture"; public bool IsAvailable => true;
            public IReadOnlyCollection<CairoCommandParameter> Parameters => Array.Empty<CairoCommandParameter>();
        }
        private sealed class NoSettings : ISettingsUIService { public void Show() => throw new InvalidOperationException("Unapproved action"); public void Show(string tab) => Show(); }
        private sealed class Desktop : IDesktopManager
        { public bool IsOverlayOpen { get; set; } public bool IsEnabled => false; public void Initialize() { } public void ResetPosition(bool changed) { }
            public void SetPath(string path) => throw new InvalidOperationException("Unapproved action"); public void ToggleOverlay() => throw new InvalidOperationException("Unapproved action"); }
    }
}
