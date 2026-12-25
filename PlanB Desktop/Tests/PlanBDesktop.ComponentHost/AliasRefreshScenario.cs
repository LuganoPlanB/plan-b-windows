// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.MenuBar;
using PlanBDesktop.MenuBarExtensions;
using PlanBDesktop.Services;
using PlanBDesktop.Taskbar;
using PlanBDesktop.Taskbar.SupportingClasses;
using PlanBDesktop.Tests.Fixtures;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using Microsoft.Extensions.Logging.Abstractions;

namespace PlanBDesktop.Testing
{
    // Runs only after Program and HostedDesktop's source/guest/display guards.
    // Uses real HWND identity, controls, watcher and configuration coordinator.
    // Shell inventory ingestion, appbars, installed apps and system actions stay off.
    internal static class AliasRefreshScenario
    {
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"]; Directory.CreateDirectory(output);
            string root = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "AliasRefresh-" + Guid.NewGuid().ToString("N"));
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "AliasRefresh" };
            var checks = new List<string>(); string stage = "setup";
            Func<object> describe = () => null;
            void Require(bool value, string id)
            { checks.Add(id); if (!value) { report["lastState"] = describe(); throw new InvalidOperationException(id); } }
            int aliasPublications = 0, refusalAttempts = 0;
            EventHandler aliasObserver = (_, _) => aliasPublications++;
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Window host = null, settingsWindow = null; var owners = new List<Window>();
            ShellManagerService shell = null; WindowManager manager = null; AppGrabberService catalog = null;
            WindowMetadataService metadata = null; TaskDisplayNames names = null; DesktopConfigurationService coordinator = null;
            bool ran = false;
            try
            {
                Directory.CreateDirectory(root);
                var settings = new Settings { Language = "en_US", DefaultProgramsCategory = "制作", EnableSysTray = true,
                    EnableTaskbarThumbnails = false, ShowTaskbarLabels = true, TaskbarGroupingStyle = 1 };
                SyntheticSettings.Publish(settings);
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                string path = Path.Combine(root, "catalog.xml");
                // Deliberately equal Name+Target with distinct shortcut actions.
                string Entry(string shortcut) => $"<Application><Name>tab-CANARY</Name><Path>{shortcut}</Path><Target>Code.exe</Target></Application>";
                string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'>" + Entry("first.lnk") + Entry("second.lnk") +
                    "</Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'>" +
                    "<Application><Name>Budget-private-2026.xlsx</Name><Path>appx:PlanB.Alias.Draw</Path><Target>PlanB.Alias.Draw</Target></Application>" +
                    "<Application><Name>title-CANARY-L1</Name><Path>appx:PlanB.Alias.Write</Path><Target>PlanB.Alias.Write</Target></Application></Category></CategoryList>";
                File.WriteAllText(path, xml); File.WriteAllText(path + ".bak", xml);
                var hashes = new[] { path, path + ".bak" }.Select(p => SHA256.HashData(File.ReadAllBytes(p))).ToArray();
                catalog = new AppGrabberService(path);
                var all = catalog.CategoryList.FlatList.Concat(catalog.QuickLaunch).ToList();
                var image = new DrawingImage(new GeometryDrawing(Brushes.DodgerBlue, new Pen(Brushes.White, 1), new RectangleGeometry(new Rect(1,1,14,14)))); image.Freeze();
                foreach (var item in all) item.Icon = image;
                var proxyCatalog = DispatchProxy.Create<IAppGrabber, LauncherCatalogProxy>();
                var proxy = (LauncherCatalogProxy)(object)proxyCatalog; proxy.Service = catalog; proxy.Apps = all;
                shell = new ShellManagerService(settings); // no native task/tray ingestion starts
                manager = new WindowManager(new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher), NullLogger<WindowManager>.Instance, shell);
                metadata = new WindowMetadataService(new WindowIdentityLookup(), null);
                var members = new ObservableCollection<object>();
                foreach (string id in new[] { "PlanB.Alias.Draw", "PlanB.Alias.Write" })
                {
                    var owner = new Window { Title = "Budget-private-2026.xlsx tab-CANARY", Width = 60, Height = 40, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
                    IntPtr handle = new WindowInteropHelper(owner).EnsureHandle(); owners.Add(owner);
                    TaskbarNamesScenario.SetId(handle, id);
                    members.Add(TaskbarNamesScenario.ManagedWindow(handle, owner.Title, "制作"));
                }
                names = new TaskDisplayNames(members, metadata, value => ((ApplicationWindow)value).Handle, new DispatcherSynchronizationContext(app.Dispatcher));
                var panel = new StackPanel { Margin = new Thickness(12) };
                var heading = new TextBlock { Text = "制作 — Application aliases", Foreground = Brushes.White };
                panel.Children.Add(heading);
                var taskView = new ListCollectionView(members); taskView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ApplicationWindow.Category)));
                var listView = new ListCollectionView(members); listView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ApplicationWindow.Category)));
                var tasks = new TaskWindowList { Settings = settings, Names = names, ItemsSource = taskView, ButtonWidth = 160, Height = 50 };
                AutomationProperties.SetAutomationId(tasks, "alias-tasks");
                panel.Children.Add(tasks);
                var taskList = new TaskWindowList { Settings = settings, Names = names, ItemsSource = listView, PopupMode = true, Height = 70 };
                AutomationProperties.SetAutomationId(taskList, "alias-task-list");
                panel.Children.Add(taskList);
                var pins = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var item in catalog.QuickLaunch)
                {
                    var pin = new QuickLaunchButton { DataContext = item, Width = 40, Height = 36 };
                    ((Button)pin.FindName("btn")).IsEnabled = false; pins.Children.Add(pin);
                    AutomationProperties.SetAutomationId((Button)pin.FindName("btn"), "alias-pin-" + pins.Children.Count);
                }
                panel.Children.Add(pins);
                var programs = new ProgramsMenu { AppGrabber = proxyCatalog, ViewSettings = settings, Width = 540 }; panel.Children.Add(programs);
                AutomationProperties.SetAutomationId((DependencyObject)programs.FindName("categorizedProgramsList"), "alias-programs");
                var icon = new NotifyIcon(shell.ShellManager.NotificationArea, ((ApplicationWindow)members[0]).Handle) {
                    UID = 1, GUID = Guid.NewGuid(), Title = "Budget-private-2026.xlsx", Path = @"C:\Private\Docs\untrusted.exe", Icon = image };
                var tray = new SystemTrayIcon { DataContext = icon, Width = 38, Height = 36, IsEnabled = false }; panel.Children.Add(tray);
                AutomationProperties.SetAutomationId(tray, "alias-tray");
                var area = shell.ShellManager.NotificationArea;
                var pinned = new ObservableCollection<NotifyIcon> { icon };
                area.TrayIcons = new ObservableCollection<NotifyIcon> { icon };
                area.PinnedIcons = CollectionViewSource.GetDefaultView(pinned);
                area.UnpinnedIcons = CollectionViewSource.GetDefaultView(new ObservableCollection<NotifyIcon>());
                area.AllIcons = CollectionViewSource.GetDefaultView(area.TrayIcons);
                var surface = new Border { Background = (Brush)app.Resources["MenuBackgroundGradient"], Child = panel };
                var work = SystemParameters.WorkArea;
                host = new Window { Title = "Application aliases", Content = surface, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize, Left = work.Left + 20, Top = work.Top + 20, Width = 580, Height = Math.Min(650, work.Height - 40) };
                TrayApplicationName.SetMetadata(host, metadata);
                string config = Path.Combine(root, "config"); Directory.CreateDirectory(config);
                string aliases = Path.Combine(config, "aliases.toml");
                coordinator = new DesktopConfigurationService(settings, manager, config);
                var ui = new SettingsUIService(null, proxyCatalog, new SettingsUpdateScenario.CountingUpdater(), shell,
                    new SettingsUpdateScenario.Theme(), null, settings, metadata, coordinator);
                ApplicationAliases.Changed += aliasObserver;
                coordinator.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                string PackageLabel(string label) => label.StartsWith("Code ", StringComparison.Ordinal) ? label.Substring(5) : label;
                string Aliases(string label) => "schema=1\n[aliases.exe]\n'Code.exe'='" + label + "'\n[aliases.aumid]\n'PlanB.Alias.Draw'='" + PackageLabel(label) + "'\n'PlanB.Alias.Write'='" + PackageLabel(label) + "'";
                async Task Until(Func<bool> condition, string id, Action invariant = null, Window presentation = null)
                {
                    var deadline = System.Diagnostics.Stopwatch.StartNew();
                    while (true)
                    {
                        invariant?.Invoke();
                        if (condition()) break;
                        if (deadline.Elapsed > TimeSpan.FromSeconds(15)) Require(false, id);
                        await ComponentScenario.Present(presentation ?? host);
                    }
                    Require(true, id);
                }
                async Task Reload(string text, Window presentation = null)
                {
                    if (text == null) File.Delete(aliases); else File.WriteAllText(aliases, text);
                    await coordinator.ReloadAsync(); await ComponentScenario.Present(presentation ?? host);
                }
                bool Labels(string text) => all.All(a => a.DisplayName == (a.IsStoreApp ? PackageLabel(text) : text)) &&
                    members.Cast<object>().All(w => names.GetName(w)?.Name.Label == PackageLabel(text)) && TrayApplicationName.GetName(tray) == PackageLabel(text);
                bool Diagnostic(string file, int line, int column, string key, string code) =>
                    coordinator.Diagnostic == new ConfigurationDiagnostic(file, line, column, key, code);
                describe = () =>
                {
                    var error = coordinator.Diagnostic;
                    string Known(string value, params string[] allowed) => value == null ? null : allowed.Contains(value, StringComparer.Ordinal) ? value : "other";
                    return new { stage, aliasPublications, refusalAttempts, settings.ShowTaskbarLabels, settings.TaskbarGroupingStyle,
                        diagnostic = error == null ? null : new {
                            file = Known(error.File, "aliases.toml", "desktop.toml"), error.Line, error.Column,
                            key = Known(error.Key, "$", "taskbar.labels"),
                            code = Known(error.Code, "invalid-alias", "invalid-toml", "configuration-apply-failed", "configuration-rollback-failed", "configuration-reload-failed", "configuration-deferred", "configuration-not-stable") },
                        writerLabelsRetained = Labels("Writer"), editorLabelsCurrent = Labels("Editor"),
                        taskButtons = Descendants<TaskButton>(tasks).Count(b => b.IsVisible),
                        listButtons = Descendants<TaskButton>(taskList).Count(b => b.IsVisible),
                        settingsVisible = settingsWindow?.IsVisible == true };
                };
                void ClearOwners()
                {
                    foreach (var owner in owners)
                    {
                        var handle = new WindowInteropHelper(owner).Handle;
                        if (handle != IntPtr.Zero) TaskbarNamesScenario.SetId(handle, null);
                        owner.Close();
                    }
                    owners.Clear();
                }
                host.Loaded += async (_, _) =>
                {
                    if (ran) return; ran = true;
                    try
                    {
                        stage = "negative-control";
                        await Until(() => members.Cast<object>().All(w => names.GetName(w)?.HasIdentity == true), "native-identity-ready");
                        var baseline = members.Cast<object>().Select(w => names.GetName(w).Name).ToArray();
                        heading.Text = "Budget-private-2026.xlsx"; await ComponentScenario.Present(host);
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(host)).Count > 0, "negative-wpf-control");
                        Require(AppNamePrivacyFixtures.FindLeaks((await ProgramsRecoveryScenario.Uia(host)).Select(v => v.Name)).Count > 0, "negative-uia-control");
                        heading.Text = "制作 — Application aliases";
                        stage = "override";
                        var search = (TextBox)programs.FindName("txtProgramsSearch"); programs.FocusSearchBox();
                        await Until(() => !(bool)typeof(ProgramsMenu).GetField("_isFetchingSearchCache", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(programs), "search-inventory-ready");
                        search.Text = "Code"; await ComponentScenario.Present(host);
                        var results = (ItemsControl)programs.FindName("searchResultsList");
                        Require(results.Items.Count == 2, "equal-profiles-both-present");
                        var profiles = results.Items.Cast<ApplicationInfo>().ToArray();
                        Require(profiles[0].Equals(profiles[1]) && !ReferenceEquals(profiles[0], profiles[1]), "equal-model-negative-fixture");
                        var focused = Rows(results).Single(r => ReferenceEquals(r.DataContext, profiles[1]));
                        host.Activate(); Require(focused.Focus(), "second-original-action-focused");
                        // Code remains a substring: both actions survive and focus must stay exact.
                        await Reload(Aliases("Code Editor"));
                        await Until(() => Labels("Code Editor"), "all-surfaces-current-generation");
                        await Until(() => results.Items.Count == 2 && Rows(results).Count(r => r.IsVisible && profiles.Any(p => ReferenceEquals(p, r.DataContext)) &&
                            AutomationProperties.GetName(r).StartsWith("Code Editor", StringComparison.Ordinal)) == 2, "queued-search-refilter-current-actions");
                        Require(results.Items.Count == 2 && results.Items.Cast<ApplicationInfo>().Any(a => ReferenceEquals(a, profiles[1])) &&
                            ReferenceEquals((Keyboard.FocusedElement as FrameworkElement)?.DataContext, profiles[1]), "selected-equal-profile-survives-refresh");
                        var active = Rows(results).Single(r => ReferenceEquals(r.DataContext, profiles[1]));
                        active.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, active));
                        Require(ReferenceEquals(proxy.Launched.Last(), profiles[1]), "real-search-dispatch-exact-action");
                        search.Text = "Code";
                        stage = "replace-aliases";
                        await Reload(Aliases("Editor")); await Until(() => Labels("Editor"), "replace-all-surfaces");
                        await Until(() => results.Items.Count == 0, "active-filter-removes-old-names");
                        Require(!results.IsKeyboardFocusWithin, "removed-action-does-not-select-another");
                        long identity = names.GetName(members[0]).IdentityRevision;
                        names.RefreshIdentities(); await Reload(Aliases("Writer"));
                        await Until(() => Labels("Writer"), "alias-during-identity-refresh");
                        Require(names.GetName(members[0]).IdentityRevision == identity, "alias-keeps-identity-token");
                        await Until(() => coordinator.Diagnostic == null && Labels("Writer"), "writer-generation-acknowledged");
                        stage = "invalid-alias-save";
                        string invalid = "schema=1\n[aliases.exe]\n'C:\\Private\\Docs\\Code.exe'='Budget-private-2026.xlsx'";
                        int beforeInvalid = aliasPublications;
                        void RetainedInvalid()
                        {
                            if (aliasPublications != beforeInvalid || !Labels("Writer")) Require(false, "invalid-save-cannot-publish-or-change-labels");
                        }
                        await Reload(invalid);
                        // ReloadAsync acknowledges its own worker, not a queued
                        // diagnostic or a superseding watcher generation.
                        await Until(() => Diagnostic("aliases.toml", 3, 1, "$", "invalid-alias"), "exact-invalid-alias-diagnostic-arrived", RetainedInvalid);
                        Require(coordinator.Diagnostic?.File == "aliases.toml" && coordinator.Diagnostic.Line == 3 && Labels("Writer"), "malformed-save-keeps-coherent-labels");
                        Require(!coordinator.Diagnostic.ToString().Contains("Private", StringComparison.Ordinal) && File.ReadAllText(aliases) == invalid, "opaque-diagnostics-and-no-auto-rewrite");
                        stage = "repair-invalid-alias";
                        await Reload(Aliases("Writer"));
                        await Until(() => coordinator.Diagnostic == null && Labels("Writer"), "repaired-alias-diagnostic-cleared", RetainedInvalid);
                        stage = "settings-participant-refusal";
                        string desktop = Path.Combine(config, "desktop.toml");
                        System.ComponentModel.PropertyChangedEventHandler fault = (_, e) =>
                        {
                            if (e.PropertyName == nameof(Settings.ShowTaskbarLabels) && !settings.ShowTaskbarLabels)
                            { refusalAttempts++; throw new InvalidOperationException("synthetic participant refusal"); }
                        };
                        int beforeRefusal = aliasPublications;
                        void RetainedRefusal()
                        {
                            if (aliasPublications != beforeRefusal || !Labels("Writer") || !settings.ShowTaskbarLabels)
                                Require(false, "refused-settings-cannot-publish-aliases-or-preferences");
                        }
                        settings.PropertyChanged += fault;
                        try
                        {
                            File.WriteAllText(desktop, "schema=1\ntaskbar.labels=false");
                            await Reload(Aliases("Refused"));
                            await Until(() => refusalAttempts > 0 && Diagnostic("desktop.toml", 2, 1, "taskbar.labels", "configuration-apply-failed"),
                                "actual-labels-listener-refused-and-located-diagnostic-arrived", RetainedRefusal);
                            Require(coordinator.Diagnostic != null && settings.ShowTaskbarLabels && Labels("Writer"), "failed-settings-transaction-keeps-old-aliases");
                        }
                        finally { settings.PropertyChanged -= fault; File.Delete(desktop); }
                        stage = "remove-overrides";
                        await Reload(null);
                        await Until(() => coordinator.Diagnostic == null && all.Where(a => !a.IsStoreApp).All(a => a.DisplayName == "Code") &&
                            members.Cast<object>().Select(w => names.GetName(w).Name).SequenceEqual(baseline), "deletion-restores-lower-priority");
                        stage = "restore-and-realize-surfaces";
                        await Reload(Aliases("Editor")); await Until(() => coordinator.Diagnostic == null && Labels("Editor"), "restore-for-capture");
                        search.Clear(); await ComponentScenario.Present(host);
                        string scale = options["resolution"] == "1366x768" ? "Low" : "High";
                        foreach (var control in new[] { (tasks, "alias-tasks"), (taskList, "alias-task-list") })
                        {
                            stage = control.Item2;
                            await Until(() => settings.TaskbarGroupingStyle == (int)TaskGroupingMode.Application &&
                                Descendants<TaskButton>(control.Item1).Count(b => b.IsVisible) == 2, control.Item2 + "-separate-application-buttons-realized");
                            var buttons = Descendants<TaskButton>(control.Item1).Where(b => b.IsVisible).ToArray();
                            Require(buttons.Length == 2 && buttons.All(b => TaskNameBinding.GetDisplayName(b) == "Editor"), control.Item2 + "-each-current-wpf-label");
                            var peers = await ProgramsRecoveryScenario.Uia(host, control.Item2, true);
                            Require(buttons.All(b => peers.Any(p => !p.Offscreen && p.Name == TaskNameBinding.GetAccessibleName(b))), control.Item2 + "-each-current-uia-label");
                        }
                        foreach (var pin in pins.Children.Cast<QuickLaunchButton>())
                        {
                            stage = "pins-wpf-uia";
                            var button = (Button)pin.FindName("btn"); var item = (ApplicationInfo)pin.DataContext;
                            Require(AutomationProperties.GetName(button) == item.AccessibleName && (string)button.ToolTip == item.AccessibleName, "pin-current-wpf-label");
                            var peers = await ProgramsRecoveryScenario.Uia(host, AutomationProperties.GetAutomationId(button), true);
                            Require(peers.Any(p => p.Name == item.AccessibleName && !p.Offscreen && !p.Enabled), "pin-current-disabled-uia-label");
                        }
                        stage = "tray-wpf-uia";
                        Require(AutomationProperties.GetName(tray) == "Editor", "tray-current-wpf-label");
                        var trayPeers = await ProgramsRecoveryScenario.Uia(host, "alias-tray", true);
                        Require(trayPeers.Any(p => p.Name == "Editor" && !p.Offscreen), "tray-current-uia-label");
                        stage = "programs-wpf-uia";
                        var programPeers = await ProgramsRecoveryScenario.Uia(host, "alias-programs", true);
                        var programRows = Rows(programs).Where(r => r.IsVisible && r.DataContext is ApplicationInfo).ToArray();
                        Require(all.Where(a => a.IsStoreApp).All(a => programRows.Any(r => ReferenceEquals(r.DataContext, a) && AutomationProperties.GetName(r) == a.AccessibleName) &&
                            programPeers.Any(p => !p.Offscreen && p.Name == a.AccessibleName)), "each-program-current-wpf-uia-label");
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(host)).Count == 0, "all-wpf-safe");
                        var uia = await ProgramsRecoveryScenario.Uia(host);
                        Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(v => v.Name + " " + v.Help)).Count == 0, "all-uia-safe");
                        Require(uia.Any(v => v.Name.Contains("Editor", StringComparison.Ordinal) && !v.Offscreen), "visible-named-peers");
                        File.WriteAllText(Path.Combine(output, "alias-refresh-" + scale + ".uia.json"), JsonSerializer.Serialize(uia));
                        stage = "main-capture";
                        report["capture"] = ProgramsRecoveryScenario.Capture(host, surface, output, "alias-refresh-" + scale + ".png", options);
                        stage = "settings-rows";
                        host.Hide(); ui.Show(); settingsWindow = app.Windows.Cast<Window>().Single(w => w is PlanBDesktop.SettingsUI);
                        var settingsPanel = (FrameworkElement)settingsWindow.FindName("pnlTraySettings");
                        DependencyObject ancestor = settingsPanel;
                        while (ancestor is not TabItem && ancestor != null) ancestor = LogicalTreeHelper.GetParent(ancestor) ?? VisualTreeHelper.GetParent(ancestor);
                        ((TabItem)ancestor).IsSelected = true; settingsPanel.BringIntoView(); await ComponentScenario.Present(settingsWindow);
                        report["settingsGeometry"] = await TraySettingsNamesScenario.FitSettingsWindow(settingsWindow);
                        var frame = HostedDesktopNative.WindowBounds(new WindowInteropHelper(settingsWindow).Handle);
                        var workArea = HostedDesktopNative.WorkArea();
                        Require(frame[0] >= workArea[0] && frame[1] >= workArea[1] && frame[2] <= workArea[2] && frame[3] <= workArea[3], "settings-window-contained-in-work-area");
                        // SizeToContent and tab layout may have replaced the first
                        // BringIntoView request. Scroll only after fitting/layout.
                        settingsPanel.BringIntoView(); await ComponentScenario.Present(settingsWindow);
                        var pinnedList = (ItemsControl)settingsWindow.FindName("PinnedIcons");
                        AutomationProperties.SetAutomationId(pinnedList, "alias-settings-pinned");
                        await Until(() => Descendants<TrayApplicationIcon>(pinnedList).Count(row => row.IsVisible && ReferenceEquals(row.DataContext, icon) && TrayApplicationName.GetName(row) == "Editor") == 1,
                            "settings-current-row-deadline", presentation: settingsWindow);
                        var settingsRow = Descendants<TrayApplicationIcon>(pinnedList).Single(row => row.IsVisible && ReferenceEquals(row.DataContext, icon));
                        var pinnedGroup = (Panel)VisualTreeHelper.GetParent(pinnedList);
                        var pinnedHeading = pinnedGroup.Children.OfType<TextBlock>().Single();
                        var viewport = VisualAncestor<ScrollContentPresenter>(settingsRow);
                        var scroll = VisualAncestor<ScrollViewer>(settingsRow);
                        Require(viewport != null && scroll != null, "actual-settings-scroll-viewport");
                        var focus = (RadioButton)settingsWindow.FindName("radTrayMode0");
                        settingsWindow.Activate();
                        Require(focus.Focus() && focus.IsKeyboardFocused, "settings-keyboard-focus");
                        Require(focus.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) && settingsWindow.IsKeyboardFocusWithin, "settings-keyboard-traversal");
                        Require(focus.Focus(), "settings-keyboard-focus-restored");
                        pinnedGroup.BringIntoView(); await ComponentScenario.Present(settingsWindow);
                        object ViewportState()
                        {
                            double[] Bounds(FrameworkElement element)
                            {
                                var rect = element.TransformToAncestor(viewport).TransformBounds(new Rect(new Point(), element.RenderSize));
                                return new[] { rect.Left, rect.Top, rect.Right, rect.Bottom };
                            }
                            return new { row = Bounds(settingsRow), heading = Bounds(pinnedHeading), viewport = new[] { viewport.ActualWidth, viewport.ActualHeight },
                                scroll.HorizontalOffset, scroll.VerticalOffset, rowInside = InsideViewport(settingsRow, viewport), headingInside = InsideViewport(pinnedHeading, viewport) };
                        }
                        void RetainedSettingsRow()
                        {
                            if (!ReferenceEquals(Descendants<TrayApplicationIcon>(pinnedList).SingleOrDefault(row => ReferenceEquals(row.DataContext, icon)), settingsRow) ||
                                !ReferenceEquals(Keyboard.FocusedElement, focus)) Require(false, "settings-live-refresh-keeps-realized-row-and-keyboard-focus");
                        }
                        async Task CheckSettingsRow(string label, string phase)
                        {
                            await Until(() => coordinator.Diagnostic == null && TrayApplicationName.GetName(settingsRow) == label &&
                                AutomationProperties.GetName(settingsRow) == label && AutomationProperties.GetHelpText(settingsRow) == label &&
                                settingsRow.ToolTip is string tip && tip == label,
                                "settings-" + phase + "-current-label-tooltip-and-help", RetainedSettingsRow, settingsWindow);
                            report["settingsViewport-" + phase] = ViewportState();
                            Require(InsideViewport(settingsRow, viewport) && InsideViewport(pinnedHeading, viewport), "settings-" + phase + "-row-and-pinned-heading-inside-viewport");
                            var peers = await ProgramsRecoveryScenario.Uia(settingsWindow, "alias-settings-pinned", true);
                            Require(peers.Any(peer => peer.Id == "alias-settings-pinned" && peer.Type == "ControlType.List") &&
                                peers.Count(peer => peer.Type == "ControlType.Custom" && peer.Name == label && !peer.Offscreen) == 1 &&
                                peers.Count(peer => peer.Type == "ControlType.Custom") == 1 &&
                                AppNamePrivacyFixtures.FindLeaks(peers.Select(peer => peer.Name + " " + peer.Help)).Count == 0,
                                "settings-" + phase + "-scoped-current-uia-row");
                            RetainedSettingsRow();
                            File.WriteAllText(Path.Combine(output, "alias-refresh-settings-" + phase + "-" + scale + ".uia.json"), JsonSerializer.Serialize(peers));
                        }
                        stage = "settings-visible-before-refresh";
                        await CheckSettingsRow("Editor", "before");
                        stage = "settings-live-alias-replacement";
                        await Reload(Aliases("Writer"), settingsWindow);
                        await CheckSettingsRow("Writer", "replaced");
                        stage = "settings-live-alias-restoration";
                        await Reload(Aliases("Editor"), settingsWindow);
                        await CheckSettingsRow("Editor", "restored");
                        stage = "settings-visible-capture";
                        var settingsUia = await ProgramsRecoveryScenario.Uia(settingsWindow);
                        Require(settingsUia.Any(v => v.Name == "Editor" && !v.Offscreen) && AppNamePrivacyFixtures.FindLeaks(settingsUia.Select(v => v.Name + " " + v.Help)).Count == 0, "actual-settings-row-current-safe-name");
                        Require(settingsUia.Any(v => v.Focused && !v.Offscreen), "settings-uia-keeps-keyboard-focus");
                        report["settingsViewport-at-capture"] = ViewportState();
                        Require(InsideViewport(settingsRow, viewport) && InsideViewport(pinnedHeading, viewport), "settings-capture-row-and-heading-inside-viewport");
                        File.WriteAllText(Path.Combine(output, "alias-refresh-settings-" + scale + ".uia.json"), JsonSerializer.Serialize(settingsUia));
                        report["settingsCapture"] = ProgramsRecoveryScenario.Capture(settingsWindow, (FrameworkElement)settingsWindow.Content, output, "alias-refresh-settings-" + scale + ".png", options);
                        settingsWindow.Close(); settingsWindow = null;
                        Require(hashes[0].SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))) && hashes[1].SequenceEqual(SHA256.HashData(File.ReadAllBytes(path + ".bak"))), "catalog-primary-backup-bytes-preserved");
                        using var restarted = new AppGrabberService(path);
                        Require(restarted.CategoryList.FlatList.Concat(restarted.QuickLaunch).Select(a => (a.Name,a.Path,a.Target)).SequenceEqual(all.Select(a => (a.Name,a.Path,a.Target))), "fresh-catalog-retains-original-actions");
                        report["status"] = "passed";
                    }
                    catch (Exception error)
                    {
                        report["lastState"] = describe();
                        var capture = error as ProgramsRecoveryScenario.CaptureFailure;
                        report["failure"] = new { stage, check = capture?.CheckId ?? checks.LastOrDefault(), type = error.GetType().FullName, error.HResult, captureMetrics = capture?.Metrics };
                    }
                    finally { coordinator.Dispose(); names.Dispose(); metadata.Dispose(); ClearOwners(); settingsWindow?.Close(); host.Close(); app.Shutdown(); }
                };
                host.Show(); app.Run();
            }
            catch (Exception error) { report["failure"] = new { stage, type = error.GetType().FullName, error.HResult }; }
            finally
            {
                ApplicationAliases.Changed -= aliasObserver;
                coordinator?.Dispose(); names?.Dispose(); metadata?.Dispose(); settingsWindow?.Close(); host?.Close();
                foreach (var owner in owners)
                {
                    var handle = new WindowInteropHelper(owner).Handle;
                    if (handle != IntPtr.Zero) TaskbarNamesScenario.SetId(handle, null);
                    owner.Close();
                }
                manager?.Dispose(); shell?.Dispose(); catalog?.Dispose();
                try { if (Directory.Exists(root)) Directory.Delete(root, true); }
                catch { report["status"] = "failed"; report["cleanupFailed"] = true; }
                report["checks"] = checks; report["assertions"] = checks.Count;
                report["profileUnchanged"] = !File.Exists(Program.ProfileSettingsPath());
                if (File.Exists(Program.ProfileSettingsPath())) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "AliasRefresh-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static IEnumerable<MenuItem> Rows(DependencyObject node)
        {
            if (node is MenuItem row) { yield return row; yield break; }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) foreach (var child in Rows(VisualTreeHelper.GetChild(node, i))) yield return child;
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
        {
            if (node is T result) yield return result;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
        }
        private static T VisualAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            for (; node != null; node = VisualTreeHelper.GetParent(node)) if (node is T result) return result;
            return null;
        }
        private static bool InsideViewport(FrameworkElement element, FrameworkElement viewport)
        {
            if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0) return false;
            var rect = element.TransformToAncestor(viewport).TransformBounds(new Rect(new Point(), element.RenderSize));
            // WPF can round bounds to adjacent device pixels at fractional DPI.
            return rect.Left >= -0.5 && rect.Top >= -0.5 && rect.Right <= viewport.ActualWidth + 0.5 && rect.Bottom <= viewport.ActualHeight + 0.5;
        }
        private static IEnumerable<string> Text(DependencyObject node)
        {
            if (node is TextBlock text) yield return text.Text;
            if (node is FrameworkElement element) { yield return element.ToolTip as string; yield return AutomationProperties.GetName(element); yield return AutomationProperties.GetHelpText(element); }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) foreach (var value in Text(VisualTreeHelper.GetChild(node, i))) yield return value;
        }
    }
}
