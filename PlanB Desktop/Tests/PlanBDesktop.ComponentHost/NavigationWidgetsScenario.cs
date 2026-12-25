// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.MenuBar;
using PlanBDesktop.Tests.Fixtures;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace PlanBDesktop.Testing
{
    // Called only after Program.Guard has verified the exact reviewed source and fresh guest.
    internal static class NavigationWidgetsScenario
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"]; Directory.CreateDirectory(output);
            string scale = options["resolution"] == "1366x768" ? "Low" : "High";
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "NavigationWidgets" };
            var checks = new List<string>();
            string stage = "setup", lastInputReason = null;
            Func<object> observe = () => null;
            void Require(bool value, string id)
            {
                report["activeCheck"] = id;
                checks.Add(id);
                if (!value) { report["failedCheck"] = id; report["failureState"] = observe(); throw new InvalidOperationException(id); }
            }
            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var owners = new List<NavigationMenus>(); var stackHosts = new List<NavigationWidgetHost>(); var contexts = new List<NavigationContext>();
            var profile = PlanBDesktop.Common.ApplicationIdentity.Profile;
            AppGrabberService stored = null; Window window = null; bool ownProfile = false;
            try
            {
                if (Directory.Exists(profile.LocalDirectory) || Directory.Exists(profile.RoamingDirectory)) throw new InvalidOperationException("Fresh profile required");
                profile.EnsureDirectories(); ownProfile = true;
                File.WriteAllText(profile.StacksFile, "<ArrayOfString />");
                File.WriteAllText(profile.AppGrabberFile, "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'/><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'><Application><Name>Budget-private-2026.xlsx</Name><Path>C:\\Synthetic\\Code.exe</Path><Target>C:\\Synthetic\\Code.exe</Target></Application></Category></CategoryList>");
                var settings = new Settings { Language = "en_US", DefaultProgramsCategory = "制作", ShowStacksRemovableDrives = false, };
                SyntheticSettings.Publish(settings);
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                stored = new AppGrabberService(profile.AppGrabberFile);
                var catalog = DispatchProxy.Create<IAppGrabber, Catalog>(); var proxy = (Catalog)(object)catalog; proxy.Stored = stored;
                var commands = DispatchProxy.Create<ICommandService, Commands>();
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(application.Dispatcher);
                var body = new StackPanel { Margin = new Thickness(12, 12, 12, 0) };
                var surface = new Border { Background = Brushes.DimGray, Child = body };
                window = new Window { Content = surface, Title = "Navigation widgets", Width = 900, SizeToContent = SizeToContent.Height, Left = 20, Top = 60,
                    DataContext = new PlanBDesktop.Common.Localization.DisplayString(),
                    ShowInTaskbar = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize };
                var menus = new List<Menu>(); var controls = new List<ProgramsMenu>(); var fills = new List<Grid>();
                var expectedRoots = new List<MenuItem[]>();
                for (int i = 0; i < 2; i++)
                {
                    body.Children.Add(new TextBlock { Text = i == 0 ? "Primary — 制作" : "Secondary — independent source", Foreground = Brushes.White });
                    var dock = new DockPanel { LastChildFill = true, Height = 24, Margin = new Thickness(0, 0, 0, i == 0 ? 16 : 0) };
                    var menu = new Menu { Style = (Style)application.FindResource("PlanBMenuBarMainContainerStyle") }; menus.Add(menu);
                    var main = new MenuItem { Header = new Image { Width = 38, Height = 22, Source = (ImageSource)application.FindResource("MenuIcon") }, Style = (Style)application.FindResource("PlanBMenuItemPlanBMenuStyle") };
                    // Match the shipped localized captions; en_US declares no access key.
                    // Inventing _Programs and _Places creates competing P registrations.
                    var programs = new MenuItem { Header = DisplayString.sProgramsMenu, StaysOpenOnClick = true, AllowDrop = true,
                        ItemContainerStyle = (Style)application.FindResource("PlanBMenuItemContainerStyle"), FontWeight = FontWeights.SemiBold };
                    var places = new MenuItem { Header = DisplayString.sPlacesMenu, FontWeight = FontWeights.SemiBold }; places.Items.Add(new MenuItem());
                    expectedRoots.Add(new[] { main, programs, places });
                    var context = new NavigationContext(catalog, commands, settings, StacksManager.Instance, () => window.Width,
                        () => programs.IsSubmenuOpen = true, (source, app) => source.LaunchProgram(app), i == 0 ? "primary" : "secondary");
                    contexts.Add(context);
                    var control = new ProgramsMenu { Context = context }; controls.Add(control);
                    AutomationProperties.SetAutomationId((TabControl)control.FindName("categorizedProgramsList"), "navigation-programs-" + i);
                    programs.Items.Add(new MenuItem { Header = control, StaysOpenOnClick = true });
                    dock.Children.Add(menu); var extras = new Border { Width = 100 }; DockPanel.SetDock(extras, Dock.Right); dock.Children.Add(extras);
                    var fill = new Grid(); fills.Add(fill); dock.Children.Add(fill); body.Children.Add(dock);
                    var stack = new StacksContainer { Context = context }; var stackHost = new NavigationWidgetHost(null, fill, context.MonitorId); stackHosts.Add(stackHost);
                    stackHost.Reconcile(new[] { ("stacks", "stacks", (object)stack, (Action)(() => stack.Context = null)) });
                    owners.Add(new NavigationMenus(context, facade, menu, main, programs, places, control, null, null, null));
                }
                observe = () => new
                {
                    stage, lastInputReason,
                    window = new { window.IsActive, window.IsVisible, window.ActualWidth, window.ActualHeight },
                    focusRole = FocusRole(),
                    roots = menus.Select((menu, screen) => new
                    {
                        screen,
                        rows = menu.Items.OfType<MenuItem>().Select((root, index) => new
                        {
                            index, root.IsLoaded, root.IsVisible, root.IsEnabled, root.IsSubmenuOpen, root.IsKeyboardFocused,
                            headerMatchesLocalized = index == 1 ? Equals(root.Header, DisplayString.sProgramsMenu) : index == 2 ? Equals(root.Header, DisplayString.sPlacesMenu) : root.Header is Image,
                            recognizesAccessKey = root.Template?.FindName("HeaderHost", root) is ContentPresenter presenter && presenter.RecognizesAccessKey,
                            accessKeys = AccessKeys(root).Select(key => (int)key).ToArray()
                        }).ToArray()
                    }).ToArray()
                };
                application.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        window.Show(); window.Activate();
                        await ComponentScenario.Present(window);
                        stage = "default-presentation";
                        string[] ids = { "plan-b", "programs", "places" };
                        Require(menus.Select((menu, screen) => menu.Items.Cast<object>().SequenceEqual(expectedRoots[screen]) &&
                            ids.Select((id, index) => ReferenceEquals(owners[screen].Renderer.FindRoot(id), expectedRoots[screen][index])).All(value => value)).All(value => value), "default-three-root-order");
                        Require(controls[0].Context.Catalog == controls[1].Context.Catalog && controls[0].Parent != controls[1].Parent, "shared-catalog-independent-wpf-parents");
                        Require(fills.All(fill => fill.ActualWidth > 100), "stacks-fill-remainder");
                        var wide = fills.Select(fill => fill.ActualWidth).ToArray();
                        window.Width = 400; await ComponentScenario.Present(window);
                        Require(fills.Select((fill, index) => fill.ActualWidth < wide[index] && fill.ActualWidth <= 276 && fill.ActualWidth > 0).All(value => value), "overflow-constrains-stacks-to-available-width");
                        window.Width = 900;
                        stage = "primary-source-opening";
                        var first = expectedRoots[0][1];
                        Require(SetForegroundWindow(new WindowInteropHelper(window).Handle) && first.Focus(), "primary-programs-root-focus-requested");
                        await Until(() => first.IsKeyboardFocused && InputReady(first), "primary-programs-native-input-ready");
                        Require(!first.IsSubmenuOpen, "primary-keyboard-opening-starts-closed");
                        Key(0x0d);
                        await Until(() => first.IsSubmenuOpen && controls[0].IsLoaded, "primary-programs-enter-opens-popup");
                        await VerifyProgramsSource(0, first, "primary");
                        first.ApplyTemplate(); var firstPopup = (Popup)first.Template.FindName("SubMenuPopup", first);
                        first.IsSubmenuOpen = false;
                        await Until(() => !first.IsSubmenuOpen && !firstPopup.IsOpen, "primary-popup-dismissed-before-secondary");
                        owners[0].Renderer.SourceVisibility("programs", false);
                        Require(((MenuItem)menus[0].Items[1]).Visibility == Visibility.Collapsed && ((MenuItem)menus[1].Items[1]).Visibility == Visibility.Visible, "disabled-source-is-instance-local");
                        var second = (MenuItem)menus[1].Items[1];
                        stage = "native-programs-keyboard";
                        Require(Equals(second.Header, DisplayString.sProgramsMenu) && Equals(((MenuItem)menus[1].Items[2]).Header, DisplayString.sPlacesMenu), "shipped-localized-navigation-captions");
                        second.ApplyTemplate();
                        Require(second.Template.FindName("HeaderHost", second) is ContentPresenter presenter && presenter.RecognizesAccessKey, "production-header-recognizes-access-keys");
                        report["localizedAccessKeys"] = new { programs = AccessKeys(second).Select(key => (int)key).ToArray(), places = AccessKeys((MenuItem)menus[1].Items[2]).Select(key => (int)key).ToArray() };
                        Require(SetForegroundWindow(new WindowInteropHelper(window).Handle), "own-native-keyboard-target");
                        Require(second.Focus(), "programs-root-focus-requested");
                        await Until(() => second.IsKeyboardFocused && InputReady(second), "programs-root-native-input-ready");
                        Require(!second.IsSubmenuOpen, "native-keyboard-opening-starts-closed");
                        Key(0x0d); // The shipped header supports normal focused MenuItem Enter navigation.
                        await Until(() => second.IsSubmenuOpen && controls[1].IsLoaded, "native-programs-enter-opens-popup");
                        await VerifyProgramsSource(1, second, "secondary");
                        owners[0].Renderer.SourceVisibility("programs", true);
                        var search = (TextBox)controls[1].FindName("txtProgramsSearch");
                        controls[1].FocusSearchBox();
                        await Until(() => search.IsKeyboardFocused && InputReady(search), "programs-search-native-input-ready");
                        Require(controls[1].IsKeyboardFocusWithin, "programs-keyboard-focus");
                        var beforeTab = Keyboard.FocusedElement;
                        Key(0x09);
                        await Until(() => !ReferenceEquals(beforeTab, Keyboard.FocusedElement) && controls[1].IsKeyboardFocusWithin && Keyboard.FocusedElement is FrameworkElement { IsVisible: true, IsEnabled: true }, "native-tab-traverses-programs-controls");
                        controls[1].FocusSearchBox();
                        var unsafeText = new TextBlock { Text = "Budget-private-2026.xlsx tab-CANARY" }; body.Children.Add(unsafeText);
                        await ComponentScenario.Present(window);
                        Require(AppNamePrivacyFixtures.FindLeaks((await ProgramsRecoveryScenario.Uia(window)).Select(row => row.Name + " " + row.Help)).Count > 0, "uia-canary-positive-control");
                        body.Children.Remove(unsafeText);
                        ((MenuItem)menus[0].Items[2]).IsEnabled = false;
                        await Capture("");
                        contexts[0].Revoke(); owners[0].Dispose(); stackHosts[0].Dispose(); await ComponentScenario.Present(window);
                        Require(menus[0].Items.Count == 0 && menus[1].Items.Cast<object>().SequenceEqual(expectedRoots[1]) &&
                            ReferenceEquals(owners[1].Renderer.FindRoot("programs"), second) && second.IsSubmenuOpen, "close-primary-preserves-secondary-popup");
                        controls[1].FocusSearchBox(); await ComponentScenario.Present(window); await Capture("-secondary");
                        report["status"] = "passed";
                    }
                    catch (Exception error) { Failure(error); }
                    finally { CleanupViews(); window.Close(); application.Shutdown(); }
                });
                application.Run();
                async Task Capture(string suffix)
                {
                    stage = "capture" + suffix;
                    report["activeCheck"] = stage;
                    await ComponentScenario.Present(window);
                    var active = menus.SelectMany(menu => menu.Items.OfType<MenuItem>()).Where(root => root.IsSubmenuOpen).ToArray();
                    var uia = await MenuCompositionScenario.Uia(window, active);
                    Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(row => row.Name + " " + row.Help)).Count == 0, "safe-uia" + suffix);
                    Require(uia.Any(row => row.Focused && !row.Offscreen), "visible-focus" + suffix);
                    string prefix = "navigation-widgets" + suffix + "-" + scale;
                    File.WriteAllText(Path.Combine(output, prefix + ".uia.json"), JsonSerializer.Serialize(uia));
                    report[prefix] = ProgramsRecoveryScenario.Capture(window, surface, output, prefix + ".png", options);
                    if (active.Length == 1)
                    {
                        active[0].ApplyTemplate();
                        var popup = (Popup)active[0].Template.FindName("SubMenuPopup", active[0]);
                        report[prefix + "-popup"] = ProgramsRecoveryScenario.Capture(window, (FrameworkElement)popup.Child, output, prefix + "-popup.png", options);
                    }
                }
                bool InputReady(FrameworkElement target)
                {
                    lastInputReason = MenuCompositionScenario.InputReadiness(window, target);
                    return lastInputReason == null;
                }
                async Task VerifyProgramsSource(int screen, MenuItem root, string prefix)
                {
                    string check = prefix + "-shared-programs-source";
                    report["activeCheck"] = check;
                    var tabs = (TabControl)controls[screen].FindName("categorizedProgramsList");
                    var category = stored.CategoryList.GetCategory("制作");
                    Require(ReferenceEquals(tabs.ItemsSource, stored.CategoryList) && ReferenceEquals(tabs.SelectedItem, category), prefix + "-shared-catalog-category-rendered");
                    root.ApplyTemplate(); var popup = (Popup)root.Template.FindName("SubMenuPopup", root);
                    Require(root.IsSubmenuOpen && popup.IsOpen && popup.Child is FrameworkElement { IsLoaded: true } child &&
                        PresentationSource.FromVisual(child) is HwndSource, prefix + "-actual-popup-provider-loaded");
                    report["activeCheck"] = prefix + "-scoped-source-code-row-visible";
                    var timer = Stopwatch.StartNew(); int observations = 0;
                    List<ProgramsRecoveryScenario.UiaValue> rows;
                    while (true)
                    {
                        await ComponentScenario.Present(window); observations++;
                        rows = await MenuCompositionScenario.UiaScoped(root, "navigation-programs-" + screen);
                        if (AppNamePrivacyFixtures.FindLeaks(rows.Select(row => row.Name + " " + row.Help)).Count != 0)
                            Require(false, prefix + "-scoped-source-safe-uia");
                        if (rows.Count(row => row.Type == "ControlType.MenuItem" && row.Name == "Code" && row.Enabled && !row.Offscreen) == 1) break;
                        if (timer.Elapsed >= TimeSpan.FromSeconds(15))
                        { report[check] = new { observations, elapsedMilliseconds = timer.ElapsedMilliseconds, rowCount = rows.Count }; Require(false, prefix + "-scoped-source-code-row-visible"); }
                        await Task.Delay(20);
                    }
                    Require(true, prefix + "-scoped-source-safe-uia");
                    Require(true, prefix + "-scoped-source-code-row-visible");
                    report[check] = new { observations, elapsedMilliseconds = timer.ElapsedMilliseconds,
                        automationId = "navigation-programs-" + screen, sharedCategory = true,
                        rows = rows.Where(row => row.Type == "ControlType.MenuItem").ToArray() };
                }
                async Task Until(Func<bool> ready, string check)
                {
                    report["activeCheck"] = check;
                    var timer = Stopwatch.StartNew(); int observations = 0;
                    while (true)
                    {
                        await ComponentScenario.Present(window); observations++;
                        if (ready()) break;
                        if (timer.Elapsed >= TimeSpan.FromSeconds(15))
                        { report[check] = new { observations, elapsedMilliseconds = timer.ElapsedMilliseconds }; Require(false, check); }
                        await Task.Delay(20); // Poll the measured native/presentation/focus state.
                    }
                    report[check] = new { observations, elapsedMilliseconds = timer.ElapsedMilliseconds };
                    Require(true, check);
                }
                string FocusRole()
                {
                    var focus = Keyboard.FocusedElement;
                    for (int i = 0; i < controls.Count; i++)
                    {
                        if (ReferenceEquals(focus, controls[i].FindName("txtProgramsSearch"))) return "programs-search-" + i;
                        if (controls[i].IsKeyboardFocusWithin) return "programs-content-" + i;
                    }
                    for (int i = 0; i < menus.Count; i++) if (menus[i].IsKeyboardFocusWithin) return "navigation-root-" + i;
                    return focus == null ? "none" : "other-owned-control";
                }
            }
            catch (Exception error) { Failure(error); }
            finally
            {
                CleanupViews(); stored?.Dispose();
                if (ownProfile)
                {
                    StacksManager.Instance.Dispose();
                    Directory.Delete(profile.LocalDirectory, true); Directory.Delete(profile.RoamingDirectory, true);
                }
                report["checks"] = checks; report["assertions"] = checks.Count;
                report["monitorCoverage"] = "two synthetic presentations; physical multi-monitor unverified";
                File.WriteAllText(Path.Combine(output, "NavigationWidgets-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
            void CleanupViews()
            {
                foreach (var context in contexts) context.Revoke(); foreach (var owner in owners) owner.Dispose(); foreach (var host in stackHosts) host.Dispose();
            }
            void Failure(Exception error)
            {
                report["failedStage"] = stage;
                if (!report.ContainsKey("failedCheck")) report["failedCheck"] = report.TryGetValue("activeCheck", out var check) ? check : stage;
                report["failureState"] = observe();
                report["failure"] = ComponentFailure.Describe(error);
                if (error is ProgramsRecoveryScenario.CaptureFailure capture) report["captureFailure"] = new { check = capture.CheckId, metrics = capture.Metrics };
            }
        }
        private static void Key(byte key)
        {
            keybd_event(key, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 2, UIntPtr.Zero);
        }
        private static IEnumerable<char> AccessKeys(DependencyObject root)
        {
            if (root is AccessText text && text.AccessKey != '\0') yield return text.AccessKey;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (char key in AccessKeys(VisualTreeHelper.GetChild(root, i))) yield return key;
        }
        public class Catalog : DispatchProxy
        {
            internal AppGrabberService Stored;
            protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
            {
                "get_CategoryList" => Stored.CategoryList,
                "GetApps" => Stored.CategoryList.Where(category => category.Type != AppCategoryType.All).SelectMany(category => category).ToList(),
                _ => throw new InvalidOperationException("Unapproved catalog operation")
            };
        }
        public class Commands : DispatchProxy
        {
            protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
            {
                "get_Commands" => Array.Empty<IPlanBCommandInfo>(),
                "InvokeCommand" => false,
                _ => throw new InvalidOperationException("Unapproved command operation")
            };
        }
    }
}
