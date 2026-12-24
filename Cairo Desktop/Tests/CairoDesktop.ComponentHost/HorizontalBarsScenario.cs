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
using CairoDesktop.Taskbar.SupportingClasses;
using ManagedShell.WindowsTasks;
using System.ComponentModel;
using System.Windows.Interop;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using Native = ManagedShell.Interop.NativeMethods;
using System.Runtime.InteropServices;

namespace CairoDesktop.Testing
{
    // Program.Guard and the paired hosted wrapper run before any native action.
    // Real DI, native owners, parser, watcher, transaction, widgets and Explorer;
    // only catalog/task inventories and installed/system dispatch are synthetic.
    internal static class HorizontalBarsScenario
    {
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        private const string Unified = "schema=1\n[[bar]]\nid='unified'\nreplaces=['menubar','taskbar']\nsize=40\nleft=['programs','quicklaunch']\ncenter=['windows','stacks']\nright=['clock','task-list']\n";
        private const string Separate = "schema=1\n[[bar]]\nid='navigation'\nreplaces=['menubar','taskbar']\nsize=40\nleft=['programs']\nright=['clock']\n[[bar]]\nid='tasks'\nposition='top'\nsize=45\ncenter=['windows']\nright=['task-list']\n";
        private const string Reversed = "schema=1\n[[bar]]\nid='tasks'\nposition='top'\nsize=45\ncenter=['windows']\nright=['task-list']\n[[bar]]\nid='navigation'\nreplaces=['menubar','taskbar']\nsize=40\nleft=['programs']\nright=['clock']\n";
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"]; Directory.CreateDirectory(output);
            string scale = options["resolution"] == "1366x768" ? "Low" : "High";
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "HorizontalBars" };
            var checks = new List<string>(); var snapshots = new List<object>(); var cleanup = new List<string>();
            var restartRenewal = new List<object>(); int taskbarCreatedCallbacks = 0;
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
                const string catalogXml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'><Application><Name>Budget-private-2026.xlsx</Name><Path>C:\\Synthetic\\Code.exe</Path><Target>C:\\Synthetic\\Code.exe</Target></Application></Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/></CategoryList>";
                File.WriteAllText(profile.AppGrabberFile, catalogXml); File.WriteAllText(profile.AppGrabberFile + ".bak", catalogXml);
                var settings = new Settings { Language = "en_US", EnableMenuBar = true, EnableTaskbar = false,
                    EnableDesktop = false, EnableSysTray = false, EnableMenuExtraClock = true, EnableMenuExtraVolume = false,
                    EnableMenuExtraSearch = false, EnableMenuExtraActionCenter = false, EnablePlacesMenu = false,
                    EnableMenuBarShadow = false, EnableMenuBarBlur = false, EnableTaskbarThumbnails = false, FullWidthTaskBar = true,
                    EnableMenuBarMultiMon = false, EnableTaskbarMultiMon = false, TaskbarGroupingStyle = 1 };
                SyntheticSettings.Publish(settings);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher);
                string config = Path.Combine(profile.RoamingDirectory, "config"); Directory.CreateDirectory(config);
                string desktop = Path.Combine(config, "desktop.toml");
                File.WriteAllText(Path.Combine(config, "aliases.toml"), "schema=1\n[aliases.aumid]\n'PlanB.Horizontal.Code'='Code'\n");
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
                var taskService = host.Services.GetRequiredService<TaskbarWindowService>();
                Require(ReferenceEquals(layout, host.Services.GetServices<IWindowService>().Single(s => s is HorizontalBarWindowService)), "actual-di-single-layout-owner");
                shell = host.Services.GetRequiredService<ShellManagerService>(); manager = host.Services.GetRequiredService<WindowManager>();
                manager.TaskbarCreated += (_, _) => taskbarCreatedCallbacks++;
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
                    IntPtr hwnd = new WindowInteropHelper(target).EnsureHandle(); TaskbarNamesScenario.SetId(hwnd, "PlanB.Horizontal.Code");
                    var member = TaskbarNamesScenario.ManagedWindow(hwnd, target.Title, "Code"); inventory.Add(member); targets.Add(target); members.Add(member);
                }
                foreach (var service in host.Services.GetServices<IWindowService>()) service.Register();
                manager.InitialSetup();
                Require(manager.ConfigurationWindows.Count == 1, "disabled-at-start-menu-only");
                coordinator.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                DesktopConfigurationStatus ReloadStatus() => (DesktopConfigurationStatus)typeof(DesktopConfigurationService)
                    .GetField("status", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(coordinator);
                object ReloadState()
                {
                    string actualFile = File.Exists(desktop) ? File.ReadAllText(desktop) : null;
                    return new { waitId = lastWait, requestedFile = requestedLayout, actualFile,
                        requestedIdentity = requestedLayout == null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(requestedLayout))),
                        currentIdentity = BarConfigurationState.Current?.ContentIdentity,
                        currentBars = BarConfigurationState.Current?.Bars.Select(definition => new { definition.Id, definition.AutoHide, definition.Monitor, definition.Size }).ToArray(),
                        deferred = ReloadStatus().Deferred, diagnostic = coordinator.Diagnostic?.Code,
                        coordinator.StatusText, preferenceResult = settings.Configuration.LastEdit.Status.ToString(),
                        settings.TaskbarGroupingStyle };
                }
                var applyFailures = new List<object>(); report["layoutApplyFailures"] = applyFailures;
                layout.ApplyFailureCheckpoint = error => applyFailures.Add(new { stage, active, detail = ComponentFailure.Describe(error) });
                var inputStates = new List<object>();
                report["inputStates"] = inputStates;
                object Observe(string name)
                {
                    var value = new { name, at = DateTime.UtcNow.ToString("o"), area = HostedDesktopNative.WorkArea(),
                        bars = manager.ConfigurationWindows.Where(w => w.Handle != IntPtr.Zero && !w.IsClosing).Select(w => new { handle = w.Handle.ToInt64(), edge = (int)w.AppBarEdge, mode = (int)w.AppBarMode,
                            bounds = HostedDesktopNative.WindowBounds(w.Handle), visible = w.IsVisible, popup = w.IsConfigurationPopupOpen,
                            overflow = w is HorizontalBarWindow horizontal && horizontal.Surface.IsOverflowOpen,
                            input = PhysicalInputFixture.Observe(w),
                            navigation = Descendants<MenuItem>(w).Where(root => root.Parent is Menu).Select(root => PhysicalInputFixture.Observe(w, root)).ToArray(),
                            owned = w.OwnedWindows.Cast<Window>().Select(owned => new { type = owned.GetType().Name, visible = owned.IsVisible }).ToArray(),
                            tasks = Descendants<TaskButton>(w).Select(button => new { button.IsMouseOver, button.IsKeyboardFocusWithin,
                                groupCount = button.WindowGroup?.Count, previewVisible = button.ThumbWindow?.IsVisible == true,
                                hoverPending = ((System.Windows.Threading.DispatcherTimer)typeof(TaskButton).GetField("thumbTimer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(button))?.IsEnabled == true }).ToArray() }).ToArray(),
                        normal = shell.ShellManager.AppBarManager.AppBars.Select(w => w.Handle.ToInt64()).ToArray(),
                        hidden = shell.ShellManager.AppBarManager.AutoHideBars.Select(w => w.Handle.ToInt64()).ToArray(),
                        overlap = shell.ShellManager.AppBarManager.OverlappingBars.Select(w => w.Handle.ToInt64()).ToArray(),
                        explorerHidden = shell.ShellManager.ExplorerHelper.HideExplorerTaskbar, diagnostic = coordinator.Diagnostic?.Code,
                        geometryTargets = host.Services.GetRequiredService<TaskWidgetRuntime>().Geometry.TargetCount,
                        geometryClaims = host.Services.GetRequiredService<TaskWidgetRuntime>().Geometry.ClaimCount,
                        nativeBoundsSubscribers = members.Select(TaskWidgetsScenario.BoundsSubscriberCount).ToArray(), reload = ReloadState(), taskbarCreatedCallbacks };
                    snapshots.Add(value); return value;
                }
                async Task Until(Func<bool> ready, string id)
                {
                    active = lastWait = id;
                    var deadline = DateTime.UtcNow.AddSeconds(15);
                    while (!ready())
                    {
                        if (DateTime.UtcNow >= deadline)
                        { report["waitFailure"] = ReloadState(); Observe("wait-timeout-" + id); throw new TimeoutException(id); }
                        await Task.Delay(50);
                    }
                    checks.Add(id);
                }
                DesktopConfigurationCandidate Candidate(string text) => DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult>
                { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes(text)) }, settings.Configuration);
                bool Deferred() => ReloadStatus().Deferred;
                bool ReservationsSettled()
                {
                    int[] area = HostedDesktopNative.WorkArea();
                    var normal = shell.ShellManager.AppBarManager.AppBars.OfType<CairoAppBarWindow>().Where(window => window.Handle != IntPtr.Zero).ToArray();
                    foreach (var edge in new[] { AppBarEdge.Top, AppBarEdge.Bottom })
                    {
                        var matching = normal.Where(window => window.AppBarEdge == edge).Select(window => HostedDesktopNative.WindowBounds(window.Handle)).ToArray();
                        if (matching.Length > 0 && area[edge == AppBarEdge.Top ? 1 : 3] != (edge == AppBarEdge.Top ? matching.Max(b => b[3]) : matching.Min(b => b[1]))) return false;
                    }
                    return true;
                }
                bool DefaultOwnersReady()
                {
                    var windows = manager.ConfigurationWindows.ToArray();
                    var normal = shell.ShellManager.AppBarManager.AppBars.OfType<CairoAppBarWindow>().ToArray();
                    return !BarConfigurationState.IsExplicit && layout.Windows.Count == 0 && windows.Length == 2 && normal.Length == 2 &&
                        windows.All(window => normal.Contains(window) && window.IsVisible && window.AppBarMode == AppBarMode.Normal) &&
                        shell.ShellManager.AppBarManager.AutoHideBars.Count == 0 && shell.ShellManager.AppBarManager.OverlappingBars.Count == 0;
                }
                async Task Reload(string text, Func<bool> ready)
                {
                    requestedLayout = text; File.WriteAllText(desktop, text);
                    var reload = coordinator.ReloadAsync();
                    await Until(() => reload.IsCompleted, "reload-request-completed"); await reload;
                    string identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
                    await Until(() => coordinator.Diagnostic == null && BarConfigurationState.Current?.ContentIdentity == identity && ready() && ReservationsSettled(), "coherent-reload");
                }
                app.Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        await PhysicalInputFixture.Acquire(manager.ConfigurationWindows.First(), checks, inputStates);
                        stage = "lazy-task-promotion";
                        const string pinsOnly = "schema=1\n[[bar]]\nid='bootstrap-tasks'\nsize=40\nleft=['quicklaunch']\n";
                        const string promoted = "schema=1\n[[bar]]\nid='bootstrap-tasks'\nsize=40\nleft=['quicklaunch']\ncenter=['windows']\nright=['task-list']\n";
                        var resources = new List<object>(); report["taskResourceStates"] = resources;
                        void Resources(string name)
                        {
                            var state = taskService.PresentationResources;
                            resources.Add(new { name, state.NamesLive, state.TimerLive, state.Users, state.Holds, state.InventoryInitialized });
                        }
                        Require(!taskService.PresentationResources.InventoryInitialized && !taskService.PresentationResources.NamesLive, "disabled-start-does-not-initialize-task-resources");
                        await Reload(pinsOnly, () => layout.Windows.OfType<HorizontalBarWindow>().Count(w => w.Placement.Id == "bootstrap-tasks") == 1);
                        var pinsBar = layout.Windows.OfType<HorizontalBarWindow>().Single(w => w.Placement.Id == "bootstrap-tasks");
                        await ComponentScenario.Present(pinsBar);
                        await Until(() => Descendants<QuickLaunchButton>(pinsBar.Surface).Any(pin => pin.IsLoaded && pin.IsVisible), "lazy-pin-view-loaded");
                        var retainedPin = Descendants<QuickLaunchButton>(pinsBar.Surface).Single(pin => pin.IsVisible);
                        var pinButton = Descendants<ButtonBase>(retainedPin).Single(); var pinsHandle = pinsBar.Handle;
                        var pinContext = retainedPin.Context;
                        Require(pinContext?.IsActive == true, "pins-only-context-is-live");
                        var retainedStates = new List<object>(); report["retainedTaskStates"] = retainedStates;
                        void Retained(string name)
                        {
                            retainedStates.Add(new { name, sameHandle = pinsBar.Handle == pinsHandle,
                                samePin = retainedPin.IsDescendantOf(pinsBar.Surface), contextPresent = retainedPin.Context != null,
                                sameContext = ReferenceEquals(retainedPin.Context, pinContext), contextActive = retainedPin.Context?.IsActive == true, namesNull = retainedPin.Context?.Names == null,
                                pinButton.IsKeyboardFocused, foregroundOwned = PhysicalInputFixture.IsForeground(pinsBar),
                                area = HostedDesktopNative.WorkArea() });
                            Resources(name);
                        }
                        Native.SetForegroundWindow(pinsBar.Handle); Require(pinButton.Focus(), "lazy-pin-focus-acquired");
                        await Until(() => pinButton.IsKeyboardFocused && PhysicalInputFixture.IsForeground(pinsBar), "lazy-pin-native-focus-baseline");
                        Require(!taskService.PresentationResources.InventoryInitialized && !taskService.PresentationResources.NamesLive && !taskService.PresentationResources.TimerLive && taskService.PresentationResources.Users == 0, "pins-only-keeps-inventory-names-and-timer-lazy");
                        Resources("pins-only");
                        var pinArea = HostedDesktopNative.WorkArea(); int upgradeFailures = 0; TaskDisplayNames upgradeNames = null;
                        taskService.PresentationCheckpoint = point =>
                        {
                            if (point == "upgrading") { upgradeFailures++; upgradeNames = taskService.PresentationNames; throw new InvalidOperationException("synthetic-retained-task-upgrade"); }
                        };
                        var failedUpgrade = Candidate(promoted).Apply(settings.Configuration); taskService.PresentationCheckpoint = _ => { };
                        Require(!failedUpgrade.Applied && upgradeFailures == 1 && upgradeNames != null, "retained-task-upgrade-failure-after-real-resource-acquisition");
                        Retained("failed-upgrade-before-identity-check");
                        Require(ReferenceEquals(retainedPin.Context, pinContext) && retainedPin.Context?.Names == null && !taskService.PresentationResources.NamesLive && !taskService.PresentationResources.TimerLive && taskService.PresentationResources.Users == 0 && taskService.PresentationResources.Holds == 0, "failed-task-upgrade-restores-null-bindings-and-releases-resources");
                        await Until(() => upgradeNames.WhenIdle.IsCompleted, "failed-task-upgrade-work-settled");
                        Require(pinsBar.Handle == pinsHandle && retainedPin.IsDescendantOf(pinsBar.Surface) && pinButton.IsKeyboardFocused && HostedDesktopNative.WorkArea().SequenceEqual(pinArea), "failed-retained-upgrade-preserves-pin-focus-hwnd-and-reservations");
                        Resources("failed-upgrade-cleaned");
                        int presentationFailures = 0; TaskDisplayNames failedNames = null;
                        taskService.PresentationCheckpoint = point =>
                        {
                            if (point == "mounted") { presentationFailures++; failedNames = taskService.PresentationNames; throw new InvalidOperationException("synthetic-new-task-presentation"); }
                        };
                        var failedPresentation = Candidate(pinsOnly + "[[bar]]\nid='failed-tasks'\nsize=40\ncenter=['windows']\nright=['task-list']\n").Apply(settings.Configuration);
                        taskService.PresentationCheckpoint = _ => { };
                        Require(!failedPresentation.Applied && presentationFailures == 1 && failedNames != null, "new-task-presentation-failure-after-real-resource-acquisition");
                        Retained("failed-presentation-before-identity-check");
                        Require(ReferenceEquals(retainedPin.Context, pinContext) && retainedPin.Context?.Names == null && !taskService.PresentationResources.NamesLive && !taskService.PresentationResources.TimerLive && taskService.PresentationResources.Users == 0 && taskService.PresentationResources.Holds == 0, "failed-disabled-presentation-leaves-no-names-or-timer");
                        await Until(() => failedNames.WhenIdle.IsCompleted, "failed-task-owner-work-settled");
                        Require(pinsBar.Handle == pinsHandle && retainedPin.IsDescendantOf(pinsBar.Surface) && pinButton.IsKeyboardFocused && HostedDesktopNative.WorkArea().SequenceEqual(pinArea), "failed-new-presentation-preserves-pin-focus-hwnd-and-reservations");
                        Resources("failed-presentation-cleaned");
                        await Reload(promoted, () => layout.Windows.OfType<HorizontalBarWindow>().Any(w => w.Placement.Id == "bootstrap-tasks" && w.Placement.Center.Contains("windows")));
                        Require(pinsBar.Handle == pinsHandle && retainedPin.IsDescendantOf(pinsBar.Surface) && pinButton.IsKeyboardFocused, "task-promotion-retains-pin-view-hwnd-and-focus");
                        await Until(() => taskService.PresentationNames?.GetName(members[0])?.Name.Label == "Code" && Descendants<TaskButton>(pinsBar.Surface).Any(button => button.IsVisible && TaskNameBinding.GetDisplayName(button) == "Code"), "promoted-task-rows-have-resolved-code-labels");
                        var sharedNames = taskService.PresentationNames;
                        var runningView = Descendants<TaskWindowList>(pinsBar.Surface).Single(list => !list.PopupMode);
                        Require(ReferenceEquals(runningView.Context.Names, sharedNames) && ReferenceEquals(runningView.Names, sharedNames) && taskService.PresentationResources.Users == 1 && taskService.PresentationResources.TimerLive, "promoted-context-and-view-use-one-live-name-owner");
                        var beforeAlias = await ProgramsRecoveryScenario.Uia(pinsBar);
                        Require(beforeAlias.Any(row => row.Name.Contains("Code") && !row.Offscreen), "promoted-real-uia-before-alias");
                        Retained("same-id-promoted");
                        File.WriteAllText(Path.Combine(config, "aliases.toml"), "schema=1\n[aliases.aumid]\n'PlanB.Horizontal.Code'='Editor'\n");
                        var aliasReload = coordinator.ReloadAsync(); await Until(() => aliasReload.IsCompleted, "promoted-alias-reload-completed"); await aliasReload;
                        await Until(() => sharedNames.GetName(members[0])?.Name.Label == "Editor" && Descendants<TaskButton>(pinsBar.Surface).Any(button => button.IsVisible && TaskNameBinding.GetDisplayName(button) == "Editor"), "promoted-task-rows-follow-alias-change");
                        var afterAlias = await ProgramsRecoveryScenario.Uia(pinsBar);
                        Require(afterAlias.Any(row => row.Name.Contains("Editor") && !row.Offscreen) && AppNamePrivacyFixtures.FindLeaks(afterAlias.Select(row => row.Name + " " + row.Help)).Count == 0, "promoted-real-uia-after-alias-is-safe");
                        Require(ReferenceEquals(sharedNames, taskService.PresentationNames) && pinsBar.Handle == pinsHandle && retainedPin.IsDescendantOf(pinsBar.Surface) && pinButton.IsKeyboardFocused, "alias-update-retains-name-owner-pin-hwnd-and-focus");
                        Resources("alias-refreshed");
                        await Reload(pinsOnly, () => pinsBar.Placement.Center.Count == 0 && pinsBar.Placement.End.Count == 0);
                        Retained("downgrade-before-identity-check");
                        Require(ReferenceEquals(retainedPin.Context, pinContext) && retainedPin.Context?.Names == null && runningView.Names == null && !taskService.PresentationResources.NamesLive && !taskService.PresentationResources.TimerLive && taskService.PresentationResources.Users == 0, "retained-task-downgrade-clears-bindings-and-stops-name-owner");
                        Require(pinsBar.Handle == pinsHandle && retainedPin.IsDescendantOf(pinsBar.Surface) && pinButton.IsKeyboardFocused, "task-downgrade-retains-pin-view-hwnd-and-focus");
                        Resources("downgraded-to-pins");
                        await Reload(promoted, () => pinsBar.Placement.Center.Contains("windows"));
                        await Until(() => taskService.PresentationNames?.GetName(members[0])?.Name.Label == "Editor" && Descendants<TaskButton>(pinsBar.Surface).Any(button => button.IsVisible && TaskNameBinding.GetDisplayName(button) == "Editor"), "regrown-task-rows-use-current-resolved-alias");
                        Require(!ReferenceEquals(sharedNames, taskService.PresentationNames) && ReferenceEquals(runningView, Descendants<TaskWindowList>(pinsBar.Surface).Single(list => !list.PopupMode)) && ReferenceEquals(runningView.Names, taskService.PresentationNames), "retained-task-view-rebinds-to-new-live-name-owner");
                        Require(pinsBar.Handle == pinsHandle && retainedPin.IsDescendantOf(pinsBar.Surface) && pinButton.IsKeyboardFocused, "task-regrowth-retains-pin-view-hwnd-and-focus");
                        Retained("regrown-name-owner");
                        requestedLayout = null; File.Delete(desktop); var removeBootstrap = coordinator.ReloadAsync();
                        await Until(() => removeBootstrap.IsCompleted, "bootstrap-removal-request-completed"); await removeBootstrap;
                        await Until(() => !BarConfigurationState.IsExplicit && layout.Windows.Count == 0 && manager.ConfigurationWindows.Count == 1, "bootstrap-task-layout-removed");
                        Require(!taskService.PresentationResources.NamesLive && !taskService.PresentationResources.TimerLive && taskService.PresentationResources.Users == 0 && taskService.PresentationResources.Holds == 0, "last-disabled-task-presentation-releases-shared-names");
                        Resources("removed-while-disabled");
                        File.WriteAllText(Path.Combine(config, "aliases.toml"), "schema=1\n[aliases.aumid]\n'PlanB.Horizontal.Code'='Code'\n");
                        settings.EnableTaskbar = true;
                        await Until(() => DefaultOwnersReady() && ReservationsSettled() && taskService.PresentationNames?.GetName(members[0])?.Name.Label == "Code", "legacy-defaults-and-name-owner-restored-after-lazy-bootstrap");
                        Require(manager.ConfigurationWindows.Count == 2, "real-legacy-startup-before-late-apply");
                        Resources("legacy-defaults-enabled");
                        stage = "startup-fault";
                        int initialStable = 0;
                        await Until(() =>
                        {
                            initialStable = DefaultOwnersReady() && ReservationsSettled() ? initialStable + 1 : 0;
                            return initialStable >= 3;
                        }, "initial-default-native-reservations-settled");
                        Observe("legacy-before-startup-fault");
                        var legacyHandles = manager.ConfigurationWindows.Select(w => w.Handle).ToArray(); var legacyArea = HostedDesktopNative.WorkArea();
                        report["initialDefaultArea"] = legacyArea;
                        int startupFaults = 0;
                        layout.Checkpoint = id => { if (id == "prepared-unified") { startupFaults++; throw new InvalidOperationException("synthetic-startup-fault"); } };
                        settings.Configuration.PendingStartupCandidate = Candidate(Unified);
                        Require(settings.Configuration.CompleteStartupCandidate() != null && startupFaults == 1, "startup-fault-fired-and-reported"); layout.Checkpoint = _ => { };
                        await Until(() => HostedDesktopNative.WorkArea().SequenceEqual(legacyArea), "startup-area-compensated");
                        Require(manager.ConfigurationWindows.Select(w => w.Handle).SequenceEqual(legacyHandles), "startup-keeps-legacy-native-owners"); Observe("startup-fault-restored");
                        stage = "unified"; await Reload(Unified, () => layout.Windows.Count == 1); Observe("unified-reserved");
                        var bar = (HorizontalBarWindow)layout.Windows.Single(); var handle = bar.Handle;
                        async Task LoadedWidgets()
                        {
                            Clock lastClock = null; System.Windows.Threading.DispatcherTimer lastTimer = null; int stable = 0;
                            await Until(() =>
                            {
                                var currentClock = Descendants<Clock>(bar.Surface).SingleOrDefault();
                                var currentTimer = currentClock == null ? null : (System.Windows.Threading.DispatcherTimer)typeof(Clock).GetField("_clock", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(currentClock);
                                bool ready = currentClock?.IsLoaded == true && currentClock.IsVisible && currentClock.ActualWidth > 0 && currentTimer?.IsEnabled == true &&
                                    Descendants<TaskButton>(bar.Surface).Count(button => button.IsLoaded && button.IsVisible && button.ActualWidth > 0 && button.WindowGroup?.Count > 0) == 2 &&
                                    Descendants<QuickLaunchButton>(bar.Surface).Any(button => button.IsLoaded && button.IsVisible && button.ActualWidth > 0);
                                stable = ready && ReferenceEquals(currentClock, lastClock) && ReferenceEquals(currentTimer, lastTimer) ? stable + 1 : ready ? 1 : 0;
                                lastClock = currentClock; lastTimer = currentTimer;
                                return stable >= 3;
                            }, "unified-widgets-loaded-and-clock-running");
                        }
                        await ComponentScenario.Present(bar);
                        await LoadedWidgets();
                        var clock = Descendants<Clock>(bar.Surface).Single(); var programs = Descendants<MenuItem>(bar.Surface).First(m => Equals(m.Header, Common.Localization.DisplayString.sProgramsMenu));
                        var clockTimer = (System.Windows.Threading.DispatcherTimer)typeof(Clock).GetField("_clock", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(clock);
                        Require(programs.IsLoaded && clockTimer?.IsEnabled == true, "identity-baseline-is-loaded-and-running");
                        stage = "privacy-positive-control";
                        object originalHeader = programs.Header; string originalName = AutomationProperties.GetName(programs);
                        try
                        {
                            programs.Header = "Budget-private-2026.xlsx"; AutomationProperties.SetName(programs, "Budget-private-2026.xlsx");
                            await ComponentScenario.Present(bar);
                            var unsafeUia = await ProgramsRecoveryScenario.Uia(bar);
                            Require(AppNamePrivacyFixtures.FindLeaks(unsafeUia.Select(row => row.Name + " " + row.Help)).Count > 0, "real-uia-detects-deliberately-unsafe-projection");
                        }
                        finally { programs.Header = originalHeader; AutomationProperties.SetName(programs, originalName); }
                        ManagedShell.Interop.NativeMethods.SetForegroundWindow(bar.Handle); programs.Focus();
                        await Reload(Unified.Replace("['programs','quicklaunch']", "['quicklaunch','programs']"), () => layout.Windows.Count == 1);
                        await LoadedWidgets();
                        Require(ReferenceEquals(bar, layout.Windows.Single()) && bar.Handle == handle, "reorder-retains-native-owner");
                        Require(ReferenceEquals(clock, Descendants<Clock>(bar.Surface).Single()), "reorder-retains-clock-view");
                        Require(ReferenceEquals(clockTimer, typeof(Clock).GetField("_clock", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(clock)), "reorder-retains-clock-timer");
                        Require(clockTimer.IsEnabled, "retained-clock-timer-stays-running");
                        Require(programs.IsKeyboardFocused, "reorder-retains-root-focus");
                        stage = "native-rollback"; var beforeFault = HostedDesktopNative.WorkArea(); Observe("before-native-fault");
                        int registrationFaults = 0;
                        layout.Checkpoint = id => { if (id == "registered-tasks") { registrationFaults++; throw new InvalidOperationException("synthetic-registration-fault"); } };
                        Require(!Candidate(Separate).Apply(settings.Configuration).Applied, "native-registration-fault-rejected"); layout.Checkpoint = _ => { };
                        Require(registrationFaults == 1, "native-registration-fault-hook-fired");
                        Observe("native-fault-immediate-compensation");
                        await Until(() => HostedDesktopNative.WorkArea().SequenceEqual(beforeFault), "native-area-exactly-compensated");
                        Require(layout.Windows.Count == 1 && layout.Windows[0].Handle == handle, "failed-transfer-restores-previous-hwnd"); Observe("native-fault-settled-compensation");
                        stage = "multiple"; await Reload(Separate, () => layout.Windows.Count == 2); Observe("same-edge-stack");
                        var rectangles = layout.Windows.Select(w => HostedDesktopNative.WindowBounds(w.Handle)).OrderBy(b => b[1]).ToArray();
                        Require(rectangles[0][3] <= rectangles[1][1], "same-edge-native-bars-do-not-overlap");
                        Require(HostedDesktopNative.WorkArea()[1] == rectangles.Max(b => b[3]), "work-area-matches-stacked-native-bounds");
                        stage = "order-only-rollback";
                        var priorOrder = shell.ShellManager.AppBarManager.AppBars.Select(window => window.Handle).ToArray();
                        var priorRects = layout.Windows.ToDictionary(window => window.Handle, window => HostedDesktopNative.WindowBounds(window.Handle));
                        int orderFaults = 0;
                        layout.Checkpoint = id => { if (id == "registered-navigation") { orderFaults++; Observe("order-mutated-before-failure"); throw new InvalidOperationException("synthetic-order-fault"); } };
                        Require(!Candidate(Reversed).Apply(settings.Configuration).Applied && orderFaults == 1, "order-only-fault-fired-after-registration");
                        layout.Checkpoint = _ => { };
                        await Until(() => shell.ShellManager.AppBarManager.AppBars.Select(window => window.Handle).SequenceEqual(priorOrder) &&
                            priorRects.All(pair => HostedDesktopNative.WindowBounds(pair.Key).SequenceEqual(pair.Value)), "order-only-failure-restores-exact-native-order-and-rects");
                        Observe("order-only-compensation-settled");
                        stage = "default-recovery"; requestedLayout = null; File.Delete(desktop); await coordinator.ReloadAsync();
                        await Until(() => !BarConfigurationState.IsExplicit && layout.Windows.Count == 0 && manager.ConfigurationWindows.Count == 2, "combined-to-default-removal-recovers");
                        Observe("default-recovered-presentation-before-native-settle");
                        var recoveryStarted = DateTime.UtcNow; int defaultStable = 0, defaultSamples = 0;
                        await Until(() =>
                        {
                            defaultSamples++;
                            bool exact = DefaultOwnersReady() && ReservationsSettled() && HostedDesktopNative.WorkArea().SequenceEqual(legacyArea);
                            defaultStable = exact ? defaultStable + 1 : 0;
                            return defaultStable >= 3;
                        }, "default-recovery-restores-exact-work-area");
                        report["defaultRecovery"] = new { samples = defaultSamples, stableSamples = defaultStable,
                            milliseconds = (DateTime.UtcNow - recoveryStarted).TotalMilliseconds, baselineArea = legacyArea, area = HostedDesktopNative.WorkArea() };
                        Observe("default-recovered"); await Reload(Separate, () => layout.Windows.Count == 2);
                        stage = "popup-deferral"; var navigation = (HorizontalBarWindow)layout.Windows.Single(w => ((HorizontalBarWindow)w).Placement.Id == "navigation");
                        await ComponentScenario.Present(navigation);
                        MenuItem navigationRoot = null;
                        await Until(() =>
                        {
                            navigationRoot = Descendants<MenuItem>(navigation.Surface).FirstOrDefault(root => Equals(root.Header, Common.Localization.DisplayString.sProgramsMenu));
                            return navigationRoot?.IsLoaded == true && navigationRoot.IsVisible && navigationRoot.IsEnabled && navigationRoot.HasItems &&
                                navigationRoot.ActualWidth > 0 && PresentationSource.FromVisual(navigationRoot) is HwndSource;
                        }, "separate-programs-root-loaded-and-presented");
                        void InputState(string id)
                        {
                            if (inputStates.Count < 48) inputStates.Add(new { stage = id, input = PhysicalInputFixture.Observe(navigation, navigationRoot) });
                        }
                        navigationRoot.SubmenuOpened += (_, args) => { if (ReferenceEquals(args.Source, navigationRoot)) InputState("programs-submenu-opened"); };
                        navigationRoot.SubmenuClosed += (_, args) => { if (ReferenceEquals(args.Source, navigationRoot)) InputState("programs-submenu-closed"); };
                        navigationRoot.Loaded += (_, _) => InputState("programs-root-loaded");
                        navigationRoot.Unloaded += (_, _) => InputState("programs-root-unloaded");
                        Native.SetForegroundWindow(navigation.Handle);
                        await Until(() => PhysicalInputFixture.IsForeground(navigation), "programs-dispatch-owner-native-foreground");
                        InputState("before-programs-toggle");
                        Require(navigation.ToggleNavigation(true), "actual-programs-popup-open");
                        InputState("immediately-after-programs-toggle");
                        await Until(() => navigation.IsConfigurationPopupOpen, "popup-is-open");
                        InputState("after-programs-toggle");
                        requestedLayout = Unified; File.WriteAllText(desktop, Unified); var pending = coordinator.ReloadAsync(); await Until(Deferred, "popup-reload-is-deferred");
                        Require(layout.Windows.Count == 2, "open-popup-keeps-previous-generation");
                        navigation.ToggleNavigation(true); await pending; await Until(() => layout.Windows.Count == 1 && coordinator.Diagnostic == null, "popup-close-applies-current-generation");
                        stage = "pending-task-hover"; settings.TaskbarGroupingStyle = 2;
                        bar = (HorizontalBarWindow)layout.Windows.Single();
                        await Until(() => Descendants<TaskButton>(bar.Surface).Any(button => button.IsVisible && button.WindowGroup?.Count == 2), "owned-group-is-realized");
                        var grouped = Descendants<TaskButton>(bar.Surface).First(button => button.IsVisible && button.WindowGroup?.Count == 2);
                        var hover = grouped.PointToScreen(new Point(grouped.ActualWidth / 2, grouped.ActualHeight / 2));
                        Require(SetCursorPos((int)hover.X, (int)hover.Y), "native-pointer-enters-owned-task");
                        var hoverTimer = (System.Windows.Threading.DispatcherTimer)typeof(TaskButton).GetField("thumbTimer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(grouped);
                        await Until(() => hoverTimer.IsEnabled, "actual-task-hover-delay-pending");
                        Require(Candidate(Unified.Replace("['programs','quicklaunch']", "['quicklaunch','programs']")).Apply(settings.Configuration).Applied, "reload-cancels-pending-task-hover");
                        Require(!hoverTimer.IsEnabled && grouped.ThumbWindow == null, "retired-hover-cancelled-before-pointer-moves");
                        // A layout/grouping change can realize another control
                        // under a stationary pointer. That is a new hover, not
                        // the cancelled ticket; keep the next action independent.
                        Require(SetCursorPos(bar.Screen.Bounds.Left + bar.Screen.Bounds.Width / 2, bar.Screen.Bounds.Top + bar.Screen.Bounds.Height / 2), "pointer-leaves-task-region");
                        await Task.Delay((int)Math.Min(1500, hoverTimer.Interval.TotalMilliseconds + 100));
                        Require(!hoverTimer.IsEnabled && grouped.ThumbWindow == null, "retired-hover-does-not-open-a-preview");
                        await Until(() => !bar.IsConfigurationPopupOpen, "task-popups-settle-before-next-action");
                        settings.TaskbarGroupingStyle = 1;
                        await Until(() => settings.TaskbarGroupingStyle == 1 && !bar.IsConfigurationPopupOpen, "grouping-settles-with-pointer-off-tasks");
                        Observe("before-autohide-reload");
                        stage = "pending-auto-hide";
                        await Reload(Unified + "autohide=true\n", () => layout.Windows.Single().AppBarMode == AppBarMode.AutoHide); Observe("autohide-work-area");
                        bar = (HorizontalBarWindow)layout.Windows.Single(); Require(bar.ToggleNavigation(true), "autohide-opens-real-popup");
                        await Until(() => bar.IsConfigurationPopupOpen, "autohide-popup-open");
                        var popupRoot = Descendants<MenuItem>(bar.Surface).First(m => Equals(m.Header, Common.Localization.DisplayString.sProgramsMenu));
                        var popup = MenuCompositionScenario.Popup(popupRoot);
                        await Until(() => popup.Child is FrameworkElement element && element.IsLoaded && element.ActualWidth > 0 && PresentationSource.FromVisual(element) != null, "autohide-popup-native-ready");
                        Require(popup.Child is FrameworkElement, "owned-autohide-popup-surface");
                        var child = (FrameworkElement)popup.Child; var point = child.PointToScreen(new Point(Math.Max(1, child.ActualWidth / 2), Math.Max(1, child.ActualHeight / 2)));
                        Require(SetCursorPos((int)point.X, (int)point.Y), "owned-popup-pointer-enter"); child.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                        await Task.Delay(350); Require(bar.IsConfigurationPopupOpen && bar.IsVisible, "autohide-keeps-popup-on-pointer-and-focus-transition");
                        var popupUia = await MenuCompositionScenario.Uia(bar, popupRoot);
                        Require(popupUia.Any(row => row.Focused && !row.Offscreen), "autohide-popup-keeps-real-uia-focus");
                        var surfaceOrigin = bar.Surface.PointToScreen(new Point());
                        Require(surfaceOrigin.Y >= bar.Screen.Bounds.Top && surfaceOrigin.Y + bar.Surface.ActualHeight * bar.DpiScale <= bar.Screen.Bounds.Bottom &&
                            HostedDesktopNative.IsWindowVisible(((HwndSource)PresentationSource.FromVisual(child)).Handle), "popup-and-revealed-bar-remain-physically-onscreen");
                        bar.ToggleNavigation(true); await Until(() => !bar.IsConfigurationPopupOpen, "autohide-popup-closed");
                        bar = (HorizontalBarWindow)layout.Windows.Single(); Require(bar.ToggleNavigation(true), "pending-unhide-action-accepted");
                        Require(Candidate(Unified).Apply(settings.Configuration).Applied, "layout-reload-during-pending-timer");
                        await Task.Delay(400); Require(!bar.IsConfigurationPopupOpen, "retired-delayed-action-cancelled");
                        await Reload(Unified, () => layout.Windows.Single().AppBarMode == AppBarMode.Normal);
                        stage = "invalid-file"; var safeHandles = layout.Windows.Select(w => w.Handle).ToArray(); var safeArea = HostedDesktopNative.WorkArea();
                        const string invalid = "schema=1\nmenubar.size=-1\n"; requestedLayout = invalid; File.WriteAllText(desktop, invalid); await coordinator.ReloadAsync();
                        await Until(() => coordinator.Diagnostic != null, "invalid-layout-has-diagnostic");
                        Require(layout.Windows.Select(w => w.Handle).SequenceEqual(safeHandles) && HostedDesktopNative.WorkArea().SequenceEqual(safeArea), "invalid-file-retains-native-generation");
                        Require(File.ReadAllText(desktop) == invalid, "invalid-file-never-rewritten");
                        stage = "dormant-original"; settings.EnableTaskbar = false;
                        await Reload("schema=1\n[menubar]\nleft=['programs']\nright=['clock']", () => layout.Windows.Count == 1);
                        await Until(() => HostedDesktopNative.IsWindowVisible(HostedDesktopNative.ExplorerTaskbar()), "disabled-taskbar-physically-restores-explorer");
                        Require(!shell.ShellManager.ExplorerHelper.HideExplorerTaskbar, "disable-restores-explorer");
                        settings.TaskbarButtonHeight = 34; settings.TaskbarIconSize = ManagedShell.Common.Enums.IconSize.Small;
                        settings.EnableTaskbar = true;
                        await Until(() => host.Services.GetRequiredService<TaskbarWindowService>().Windows.Any(window => Math.Abs(window.ActualHeight - 34) < 0.1), "enable-restores-dormant-inherited-taskbar");
                        Observe("dormant-original-enabled"); settings.EnableTaskbar = false;
                        stage = "explorer-restart"; await Reload(Unified, () => layout.Windows.Count == 1);
                        Require(!shell.ShellManager.ExplorerHelper.HideExplorerTaskbar, "disabled-replacement-keeps-explorer-visible");
                        var restartHandle = layout.Windows[0].Handle; var beforeRestartArea = HostedDesktopNative.WorkArea();
                        int beforeRestartCallbacks = taskbarCreatedCallbacks;
                        report["restartBaseline"] = new { handle = restartHandle.ToInt64(), area = beforeRestartArea, taskbarCreatedCallbacks };
                        Observe("before-explorer-restart");
                        layout.Checkpoint = id =>
                        {
                            if (!id.StartsWith("explorer-", StringComparison.Ordinal)) return;
                            restartRenewal.Add(new { id, at = DateTime.UtcNow.ToString("o"), area = HostedDesktopNative.WorkArea(),
                                normal = shell.ShellManager.AppBarManager.AppBars.Select(window => window.Handle.ToInt64()).ToArray(), taskbarCreatedCallbacks });
                            Observe(id);
                        };
                        report["restart"] = await TraySettingsNamesScenario.RestartExplorer();
                        await Until(() => taskbarCreatedCallbacks > beforeRestartCallbacks, "actual-taskbarcreated-callback-observed");
                        Require(restartRenewal.Count >= 4, "actual-configured-owner-registration-renewal-observed");
                        await Until(() => layout.Windows.Count == 1 && layout.Windows[0].Handle == restartHandle && HostedDesktopNative.WorkArea().SequenceEqual(beforeRestartArea), "explorer-restart-keeps-owner-and-work-area"); Observe("explorer-restarted");
                        layout.Checkpoint = _ => { };
                        Require(Environment.ProcessId == process, "same-process-through-all-layouts");
                        stage = "capture"; bar = (HorizontalBarWindow)layout.Windows.Single(); await ComponentScenario.Present(bar);
                        await Until(() => Descendants<TaskButton>(bar.Surface).Any(button => button.IsVisible) && Descendants<QuickLaunchButton>(bar.Surface).Any(button => button.IsVisible), "real-synthetic-task-and-pin-rows");
                        Require(Descendants<QuickLaunchButton>(bar.Surface).All(button => ReferenceEquals(button.Context?.Owner, bar)), "quicklaunch-uses-real-configured-owner");
                        var pin = Descendants<QuickLaunchButton>(bar.Surface).First(button => button.IsVisible);
                        var running = Descendants<TaskButton>(bar.Surface).First(button => button.IsVisible);
                        var pinBounds = new Rect(pin.PointToScreen(new Point()), pin.PointToScreen(new Point(pin.ActualWidth, pin.ActualHeight)));
                        var taskBounds = new Rect(running.PointToScreen(new Point()), running.PointToScreen(new Point(running.ActualWidth, running.ActualHeight)));
                        Require(pinBounds.Right <= taskBounds.Left + 2, "real-pin-and-running-controls-do-not-overlap");
                        Require(host.Services.GetRequiredService<TaskWidgetRuntime>().Geometry.TargetCount == 2 && members.All(member => TaskWidgetsScenario.BoundsSubscriberCount(member) == 1), "one-eligible-geometry-owner-per-synthetic-window");
                        Require(members.All(member => { var rect = TaskWidgetsScenario.Query(member); return rect.Right > rect.Left && rect.Bottom > rect.Top; }), "actual-native-task-bounds-are-available");
                        stage = "accessible-overflow"; bar.Surface.MaxWidth = 80; await ComponentScenario.Present(bar);
                        var overflowButton = Descendants<ToggleButton>(bar.Surface).Single(button => Equals(button.Content, "\u2026"));
                        Require(overflowButton.IsVisible, "tiny-viewport-exposes-overflow");
                        Native.SetForegroundWindow(bar.Handle); overflowButton.Focus(); keybd_event(0x28, 0, 0, UIntPtr.Zero); keybd_event(0x28, 0, 2, UIntPtr.Zero);
                        await Until(() => bar.Surface.IsOverflowOpen, "native-keyboard-opens-overflow");
                        var overflowPopup = (Popup)typeof(HorizontalRegionHost).GetField("popup", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(bar.Surface);
                        await Until(() => overflowPopup.Child is FrameworkElement element && element.IsLoaded && PresentationSource.FromVisual(element) != null, "overflow-provider-ready");
                        keybd_event(0x28, 0, 0, UIntPtr.Zero); keybd_event(0x28, 0, 2, UIntPtr.Zero);
                        var overflowUia = await PopupUia(overflowPopup);
                        Require(AppNamePrivacyFixtures.FindLeaks(overflowUia.Select(row => row.Name + " " + row.Help)).Count == 0 && overflowUia.Any(row => row.Name.Contains("Code") && !row.Offscreen), "overflow-keeps-real-safe-task-actions");
                        Require(overflowUia.Any(row => row.Focused && !row.Offscreen), "native-keyboard-focus-enters-overflow");
                        var hiddenPrograms = Descendants<MenuItem>(overflowPopup.Child).First(root => Equals(root.Header, Common.Localization.DisplayString.sProgramsMenu));
                        bar.Surface.CloseOverflow();
                        // Popup.IsOpen changes before WPF finishes hiding its
                        // animated native presentation. Observe the settled
                        // closed state before testing the hotkey's reveal.
                        await Until(() => !bar.Surface.IsOverflowOpen && !overflowPopup.IsOpen && !hiddenPrograms.IsVisible &&
                            (PresentationSource.FromVisual(overflowPopup.Child) is not HwndSource closedSource ||
                                !HostedDesktopNative.IsWindowVisible(closedSource.Handle)), "programs-root-is-in-closed-overflow");
                        Require(bar.ToggleNavigation(true), "hotkey-reveals-overflow-root");
                        await Until(() => hiddenPrograms.IsSubmenuOpen && hiddenPrograms.IsVisible, "hidden-root-remains-reachable");
                        bar.ToggleNavigation(true); bar.Surface.CloseOverflow(); bar.Surface.MaxWidth = double.PositiveInfinity; await ComponentScenario.Present(bar);
                        stage = "capture-normal";
                        var uia = await ProgramsRecoveryScenario.Uia(bar);
                        Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(row => row.Name + " " + row.Help)).Count == 0, "horizontal-uia-is-safe");
                        Require(uia.Any(row => row.Type == "ControlType.MenuItem" && !row.Offscreen), "real-uia-navigation-visible");
                        Require(uia.Any(row => row.Name.Contains("Code") && !row.Offscreen), "safe-synthetic-code-rows-visible-in-uia");
                        File.WriteAllText(Path.Combine(output, "horizontal-bars-" + scale + ".uia.json"), JsonSerializer.Serialize(uia));
                        report["capture"] = await TaskSurfaceCapture.Capture(bar, bar.Surface, false, output, "horizontal-bars-" + scale + ".png", options);
                        stage = "recovery-task-access";
                        var previousRecovery = LifecycleRecovery.Current;
                        LifecycleRecovery.Current = new(profile.LocalDirectory, () => DateTime.UtcNow, requested: true);
                        try
                        {
                            settings.EnableTaskbar = true;
                            await Until(() => !shell.ShellManager.ExplorerHelper.HideExplorerTaskbar && HostedDesktopNative.IsWindowVisible(HostedDesktopNative.ExplorerTaskbar()), "recovery-horizontal-update-retains-native-task-access");
                            Observe("recovery-horizontal");
                            requestedLayout = null; File.Delete(desktop); await coordinator.ReloadAsync();
                            await Until(() => !BarConfigurationState.IsExplicit && layout.Windows.Count == 0 && taskService.Windows.Any(w => w.IsVisible), "recovery-restores-classic-presentation");
                            settings.EnableTaskbar = false; settings.EnableTaskbar = true;
                            await Until(() => !shell.ShellManager.ExplorerHelper.HideExplorerTaskbar && HostedDesktopNative.IsWindowVisible(HostedDesktopNative.ExplorerTaskbar()), "recovery-classic-update-retains-native-task-access");
                            Observe("recovery-classic");
                        }
                        finally
                        {
                            try { settings.EnableTaskbar = false; }
                            finally { LifecycleRecovery.Current = previousRecovery; }
                        }
                        Require(File.ReadAllText(profile.AppGrabberFile) == catalogXml && File.ReadAllText(profile.AppGrabberFile + ".bak") == catalogXml, "synthetic-catalog-and-backup-unchanged");
                        report["status"] = "passed";
                    }
                    catch (Exception error) { report["captureFailure"] = ProgramsRecoveryScenario.CaptureFailure.PublicEvidence(error); report["failure"] = new { stage, active, detail = ComponentFailure.Describe(error) }; Observe("failure"); }
                    finally
                    {
                        layout.Checkpoint = _ => { }; layout.ApplyFailureCheckpoint = _ => { }; taskService.PresentationCheckpoint = _ => { };
                        using var stopTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        try { await coordinator.StopAsync(stopTimeout.Token); } catch { cleanup.Add("coordinator-stop"); }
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
                report["restartRenewal"] = restartRenewal;
                report["limits"] = (PhysicalDesktopAuthorization.IsPhysical ? "One approved physical console; fresh synthetic application state, no guest isolation. " : "One physical hosted screen; ") + "No docking, connector transitions, reboot or installed-delivery claim. Captures use production disabled-replacement preference with Explorer visible.";
                File.WriteAllText(Path.Combine(output, "HorizontalBars-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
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
