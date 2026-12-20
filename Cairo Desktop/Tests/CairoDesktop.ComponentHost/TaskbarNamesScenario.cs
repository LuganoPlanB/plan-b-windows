// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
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
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Taskbar;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Tests.Fixtures;
using ManagedShell.WindowsTasks;

namespace CairoDesktop.Testing
{
    // Program.Guard precedes construction. This host never creates an appbar,
    // ShellManager or TasksService, and never enumerates other applications.
    internal static class TaskbarNamesScenario
    {
        private static string stage = "setup";
        private static readonly List<object> observations = new List<object>();
        private static readonly Dictionary<string, object> report = new Dictionary<string, object>();
        private static int assertions;
        private sealed class SurfaceCheckFailure : Exception
        { internal string CheckId { get; } internal SurfaceCheckFailure(string check) => CheckId = check; }
        private sealed class SurfaceWaitFailure : TimeoutException
        { internal string CheckId { get; } internal SurfaceWaitFailure(string check) => CheckId = check; }
        private static string FailureCheckId(Exception error) => error is SurfaceCheckFailure check ? check.CheckId : (error as SurfaceWaitFailure)?.CheckId;
        private static void Require(bool value, string check)
        { assertions++; if (!value) throw new SurfaceCheckFailure(check); }

        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Window host = null;
            TaskDisplayNames names = null;
            WindowMetadataService metadata = null;
            HoldingContext publications = null;
            var fixtures = new List<Fixture>();
            var cleared = new HashSet<IntPtr>();
            var errors = new ConcurrentQueue<string>();
            app.DispatcherUnhandledException += (_, args) => { errors.Enqueue(args.Exception.GetType().FullName); args.Handled = true; };
            bool success = false;
            try
            {
                typeof(Settings).GetField("_isInitializing", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
                var settings = new Settings();
                typeof(Settings).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, settings);
                settings.Language = "en_US"; settings.EnableTaskbarThumbnails = false; settings.ShowTaskbarLabels = true; settings.TaskbarGroupingStyle = 1;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                var area = SystemParameters.WorkArea;
                host = new Window { Title = "Task application names", ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
                    Left = area.Left + 24, Top = area.Top + 24, Width = Math.Min(1120, area.Width - 48), Height = Math.Min(650, area.Height - 48),
                    WindowStartupLocation = WindowStartupLocation.Manual, Background = (Brush)app.Resources["MenuBackgroundGradient"] };
                var root = new StackPanel { Margin = new Thickness(12) };
                host.Content = root;
                var members = new ObservableCollection<object>();
                var definitions = new[] { ("Firefox", "PlanB.Fixture.Firefox"), ("Firefox", "PlanB.Fixture.Firefox"),
                    ("Word", "PlanB.Fixture.Word"), ("Word", "PlanB.Fixture.Word"), ("Terminal", "PlanB.Fixture.Terminal"),
                    ("Terminal", "PlanB.Fixture.Terminal"), ("制作", "PlanB.Fixture.Localized"), ("", "PlanB.Fixture.Missing") };
                for (int i = 0; i < definitions.Length; i++)
                {
                    var target = new Window { Title = AppNamePrivacyFixtures.Canaries[i % 5].UnsafeProjection,
                        WindowStyle = WindowStyle.None, ShowInTaskbar = false, Width = 96, Height = 64,
                        Left = area.Right - 120, Top = area.Bottom - 90, Content = new TextBlock { Text = "Synthetic window", Background = Brushes.White } };
                    new WindowInteropHelper(target).EnsureHandle();
                    var handle = new WindowInteropHelper(target).Handle;
                    var window = ManagedWindow(handle, target.Title, definitions[i].Item2);
                    fixtures.Add(new Fixture(window, target, definitions[i].Item1));
                    SetId(handle, definitions[i].Item2); members.Add(window);
                }
                var missing = ManagedWindow(IntPtr.Zero, "Budget-private-2026.xlsx", "Missing-process");
                fixtures.Add(new Fixture(missing, null, "Application")); members.Add(missing);
                var aliases = definitions.Where(x => x.Item1.Length > 0).Distinct().Select(x => new KeyValuePair<string, string>(x.Item2, x.Item1))
                    .Append(new KeyValuePair<string, string>("PlanB.Fixture.Firefox.Changed", "Firefox"));
                metadata = new WindowMetadataService(new WindowIdentityLookup(), null);
                publications = new HoldingContext(app.Dispatcher);
                names = new TaskDisplayNames(members, metadata, value => ((ApplicationWindow)value).Handle, publications,
                    new AppNameResolver(new AppNameAliases(aumids: aliases)));
                var categories = new TaskCategoryNames(new[] { "Editors", "Documents", "制作" });
                var source = new ListCollectionView(members);
                source.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ApplicationWindow.Category)));
                var popupSource = new ListCollectionView(members);
                popupSource.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ApplicationWindow.Category)));
                stage = "task-lists";
                var bar = new TaskWindowList { Settings = settings, Names = names, Categories = categories, ItemsSource = source, ButtonWidth = 105, Height = 55, Margin = new Thickness(12, 0, 12, 0) };
                AutomationProperties.SetAutomationId(bar, "taskbar-names-bar");
                var menu = new TaskWindowList { Settings = settings, Names = names, Categories = categories, ItemsSource = popupSource, PopupMode = true, Width = 460 };
                AutomationProperties.SetAutomationId(menu, "taskbar-names-popup");
                var popup = new Popup { PlacementTarget = root, Placement = PlacementMode.Relative, HorizontalOffset = 10, VerticalOffset = 80,
                    AllowsTransparency = true, StaysOpen = true, Child = new Border { Background = (Brush)app.Resources["MenuBackgroundGradient"], Child = menu, Padding = new Thickness(4) } };
                root.Children.Add(new TextBlock { Text = "Running applications", Foreground = Brushes.White, Margin = new Thickness(3) });
                root.Children.Add(bar);
                var thumbnails = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 360, 0, 0) };
                stage = "task-thumbnails";
                foreach (var fixture in new[] { fixtures[0], fixtures[2], fixtures[4] })
                {
                    var thumbnail = new TaskThumbnail { DataContext = fixture.Window, Margin = new Thickness(8) };
                    ((FrameworkElement)thumbnail.FindName("dwmThumbnail")).Height = 48; // Compact fixture surface; this scenario measures captions, not live imagery.
                    TaskNameBinding.SetOwner(thumbnail, names); thumbnails.Children.Add(thumbnail);
                }
                root.Children.Add(thumbnails);
                host.Loaded += async (_, _) =>
                {
                    try
                    {
                        stage = "initial-paint";
                        popup.IsOpen = true;
                        await ComponentScenario.Present(host);
                        Require(bar.IsLoaded && Descendants<TaskButton>(bar).Any(), "Real loaded task buttons");
                        await Check(host, root, popup, "initial", output);
                        Require(Descendants<TaskButton>(bar).All(button => TaskNameBinding.GetDisplayName(button) == "Application"), "No provisional names");
                        stage = "negative-control";
                        await NegativeControl(host, root, popup, Descendants<TaskButton>(bar).First(), output);
                        stage = "async-publication";
                        await Wait(() => publications.Count >= members.Count * 2, 20);
                        publications.Release();
                        await Wait(() => fixtures.Where(f => f.Expected.Length > 0).All(f => names.GetName(f.Window).Name.Label == f.Expected), 20);
                        await ComponentScenario.Present(host);
                        popup.IsOpen = true; await ComponentScenario.Present(host);
                        await Check(host, root, popup, "resolved", output);
                        var resolvedAutomation = await Uia(host, popup);
                        Require(fixtures.Where(f => f.Expected.Length > 0).All(f => resolvedAutomation.Any(value => value.Name == f.Expected + " · " + names.GetOrdinal(f.Window))), "Expected application and ordinal UIA names");
                        Require(resolvedAutomation.Any(value => value.Type == "ControlType.ListItem") && resolvedAutomation.Any(value => value.Type == "ControlType.Group"), "Actual list item and group automation providers");
                        Require(Descendants<TaskButton>(bar).Where(button => button.DataContext is ApplicationWindow).All(button =>
                            TaskNameBinding.GetDisplayName(button) == names.GetName(button.DataContext).Name.Label), "Same direct labels");
                        stage = "queued-thumbnail-action";
                        var queuedThumbnail = (TaskThumbnail)thumbnails.Children[0];
                        var queuedPeer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(queuedThumbnail);
                        var queuedInvoke = (System.Windows.Automation.Provider.IInvokeProvider)queuedPeer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke);
                        var foreground = GetForegroundWindow();
                        queuedInvoke.Invoke(); queuedThumbnail.DataContext = fixtures[2].Window;
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(GetForegroundWindow() == foreground, "Queued thumbnail rebind cannot select replacement HWND");
                        queuedThumbnail.DataContext = fixtures[0].Window;
                        queuedInvoke.Invoke(); queuedThumbnail.IsEnabled = false; queuedThumbnail.IsEnabled = true;
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(GetForegroundWindow() == foreground, "Disabled and re-enabled thumbnail cancels prior invocation");
                        observations.Add(new { scenario = "queued-thumbnail-action", cancelledRebind = true, cancelledDisable = true });
                        stage = "identity-refresh";
                        await Idle(names).WaitAsync(TimeSpan.FromSeconds(10));
                        SetId(fixtures[0].Window.Handle, "PlanB.Fixture.Terminal"); names.RefreshIdentities();
                        await Wait(() => names.GetName(fixtures[0].Window).Name.Label == "Terminal", 20);
                        await Check(host, root, popup, "changed-identity", output);
                        await Idle(names).WaitAsync(TimeSpan.FromSeconds(10));
                        SetId(fixtures[0].Window.Handle, "PlanB.Fixture.Firefox"); names.RefreshIdentities();
                        await Wait(() => names.GetName(fixtures[0].Window).Name.Label == "Firefox", 20);
                        stage = "title-churn";
                        foreach (var fixture in fixtures)
                            foreach (var canary in AppNamePrivacyFixtures.Canaries)
                            {
                                typeof(ApplicationWindow).GetField("_title", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(fixture.Window, canary.UnsafeProjection);
                                fixture.Window.OnPropertyChanged("Title");
                            }
                        await Check(host, root, popup, "title-churn", output);
                        stage = "simulated-monitors";
                        var monitorPolicy = typeof(TaskWindowList).Assembly.GetType("CairoDesktop.Taskbar.TaskbarFilter").GetMethod("MatchesScreen", BindingFlags.NonPublic | BindingFlags.Static);
                        source.Filter = value =>
                        {
                            int index = fixtures.FindIndex(fixture => ReferenceEquals(fixture.Window, value));
                            return (bool)monitorPolicy.Invoke(null, new object[] { true, index % 2 == 0, index != 1 });
                        };
                        await ComponentScenario.Present(host);
                        Require(source.Count < popupSource.Count && source.Contains(fixtures[1].Window), "Primary fallback includes simulated orphan monitor");
                        await Check(host, root, popup, "simulated-monitor-orphan", output);
                        source.Filter = null;
                        stage = "closure-during-publication";
                        await Idle(names).WaitAsync(TimeSpan.FromSeconds(10)); publications.Hold();
                        var closingNative = new Window { Title = "title-CANARY-L1 closure", ShowInTaskbar = false, WindowStyle = WindowStyle.None, Width = 96, Height = 64 };
                        new WindowInteropHelper(closingNative).EnsureHandle();
                        var closingHandle = new WindowInteropHelper(closingNative).Handle;
                        var closingWindow = ManagedWindow(closingHandle, closingNative.Title, "PlanB.Fixture.Firefox");
                        fixtures.Add(new Fixture(closingWindow, closingNative, "Firefox"));
                        SetId(closingHandle, "PlanB.Fixture.Firefox"); members.Add(closingWindow);
                        await Wait(() => publications.Count >= 2, 20);
                        await Check(host, root, popup, "held-publication", output);
                        members.RemoveAt(members.Count - 1);
                        SetId(closingHandle, null); closingNative.Close(); cleared.Add(closingHandle);
                        publications.Release(); await ComponentScenario.Present(host);
                        Require(names.GetName(closingWindow) == null, "Retired window cannot publish");
                        await Check(host, root, popup, "closed-publication", output);
                        foreach (int mode in new[] { 0, 1, 2 })
                        {
                            stage = "group-mode-" + mode;
                            settings.TaskbarGroupingStyle = mode;
                            await ComponentScenario.Present(host);
                            await Check(host, root, popup, "mode-" + mode + "-old-key", output);
                            // Simulate the category provider finishing a live regroup after its setting changed.
                            foreach (var fixture in fixtures) fixture.Window.Category = mode == 0 ?
                                (fixture.Expected == "Word" ? "Documents" : fixture.Expected == "制作" ? "制作" : "Editors") : "PlanB.Fixture." + fixture.Expected;
                            source.Refresh(); popupSource.Refresh();
                            await ComponentScenario.Present(host);
                            if (mode == 2)
                            {
                                // Keep the popup closed: its direct entries must not hide
                                // absent or indistinguishable combined GroupItem peers.
                                popup.IsOpen = false;
                                var originalOrder = source.Cast<ApplicationWindow>().Select(window => window.Handle).ToArray();
                                var originalOrdinals = members.Cast<ApplicationWindow>().Select(window => names.GetOrdinal(window)).ToArray();
                                source.Filter = value => !ReferenceEquals(value, fixtures[1].Window);
                                await ComponentScenario.Present(host);
                                await CheckCombined(host, root, popup, source, names, "one-firefox", output);
                                Require(source.Groups.Cast<CollectionViewGroup>().Single(group => group.Items.Contains(fixtures[0].Window)).Items.Count == 1, "One Firefox combined entry");
                                source.Filter = null;
                                await ComponentScenario.Present(host);
                                await CheckCombined(host, root, popup, source, names, "two-firefox", output);
                                Require(source.Groups.Cast<CollectionViewGroup>().Single(group => group.Items.Contains(fixtures[0].Window)).Items.Count == 2, "Two Firefox combined entries");
                                Require(originalOrder.SequenceEqual(source.Cast<ApplicationWindow>().Select(window => window.Handle)) && originalOrdinals.SequenceEqual(members.Cast<ApplicationWindow>().Select(window => names.GetOrdinal(window))), "Firefox transitions preserve HWND order and ordinals");
                            }
                            await Check(host, root, popup, "mode-" + mode, output);
                            settings.ShowTaskbarLabels = false;
                            await ComponentScenario.Present(host);
                            await Check(host, root, popup, "mode-" + mode + "-labels-off", output);
                            if (mode == 2) await CheckCombined(host, root, popup, source, names, "labels-off", output);
                            Require(Descendants<TextBlock>(bar).Where(block => block.Name == "WinTitle").All(block => block.Visibility == Visibility.Collapsed), "Hidden labels retain safe text");
                            settings.ShowTaskbarLabels = true;
                            if (mode == 2)
                            {
                                await ComponentScenario.Present(host);
                                await CheckCombined(host, root, popup, source, names, "labels-restored", output);
                                stage = "grouped-navigation";
                                popup.IsOpen = false;
                                var grouped = Descendants<TaskButton>(bar).First(button => button.WindowGroup?.Count > 1);
                                grouped.SelectWindow();
                                var navigation = grouped.ThumbWindow;
                                Require(navigation != null, "Actual grouped task navigation window");
                                navigation.Owner = host; navigation.Left = host.Left + 36; navigation.Top = host.Top + 120;
                                try
                                {
                                    await ComponentScenario.Present(navigation);
                                    var entries = Descendants<TaskThumbnail>(navigation).ToArray();
                                    Require(entries.Length == grouped.WindowGroup.Count && entries.All(entry => entry.IsLoaded && ReferenceEquals(entry.ThumbWindow, navigation)), "Real grouped thumbnail entries and owner bindings");
                                    var projections = Text(navigation).ToArray();
                                    Require(AppNamePrivacyFixtures.FindLeaks(projections).Count == 0 && !projections.Any(value => value?.Contains("PlanB.Fixture.", StringComparison.Ordinal) == true), "Safe grouped thumbnail projections");
                                    var automation = await Uia(navigation, new Popup());
                                    Require(AppNamePrivacyFixtures.FindLeaks(automation.Select(value => value.Name)).Count == 0, "Safe grouped thumbnail UIA");
                                    string entryName = TaskNameBinding.GetAccessibleName(entries[0]);
                                    Require(automation.Any(value => value.Name == entryName && value.Type == "ControlType.Custom"), "Actual invokable thumbnail automation entry");
                                    File.WriteAllText(Path.Combine(output, "uia-grouped-navigation.json"), JsonSerializer.Serialize(automation, new JsonSerializerOptions { WriteIndented = true }));
                                    var navigationHandle = new WindowInteropHelper(navigation).Handle;
                                    var expectedWindow = (ApplicationWindow)entries[0].DataContext;
                                    await Task.Run(() =>
                                    {
                                        var condition = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, entryName), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Custom));
                                        var entry = AutomationElement.FromHandle(navigationHandle).FindFirst(TreeScope.Descendants, condition);
                                        ((InvokePattern)entry.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                                    }).WaitAsync(TimeSpan.FromSeconds(10));
                                    await Wait(() => GetForegroundWindow() == expectedWindow.Handle && !navigation.IsVisible, 5);
                                    Require(grouped.ThumbWindow == null, "Selection closes grouped navigation");
                                    observations.Add(new { scenario = "grouped-navigation", correctNativeTarget = true, entryCount = entries.Length });
                                }
                                finally { if (navigation.IsVisible) navigation.Close(); host.Activate(); }
                                popup.IsOpen = true;
                            }
                        }
                        stage = "selection";
                        popup.IsOpen = false;
                        settings.TaskbarGroupingStyle = 1;
                        await ComponentScenario.Present(host);
                        // Disabled actions and recovery use the same actual control and command source.
                        var recovery = Descendants<TaskButton>(bar).Single(value => ReferenceEquals(value.DataContext, missing));
                        var recoveryButton = (Button)recovery.FindName("btn");
                        recoveryButton.IsEnabled = false;
                        await Check(host, root, popup, "disabled", output);
                        Require(!(await Uia(host, popup)).Single(value => value.Type == "ControlType.Button" && value.Name == AutomationProperties.GetName(recoveryButton)).Enabled, "Disabled task action observed by UIA");
                        recovery.Settings = null;
                        Require(recovery.WindowGroup == null, "Missing settings detach command source");
                        recovery.Settings = settings;
                        recovery.DataContext = fixtures[0].Window;
                        recoveryButton.IsEnabled = true;
                        Require(ReferenceEquals(recovery.WindowGroup[0], fixtures[0].Window), "Recovered context binds correct target");
                        Require(TaskNameBinding.GetDisplayName(recovery) == "Firefox", "Recovered safe label");
                        TaskNameBinding.SetOwner(recovery, null);
                        Require(TaskNameBinding.GetDisplayName(recovery) == "Application", "Missing owner has safe placeholder before paint");
                        recovery.ClearValue(TaskNameBinding.OwnerProperty);
                        Require(TaskNameBinding.GetDisplayName(recovery) == "Firefox", "Inherited owner restored");
                        recovery.ClearValue(FrameworkElement.DataContextProperty);
                        foreach (var fixture in fixtures.Where(f => f.Native != null).Take(1))
                        { HostedDesktopNative.ShowWindow(fixture.Window.Handle, 6); } // Minimize only an owned synthetic HWND.
                        foreach (var fixture in fixtures.Where(f => f.Native != null && f.Expected.Length > 0 && !cleared.Contains(f.Window.Handle)))
                        {
                            var button = Descendants<TaskButton>(bar).Single(value => ReferenceEquals(value.DataContext, fixture.Window));
                            var inner = (Button)button.FindName("btn");
                            Require(ReferenceEquals(button.WindowGroup[0], fixture.Window), "Original command source");
                            string accessible = AutomationProperties.GetName(inner);
                            var hostHandle = new WindowInteropHelper(host).Handle;
                            await Task.Run(() =>
                            {
                                var condition = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                                    new PropertyCondition(AutomationElement.NameProperty, accessible));
                                var matches = AutomationElement.FromHandle(hostHandle).FindAll(TreeScope.Descendants, condition);
                                if (matches.Count != 1) throw new InvalidOperationException("Unique task automation action");
                                ((InvokePattern)matches[0].GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                            }).WaitAsync(TimeSpan.FromSeconds(10));
                            await Wait(() => GetForegroundWindow() == fixture.Window.Handle, 5);
                            observations.Add(new { scenario = "selected", fixture = fixtures.IndexOf(fixture), correctNativeTarget = true });
                            host.Activate(); await ComponentScenario.Present(host);
                        }
                        stage = "preview-privacy";
                        await PreviewPrivacy(host, root, popup, bar, names, fixtures, settings, output, options);
                        stage = "layout-and-focus";
                        popup.IsOpen = true;
                        var direct = Descendants<TaskButton>(bar).First(); var directButton = (Button)direct.FindName("btn");
                        directButton.Focus(); Require(directButton.IsKeyboardFocused, "Task keyboard focus");
                        var keyboardAutomation = await Uia(host, popup);
                        Require(keyboardAutomation.Any(value => value.Focused && value.Type == "ControlType.Button" && value.Name == AutomationProperties.GetName(directButton)), "Focused task action observed by real UIA");
                        File.WriteAllText(Path.Combine(output, "uia-keyboard-focused.json"), JsonSerializer.Serialize(keyboardAutomation, new JsonSerializerOptions { WriteIndented = true }));
                        var focused = Keyboard.FocusedElement;
                        directButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                        Require(host.IsKeyboardFocusWithin && !ReferenceEquals(focused, Keyboard.FocusedElement), "Keyboard moves within task surface");
                        string themePath = Path.GetFullPath(Path.Combine(options["binary-directory"], "Themes", "Flat.xaml"));
                        Require(File.Exists(themePath) && (File.GetAttributes(themePath) & FileAttributes.ReparsePoint) == 0, "Reviewed loose theme file");
                        object oldGroupBrush = app.Resources["TaskGroupBorder"];
                        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(themePath, UriKind.Absolute) });
                        Require(!ReferenceEquals(oldGroupBrush, app.Resources["TaskGroupBorder"]) && app.Resources["TaskGroupBorder"] is SolidColorBrush changed && changed.Color == Color.FromArgb(0x77, 0, 0, 0), "Shipped theme resource changed");
                        report["theme"] = new { source = "Themes/Flat.xaml", sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(themePath))), resourceChanged = true };
                        await ComponentScenario.Present(host);
                        await Check(host, root, popup, "theme-swap", output);
                        var groupBounds = Descendants<GroupItem>(menu).Select(group => group.TransformToAncestor(menu).TransformBounds(new Rect(group.RenderSize))).ToArray();
                        Require(groupBounds.Length >= 2 && groupBounds.Zip(groupBounds.Skip(1), (a, b) => b.Top >= a.Bottom - 1).All(value => value), "Popup groups stack vertically");
                        var measured = root.PointToScreen(new Point()); var end = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
                        Require(end.Y - measured.Y > 0 && end.X - measured.X > 0, "Nonempty task surface");
                        var finalAutomation = await Uia(host, popup);
                        File.WriteAllText(Path.Combine(output, "taskbar-names-" + (options["expected-dpi"] == "96" ? "Low" : "High") + ".uia.json"), JsonSerializer.Serialize(finalAutomation, new JsonSerializerOptions { WriteIndented = true }));
                        Capture(host, root, popup, output, options);
                        Require(errors.IsEmpty, "No asynchronous WPF faults");
                        report["status"] = "passed"; success = true;
                    }
                    catch (Exception error) { report["failure"] = new { stage, type = error.GetType().FullName, hresult = error.HResult, checkId = FailureCheckId(error), diagnostic = ComponentFailure.Describe(error) }; }
                    finally
                    {
                        popup.IsOpen = false;
                        names.Dispose(); metadata.Dispose(); publications.Dispose();
                        try { await Task.WhenAll(Idle(names), Idle(metadata)).WaitAsync(TimeSpan.FromSeconds(10)); }
                        catch (Exception error) { success = false; report["settlementFailure"] = error.GetType().FullName; }
                        Cleanup();
                        host.Close(); app.Shutdown();
                    }
                };
                stage = "host-show"; host.Show(); app.Run();
            }
            catch (Exception error) { report["failure"] = new { stage, type = error.GetType().FullName, hresult = error.HResult, checkId = FailureCheckId(error), diagnostic = ComponentFailure.Describe(error) }; }
            finally
            {
                names?.Dispose(); metadata?.Dispose(); publications?.Dispose();
                Cleanup();
                host?.Close();
                if (!errors.IsEmpty) { success = false; report["eventFaults"] = errors.Distinct().ToArray(); }
                report["status"] = success ? "passed" : "failed";
                report["component"] = "TaskbarNames"; report["variant"] = "after"; report["loadMode"] = "cold";
                report["assertions"] = assertions; report["observations"] = observations;
                report["profileUnchanged"] = !File.Exists(Program.ProfileSettingsPath());
                if (File.Exists(Program.ProfileSettingsPath())) { success = false; report["status"] = "failed"; }
                report["binaries"] = new[] { "CairoDesktop.Taskbar.dll", "CairoDesktop.Infrastructure.dll", "CairoDesktop.Common.dll" }.ToDictionary(name => name,
                    name => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(options["binary-directory"], name)))));
                File.WriteAllText(Path.Combine(output, "TaskbarNames-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return success ? 0 : 1;

            void Cleanup()
            {
                foreach (var fixture in fixtures)
                {
                    if (fixture.Native == null || cleared.Contains(fixture.Window.Handle)) continue;
                    try { SetId(fixture.Window.Handle, null); }
                    catch (Exception error) { success = false; report["cleanupFailure"] = error.GetType().FullName; }
                    finally
                    {
                        try { fixture.Native.Close(); cleared.Add(fixture.Window.Handle); }
                        catch (Exception error) { success = false; report["closeFailure"] = error.GetType().FullName; }
                    }
                }
            }
        }

        private static async Task PreviewPrivacy(Window host, FrameworkElement root, Popup popup, TaskWindowList bar,
            TaskDisplayNames names, List<Fixture> fixtures, Settings settings, string output, Dictionary<string, string> options)
        {
            popup.IsOpen = false;
            var button = Descendants<TaskButton>(bar).Single(value => ReferenceEquals(value.DataContext, fixtures[0].Window));
            var inner = (Button)button.FindName("btn");
            var native = new PreviewCalls();
            int openKeys = 0, selectKeys = 0, navigationKeys = 0, popupClosed = 0;
            var popupObservers = new List<(Window Window, EventHandler Closed)>();
            System.Windows.Input.KeyEventHandler openObserver = null, selectObserver = null, navigationObserver = null;
            button.PreviewNativeDecorator = value => new CountedPreview(value, native);
            GetCursorPos(out var cursor);
            TaskThumbWindow navigation = null;
            void KeyboardSnapshot(string point)
            {
                var current = button.ThumbWindow;
                native.Keyboard.Add(new { point, openKeys, selectKeys, navigationKeys, popupClosed,
                    buttonLoaded = button.IsLoaded, buttonEnabled = button.IsEnabled, button.ListMode, groupCount = button.WindowGroup?.Count ?? 0,
                    innerFocused = inner.IsKeyboardFocused, innerHasFocus = inner.IsKeyboardFocusWithin, modifiers = (int)Keyboard.Modifiers,
                    hostForeground = GetForegroundWindow() == new WindowInteropHelper(host).Handle,
                    nativeFocusIsHost = GetFocus() == new WindowInteropHelper(host).Handle,
                    popupPresent = current != null, popupVisible = current?.IsVisible == true, popupLoaded = current?.IsLoaded == true,
                    popupHasFocus = current?.IsKeyboardFocusWithin == true, popupAnimating = current?.IsAnimating == true,
                    popupForeground = current != null && GetForegroundWindow() == new WindowInteropHelper(current).Handle,
                    captionFocused = Keyboard.FocusedElement is TaskThumbnail,
                    focusType = Keyboard.FocusedElement?.GetType().FullName,
                    focusedTabStop = Keyboard.FocusedElement is Control focused && focused.IsTabStop,
                    closeTimerPending = (typeof(TaskButton).GetField("closeThumbTimer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(button) as DispatcherTimer)?.IsEnabled == true,
                    hoverTimerPending = (typeof(TaskButton).GetField("thumbTimer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(button) as DispatcherTimer)?.IsEnabled == true,
                    nativeAcquisitions = native.Acquisitions, nativeActive = native.Active.Count });
            }
            var groupMembers = new ObservableCollection<object>(fixtures.Take(6).Select(value => (object)value.Window));
            using var group = new TaskGroup(new ReadOnlyObservableCollection<object>(groupMembers), names, settings: settings);
            try
            {
                native.Phase = "disabled-hover";
                MovePointer(inner); await Wait(() => inner.IsMouseOver, 5);
                await Task.Delay(SystemParameters.MouseHoverTime + TimeSpan.FromMilliseconds(150));
                Require(button.ThumbWindow == null && native.Acquisitions == 0, "Disabled single hover makes zero native calls");
                native.Phase = "disable-during-delay";
                MovePointer(root, root.ActualWidth - 8, root.ActualHeight - 8);
                await Wait(() => !inner.IsMouseOver, 5);
                settings.EnableTaskbarThumbnails = true; MovePointer(inner);
                var timer = (DispatcherTimer)typeof(TaskButton).GetField("thumbTimer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(button);
                await Wait(() => inner.IsMouseOver && timer.IsEnabled, 5);
                Require(timer.IsEnabled, "Real hover delay pending before disable");
                settings.EnableTaskbarThumbnails = false;
                await Task.Delay(SystemParameters.MouseHoverTime + TimeSpan.FromMilliseconds(150));
                Require(!timer.IsEnabled && button.ThumbWindow == null && native.Acquisitions == 0, "Disable cancels pending hover before native capture");

                native.Phase = "enabled-single";
                MovePointer(root, root.ActualWidth - 8, root.ActualHeight - 8);
                await Wait(() => !inner.IsMouseOver, 5);
                settings.EnableTaskbarThumbnails = true; MovePointer(inner);
                await Wait(() => button.ThumbWindow != null && native.Active.Count == 1, 10);
                navigation = button.ThumbWindow;
                Require(native.Registered > 0 && native.Refreshed > 0, "Real positive thumbnail registration and refresh");
                var entry = Descendants<TaskThumbnail>(navigation).Single();
                native.Phase = "setter-does-not-authorize";
                var image = Descendants<DwmThumbnail>(entry).Single();
                image.SourceWindowHandle = IntPtr.Zero;
                image.SourceWindowHandle = fixtures[2].Window.Handle;
                int noGrant = native.Acquisitions;
                await ComponentScenario.Present(navigation);
                Require(native.Active.Count == 0 && native.Acquisitions == noGrant, "Retargeting public handle through zero cannot reuse permission");
                settings.EnableTaskbarThumbnails = false; settings.EnableTaskbarThumbnails = true;
                await Wait(() => native.Active.Count == 1, 5);
                native.Phase = "native-registration-failure";
                settings.EnableTaskbarThumbnails = false; native.ZeroNextRegistration = true;
                settings.EnableTaskbarThumbnails = true;
                await Wait(() => !native.ZeroNextRegistration, 5);
                Require(native.Active.Count == 0, "Failed registration retains no native image");
                int failedRegistration = native.Acquisitions;
                await ComponentScenario.Present(navigation);
                Require(native.Acquisitions == failedRegistration, "Failed registration does not repeat from stale callbacks");
                settings.EnableTaskbarThumbnails = false; settings.EnableTaskbarThumbnails = true;
                await Wait(() => native.Active.Count == 1, 5);
                MovePointer(entry); await Wait(() => native.Peeked > 0, 5);
                MovePointer(entry, 20, 10); await Wait(() => entry.IsMouseOver, 5);
                native.Phase = "disable-open";
                settings.EnableTaskbarThumbnails = false;
                Require(native.Active.Count == 0 && native.PeekStopped > 0, "Disable synchronously releases native image and Peek");
                int stopped = native.Acquisitions;
                await ComponentScenario.Present(navigation);
                Require(native.Acquisitions == stopped && Descendants<DwmThumbnail>(navigation).All(value => value.Visibility == Visibility.Collapsed), "Disabled layout and render callbacks make zero capture calls");
                native.Phase = "reenabled-fresh";
                settings.EnableTaskbarThumbnails = true;
                await Wait(() => native.Active.Count == 1, 5);
                Require(native.Registered > 1, "Reenable creates a fresh native thumbnail");
                native.Phase = "native-refresh-failure";
                native.FailNextRefresh = true; image.Refresh();
                Require(native.Active.Count == 0 && navigation.IsVisible, "Native refresh failure releases image and preserves caption navigation");
                int failedRefresh = native.Acquisitions;
                await ComponentScenario.Present(navigation);
                Require(native.Acquisitions == failedRefresh, "Failed native refresh is not repeated by stale layout callbacks");
                settings.EnableTaskbarThumbnails = false; settings.EnableTaskbarThumbnails = true;
                await Wait(() => native.Active.Count == 1, 5);
                native.Phase = "per-window-suppression";
                names.Previews.SetSuppressed(fixtures[0].Window, true);
                Require(native.Active.Count == 0 && navigation.IsVisible, "Per-window suppression retains caption navigation");
                stopped = native.Acquisitions;
                await ComponentScenario.Present(navigation);
                Require(native.Acquisitions == stopped, "Suppressed per-window entry makes zero native calls");
                names.Previews.SetSuppressed(fixtures[0].Window, false);
                await Wait(() => native.Active.Count == 1, 5);
                native.Phase = "same-label-identity";
                long revision = names.GetName(fixtures[0].Window).IdentityRevision;
                int released = native.Released;
                SetId(fixtures[0].Window.Handle, "PlanB.Fixture.Firefox.Changed"); names.RefreshIdentities();
                await Wait(() => names.GetName(fixtures[0].Window).IdentityRevision > revision && native.Released > released, 10);
                Require(names.GetName(fixtures[0].Window).Name.Label == "Firefox", "Silent identity replacement has same safe name");
                await Wait(() => native.Active.Count == 1, 5);
                SetId(fixtures[0].Window.Handle, "PlanB.Fixture.Firefox"); names.RefreshIdentities();
                await Idle(names).WaitAsync(TimeSpan.FromSeconds(10)); await ComponentScenario.Present(navigation);
                native.Phase = "queued-identity-action";
                var actionPeer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(entry);
                var action = (System.Windows.Automation.Provider.IInvokeProvider)actionPeer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke);
                var beforeAction = GetForegroundWindow(); action.Invoke();
                names.GetName(fixtures[0].Window).Invalidate();
                await Dispatcher.Yield(DispatcherPriority.Background);
                Require(GetForegroundWindow() == beforeAction && navigation.IsVisible && native.Active.Count == 0, "Queued action rejects changed identity on same window object");
                names.RefreshIdentities();
                await Wait(() => names.GetName(fixtures[0].Window).HasIdentity && native.Active.Count == 1, 5);
                native.Phase = "close"; navigation.Close(); navigation = null;
                Require(native.Active.Count == 0, "Close synchronously unregisters preview");

                native.Phase = "large-group";
                button.DataContext = group;
                MovePointer(root, root.ActualWidth - 8, root.ActualHeight - 8);
                await Wait(() => !inner.IsMouseOver, 5); MovePointer(inner);
                await Wait(() => inner.IsMouseOver && timer.IsEnabled, 5);
                int globalNotices = 0;
                PropertyChangedEventHandler observed = (_, _) => globalNotices++;
                names.PropertyChanged += observed;
                try
                {
                    groupMembers.RemoveAt(5);
                    Require(!timer.IsEnabled && globalNotices == 0, "Group-only membership change cancels pending hover without global names event");
                    groupMembers.Add(fixtures[5].Window);
                }
                finally { names.PropertyChanged -= observed; }
                stopped = native.Acquisitions;
                await Task.Delay(SystemParameters.MouseHoverTime + TimeSpan.FromMilliseconds(150));
                Require(button.ThumbWindow == null && native.Acquisitions == stopped, "Stale group hover tick cannot open or capture");
                button.SelectWindow(); navigation = button.ThumbWindow;
                await ComponentScenario.Present(navigation);
                stopped = native.Acquisitions;
                Require(group.Windows.Count == 6 && native.Active.Count == 0 && !navigation.ShowThumbnails, "More than five entries use captions only");
                await ComponentScenario.Present(navigation);
                Require(native.Acquisitions == stopped, "Large group has zero native capture calls");
                groupMembers.RemoveAt(5);
                await Wait(() => native.Active.Count == 5, 5);
                groupMembers.Add(fixtures[5].Window);
                Require(native.Active.Count == 0, "Returning to six entries releases all native thumbnails synchronously");
                navigation.Close(); navigation = null;
                groupMembers.RemoveAt(5); groupMembers.RemoveAt(4); groupMembers.RemoveAt(3); groupMembers.RemoveAt(2);

                native.Phase = "native-cleanup-failure";
                button.SelectWindow(); navigation = button.ThumbWindow;
                await Wait(() => native.Active.Count == 2, 5);
                native.FailNextUnregister = true;
                settings.EnableTaskbarThumbnails = false;
                Require(button.ThumbWindow == null && native.Active.Count == 0 && button.PreviewFailed, "Uncertain cleanup synchronously tears down native destination");
                navigation = null; stopped = native.Acquisitions;
                button.SelectWindow(); navigation = button.ThumbWindow;
                await ComponentScenario.Present(navigation);
                Require(navigation.IsVisible && native.Acquisitions == stopped && native.Active.Count == 0, "After failed cleanup caption navigation reopens without native images");
                navigation.Close(); navigation = null;

                native.Phase = "disabled-keyboard";
                settings.EnableTaskbarThumbnails = true; // clear the isolated native-failure fallback while closed
                settings.EnableTaskbarThumbnails = false;
                Require(!button.PreviewFailed && button.ThumbWindow == null, "Global preview-off keyboard check starts with healthy closed button");
                int beforeKeyboard = native.Acquisitions;
                openObserver = (_, args) =>
                {
                    if (args.Key != System.Windows.Input.Key.Enter) return;
                    openKeys++;
                    native.Keyboard.Add(new { point = "open-preview-keydown", handled = args.Handled });
                    var opened = button.ThumbWindow;
                    if (opened != null && !popupObservers.Any(value => ReferenceEquals(value.Window, opened)))
                    {
                        EventHandler closed = (_, _) => { popupClosed++; KeyboardSnapshot("popup-closed"); };
                        opened.Closed += closed; popupObservers.Add((opened, closed));
                    }
                    KeyboardSnapshot("open-key-delivered");
                };
                inner.AddHandler(Keyboard.PreviewKeyDownEvent, openObserver, true);
                host.Activate(); MovePointer(root, root.ActualWidth - 8, root.ActualHeight - 8);
                await Wait(() => !inner.IsMouseOver, 5, "preview-keyboard-pointer-out"); inner.Focus();
                await Wait(() => inner.IsKeyboardFocused && GetForegroundWindow() == new WindowInteropHelper(host).Handle, 5, "preview-keyboard-host-foreground");
                Require(inner.IsKeyboardFocused && GetForegroundWindow() == new WindowInteropHelper(host).Handle, "Owned task button focused before keyboard input");
                KeyboardSnapshot("before-open-input");
                native.Phase = "disabled-keyboard-open-input";
                SendKey(host, inner, 0x0D, "preview-keyboard-open", native.Keyboard);
                await Wait(() => openKeys > 0, 5, "preview-keyboard-open-wpf-delivery");
                KeyboardSnapshot("after-open-wpf-delivery");
                native.Phase = "disabled-keyboard-open-popup";
                await Wait(() => button.ThumbWindow?.IsVisible == true, 5, "preview-keyboard-popup-created"); navigation = button.ThumbWindow;
                KeyboardSnapshot("popup-created");
                native.Phase = "disabled-keyboard-popup-presentation";
                try { await ComponentScenario.Present(navigation); }
                catch (TimeoutException) { throw new SurfaceWaitFailure("preview-keyboard-popup-presentation"); }
                KeyboardSnapshot("popup-presented");
                await Wait(() => navigation.IsKeyboardFocusWithin && Keyboard.FocusedElement is TaskThumbnail, 5, "preview-keyboard-current-caption-focused");
                Require(navigation.IsKeyboardFocusWithin && Keyboard.FocusedElement is TaskThumbnail && native.Active.Count == 0 && native.Acquisitions == beforeKeyboard, "Keyboard opens focused caption-only group navigation with zero native calls");
                await Wait(() => !navigation.IsAnimating, 5, "preview-keyboard-popup-animation");
                var captions = Descendants<TaskThumbnail>(navigation).ToArray();
                var captionItems = Descendants<TaskThumbnailItems>(navigation).Single();
                Require(!captionItems.Focusable && !captionItems.IsTabStop && captions.Length == 2 && captions.All(value => value.Focusable && value.IsTabStop), "Only caption entries are task-navigation tab stops");
                Require(ReferenceEquals(Keyboard.FocusedElement, captions[0]) && ReferenceEquals(captions[0].DataContext, fixtures[0].Window) && ReferenceEquals(captions[1].DataContext, fixtures[1].Window), "Keyboard initially focuses first current caption in member order");
                navigationObserver = (_, args) =>
                {
                    if (args.Key != System.Windows.Input.Key.Tab) return;
                    navigationKeys++; KeyboardSnapshot("caption-tab-key-delivered");
                };
                navigation.AddHandler(Keyboard.PreviewKeyDownEvent, navigationObserver, true);
                native.Phase = "disabled-keyboard-next-caption";
                SendKey(navigation, captions[0], 0x09, "preview-keyboard-tab-next", native.Keyboard);
                await Wait(() => navigationKeys >= 1, 5, "preview-keyboard-tab-next-wpf-delivery");
                await Wait(() => ReferenceEquals(Keyboard.FocusedElement, captions[1]), 5, "preview-keyboard-second-caption-focused");
                var secondFocus = await Uia(navigation, new Popup());
                Require(secondFocus.Any(value => value.Focused && value.Type == "ControlType.Custom" && value.Name == TaskNameBinding.GetAccessibleName(captions[1])), "Real UIA confirms keyboard focus on second caption");
                File.WriteAllText(Path.Combine(output, "task-preview-keyboard-second.json"), JsonSerializer.Serialize(secondFocus, new JsonSerializerOptions { WriteIndented = true }));
                native.Phase = "disabled-keyboard-cycle-caption";
                SendKey(navigation, captions[1], 0x09, "preview-keyboard-tab-cycle", native.Keyboard);
                await Wait(() => navigationKeys >= 2, 5, "preview-keyboard-tab-cycle-wpf-delivery");
                await Wait(() => ReferenceEquals(Keyboard.FocusedElement, captions[0]), 5, "preview-keyboard-first-caption-restored");
                var firstFocus = await Uia(navigation, new Popup());
                Require(firstFocus.Any(value => value.Focused && value.Type == "ControlType.Custom" && value.Name == TaskNameBinding.GetAccessibleName(captions[0])), "Real UIA confirms keyboard cycles to first caption");
                File.WriteAllText(Path.Combine(output, "task-preview-keyboard-first.json"), JsonSerializer.Serialize(firstFocus, new JsonSerializerOptions { WriteIndented = true }));
                var closeTimer = (DispatcherTimer)typeof(TaskButton).GetField("closeThumbTimer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(button);
                await Wait(() => !closeTimer.IsEnabled, 5, "preview-keyboard-hover-close-settled");
                Require(navigation.IsVisible && navigation.IsKeyboardFocusWithin && native.Acquisitions == beforeKeyboard, "Hover close timer preserves focused caption navigation without native capture");
                KeyboardSnapshot("caption-cycle-complete");
                stopped = native.Acquisitions;
                var privacy = (await Uia(host, popup)).Concat(await Uia(navigation, new Popup())).ToArray();
                Require(AppNamePrivacyFixtures.FindLeaks(privacy.SelectMany(value => new[] { value.Name, value.Help })).Count == 0, "Suppressed navigation has safe UIA");
                Require(privacy.Any(value => value.Focused && value.Name == "Firefox · 1"), "Focused safe caption observed by real UIA");
                File.WriteAllText(Path.Combine(output, "task-preview-privacy-" + (options["expected-dpi"] == "96" ? "Low" : "High") + ".uia.json"), JsonSerializer.Serialize(privacy, new JsonSerializerOptions { WriteIndented = true }));
                native.Phase = "disabled-keyboard-privacy-capture";
                Capture(host, root, popup, output, options, "task-preview-privacy", navigation);
                report["previewCapture"] = report["capture"];
                Require(native.Acquisitions == stopped, "Suppressed keyboard and capture evidence cause zero native preview calls");
                Require(GetForegroundWindow() == new WindowInteropHelper(navigation).Handle && navigation.IsKeyboardFocusWithin && Keyboard.FocusedElement is TaskThumbnail, "Owned caption focus rechecked immediately before keyboard selection");
                selectObserver = (_, args) =>
                {
                    if (args.Key != System.Windows.Input.Key.Enter) return;
                    selectKeys++; KeyboardSnapshot("select-key-delivered");
                };
                navigation.AddHandler(Keyboard.PreviewKeyDownEvent, selectObserver, true);
                native.Phase = "disabled-keyboard-select-input";
                KeyboardSnapshot("before-select-input");
                SendKey(navigation, (TaskThumbnail)Keyboard.FocusedElement, 0x0D, "preview-keyboard-select", native.Keyboard);
                await Wait(() => selectKeys > 0, 5, "preview-keyboard-select-wpf-delivery");
                KeyboardSnapshot("after-select-wpf-delivery");
                native.Phase = "disabled-keyboard-selected-target";
                await Wait(() => button.ThumbWindow == null, 5, "preview-keyboard-selection-popup-closed");
                await Wait(() => GetForegroundWindow() == fixtures[0].Window.Handle, 5, "preview-keyboard-selection-target-foreground");
                navigation.RemoveHandler(Keyboard.PreviewKeyDownEvent, selectObserver); selectObserver = null;
                navigation.RemoveHandler(Keyboard.PreviewKeyDownEvent, navigationObserver); navigationObserver = null;
                navigation = null;
                Require(native.Active.Count == 0 && native.Acquisitions == stopped, "Caption keyboard selects exact HWND without preview capture");
                report["previewPrivacy"] = new { status = "passed", native.Registered, native.Refreshed, native.Released, native.Peeked, native.PeekStopped,
                    native.Events, native.Keyboard, activeAtEnd = native.Active.Count, correctCaptionTarget = true };
            }
            catch (Exception)
            {
                KeyboardSnapshot("failure");
                report["previewPrivacyFailure"] = new { phase = native.Phase, native.Events, native.Keyboard, active = native.Active.Count };
                throw;
            }
            finally
            {
                settings.EnableTaskbarThumbnails = false;
                if (openObserver != null) inner.RemoveHandler(Keyboard.PreviewKeyDownEvent, openObserver);
                if (selectObserver != null && navigation != null) navigation.RemoveHandler(Keyboard.PreviewKeyDownEvent, selectObserver);
                if (navigationObserver != null && navigation != null) navigation.RemoveHandler(Keyboard.PreviewKeyDownEvent, navigationObserver);
                foreach (var observed in popupObservers) observed.Window.Closed -= observed.Closed;
                navigation?.Close(); button.ThumbWindow?.Close();
                names.Previews.SetSuppressed(fixtures[0].Window, false);
                button.ClearValue(FrameworkElement.DataContextProperty); button.PreviewNativeDecorator = null;
                SetId(fixtures[0].Window.Handle, "PlanB.Fixture.Firefox");
                SetCursorPos(cursor.X, cursor.Y); host.Activate();
            }
        }
        private static void SendKey(Window target, FrameworkElement focused, ushort virtualKey, string checkId, List<object> trace)
        {
            var handle = new WindowInteropHelper(target).Handle;
            Require(target.IsVisible && target.IsLoaded && target.IsKeyboardFocusWithin && focused.IsKeyboardFocused &&
                ReferenceEquals(Window.GetWindow(focused), target) && GetForegroundWindow() == handle && Keyboard.Modifiers == ModifierKeys.None,
                checkId + "-owned-foreground-focus");
            // Program.Guard requires AMD64. INPUT's union is32 bytes on this ABI.
            int size = Marshal.SizeOf<NativeInput>();
            Require(size == 40, checkId + "-input-layout");
            Require(virtualKey == 0x0D || virtualKey == 0x09, checkId + "-reviewed-key");
            var keys = new[]
            {
                new NativeInput { Type = 1, Data = new NativeInputData { Keyboard = new NativeKeyboard { VirtualKey = virtualKey } } },
                new NativeInput { Type = 1, Data = new NativeInputData { Keyboard = new NativeKeyboard { VirtualKey = virtualKey, Flags = 2 } } }
            };
            uint accepted = SendInput((uint)keys.Length, keys, size);
            int error = accepted == keys.Length ? 0 : Marshal.GetLastWin32Error();
            uint released = 0;
            if (accepted == 1 && GetForegroundWindow() == handle && focused.IsKeyboardFocused)
                released = SendInput(1, new[] { keys[1] }, size); // release a partially accepted key while still in our guarded target
            trace.Add(new { point = checkId + "-native-input", accepted, requested = keys.Length, error, partialReleaseAccepted = released });
            Require(accepted == keys.Length, checkId + "-input-accepted");
        }
        private static void MovePointer(FrameworkElement element, double x = -1, double y = -1)
        {
            var point = element.PointToScreen(new Point(x < 0 ? element.ActualWidth / 2 : x, y < 0 ? element.ActualHeight / 2 : y));
            Require(SetCursorPos((int)point.X, (int)point.Y), "Synthetic pointer move");
        }
        private sealed record PreviewCall(string Phase, string Kind);
        private sealed class PreviewCalls
        {
            internal string Phase;
            internal int Registered, Refreshed, Released, Peeked, PeekStopped;
            internal bool FailNextRefresh, FailNextUnregister, ZeroNextRegistration;
            internal readonly HashSet<IntPtr> Active = new HashSet<IntPtr>();
            internal readonly List<PreviewCall> Events = new List<PreviewCall>();
            internal readonly List<object> Keyboard = new List<object>();
            internal int Acquisitions => Registered + Refreshed + Peeked;
        }
        private sealed class CountedPreview : ITaskPreviewNative
        {
            private readonly ITaskPreviewNative native;
            private readonly PreviewCalls calls;
            internal CountedPreview(ITaskPreviewNative native, PreviewCalls calls) { this.native = native; this.calls = calls; }
            public IntPtr Register(IntPtr destination, IntPtr source)
            {
                calls.Registered++; calls.Events.Add(new PreviewCall(calls.Phase, "register"));
                var value = native.Register(destination, source); if (value != IntPtr.Zero) calls.Active.Add(value);
                if (calls.ZeroNextRegistration)
                { calls.ZeroNextRegistration = false; if (value != IntPtr.Zero) Unregister(value); return IntPtr.Zero; }
                return value;
            }
            public void Unregister(IntPtr thumbnail)
            {
                calls.Released++; calls.Events.Add(new PreviewCall(calls.Phase, "unregister"));
                try { native.Unregister(thumbnail); } finally { calls.Active.Remove(thumbnail); }
                if (calls.FailNextUnregister) { calls.FailNextUnregister = false; throw new InvalidOperationException("Synthetic cleanup status failure"); }
            }
            public void Refresh(IntPtr thumbnail)
            {
                calls.Refreshed++; calls.Events.Add(new PreviewCall(calls.Phase, "refresh")); native.Refresh(thumbnail);
                if (calls.FailNextRefresh) { calls.FailNextRefresh = false; throw new InvalidOperationException("Synthetic refresh status failure"); }
            }
            public void Peek(bool enabled, IntPtr source, IntPtr taskbar)
            { if (enabled) calls.Peeked++; else calls.PeekStopped++; calls.Events.Add(new PreviewCall(calls.Phase, enabled ? "peek-on" : "peek-off")); native.Peek(enabled, source, taskbar); }
        }

        private static async Task CheckCombined(Window host, FrameworkElement root, Popup popup, ListCollectionView source, TaskDisplayNames names, string scenario, string output)
        {
            Require(!popup.IsOpen, "Combined UIA check has popup closed");
            await Check(host, root, popup, "combined-" + scenario, output);
            var actual = await Uia(host, popup, "taskbar-names-bar");
            var expected = source.Groups.Cast<CollectionViewGroup>().Select(group =>
            {
                var windows = group.Items.Cast<ApplicationWindow>().ToArray();
                var labels = windows.Select(window => names.GetName(window).Name.Label).Distinct(StringComparer.Ordinal).ToArray();
                string label = labels.Length == 1 ? labels[0] : "Application";
                long suffix = windows.Length > 1 ? windows.Length : names.GetOrdinal(windows[0]);
                return label + " · " + suffix.ToString(CultureInfo.CurrentUICulture);
            }).ToArray();
            var groups = actual.Where(value => value.Type == "ControlType.Group").Select(value => value.Name).ToArray();
            Require(expected.Length > 0 && expected.SequenceEqual(groups), "Combined group peers match safe names and ordinal or count in order");
            Require(groups.Distinct(StringComparer.Ordinal).Count() == groups.Length, "Combined duplicate labels remain distinguishable");
            observations.Add(new { scenario = "combined-" + scenario, groupCount = groups.Length, popupClosed = true, orderedNames = groups });
            File.WriteAllText(Path.Combine(output, "uia-combined-scoped-" + scenario + ".json"), JsonSerializer.Serialize(actual, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static async Task Check(Window host, FrameworkElement root, Popup popup, string scenario, string output)
        {
            var wpf = Text(root).Concat(popup.IsOpen ? Text(popup.Child) : Array.Empty<string>()).ToArray();
            Require(AppNamePrivacyFixtures.FindLeaks(wpf).Count == 0, "Private text in WPF projection");
            Require(!wpf.Any(value => value?.Contains("PlanB.Fixture.", StringComparison.Ordinal) == true), "Opaque group key in WPF projection");
            var uia = await Uia(host, popup);
            Require(AppNamePrivacyFixtures.FindLeaks(uia.SelectMany(value => new[] { value.Name, value.Help, value.Id, value.Status })).Count == 0, "Private text in UIA projection");
            Require(!uia.Any(value => value.Name.Contains("PlanB.Fixture.", StringComparison.Ordinal) || value.Help.Contains("PlanB.Fixture.", StringComparison.Ordinal)), "Opaque group key in UIA projection");
            var bar = Descendants<TaskWindowList>(root).Single(value => !value.PopupMode);
            await CheckTaskSurface(host, bar, scenario, output);
            if (popup.IsOpen) await CheckTaskSurface(host, Descendants<TaskWindowList>(popup.Child).Single(value => value.PopupMode), scenario, output);
            observations.Add(new { scenario, wpfTextCount = wpf.Length, automationCount = uia.Count, leaks = 0 });
            File.WriteAllText(Path.Combine(output, "uia-" + scenario + ".json"), JsonSerializer.Serialize(uia, new JsonSerializerOptions { WriteIndented = true }));
        }
        private static bool SameMembers(IEnumerable<object> actual, IEnumerable<object> expected) =>
            actual.SequenceEqual(expected, ReferenceEqualityComparer.Instance);

        private static async Task CheckTaskSurface(Window host, TaskWindowList list, string scenario, string output)
        {
            bool combined = !list.PopupMode && list.Settings?.TaskbarGroupingStyle == 2;
            string scope = list.PopupMode ? "popup-direct" : combined ? "bar-combined" : "bar-direct";
            string id = list.PopupMode ? "taskbar-names-popup" : "taskbar-names-bar";
            Require(list.IsLoaded && list.Settings != null && list.Names != null && AutomationProperties.GetAutomationId(list) == id, scope + "-current-list-owner");
            var presentation = PresentationSource.FromVisual(list) as HwndSource;
            Require(presentation != null && presentation.Handle != IntPtr.Zero, scope + "-actual-list-hwnd");
            var windows = list.Items.Cast<object>().ToArray();
            var groups = list.Items.Groups?.Cast<CollectionViewGroup>().ToArray();
            Require(windows.Length > 0 && windows.All(value => value is ApplicationWindow) && groups?.Length > 0, scope + "-nonempty-current-view");
            var members = groups.SelectMany(group => group.Items).ToArray();
            Require(members.Length == windows.Length && new HashSet<object>(members, ReferenceEqualityComparer.Instance).Count == windows.Length &&
                windows.All(window => members.Any(member => ReferenceEquals(member, window))), scope + "-reference-membership-complete");
            var containers = Descendants<GroupItem>(list).ToArray();
            Require(containers.Length == groups.Length && containers.Select(value => value.DataContext).Zip(groups,
                (actual, expected) => ReferenceEquals(actual, expected)).All(value => value), scope + "-group-containers-match-view-order");
            string fallback = new AppNameResolver(genericLabel: CairoDesktop.Common.Localization.DisplayString.sSettings_Taskbar_GroupByApplication).Resolve(new AppNameInput()).Label;
            string WindowName(object window)
            {
                string label = list.Names.GetName(window)?.Name.Label ?? fallback;
                long ordinal = list.Names.GetOrdinal(window);
                Require(ordinal > 0, scope + "-current-window-ordinal");
                return label + " · " + ordinal.ToString(CultureInfo.CurrentUICulture);
            }
            string GroupName(CollectionViewGroup group)
            {
                Require(group.Items.Count > 0 && group.Items.All(value => value is ApplicationWindow), scope + "-nonempty-group-members");
                if (list.Settings.TaskbarGroupingStyle == 0 && list.Categories != null && list.Categories.TryGetLabel(group.Name, out var heading)) return heading;
                var labels = group.Items.Select(window => list.Names.GetName(window)?.Name.Label ?? fallback).Distinct(StringComparer.Ordinal).ToArray();
                string label = labels.Length == 1 ? labels[0] : fallback;
                long suffix = group.Items.Count > 1 ? group.Items.Count : list.Names.GetOrdinal(group.Items[0]);
                Require(suffix > 0, scope + "-current-group-ordinal-or-count");
                return label + " · " + suffix.ToString(CultureInfo.CurrentUICulture);
            }
            var expectedGroups = groups.Select(GroupName).ToArray();
            var actual = await Uia(host, new Popup(), id, presentation.Handle);
            Require(actual.Count(value => value.Type == "ControlType.List") == 1 && actual.Single(value => value.Type == "ControlType.List").Id == id, scope + "-exact-automation-list");
            var peerGroups = actual.Where(value => value.Type == "ControlType.Group").Select(value => value.Name).ToArray();
            Require(peerGroups.Length > 0 && expectedGroups.SequenceEqual(peerGroups), scope + "-exact-group-peer-names-count-order");
            var buttons = Descendants<TaskButton>(list).ToArray();
            var peerButtons = actual.Where(value => value.Type == "ControlType.Button").ToArray();
            if (combined)
            {
                Require(buttons.Length == groups.Length && buttons.Select(value => value.WindowGroup).Zip(groups,
                    (actualMembers, expected) => actualMembers != null && SameMembers(actualMembers, expected.Items)).All(value => value), scope + "-group-command-identities");
                Require(peerButtons.Length == 0 && !actual.Any(value => value.Type == "ControlType.ListItem"), scope + "-no-button-or-item-substitutes");
            }
            else
            {
                Require(buttons.Length == members.Length && SameMembers(buttons.Select(value => value.DataContext), members) &&
                    buttons.Zip(members, (button, window) => button.ListMode == list.PopupMode && button.WindowGroup?.Count == 1 && ReferenceEquals(button.WindowGroup[0], window)).All(value => value), scope + "-direct-command-identities-order");
                var expectedButtons = members.Select(WindowName).ToArray();
                Require(peerButtons.Length > 0 && peerButtons.Length == expectedButtons.Length && peerButtons.All(value => value.Id == "btn") &&
                    expectedButtons.SequenceEqual(peerButtons.Select(value => value.Name)), scope + "-exact-safe-task-buttons");
                Require(buttons.Select(value => ((Button)value.FindName("btn")).IsEnabled).SequenceEqual(peerButtons.Select(value => value.Enabled)), scope + "-task-button-enabled-states");
            }
            Require(AppNamePrivacyFixtures.FindLeaks(actual.SelectMany(value => new[] { value.Name, value.Help, value.Id, value.Status })).Count == 0, scope + "-private-text-free");
            observations.Add(new { scenario = "surface-" + scenario, scope, windowCount = windows.Length, groupCount = groups.Length,
                buttonCount = peerButtons.Length, groupNames = peerGroups, originalMemberOrdinals = members.Select(value => list.Names.GetOrdinal(value)).ToArray() });
            File.WriteAllText(Path.Combine(output, "uia-surface-" + scope + "-" + scenario + ".json"), JsonSerializer.Serialize(actual, new JsonSerializerOptions { WriteIndented = true }));
        }
        private static async Task NegativeControl(Window host, FrameworkElement root, Popup popup, TaskButton button, string output)
        {
            var text = (TextBlock)button.FindName("WinTitle"); var inner = (Button)button.FindName("btn");
            var originalText = BindingOperations.GetBindingBase(text, TextBlock.TextProperty);
            var originalName = BindingOperations.GetBindingBase(inner, AutomationProperties.NameProperty);
            try
            {
                BindingOperations.SetBinding(text, TextBlock.TextProperty, new Binding("Title"));
                BindingOperations.SetBinding(inner, AutomationProperties.NameProperty, new Binding("Title"));
                await ComponentScenario.Present(host);
                var wpfLeaks = AppNamePrivacyFixtures.FindLeaks(Text(root));
                var uiaLeaks = AppNamePrivacyFixtures.FindLeaks((await Uia(host, popup)).Select(value => value.Name));
                Require(wpfLeaks.Count > 0 && uiaLeaks.Count > 0, "Negative control must detect a real unsafe binding");
                report["negativeControl"] = new { expectedFailure = true, wpfKinds = wpfLeaks.Select(value => value.ToString()), uiaKinds = uiaLeaks.Select(value => value.ToString()) };
            }
            finally
            {
                BindingOperations.SetBinding(text, TextBlock.TextProperty, originalText);
                BindingOperations.SetBinding(inner, AutomationProperties.NameProperty, originalName);
                await ComponentScenario.Present(host);
            }
            await Check(host, root, popup, "negative-restored", output);
        }
        private static IEnumerable<string> Text(DependencyObject root)
        {
            if (root == null) yield break;
            if (root is TextBlock block) yield return block.Text;
            if (root is AccessText access) yield return access.Text;
            if (root is ContentControl content && content.Content is string value) yield return value;
            if (root is FrameworkElement element)
            {
                if (element.ToolTip is string tip) yield return tip;
                yield return AutomationProperties.GetName(element); yield return AutomationProperties.GetHelpText(element);
                if (element.ContextMenu != null)
                    foreach (var menu in element.ContextMenu.Items.OfType<MenuItem>())
                        if (menu.Header is string header) yield return header;
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var text in Text(VisualTreeHelper.GetChild(root, i))) yield return text;
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T value) yield return value;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        private sealed record UiaValue(string Name, string Help, string Id, string Status, string Type, bool Enabled, bool Offscreen, bool Focused);
        private static async Task<List<UiaValue>> Uia(Window host, Popup popup, string automationId = null, IntPtr? scopedHandle = null)
        {
            var handles = new List<IntPtr> { scopedHandle ?? new WindowInteropHelper(host).Handle };
            if (!scopedHandle.HasValue && popup.IsOpen)
            {
                Require(popup.Child is FrameworkElement element && element.IsLoaded, "Actual loaded popup surface");
                var source = PresentationSource.FromVisual(popup.Child) as HwndSource;
                Require(source != null && source.Handle != IntPtr.Zero, "Actual popup HWND provider");
                handles.Add(source.Handle);
            }
            return await Task.Run(() =>
            {
                var values = new List<UiaValue>();
                foreach (var handle in handles)
                {
                    var root = AutomationElement.FromHandle(handle);
                    if (automationId != null)
                    {
                        root = root.FindFirst(TreeScope.Subtree, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
                        if (root == null) throw new SurfaceCheckFailure("Taskbar list automation scope");
                    }
                    foreach (AutomationElement element in root.FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition))
                    {
                        var current = element.Current;
                        if (current.ProcessId != Environment.ProcessId) throw new InvalidOperationException("Foreign automation provider");
                        values.Add(new UiaValue(current.Name, current.HelpText, current.AutomationId, current.ItemStatus, current.ControlType.ProgrammaticName, current.IsEnabled, current.IsOffscreen, current.HasKeyboardFocus));
                    }
                }
                return values;
            }).WaitAsync(TimeSpan.FromSeconds(15));
        }
        private static async Task Wait(Func<bool> ready, int seconds, string checkId = "task-surface-deadline")
        {
            var clock = Stopwatch.StartNew();
            while (!ready()) { if (clock.Elapsed.TotalSeconds > seconds) throw new SurfaceWaitFailure(checkId); await Task.Delay(20); }
        }
        private static Task Idle(object owner) => (Task)owner.GetType().GetProperty("WhenIdle", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(owner);
        internal static ApplicationWindow ManagedWindow(IntPtr handle, string title, string category)
        {
            var window = new ApplicationWindow(null, handle) { Category = category };
            void Set(string name, object value) => typeof(ApplicationWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(window, value);
            Set("_title", title); Set("_showInTaskbar", true); Set("_isUWP", false);
            Set("_winFileName", Environment.ProcessPath); Set("_winFileDescription", "Budget-private-2026.xlsx");
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 80, 120, 180, 255 }, 4);
            image.Freeze(); window.Icon = image;
            return window;
        }
        private sealed record Fixture(ApplicationWindow Window, Window Native, string Expected);
        private sealed class HoldingContext : SynchronizationContext, IDisposable
        {
            private readonly Dispatcher dispatcher;
            private readonly ConcurrentQueue<(SendOrPostCallback Callback, object State)> queue = new ConcurrentQueue<(SendOrPostCallback, object)>();
            private bool released, disposed;
            internal HoldingContext(Dispatcher dispatcher) => this.dispatcher = dispatcher;
            internal int Count => queue.Count;
            public override void Post(SendOrPostCallback callback, object state)
            {
                lock (queue)
                {
                    if (disposed) return;
                    if (released) dispatcher.BeginInvoke(() => callback(state));
                    else queue.Enqueue((callback, state));
                }
            }
            internal void Release()
            { lock (queue) { released = true; while (queue.TryDequeue(out var post)) post.Callback(post.State); } }
            internal void Hold() { lock (queue) { if (!queue.IsEmpty) throw new InvalidOperationException("Publication barrier not empty"); released = false; } }
            public void Dispose() { lock (queue) { disposed = true; queue.Clear(); } }
        }

        private static void Capture(Window host, FrameworkElement root, Popup popup, string output, Dictionary<string, string> options, string prefix = "taskbar-names", Window overlay = null)
        {
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (awareness == IntPtr.Zero) throw new InvalidOperationException("Task capture awareness");
            try
            {
                IntPtr handle = new WindowInteropHelper(host).Handle;
                int dpi = (int)HostedDesktopNative.GetDpiForWindow(handle);
                var mode = HostedDesktopNative.Current();
                Require(dpi == int.Parse(options["expected-dpi"], CultureInfo.InvariantCulture), "Actual task surface DPI");
                Require(mode.w + "x" + mode.h == options["resolution"], "Actual task display resolution");
                Point a = root.PointToScreen(new Point()); Point b = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
                var region = System.Drawing.Rectangle.FromLTRB((int)Math.Ceiling(a.X), (int)Math.Ceiling(a.Y), (int)Math.Floor(b.X), (int)Math.Floor(b.Y));
                bool hostBoundsKnown = GetWindowRect(handle, out var hostBounds);
                var overlays = new List<object>();
                var measured = new Dictionary<string, object>
                {
                    ["windowStyle"] = host.WindowStyle.ToString(),
                    ["hostWpf"] = new { host.Left, host.Top, host.ActualWidth, host.ActualHeight },
                    ["hostNative"] = new { known = hostBoundsKnown, hostBounds.Left, hostBounds.Top, hostBounds.Right, hostBounds.Bottom },
                    ["rootWpf"] = new { root.ActualWidth, root.ActualHeight, root.Margin },
                    ["rootScreen"] = new { left = a.X, top = a.Y, right = b.X, bottom = b.Y },
                    ["crop"] = new { region.X, region.Y, region.Width, region.Height },
                    ["overlays"] = overlays
                };
                report[prefix + "Bounds"] = measured; // approved synthetic surfaces only; retain geometry even on rejection
                Require(region.Width > 0 && region.Height > 0 && region.Left >= 0 && region.Top >= 0 && region.Right <= mode.w && region.Bottom <= mode.h, "Contained task crop");
                var allowed = new HashSet<IntPtr> { handle };
                if (overlay != null)
                {
                    Require(overlay.IsVisible && ReferenceEquals(overlay.Owner, host), "Owned visible synthetic caption overlay");
                    allowed.Add(new WindowInteropHelper(overlay).Handle);
                }
                if (popup.IsOpen && PresentationSource.FromVisual(popup.Child) is HwndSource source) allowed.Add(source.Handle);
                var origin = new NativePoint();
                Require(GetClientRect(handle, out var client) && ClientToScreen(handle, ref origin), "Known task host client bounds");
                var clientRegion = System.Drawing.Rectangle.FromLTRB(origin.X, origin.Y, origin.X + client.Right, origin.Y + client.Bottom);
                measured["client"] = new { clientRegion.X, clientRegion.Y, clientRegion.Width, clientRegion.Height };
                Require(clientRegion.Contains(region), "Crop wholly inside synthetic host client");
                foreach (var owned in allowed.Where(value => value != handle))
                {
                    bool known = GetWindowRect(owned, out var popupBounds);
                    bool contained = known && region.Contains(System.Drawing.Rectangle.FromLTRB(popupBounds.Left, popupBounds.Top, popupBounds.Right, popupBounds.Bottom));
                    overlays.Add(new { known, popupBounds.Left, popupBounds.Top, popupBounds.Right, popupBounds.Bottom, contained });
                    Require(contained, "Popup wholly inside task crop");
                }
                bool reachedHost = false, clear = true;
                EnumWindows((window, _) =>
                {
                    if (window == handle) { reachedHost = true; return false; }
                    if (!HostedDesktopNative.IsWindowVisible(window) || allowed.Contains(window)) return true;
                    if (!GetWindowRect(window, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top || region.IntersectsWith(System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom))) clear = false;
                    return true;
                }, IntPtr.Zero);
                Require(reachedHost && clear, "Unobstructed synthetic task crop");
                string scale = dpi == 96 ? "Low" : "High";
                string name = prefix + "-" + scale + ".png";
                using var bitmap = new System.Drawing.Bitmap(region.Width, region.Height);
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen(region.Left, region.Top, 0, 0, region.Size);
                bitmap.Save(Path.Combine(output, name), System.Drawing.Imaging.ImageFormat.Png);
                report["capture"] = new { path = name, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, name)))), dpi,
                    displayWidth = mode.w, displayHeight = mode.h, region.X, region.Y, region.Width, region.Height,
                    source = "Direct physical crop of contained unobstructed synthetic task surfaces; no full desktop image" };
            }
            finally { HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); }
        }
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct NativeInput { public uint Type; public NativeInputData Data; }
        [StructLayout(LayoutKind.Explicit, Size = 32)] private struct NativeInputData { [FieldOffset(0)] public NativeKeyboard Keyboard; }
        [StructLayout(LayoutKind.Sequential)] private struct NativeKeyboard
        { public ushort VirtualKey, Scan; public uint Flags, Time; public UIntPtr ExtraInfo; }
        private delegate bool EnumWindow(IntPtr window, IntPtr state);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindow callback, IntPtr state);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetFocus();
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, [In] NativeInput[] inputs, int size);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [StructLayout(LayoutKind.Sequential)] private struct Key { public Guid Format; public uint Id; }
        [StructLayout(LayoutKind.Explicit, Size = 24)] private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Pointer; }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface PropertyStore
        {
            void GetCount(out uint count); void GetAt(uint index, out Key key); void GetValue(ref Key key, out Variant value);
            void SetValue(ref Key key, ref Variant value); void Commit();
        }
        [DllImport("shell32.dll", PreserveSig = false)] private static extern void SHGetPropertyStoreForWindow(IntPtr window, [In, MarshalAs(UnmanagedType.LPStruct)] Guid iid, out PropertyStore store);
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);
        internal static void SetId(IntPtr window, string id)
        {
            SHGetPropertyStoreForWindow(window, typeof(PropertyStore).GUID, out var store);
            var key = new Key { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            var value = new Variant { Type = id == null ? (ushort)0 : (ushort)31, Pointer = id == null ? IntPtr.Zero : Marshal.StringToCoTaskMemUni(id) };
            try { store.SetValue(ref key, ref value); }
            finally { PropVariantClear(ref value); Marshal.ReleaseComObject(store); }
        }
    }
}
