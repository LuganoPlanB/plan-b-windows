// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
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
using System.Windows.Media;
using CairoDesktop.AppGrabber;
using CairoDesktop.Common;
using CairoDesktop.MenuBar;
using CairoDesktop.Taskbar;
using CairoDesktop.Tests.Fixtures;

namespace CairoDesktop.Testing
{
    // Reached only through Program.Guard and the existing paired hosted display guard.
    internal static class LauncherNamesScenario
    {
        private static readonly List<string> checks = new();
        private static string stage;
        private static object searchState;
        private static void Require(bool value, string id)
        { checks.Add(id); if (!value) throw new InvalidOperationException(id); }
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            string root = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "LauncherNames-" + Guid.NewGuid().ToString("N"));
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "LauncherNames" };
            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            AppGrabberService service = null;
            Window host = null;
            AppGrabberUI grabber = null;
            try
            {
                typeof(Settings).GetField("_isInitializing", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
                typeof(Settings).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null,
                    new Settings { Language = "en_US", DefaultProgramsCategory = "制作", EnableTaskbarThumbnails = false });
                Directory.CreateDirectory(root);
                string firstShortcut = Path.Combine(root, "Budget-private-2026.xlsx.lnk");
                string secondShortcut = Path.Combine(root, "Editor version 17.4.2.lnk");
                CreateShortcut(firstShortcut, "--profile=tab-CANARY-one", Path.Combine(root, "private-custom-icon-one.ico"));
                CreateShortcut(secondShortcut, "--profile=tab-CANARY-two", Path.Combine(root, "private-custom-icon-two.ico"));
                var shortcutHashes = new[] { firstShortcut, secondShortcut }.Select(p => SHA256.HashData(File.ReadAllBytes(p))).ToArray();
                var native = AppGrabberService.PathToApp(firstShortcut, true, true);
                Require(native.Target == @"C:\Synthetic\Code.exe" && native.Path == firstShortcut && native.DisplayName == "Code", "actual-misleading-shortcut-target-projection");
                string path = Path.Combine(root, "CairoAppConfig.xml");
                string app(string name, string shortcut, string target) => $"<Application AllowRunAsAdmin='False'><Name>{name}</Name><Path>{shortcut}</Path><Target>{target}</Target></Application>";
                string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'>" +
                    app("Budget-private-2026.xlsx", firstShortcut, @"C:\Synthetic\Code.exe") + app("Editor version 17.4.2", secondShortcut, @"C:\Synthetic\Code.exe") +
                    "</Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'>" +
                    app("tab-CANARY", "browser.lnk", "firefox.exe") + app("title-CANARY-L1", "appx:Example.Suite_abc!Draw", "Example.Suite_abc!Draw") +
                    app("title-CANARY-L1", "ambiguous.lnk", @"Code.exe --open C:\Private\Docs\Payroll.exe") +
                    app("My folder", root, root) + "</Category></CategoryList>";
                File.WriteAllText(path, xml); File.WriteAllText(path + ".bak", xml);
                byte[] original = SHA256.HashData(File.ReadAllBytes(path));
                service = new AppGrabberService(path);
                var all = service.CategoryList.FlatList.Concat(service.QuickLaunch).ToList();
                foreach (var item in all)
                {
                    var icon = new DrawingImage(new GeometryDrawing(Brushes.DodgerBlue, new Pen(Brushes.White, 1), new RectangleGeometry(new Rect(1, 1, 14, 14))));
                    icon.Freeze(); item.Icon = icon;
                }
                var catalog = DispatchProxy.Create<IAppGrabber, LauncherCatalogProxy>();
                var proxy = (LauncherCatalogProxy)(object)catalog;
                proxy.Service = service; proxy.Apps = all;
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                var programs = new ProgramsMenu { AppGrabber = catalog, Width = 540 };
                var panel = new StackPanel();
                var title = new TextBlock { Text = "制作 — Programs and pinned applications", Foreground = Brushes.White, Margin = new Thickness(8) };
                panel.Children.Add(title);
                var pins = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
                foreach (var item in catalog.QuickLaunch)
                {
                    var pin = new QuickLaunchButton { DataContext = item, Width = 40, Height = 36 };
                    ((Button)pin.FindName("btn")).IsEnabled = false;
                    pins.Children.Add(pin);
                }
                panel.Children.Add(pins); panel.Children.Add(programs);
                var surface = new Border { Background = (Brush)application.Resources["MenuBackgroundGradient"], Padding = new Thickness(12), Child = panel };
                var area = SystemParameters.WorkArea;
                host = new Window { Title = "Launcher labels", ShowInTaskbar = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    Left = area.Left + 20, Top = area.Top + 20, Width = 580, Height = Math.Min(610, area.Height - 40), Content = surface };
                host.Loaded += async (_, _) => {
                    try
                    {
                        stage = "negative-control";
                        await ComponentScenario.Present(host);
                        title.Text = AppNamePrivacyFixtures.Canaries[0].UnsafeProjection;
                        await ComponentScenario.Present(host);
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(surface)).Count > 0, "wpf-negative-control");
                        Require(AppNamePrivacyFixtures.FindLeaks((await ProgramsRecoveryScenario.Uia(host)).Select(v => v.Name)).Count > 0, "uia-negative-control");
                        title.Text = "制作 — Programs and pinned applications";
                        stage = "aliases-and-search";
                        CatalogApplicationNames.ReloadAliases(new AppNameAliases(aumids: new Dictionary<string, string> { ["Example.Suite_abc!Draw"] = "制作" }));
                        CatalogApplicationNames.Prepare(all);
                        var search = (TextBox)programs.FindName("txtProgramsSearch");
                        programs.FocusSearchBox();
                        var deadline = System.Diagnostics.Stopwatch.StartNew();
                        while ((bool)typeof(ProgramsMenu).GetField("_isFetchingSearchCache", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(programs))
                        {
                            if (deadline.Elapsed >= TimeSpan.FromSeconds(15)) throw new InvalidOperationException("controlled-search-cache-timeout");
                            await ComponentScenario.Present(host);
                        }
                        Require(true, "controlled-search-cache-ready-deadline");
                        string scale = options["resolution"] == "1366x768" ? "Low" : "High";
                        search.Text = "Code"; await ComponentScenario.Present(host);
                        var results = (ItemsControl)programs.FindName("searchResultsList");
                        AutomationProperties.SetAutomationId(results, "launcher-search-results");
                        Require(results.Items.Count == 2, "distinct-launch-profiles-in-search");
                        var matches = results.Items.Cast<ApplicationInfo>().ToArray();
                        Require(matches[0].AccessibleName != matches[1].AccessibleName, "neutral-profile-ordinals");
                        CatalogApplicationNames.Prepare(matches.Take(1));
                        Require(matches[0].AccessibleName == "Code (1)" && matches[1].AccessibleName == "Code (2)", "pin-ordinals-survive-narrow-search-scope");
                        var searchUia = await SearchRows(host, results, new[] { (matches[0], "Code (1)"), (matches[1], "Code (2)") }, "search-initial-current-peers");
                        Require(matches.All(item => searchUia.Count(v => v.Type == "ControlType.MenuItem" && !v.Offscreen && v.Name == item.AccessibleName) == 1), "actual-search-menuitem-peers-present");
                        Require(AppNamePrivacyFixtures.FindLeaks(searchUia.Select(v => v.Name + " " + v.Help)).Count == 0, "safe-search-uia-with-visible-results");
                        foreach (var item in matches)
                            Dispatch(results, item);
                        Require(proxy.Launched.SequenceEqual(matches, ReferenceEqualityComparer.Instance), "production-menu-dispatch-keeps-action-reference");
                        var otherCode = new ApplicationInfo { Path = Path.Combine(root, "another-profile.lnk"), Target = "Code.exe", Name = "title-CANARY-L1", Icon = matches[0].Icon };
                        all.Insert(0, otherCode);
                        search.Text = "Code (";
                        var mixedUia = await SearchRows(host, results, new[] { (matches[0], "Code (1)"), (matches[1], "Code (2)"), (otherCode, "Code (3)") }, "mixed-search-reserves-live-pin-ordinals");
                        File.WriteAllText(Path.Combine(output, "launcher-search-mixed-" + scale + ".uia.json"), JsonSerializer.Serialize(mixedUia));
                        Require(matches[0].AccessibleName == "Code (1)" && matches[1].AccessibleName == "Code (2)" && otherCode.AccessibleName == "Code (3)", "mixed-search-captions-identify-unique-actions");
                        search.Text = "Code (2)";
                        await SearchRows(host, results, new[] { (matches[1], "Code (2)") }, "ordinal-query-keeps-current-profile-peer");
                        Dispatch(results, matches[1]);
                        Require(ReferenceEquals(proxy.Launched.Last(), matches[1]) && matches[0].AccessibleName == "Code (1)", "ordinal-query-dispatch-keeps-original-action");
                        all.Remove(otherCode);
                        search.Text = "No such application";
                        var emptyUia = await SearchRows(host, results, Array.Empty<(ApplicationInfo, string)>(), "empty-search-removes-cached-peers");
                        File.WriteAllText(Path.Combine(output, "launcher-search-empty-" + scale + ".uia.json"), JsonSerializer.Serialize(emptyUia));
                        var replacement = new ApplicationInfo { Path = Path.Combine(root, "replacement.lnk"), Target = "chrome.exe", Name = "title-CANARY-L1", Icon = matches[0].Icon };
                        all.Add(replacement);
                        search.Text = "Chrome";
                        var replacementUia = await SearchRows(host, results, new[] { (replacement, "Chrome") }, "repopulated-search-has-only-new-model-peer");
                        File.WriteAllText(Path.Combine(output, "launcher-search-repopulated-" + scale + ".uia.json"), JsonSerializer.Serialize(replacementUia));
                        Dispatch(results, replacement);
                        Require(ReferenceEquals(proxy.Launched.Last(), replacement), "repopulated-real-row-dispatches-current-model");
                        all.Remove(replacement);
                        search.Text = "Code";
                        await SearchRows(host, results, new[] { (matches[0], "Code (1)"), (matches[1], "Code (2)") }, "restored-search-has-no-replacement-peer");
                        CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" },
                            aumids: new Dictionary<string, string> { ["Example.Suite_abc!Draw"] = "制作" }));
                        await SearchRows(host, results, Array.Empty<(ApplicationInfo, string)>(), "alias-refresh-empty-search-has-no-stale-peers");
                        Require(results.Items.Count == 0, "active-search-refresh-removes-old-alias");
                        search.Text = "Editor (2)";
                        var ordinalUia = await SearchRows(host, results, new[] { (matches[1], "Editor (2)") }, "alias-ordinal-query-keeps-visible-caption");
                        File.WriteAllText(Path.Combine(output, "launcher-search-ordinal-" + scale + ".uia.json"), JsonSerializer.Serialize(ordinalUia));
                        Dispatch(results, matches[1]);
                        Require(ReferenceEquals(proxy.Launched.Last(), matches[1]), "alias-ordinal-query-dispatches-original-profile");
                        search.Text = "Editor"; await ComponentScenario.Present(host);
                        Require(results.Items.Count == 2, "search-by-new-display-name");
                        searchUia = await SearchRows(host, results, new[] { (matches[0], "Editor (1)"), (matches[1], "Editor (2)") }, "alias-search-repopulates-current-peers");
                        Require(matches.All(item => searchUia.Count(v => v.Type == "ControlType.MenuItem" && !v.Offscreen && v.Name == item.AccessibleName) == 1), "search-peers-refreshed-after-alias");
                        Require(AppNamePrivacyFixtures.FindLeaks(searchUia.Select(v => v.Name + " " + v.Help)).Count == 0, "safe-search-after-alias-uia");
                        searchUia = await ProgramsRecoveryScenario.Uia(host);
                        File.WriteAllText(Path.Combine(output, "launcher-search-" + scale + ".uia.json"), JsonSerializer.Serialize(searchUia));
                        report["searchCapture"] = ProgramsRecoveryScenario.Capture(host, surface, output, "launcher-search-" + scale + ".png", options);
                        search.Clear(); await ComponentScenario.Present(host);
                        stage = "production-surfaces";
                        Require(matches[0].AccessibleName == "Editor (1)" && matches[1].AccessibleName == "Editor (2)", "clearing-search-preserves-visible-profile-ordinals");
                        Require(all.Single(item => item.Name == "My folder").DisplayName == "My folder", "non-app-folder-preserved");
                        Require(all.Single(item => item.Path == "ambiguous.lnk").DisplayName == "Application", "ambiguous-target-remains-neutral-after-refresh");
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(surface)).Count == 0, "safe-programs-pins-wpf");
                        var tabs = (TabControl)programs.FindName("categorizedProgramsList"); tabs.ApplyTemplate();
                        ((Button)tabs.Template.FindName("btnUninstallApps", tabs)).IsEnabled = false;
                        host.Activate(); Require(search.Focus(), "keyboard-focus");
                        Require(search.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next)), "keyboard-traversal");
                        Require(search.Focus(), "restore-keyboard-focus");
                        await ComponentScenario.Present(host);
                        var uia = await ProgramsRecoveryScenario.Uia(host);
                        Require(uia.Any(v => v.Name == "Firefox" && v.Type == "ControlType.MenuItem" && !v.Offscreen), "categorized-firefox-menuitem-present");
                        Require(uia.Any(v => v.Name == "My folder" && v.Type == "ControlType.MenuItem" && !v.Offscreen), "categorized-folder-menuitem-present");
                        Require(uia.Any(v => v.Name == "制作" && v.Type == "ControlType.MenuItem" && !v.Offscreen), "categorized-packaged-menuitem-present");
                        Require(uia.Count(v => v.Name == "Application" && v.Type == "ControlType.MenuItem" && !v.Offscreen) == 1 &&
                            uia.All(v => !v.Name.Contains("Payroll", StringComparison.Ordinal)), "categorized-ambiguous-action-neutral-peer-present");
                        Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(v => v.Name + " " + v.Help)).Count == 0, "safe-programs-pins-uia");
                        Require(uia.Any(v => v.Name.Contains("Editor", StringComparison.Ordinal) && !v.Enabled && !v.Offscreen), "disabled-pin-safe-uia");
                        Require(uia.Any(v => v.Name == "制作" && !v.Offscreen), "localized-category-uia");
                        File.WriteAllText(Path.Combine(output, "launcher-names-" + scale + ".uia.json"), JsonSerializer.Serialize(uia));
                        report["capture"] = ProgramsRecoveryScenario.Capture(host, surface, output, "launcher-names-" + scale + ".png", options);
                        stage = "app-grabber";
                        grabber = new AppGrabberUI(catalog, () => all) { Owner = host };
                        grabber.Show(); await ComponentScenario.Present(grabber);
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(grabber)).Count == 0, "safe-appgrabber-wpf");
                        var editorUia = await ProgramsRecoveryScenario.Uia(grabber);
                        Require(AppNamePrivacyFixtures.FindLeaks(editorUia.Select(v => v.Name + " " + v.Help)).Count == 0, "safe-appgrabber-uia");
                        Require(editorUia.Any(v => v.Name.Contains("Editor", StringComparison.Ordinal)), "actual-appgrabber-application-row");
                        File.WriteAllText(Path.Combine(output, "launcher-grabber-" + scale + ".uia.json"), JsonSerializer.Serialize(editorUia));
                        var opaqueContent = (FrameworkElement)grabber.FindName("bdrMain");
                        Require(opaqueContent.IsVisible && opaqueContent.ActualWidth > 0 && opaqueContent.ActualHeight > 0, "grabber-crop-is-opaque-content");
                        report["grabberCapture"] = ProgramsRecoveryScenario.Capture(grabber, opaqueContent, output, "launcher-grabber-" + scale + ".png", options);
                        grabber.Close(); grabber = null;
                        Require(original.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))) && original.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path + ".bak"))), "browse-search-dispatch-aliases-no-profile-write");
                        using var reloaded = new AppGrabberService(path);
                        Require(reloaded.CategoryList.FlatList.Concat(reloaded.QuickLaunch).Select(v => (v.Name, v.Path, v.Target)).SequenceEqual(all.Select(v => (v.Name, v.Path, v.Target))), "reload-preserves-names-targets-order");
                        Require(proxy.Launched.SequenceEqual(new[] { matches[0], matches[1], matches[1], replacement, matches[1] }, ReferenceEqualityComparer.Instance), "original-shortcut-actions-preserved");
                        Require(shortcutHashes[0].SequenceEqual(SHA256.HashData(File.ReadAllBytes(firstShortcut))) &&
                            shortcutHashes[1].SequenceEqual(SHA256.HashData(File.ReadAllBytes(secondShortcut))), "actual-shortcut-arguments-custom-icons-and-bytes-unchanged");
                        report["status"] = "passed";
                    }
                    catch (Exception ex) { report["failure"] = new { stage, type = ex.GetType().FullName, hresult = ex.HResult, check = checks.LastOrDefault(), searchState }; }
                    finally { grabber?.Close(); grabber = null; host.Close(); application.Shutdown(); }
                };
                host.Show(); application.Run();
            }
            catch (Exception ex) { report["failure"] = new { stage, type = ex.GetType().FullName, hresult = ex.HResult }; }
            finally
            {
                grabber?.Close(); host?.Close(); service?.Dispose(); CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty);
                try { if (Directory.Exists(root)) Directory.Delete(root, true); }
                catch { report["status"] = "failed"; report["cleanupFailed"] = true; }
                report["checks"] = checks; report["assertions"] = checks.Count;
                report["profileUnchanged"] = !File.Exists(Program.ProfileSettingsPath());
                if (File.Exists(Program.ProfileSettingsPath())) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "LauncherNames-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static IEnumerable<MenuItem> Rows(DependencyObject node)
        {
            if (node is MenuItem row) { yield return row; yield break; }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                foreach (var child in Rows(VisualTreeHelper.GetChild(node, i))) yield return child;
        }
        private static void Dispatch(ItemsControl list, ApplicationInfo app)
        {
            var row = Rows(list).Single(item => item.IsVisible && ReferenceEquals(item.DataContext, app));
            row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, row));
        }
        private static async Task<List<ProgramsRecoveryScenario.UiaValue>> SearchRows(Window host, ItemsControl list,
            (ApplicationInfo App, string Name)[] expected, string id)
        {
            stage = id;
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            List<ProgramsRecoveryScenario.UiaValue> values = null;
            while (true)
            {
                await ComponentScenario.Present(host);
                values = await ProgramsRecoveryScenario.Uia(host, "launcher-search-results", true);
                RequirePrivacy(values);
                var rows = Rows(list).Where(row => row.IsLoaded && row.IsVisible).ToArray();
                var peers = values.Where(value => value.Type == "ControlType.MenuItem").ToArray();
                searchState = new { expected = expected.Length, items = list.Items.Count, visibleRows = rows.Length, peers = peers.Length,
                    currentModels = rows.Count(row => expected.Any(item => ReferenceEquals(row.DataContext, item.App))),
                    names = peers.Select(peer => SafeName(peer.Name)).ToArray(), offscreen = peers.Count(peer => peer.Offscreen) };
                bool ready = values.Any(value => value.Id == "launcher-search-results" && value.Type == "ControlType.List" && (expected.Length == 0 || !value.Offscreen)) &&
                    list.Items.Count == expected.Length && rows.Length == expected.Length && peers.Length == expected.Length &&
                    expected.All(item => rows.Count(row => ReferenceEquals(row.DataContext, item.App) && AutomationProperties.GetName(row) == item.Name) == 1 &&
                        peers.Count(peer => !peer.Offscreen && peer.Name == item.Name) == 1);
                if (ready) { Require(true, id); return values; }
                if (deadline.Elapsed >= TimeSpan.FromSeconds(15)) { Require(false, id); return values; }
            }
            static void RequirePrivacy(List<ProgramsRecoveryScenario.UiaValue> current)
            {
                if (AppNamePrivacyFixtures.FindLeaks(current.Select(value => value.Name + " " + value.Help)).Count > 0)
                    throw new InvalidOperationException("unsafe-search-peer");
            }
            static string SafeName(string name) => new[] { "Code (1)", "Code (2)", "Code (3)", "Editor (1)", "Editor (2)", "Chrome", "Application" }.Contains(name) ? name : "other";
        }
        private static void CreateShortcut(string path, string arguments, string icon)
        {
            object shell = null, shortcut = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                shortcut = ((dynamic)shell).CreateShortcut(path);
                dynamic link = shortcut;
                link.TargetPath = @"C:\Synthetic\Code.exe";
                link.Arguments = arguments;
                link.IconLocation = icon + ",0";
                link.Description = "title-CANARY-L1";
                link.Save();
            }
            finally
            {
                if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
                if (shell != null) Marshal.FinalReleaseComObject(shell);
            }
        }
        private static IEnumerable<string> Text(DependencyObject root)
        {
            if (root is TextBlock block) yield return block.Text;
            if (root is AccessText access) yield return access.Text;
            if (root is ContentControl content && content.Content is string text) yield return text;
            if (root is FrameworkElement element) { yield return element.ToolTip as string; yield return AutomationProperties.GetName(element); yield return AutomationProperties.GetHelpText(element); }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (string value in Text(VisualTreeHelper.GetChild(root, i))) yield return value;
        }
    }
    public class LauncherCatalogProxy : DispatchProxy
    {
        internal AppGrabberService Service;
        internal List<ApplicationInfo> Apps;
        internal List<ApplicationInfo> Launched = new();
        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == "LaunchProgram") { Launched.Add((ApplicationInfo)args[0]); return null; }
            if (method.Name is "GetApps" or "get_ProgramList") return Apps;
            return method.Invoke(Service, args);
        }
    }
}
