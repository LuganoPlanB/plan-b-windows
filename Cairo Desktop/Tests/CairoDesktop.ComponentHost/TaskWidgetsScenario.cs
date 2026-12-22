// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.AppGrabber;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Taskbar;
using CairoDesktop.Taskbar.Services;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Tests.Fixtures;
using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Data;
using Native = ManagedShell.Interop.NativeMethods;
using Bar = CairoDesktop.Taskbar.Taskbar;

namespace CairoDesktop.Testing
{
    // Program.Guard precedes all native work. Only owned synthetic windows enter TasksService.
    internal static class TaskWidgetsScenario
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"]; Directory.CreateDirectory(output);
            string scale = options["resolution"] == "1366x768" ? "Low" : "High";
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "TaskWidgets" };
            var checks = new List<string>(); string stage = "setup", activeCheck = "setup";
            var inputStates = new List<object>();
            var geometryStates = new List<object>();
            report["geometryStates"] = geometryStates;
            var cleanupFailures = new List<string>();
            Func<object> observe = () => null;
            void Require(bool value, string id)
            { activeCheck = id; checks.Add(id); if (!value) { report["failedCheck"] = id; throw new InvalidOperationException(id); } }
            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var profile = CairoDesktop.Common.ApplicationIdentity.Profile;
            bool ownsProfile = false; ShellManagerService shell = null; WindowManager manager = null;
            DesktopConfigurationService coordinator = null; TaskbarWindowService service = null; WindowMetadataService metadata = null;
            AppGrabberService stored = null; TaskWidgetRuntime runtime = null; Bar bar = null; TaskbarWidgets view = null;
            var native = new List<Window>(); var members = new List<ApplicationWindow>();
            try
            {
                if (Directory.Exists(profile.LocalDirectory) || Directory.Exists(profile.RoamingDirectory)) throw new InvalidOperationException("Fresh profile required");
                profile.EnsureDirectories(); ownsProfile = true;
                File.WriteAllText(profile.StacksFile, "<ArrayOfString />");
                const string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'><Application><Name>Budget-private-2026.xlsx</Name><Path>C:\\Synthetic\\Code.exe</Path><Target>C:\\Synthetic\\Code.exe</Target></Application></Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'/></CategoryList>";
                File.WriteAllText(profile.AppGrabberFile, xml); File.WriteAllText(profile.AppGrabberFile + ".bak", xml);
                string original = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(profile.AppGrabberFile)));
                var settings = new Settings { Language = "en_US", EnableMenuBar = false, EnableTaskbar = true, EnableDesktop = false,
                    EnableSysTray = false, EnableTaskbarMultiMon = false, TaskbarMode = 0, TaskbarEdge = AppBarEdge.Top,
                    EnableMenuBarBlur = false, EnableTaskbarThumbnails = false, ShowTaskbarLabels = true, TaskbarGroupingStyle = 0 };
                SyntheticSettings.Publish(settings);
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                stored = new AppGrabberService(profile.AppGrabberFile);
                var catalog = DispatchProxy.Create<IAppGrabber, Catalog>(); ((Catalog)(object)catalog).Stored = stored;
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(application.Dispatcher);
                shell = new(settings); manager = new(facade, NullLogger<WindowManager>.Instance, shell);
                string config = Path.Combine(profile.RoamingDirectory, "config"); Directory.CreateDirectory(config);
                File.WriteAllText(Path.Combine(config, "aliases.toml"), "schema=1\n[aliases.aumid]\n'PlanB.TaskWidget.Code'='Code'\n");
                coordinator = new(settings, manager, config); coordinator.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                metadata = new(new WindowIdentityLookup(), null); runtime = new(); var commands = new ScenarioCommands();
                service = new(facade, new AppBarEventService(), shell, manager, new Desktop(), catalog, commands, settings, metadata,
                    initializeTaskInventory: false, widgets: runtime);
                Require(!shell.ShellManager.Tasks.GroupedWindows.Cast<object>().Any(), "no-native-task-ingestion");
                var inventory = (System.Collections.IList)((ICollectionView)shell.ShellManager.Tasks.GroupedWindows).SourceCollection;
                Require(!inventory.IsReadOnly && inventory.Count == 0, "owned-synthetic-inventory-source");
                for (int i = 0; i < 2; i++)
                {
                    var target = new Window { Title = i == 0 ? "Budget-private-2026.xlsx" : "tab-CANARY", Width = 120, Height = 80,
                        WindowStyle = WindowStyle.None, ShowInTaskbar = false, Left = 900, Top = 500, Content = new TextBlock { Text = "Owned synthetic task" } };
                    var handle = new WindowInteropHelper(target).EnsureHandle(); TaskbarNamesScenario.SetId(handle, "PlanB.TaskWidget.Code");
                    var member = TaskbarNamesScenario.ManagedWindow(handle, target.Title, "制作"); native.Add(target); members.Add(member);
                    inventory.Add(member);
                }
                service.Register(); manager.InitialSetup();
                bar = (Bar)service.Windows.Single(); view = (TaskbarWidgets)bar.FindName("TaskWidgets");
                // Preserve visible Explorer for the wrapper's unchanged physical capture gates.
                shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false;
                observe = () => new
                {
                    stage, activeCheck, bars = service.Windows.Count, registered = shell.ShellManager.AppBarManager.AppBars.Count,
                    handle = bar?.Handle.ToInt64(), contextActive = bar?.WidgetContext?.IsActive, popup = view?.Popup.IsOpen,
                    geometryTargets = runtime.Geometry.TargetCount, running = view?.Windows.Items.Count, unfiltered = view?.PopupList.Items.Count,
                    geometryClaims = runtime.Geometry.ClaimCount, nativeBoundsSubscribers = members.Select(BoundsSubscriberCount).ToArray(),
                    buttons = view == null ? 0 : Descendants<TaskButton>(view.Windows).Count(button => button.IsVisible),
                    grouping = settings.TaskbarGroupingStyle, settings.ShowTaskbarLabels,
                    deferred = Deferred(coordinator), diagnostic = coordinator.Diagnostic?.Code,
                    input = bar == null ? null : PhysicalInputFixture.Observe(bar)
                };
                application.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        stage = "native-owner"; await Present(); await coordinator.ReloadAsync();
                        await PhysicalInputFixture.Acquire(bar, checks, inputStates);
                        await Until(() => members.All(member => bar.TaskNames.GetName(member)?.Name.Label == "Code"), "safe-real-identity-publication");
                        Require(bar.Handle != IntPtr.Zero && ReferenceEquals(bar.WidgetContext.Owner, bar) && service.Windows.Count == 1, "actual-native-taskbar-owner");
                        Require(shell.ShellManager.AppBarManager.AppBars.Count == 1, "one-native-appbar-registration");
                        Require(!ReferenceEquals(view.Windows.ItemsSource, view.PopupList.ItemsSource), "distinct-unfiltered-popup-source");
                        Require(runtime.Views(view.BarId).Count == 4 && runtime.Geometry.TargetCount == 2 && runtime.Geometry.ClaimCount == 2 && members.All(member => BoundsSubscriberCount(member) == 1), "four-widgets-one-geometry-claim-and-native-handler-per-window");
                        view.Desktop.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, view.Desktop));
                        Require(commands.Calls == 1 && commands.Last == "ToggleDesktopOverlay", "show-desktop-widget-dispatches-existing-action-once");
                        var files = new[] { @"C:\Synthetic\drop.exe" }; var data = new DataObject(DataFormats.FileDrop, files);
                        var enter = Drag(data, view.Pins, DragDrop.DragEnterEvent); view.Pins.RaiseEvent(enter);
                        Require(enter.Handled && enter.Effects == DragDropEffects.Copy, "production-quicklaunch-drag-target-accepts-files");
                        var drop = Drag(data, view.Pins, DragDrop.DropEvent); view.Pins.RaiseEvent(drop);
                        Require(((Catalog)(object)catalog).Adds == 1 && ((Catalog)(object)catalog).Added.SequenceEqual(files), "production-quicklaunch-drop-forwards-exact-target-once");
                        for (int style = 0; style < 3; style++)
                        {
                            settings.TaskbarGroupingStyle = style; foreach (var member in members) member.Category = "制作";
                            await Until(() => Descendants<TaskButton>(view.Windows).Count(button => button.IsVisible) == (style == 2 ? 1 : 2), "grouping-style-" + style);
                        }
                        var grouped = Descendants<TaskButton>(view.Windows).Single(button => button.IsVisible);
                        SetForegroundWindow(bar.Handle);
                        await Until(() => PhysicalInputFixture.IsForeground(bar) && grouped.IsLoaded && grouped.IsVisible, "group-dispatch-owner-native-foreground");
                        inputStates.Add(new { stage = "before-group-dispatch", input = PhysicalInputFixture.Observe(bar) });
                        Require(grouped.DispatchInput(TaskGesture.KeyboardActivate), "group-keyboard-popup-dispatch");
                        await Until(() => grouped.ThumbWindow?.IsVisible == true, "group-caption-popup-visible");
                        Require(ReferenceEquals(grouped.ThumbWindow.Owner, bar) && !grouped.ThumbWindow.ShowThumbnails, "group-popup-uses-actual-owner-and-suppresses-pixels");
                        var caption = Descendants<TaskThumbnail>(grouped.ThumbWindow).First(row => ReferenceEquals(row.DataContext, members[1]));
                        // Showing the fixture must not perform the switch that
                        // the production caption action is supposed to prove.
                        native[1].ShowActivated = false; native[1].Show();
                        await Until(() => caption.IsLoaded && caption.IsVisible && caption.IsEnabled &&
                            PresentationSource.FromVisual(caption) is HwndSource, "group-caption-action-ready");
                        Require(PhysicalInputFixture.IsForeground(grouped.ThumbWindow) && GetForegroundWindow() != members[1].Handle, "group-target-not-foreground-before-dispatch");
                        inputStates.Add(new { stage = "before-caption-select", targetForeground = GetForegroundWindow() == members[1].Handle,
                            captionOwnerForeground = PhysicalInputFixture.IsForeground(grouped.ThumbWindow), input = PhysicalInputFixture.Observe(bar) });
                        caption.SelectWindow();
                        await Until(() => GetForegroundWindow() == members[1].Handle, "group-switches-exact-owned-window");
                        inputStates.Add(new { stage = "after-caption-select", targetForeground = GetForegroundWindow() == members[1].Handle, input = PhysicalInputFixture.Observe(bar) });
                        grouped.ThumbWindow?.Close(); native[1].Hide();
                        stage = "native-minimized-bounds";
                        // Showing/activating the owned target can finish a new
                        // layout after the grouped preview closes. Establish
                        // the baseline from that actual arranged state first.
                        native[0].Show();
                        await Until(() => native[0].IsLoaded && native[0].IsVisible && !IsIconic(members[0].Handle), "owned-window-ready-before-minimize");
                        bool Same(Native.ShortRect a, Native.ShortRect b) => a.Left==b.Left && a.Top==b.Top && a.Right==b.Right && a.Bottom==b.Bottom;
                        Native.ShortRect LiveBounds(TaskButton button)
                        {
                            if(button==null)return default;
                            var top=button.PointToScreen(new Point());var bottom=button.PointToScreen(new Point(button.ActualWidth,button.ActualHeight));
                            return new Native.ShortRect{Left=(short)top.X,Top=(short)top.Y,Right=(short)bottom.X,Bottom=(short)bottom.Y};
                        }
                        TaskButton GeometryButton() => Descendants<TaskButton>(view.Windows).SingleOrDefault(button => button.IsVisible &&
                            button.WindowGroup?.Any(member => ReferenceEquals(member,members[0]))==true);
                        int stable=0;Native.ShortRect before=default,last=default;
                        await Until(() =>
                        {
                            var button=GeometryButton();before=Query(members[0]);
                            bool matches=button?.IsLoaded==true && button.ActualWidth>0 && button.ActualHeight>0 && Same(before,LiveBounds(button));
                            stable=matches && Same(before,last)?stable+1:matches?1:0;last=before;
                            return stable>=3;
                        }, "native-window-bounds-match-stable-arranged-widget");
                        Require(before.Right > before.Left && before.Bottom > before.Top, "native-window-query-has-authoritative-bounds");
                        geometryStates.Add(new{stage="before-minimize",queryMatchesLive=Same(before,LiveBounds(GeometryButton())),queryNonzero=before.Right>before.Left&&before.Bottom>before.Top,
                            windowMinimized=IsIconic(members[0].Handle),singleNativeHandler=BoundsSubscriberCount(members[0])==1});
                        members[0].Minimize();
                        await Until(() => IsIconic(members[0].Handle), "actual-owned-window-minimized");
                        var minimized = Query(members[0]);
                        geometryStates.Add(new{stage="after-minimize",queryMatchesBaseline=Same(before,minimized),queryMatchesLive=Same(minimized,LiveBounds(GeometryButton())),
                            queryNonzero=minimized.Right>minimized.Left&&minimized.Bottom>minimized.Top,windowMinimized=IsIconic(members[0].Handle),singleNativeHandler=BoundsSubscriberCount(members[0])==1});
                        Require(Same(before,minimized), "minimized-window-keeps-live-widget-bounds");
                        native[0].Hide();
                        stage = "filter-and-layout";
                        for (int mode = 0; mode < 3; mode++)
                        {
                            Require(TaskbarFilter.ShowsAll(true, mode, true) == (mode != 1), "screen-mode-primary-" + mode);
                            Require(TaskbarFilter.ShowsAll(true, mode, false) == (mode == 0), "screen-mode-secondary-" + mode);
                        }
                        Require(TaskbarFilter.MatchesScreen(true, false, false) && !TaskbarFilter.MatchesScreen(false, false, false), "orphan-window-primary-fallback-policy");
                        // This explicit synthetic filter proves the popup is not reusing the bar view.
                        var running = (ICollectionView)view.Windows.ItemsSource; var filter = running.Filter;
                        running.Filter = item => !ReferenceEquals(item, members[1]);
                        await Until(() => view.Windows.Items.Count == 1 && view.PopupList.Items.Count == 2, "popup-retains-window-excluded-from-running-view");
                        running.Filter = filter; await Present();
                        settings.TaskbarGroupingStyle = 0; foreach (var member in members) member.Category = "制作"; await Present();
                        foreach (bool exact in new[] { false, true })
                        {
                            var fit = TaskbarLayout.FitButtons(bar.ActualWidth, view.Pins.ActualWidth, view.Desktop.ActualWidth, view.ListButton.ActualWidth,
                                view.Windows.Items.Groups.Count, view.Windows.Items.Count, 0, int.MaxValue);
                            settings.TaskbarButtonWidth = (int)fit.Width - TaskbarLayout.IconPadding(settings.TaskbarIconSize) - (exact ? 0 : 20);
                            settings.ShowTaskbarLabels = false; settings.ShowTaskbarLabels = true; await Present();
                            Require((bool)typeof(Bar).GetField("isCondensed", Hidden).GetValue(bar) == exact, exact ? "exact-fit-is-condensed" : "spare-width-keeps-preferred-size");
                        }
                        stage = "popup-reload"; var retained = runtime.Views(view.BarId).ToArray(); long handleBefore = bar.Handle.ToInt64();
                        await OpenList();
                        Require(runtime.Geometry.TargetCount == 2 && runtime.Geometry.ClaimCount == 2 && members.All(member => BoundsSubscriberCount(member) == 1), "popup-rows-do-not-claim-geometry-or-native-handlers");
                        File.WriteAllText(Path.Combine(config, "desktop.toml"), "schema=1\ntaskbar.labels=false\n"); _ = coordinator.ReloadAsync();
                        await Until(() => Deferred(coordinator), "open-popup-defers-real-configuration-reload");
                        Require(settings.ShowTaskbarLabels && bar.Handle.ToInt64() == handleBefore, "deferred-reload-preserves-native-owner-and-generation");
                        view.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                        await Until(() => !Deferred(coordinator) && !settings.ShowTaskbarLabels, "popup-close-applies-deferred-generation");
                        for (int i = 0; i < 12; i++)
                        {
                            bool labels = i % 2 == 0;
                            File.WriteAllText(Path.Combine(config, "desktop.toml"), "schema=1\ntaskbar.labels=" + labels.ToString().ToLowerInvariant() + "\n"); await coordinator.ReloadAsync();
                            await Until(() => settings.ShowTaskbarLabels == labels && coordinator.Diagnostic == null, "reload-generation-" + i);
                            Require(runtime.Views(view.BarId).SequenceEqual(retained) && bar.Handle.ToInt64() == handleBefore && runtime.Geometry.TargetCount == 2 && runtime.Geometry.ClaimCount == 2 && members.All(member => BoundsSubscriberCount(member) == 1), "reload-retains-views-owner-and-claims-" + i);
                        }
                        File.Delete(Path.Combine(config, "desktop.toml")); await coordinator.ReloadAsync(); await Until(() => settings.ShowTaskbarLabels, "reload-removal-restores-labels");
                        var canary = new TextBlock { Text = "Budget-private-2026.xlsx tab-CANARY" };
                        var outer = (StackPanel)bar.FindName("grdTaskbar"); outer.Children.Add(canary); await Present();
                        Require(AppNamePrivacyFixtures.FindLeaks((await Uia(bar, view.Popup)).Select(row => row.Name + " " + row.Help)).Count > 0, "uia-canary-positive-control");
                        outer.Children.Remove(canary); await Present();
                        await OpenList();
                        runtime.Refresh(view, TaskWidgetRuntime.Ids.Where(id => id != "task-list").Select(id => new WidgetPlacement(id, id)).ToArray());
                        Require(!view.Popup.IsOpen && BindingOperations.IsDataBound(view.Popup, Popup.IsOpenProperty), "detach-closes-popup-with-binding-retained");
                        runtime.Refresh(view); await Present(); await OpenList();
                        Require(view.Popup.IsOpen && ReferenceEquals(retained[2], runtime.Views(view.BarId)[2]), "remount-reopens-same-task-list-widget");
                        await Capture("");
                        view.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                        var old = view; var oldContext = bar.WidgetContext; string oldId = view.BarId;
                        settings.EnableTaskbar = false; await Until(() => service.Windows.Count == 0, "native-bar-disabled");
                        Require(!oldContext.IsActive && runtime.Views(oldId).Count == 0 && runtime.Geometry.TargetCount == 0 && runtime.Geometry.ClaimCount == 0 && members.All(member => BoundsSubscriberCount(member) == 0), "native-owner-unload-releases-all-presentations-claims-and-native-handlers");
                        old.Pins.RaiseEvent(Drag(data, old.Pins, DragDrop.DropEvent));
                        Require(((Catalog)(object)catalog).Adds == 1, "retired-quicklaunch-drop-is-revoked");
                        settings.EnableTaskbar = true; await Until(() => service.Windows.Count == 1, "native-bar-recreated");
                        bar = (Bar)service.Windows.Single(); view = (TaskbarWidgets)bar.FindName("TaskWidgets"); shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false;
                        await Until(() => runtime.Geometry.TargetCount == 2 && members.All(member => bar.TaskNames.GetName(member)?.Name.Label == "Code"), "replacement-owner-ready");
                        Require(!ReferenceEquals(old, view) && ReferenceEquals(view.Context.Owner, bar) && shell.ShellManager.AppBarManager.AppBars.Count == 1, "replacement-views-have-new-parent-and-one-native-owner");
                        await OpenList(); await Capture("-reloaded");
                        Require(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(profile.AppGrabberFile))) == original && File.ReadAllText(profile.AppGrabberFile + ".bak") == xml, "catalog-and-backup-bytes-preserved");
                        report["status"] = "passed";
                    }
                    catch (Exception error) { Failure(error); }
                    finally { CloseBars(); application.Shutdown(); }
                });
                application.Run();
                async Task Present() => await ComponentScenario.Present(bar);
                async Task Until(Func<bool> ready, string id)
                {
                    activeCheck = id; var timer = Stopwatch.StartNew();
                    while (!ready()) { if (timer.Elapsed >= TimeSpan.FromSeconds(20)) Require(false, id); await Present(); await Task.Delay(20); }
                    Require(true, id);
                }
                async Task OpenList()
                {
                    SetForegroundWindow(bar.Handle); Require(view.ListButton.Focus(), "task-list-native-focus");
                    await Until(() => view.ListButton.IsKeyboardFocused && MenuCompositionScenario.InputReadiness(bar, view.ListButton) == null, "task-list-owned-native-input-ready");
                    keybd_event(13, 0, 0, UIntPtr.Zero); keybd_event(13, 0, 2, UIntPtr.Zero);
                    await Until(() => view.Popup.IsOpen && view.PopupList.IsLoaded, "native-task-list-popup-open");
                }
                async Task Capture(string suffix)
                {
                    string prefix = "task-widgets" + suffix + "-" + scale;
                    var safeRows = members.Select(member => TaskNameBinding.Describe(member, bar.TaskNames, false).Accessible).ToHashSet(StringComparer.Ordinal);
                    // The popup overlaps the bar's lower edge. Capture each owned surface
                    // in its own observable state, retaining UIA for both states.
                    stage = "capture-closed-bar" + suffix;
                    var popupHandle = (PresentationSource.FromVisual(view.Popup.Child) as HwndSource)?.Handle ?? IntPtr.Zero;
                    Require(view.Popup.IsOpen && popupHandle != IntPtr.Zero, "popup-open-before-separate-captures" + suffix);
                    view.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                    await Until(() => !view.Popup.IsOpen && !HostedDesktopNative.IsWindowVisible(popupHandle), "popup-native-window-hidden-for-bar-capture" + suffix);
                    SetForegroundWindow(bar.Handle); Require(view.ListButton.Focus(), "closed-bar-native-focus" + suffix);
                    await Until(() => view.ListButton.IsKeyboardFocused && MenuCompositionScenario.InputReadiness(bar, view.ListButton) == null, "closed-bar-owned-native-input-ready" + suffix);
                    var closedUia = await Uia(bar, view.Popup);
                    Require(AppNamePrivacyFixtures.FindLeaks(closedUia.Select(row => row.Name + " " + row.Help)).Count == 0, "safe-closed-bar-uia" + suffix);
                    Require(closedUia.Any(row => row.Focused && !row.Offscreen) && safeRows.All(name => closedUia.Any(row => row.Name == name && !row.Offscreen)), "closed-bar-focus-and-safe-row" + suffix);
                    await RejectObstruction(view, false, "appbar");
                    Require(!view.Popup.IsOpen && !HostedDesktopNative.IsWindowVisible(popupHandle), "popup-still-hidden-at-bar-capture" + suffix);
                    closedUia = await Uia(bar, view.Popup);
                    Require(AppNamePrivacyFixtures.FindLeaks(closedUia.Select(row => row.Name + " " + row.Help)).Count == 0 &&
                        closedUia.Any(row => row.Focused && !row.Offscreen), "closed-bar-privacy-and-focus-after-occlusion-control" + suffix);
                    activeCheck = "appbar-physical-capture" + suffix;
                    report[prefix] = await TaskSurfaceCapture.Capture(bar, view, false, output, prefix + ".png", options);
                    SaveUia(prefix + "-closed.uia.json", closedUia, "closed-popup");

                    stage = "capture-open-popup" + suffix;
                    await OpenList();
                    var button = Descendants<TaskButton>(view.PopupList).First(row => row.IsVisible);
                    ((Button)button.FindName("btn")).Focus(); await Present();
                    var popupUia = await Uia(bar, view.Popup, popupOnly: true);
                    Require(AppNamePrivacyFixtures.FindLeaks(popupUia.Select(row => row.Name + " " + row.Help)).Count == 0, "safe-uia" + suffix);
                    Require(popupUia.Any(row => row.Focused && !row.Offscreen), "visible-popup-focus" + suffix);
                    Require(safeRows.All(name => popupUia.Any(row => row.Name == name && !row.Offscreen)), "visible-popup-safe-row" + suffix);
                    await RejectObstruction((FrameworkElement)view.Popup.Child, true, "popup");
                    Require(view.Popup.IsOpen && view.PopupList.IsLoaded, "popup-survives-occlusion-controls" + suffix);
                    ((Button)button.FindName("btn")).Focus(); await Present();
                    var uia = await Uia(bar, view.Popup);
                    popupUia = await Uia(bar, view.Popup, popupOnly: true);
                    Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(row => row.Name + " " + row.Help)).Count == 0, "safe-uia-after-occlusion-controls" + suffix);
                    Require(popupUia.Any(row => row.Focused && !row.Offscreen), "visible-popup-focus-after-occlusion-controls" + suffix);
                    activeCheck = "popup-physical-capture" + suffix;
                    report[prefix + "-popup"] = await TaskSurfaceCapture.Capture(bar, (FrameworkElement)view.Popup.Child, true, output, prefix + "-popup.png", options);
                    SaveUia(prefix + ".uia.json", uia, "open-popup");
                    Require(true, "both-owned-surfaces-physically-captured" + suffix);

                    void SaveUia(string name, List<ProgramsRecoveryScenario.UiaValue> rows, string state)
                    {
                        File.WriteAllText(Path.Combine(output, name), JsonSerializer.Serialize(rows));
                        report[name] = new { path = name, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, name)))), state, popupOpen = view.Popup.IsOpen };
                    }

                    async Task RejectObstruction(FrameworkElement surface, bool popup, string id)
                    {
                        activeCheck = id + "-unobstructed-baseline" + suffix;
                        var baseline = TaskSurfaceCapture.Inspect(bar, surface, popup, options);
                        double dpi = (int)baseline.Metrics["dpi"] / 96d;
                        var crop = baseline.Crop;
                        var blocker = new Window { Owner = bar, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
                            ShowActivated = false, Focusable = false, Topmost = true, ResizeMode = ResizeMode.NoResize,
                            Width = 16, Height = 16, Left = (crop.Left + crop.Width / 2d) / dpi - 8,
                            Top = (crop.Top + crop.Height / 2d) / dpi - 8, Background = Brushes.Magenta };
                        try
                        {
                            blocker.Show();
                            IntPtr handle = new WindowInteropHelper(blocker).Handle;
                            await Until(() => HostedDesktopNative.OwnsPoint(handle, crop.Left + crop.Width / 2, crop.Top + crop.Height / 2), id + "-actual-native-obstruction" + suffix);
                            ProgramsRecoveryScenario.CaptureFailure rejected = null;
                            try { TaskSurfaceCapture.Inspect(bar, surface, popup, options); }
                            catch (ProgramsRecoveryScenario.CaptureFailure error) { rejected = error; }
                            Require(rejected?.CheckId == "unobstructed-owned-surface" && (int)rejected.Metrics["missedProbes"] > 0,
                                id + "-physical-occlusion-rejected" + suffix);
                            report[prefix + "-" + id + "-occlusion-control"] = rejected.Metrics;
                        }
                        finally { blocker.Close(); }
                        await Present();
                        activeCheck = id + "-unobstructed-restored" + suffix;
                        var restored = TaskSurfaceCapture.Inspect(bar, surface, popup, options);
                        Require(restored.Handle == baseline.Handle && restored.Crop == baseline.Crop, id + "-same-owned-surface-restored" + suffix);
                    }
                }
            }
            catch (Exception error) { Failure(error); }
            finally
            {
                CloseBars(); Clean("coordinator", () => coordinator?.Dispose()); Clean("service", () => service?.Dispose());
                Clean("explorer", () => { if (shell != null) shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false; });
                Clean("manager", () => manager?.Dispose()); Clean("runtime", () => runtime?.Dispose());
                Clean("metadata", () => metadata?.Dispose()); Clean("catalog", () => stored?.Dispose()); Clean("shell", () => shell?.Dispose());
                foreach (var target in native) Clean("owned-window", target.Close);
                if (ownsProfile) { Clean("local-profile", () => Directory.Delete(profile.LocalDirectory, true)); Clean("roaming-profile", () => Directory.Delete(profile.RoamingDirectory, true)); }
                report["checks"] = checks; report["assertions"] = checks.Count;
                report["inputStates"] = inputStates;
                report["cleanupFailures"] = cleanupFailures;
                report["screenCoverage"] = (PhysicalDesktopAuthorization.IsPhysical ? "native approved physical console, fresh synthetic state without guest isolation" : "native single guest screen") + "; all-mode and orphan policy simulations; no physical docking claim";
                File.WriteAllText(Path.Combine(output, "TaskWidgets-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
            void CloseBars()
            { if (service != null) foreach (var window in service.Windows.ToArray()) Clean("native-bar", () => { window.AllowClose = true; window.Close(); }); }
            void Clean(string id, Action action)
            { try { action(); } catch { cleanupFailures.Add(id); report["status"] = "failed"; } }
            void Failure(Exception error)
            {
                report["failedCheck"] = activeCheck; report["failedStage"] = stage;
                try { report["state"] = observe(); } catch { report["stateUnavailable"] = true; }
                report["failure"] = ComponentFailure.Describe(error);
                report["captureFailure"] = ProgramsRecoveryScenario.CaptureFailure.PublicEvidence(error);
            }
        }
        private static bool Deferred(DesktopConfigurationService coordinator)
        {
            var state = typeof(DesktopConfigurationService).GetField("status", Hidden).GetValue(coordinator);
            return (bool)state.GetType().GetProperty("Deferred", Hidden | BindingFlags.Public).GetValue(state);
        }
        internal static Native.ShortRect Query(ApplicationWindow window)
        {
            var field = typeof(ApplicationWindow).GetFields(Hidden | BindingFlags.Public).Single(info => info.FieldType.Name == "GetButtonRectEventHandler");
            var handlers = (Delegate)field.GetValue(window) ?? throw new InvalidOperationException("Missing native bounds subscriber");
            object[] args = { new Native.ShortRect { Left = short.MinValue, Right = short.MinValue } }; handlers.DynamicInvoke(args); return (Native.ShortRect)args[0];
        }
        internal static int BoundsSubscriberCount(ApplicationWindow window)
        {
            var field = typeof(ApplicationWindow).GetFields(Hidden | BindingFlags.Public).Single(info => info.FieldType.Name == "GetButtonRectEventHandler");
            return (field.GetValue(window) as Delegate)?.GetInvocationList().Length ?? 0;
        }
        private static DragEventArgs Drag(IDataObject data, DependencyObject target, RoutedEvent routed)
        {
            var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), Hidden, null,
                new object[] { data, DragDropKeyStates.None, DragDropEffects.Copy, target, new Point() }, null);
            args.RoutedEvent = routed; return args;
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T value) yield return value;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var item in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return item;
        }
        private static async Task<List<ProgramsRecoveryScenario.UiaValue>> Uia(Window bar, Popup popup, bool popupOnly = false)
        {
            var handles = new List<IntPtr>();
            if (!popupOnly) handles.Add(new WindowInteropHelper(bar).Handle);
            if (popup.IsOpen && PresentationSource.FromVisual(popup.Child) is HwndSource source) handles.Add(source.Handle);
            if (handles.Count == 0) throw new InvalidOperationException("Missing owned task popup UIA provider");
            return await Task.Run(() =>
            {
                var rows = new Dictionary<string, ProgramsRecoveryScenario.UiaValue>();
                foreach (var handle in handles)
                    foreach (AutomationElement element in AutomationElement.FromHandle(handle).FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition))
                    {
                        var value = element.Current; if (value.ProcessId != Environment.ProcessId) throw new InvalidOperationException("Foreign task UIA provider");
                        rows[string.Join(".", element.GetRuntimeId())] = new(value.Name, value.HelpText, value.AutomationId, value.ControlType.ProgrammaticName, value.IsEnabled, value.IsOffscreen, value.HasKeyboardFocus);
                    }
                return rows.Values.ToList();
            }).WaitAsync(TimeSpan.FromSeconds(15));
        }
        private sealed class Desktop : IDesktopManager
        {
            public bool IsOverlayOpen { get; set; } public bool IsEnabled => true;
            public void Initialize() { } public void SetPath(string path) => throw new InvalidOperationException();
            public void ResetPosition(bool displayChanged) { } public void ToggleOverlay() { }
        }
        private sealed class ScenarioCommands : ICommandService
        {
            internal int Calls; internal string Last;
            public IReadOnlyCollection<ICairoCommandInfo> Commands => Array.Empty<ICairoCommandInfo>();
            public event EventHandler<CommandInvokedEventArgs> CommandInvoked { add { } remove { } }
            public void Start() { } public void Dispose() { }
            public bool InvokeCommand(string identifier, params (string name, object value)[] args) { Calls++; Last = identifier; return identifier == "ToggleDesktopOverlay"; }
        }
        public class Catalog : DispatchProxy
        {
            internal AppGrabberService Stored;
            internal int Adds; internal string[] Added;
            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (method.Name == "AddByPath") { Adds++; Added = args[0] as string[]; return null; }
                return method.Name switch
                { "get_CategoryList" => Stored.CategoryList, "get_QuickLaunch" => Stored.QuickLaunch, "get_QuickLaunchManager" => Stored.QuickLaunchManager, _ => throw new InvalidOperationException("Unapproved catalog operation") };
            }
        }
    }
}
