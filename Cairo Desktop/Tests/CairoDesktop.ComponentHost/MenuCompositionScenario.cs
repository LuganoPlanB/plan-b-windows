// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.MenuBar;
using CairoDesktop.MenuBar.Services;
using CairoDesktop.Tests.Fixtures;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Collections;
using System.ComponentModel;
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
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Rectangle = System.Windows.Shapes.Rectangle;
using System.Windows.Threading;
using Bar = CairoDesktop.MenuBar.MenuBar;
using ApplicationIdentity = CairoDesktop.Common.ApplicationIdentity;

namespace CairoDesktop.Testing
{
    // The existing guard admits only the pinned draft-PR Windows guest. These
    // are actual bars, WPF menus, popup HWNDs, registry, coordinator and native
    // folder reader. Only installed-app/system dispatch and search ingestion
    // are replaced with a bounded inventory owned by this scenario.
    internal static class MenuCompositionScenario
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint process);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
        private static Bar inputBar;
        private static string lastInputReason;
        private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static object Read(object value, string name) => value?.GetType().GetProperty(name, Private | BindingFlags.Public)?.GetValue(value);
        private static object CurrentDocument => typeof(Settings).Assembly.GetType("CairoDesktop.Common.MenuConfigurationState")
            .GetProperty("Current", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        private static bool Deferred(DesktopConfigurationService service) =>
            Read(typeof(DesktopConfigurationService).GetField("status", Private).GetValue(service), "Deferred") is true;
        private static string DocumentIdentity(object document)
        {
            var values = new List<string>();
            void Fields(object item, params string[] names)
            { foreach (string name in names) { string text = Read(item, name)?.ToString() ?? ""; values.Add(text.Length + ":" + text); } }
            IEnumerable<object> Items(object value, string name) => ((IEnumerable)Read(value, name)).Cast<object>();
            foreach (var menu in Items(document, "Menus"))
            {
                values.Add("menu"); Fields(menu, "Id", "Source"); Fields(Read(menu, "Caption"), "Text", "ResourceKey");
                foreach (var item in Items(menu, "Items")) { values.Add("item"); Fields(item, "Kind", "Target"); }
            }
            var sources = Read(document, "Sources");
            foreach (var folder in Items(sources, "Folders")) { values.Add("folder"); Fields(folder, "Id", "Path", "Label"); }
            foreach (var collection in Items(sources, "Collections"))
            { values.Add("collection"); Fields(collection, "Id", "Label"); values.AddRange(Items(collection, "Applications").Cast<string>()); }
            foreach (var bookmark in Items(sources, "Bookmarks")) { values.Add("bookmark"); Fields(bookmark, "Id", "Label", "Folder"); }
            // Private authored paths/identities are compared only in memory;
            // bounded reports receive a digest and booleans, never these values.
            return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\0", values))));
        }
        private static bool SameAliases(AppNameAliases expected)
        {
            var current = ApplicationAliases.Current;
            return expected.Aumids.Count == current.Aumids.Count && expected.Executables.Count == current.Executables.Count &&
                expected.Aumids.All(pair => current.Aumids.TryGetValue(pair.Key, out string value) && value == pair.Value) &&
                expected.Executables.All(pair => current.Executables.TryGetValue(pair.Key, out string value) && value == pair.Value);
        }
        private static object SafeDiagnostic(ConfigurationDiagnostic value)
        {
            if (value == null) return null;
            string file = new[] { "desktop.toml", "aliases.toml", "menus.toml", "keybindings.toml", "rules.toml" }.Contains(value.File) ? value.File : "<config>";
            string code = value.Code is { Length: > 0 and <= 96 } && value.Code.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-') ? value.Code : "unknown";
            return new { file, code, value.Line, value.Column };
        }
        private static string Text(MenuItem item) => item.Header is TextBlock block ? block.Text : item.Header?.ToString();
        private static MenuItem[] Rows(MenuItem item) => item.Items.OfType<MenuItem>().ToArray();
        private static object Call(object owner, string method, params object[] args) => owner.GetType().GetMethod(method, Private).Invoke(owner, args);
        private static Menu Composed(Bar bar) => (Menu)bar.FindName("ComposedMenu");
        internal static Popup Popup(MenuItem root)
        {
            root.ApplyTemplate();
            return (Popup)root.Template.FindName("SubMenuPopup", root) ?? throw new InvalidOperationException("Missing production popup");
        }
        private static void CloseAll(Menu menu)
        { foreach (var root in menu.Items.OfType<MenuItem>()) root.IsSubmenuOpen = false; }
        private static async Task Until(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!ready()) { if (DateTime.UtcNow >= deadline) throw new TimeoutException("Menu observation deadline"); await Task.Delay(20); }
        }
        private static void OwnInput(FrameworkElement target)
        {
            SetForegroundWindow(inputBar.Handle);
            string reason = lastInputReason = InputReadiness(target);
            if (reason != null) throw new InvalidOperationException("Owned menu input: " + reason);
        }
        private static string InputReadiness(FrameworkElement target, bool pointer = false)
            => InputReadiness(inputBar, target, pointer);
        internal static string InputReadiness(Window owner, FrameworkElement target, bool pointer = false)
        {
            if (GetForegroundWindow() != new WindowInteropHelper(owner).Handle || !target.IsVisible || PresentationSource.FromVisual(target) is not HwndSource source)
                return "foreground-or-presentation";
            GetWindowThreadProcessId(source.Handle, out uint process);
            if (process != Environment.ProcessId) return "foreign-provider";
            if (!HostedDesktopNative.WindowUnoccluded(source.Handle)) return "occluded-provider";
            var point = target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
            if (WindowFromPoint(new NativePoint { X = (int)point.X, Y = (int)point.Y }) != source.Handle) return "target-hit-mismatch";
            if (pointer)
            {
                if (!GetCursorPos(out var cursor)) return "pointer-unavailable";
                var top = target.PointToScreen(new Point()); var bottom = target.PointToScreen(new Point(target.ActualWidth, target.ActualHeight));
                if (cursor.X < top.X || cursor.Y < top.Y || cursor.X >= bottom.X || cursor.Y >= bottom.Y) return "pointer-outside-target";
                if (WindowFromPoint(cursor) != source.Handle) return "pointer-hit-mismatch";
            }
            return null;
        }
        private static DragEventArgs Drag(IDataObject data, DragDropKeyStates keys, MenuItem target, RoutedEvent routed)
        {
            var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { data, keys, DragDropEffects.Link, target, new Point() }, null);
            args.RoutedEvent = routed; return args;
        }
        private static async Task NativeKey(FrameworkElement target, byte key)
        {
            OwnInput(target);
            if (!target.Focus() || !target.IsKeyboardFocused) throw new InvalidOperationException("Native key target focus");
            keybd_event(key, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 2, UIntPtr.Zero);
            await target.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        private static async Task NativeClick(FrameworkElement target)
        {
            OwnInput(target);
            var point = target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
            if (!target.IsVisible || !SetCursorPos((int)point.X, (int)point.Y)) throw new InvalidOperationException("Native mouse target");
            mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
            await target.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        private static bool VisibleFocusCue(MenuItem item)
        {
            item.ApplyTemplate();
            return item.Template.FindName("KeyboardFocusCue", item) is Rectangle cue &&
                cue.IsVisible && cue.Visibility == Visibility.Visible && !cue.Focusable && !cue.IsHitTestVisible &&
                cue.ActualWidth > 0 && cue.ActualHeight > 0 && cue.Opacity > 0 &&
                cue.StrokeThickness >= 1 && cue.Stroke?.Opacity > 0 &&
                ReferenceEquals(cue.Stroke, item.Foreground) &&
                (cue.Stroke is not SolidColorBrush solid || solid.Color.A > 0);
        }
        private static Rect RowBounds(MenuItem item) => new(item.PointToScreen(new Point()), item.RenderSize);
        private static bool SameBounds(Rect first, Rect second) => Math.Abs(first.X - second.X) < 0.01 &&
            Math.Abs(first.Y - second.Y) < 0.01 && Math.Abs(first.Width - second.Width) < 0.01 && Math.Abs(first.Height - second.Height) < 0.01;
        internal static async Task<List<ProgramsRecoveryScenario.UiaValue>> Uia(Window bar, params MenuItem[] roots)
        {
            var handles = new List<IntPtr> { new WindowInteropHelper(bar).Handle };
            foreach (var root in roots.Where(root => root.IsSubmenuOpen))
            {
                var popup = Popup(root);
                if (popup.Child is not FrameworkElement { IsLoaded: true } child || PresentationSource.FromVisual(child) is not HwndSource source)
                    throw new InvalidOperationException("Unloaded production popup provider");
                handles.Add(source.Handle);
            }
            return await Task.Run(() =>
            {
                var result = new Dictionary<string, ProgramsRecoveryScenario.UiaValue>();
                foreach (var handle in handles.Distinct())
                {
                    var root = AutomationElement.FromHandle(handle);
                    foreach (AutomationElement element in root.FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition))
                    {
                        var current = element.Current;
                        if (current.ProcessId != Environment.ProcessId) throw new InvalidOperationException("Foreign menu UIA provider");
                        result[string.Join(".", element.GetRuntimeId())] = new(current.Name, current.HelpText, current.AutomationId,
                            current.ControlType.ProgrammaticName, current.IsEnabled, current.IsOffscreen, current.HasKeyboardFocus);
                    }
                }
                return result.Values.ToList();
            }).WaitAsync(TimeSpan.FromSeconds(15));
        }
        internal static async Task<List<ProgramsRecoveryScenario.UiaValue>> UiaScoped(MenuItem owner, string automationId)
        {
            var popup = Popup(owner);
            if (!owner.IsSubmenuOpen || !popup.IsOpen || popup.Child is not FrameworkElement { IsLoaded: true } child ||
                PresentationSource.FromVisual(child) is not HwndSource source)
                throw new InvalidOperationException("Unloaded scoped production popup provider");
            return await Task.Run(() =>
            {
                var result = new List<ProgramsRecoveryScenario.UiaValue>();
                var root = AutomationElement.FromHandle(source.Handle);
                var scope = root.FindFirst(TreeScope.Subtree, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
                if (scope == null) return result; // The bounded caller waits for this actual provider.
                foreach (AutomationElement element in scope.FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition))
                {
                    var current = element.Current;
                    if (current.ProcessId != Environment.ProcessId) throw new InvalidOperationException("Foreign scoped menu UIA provider");
                    result.Add(new(current.Name, current.HelpText, current.AutomationId, current.ControlType.ProgrammaticName,
                        current.IsEnabled, current.IsOffscreen, current.HasKeyboardFocus));
                }
                return result;
            }).WaitAsync(TimeSpan.FromSeconds(15));
        }
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            string scratch = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "MenuComposition-" + Guid.NewGuid().ToString("N"));
            string config = Path.Combine(scratch, "config"), browse = Path.Combine(scratch, "Workspace");
            var profile = ApplicationIdentity.Profile;
            if (Directory.Exists(profile.LocalDirectory) || Directory.Exists(profile.RoamingDirectory)) throw new InvalidOperationException("Fresh menu profile required");
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "MenuComposition", ["process"] = Environment.ProcessId };
            var checks = new List<string>(); var captures = new List<object>();
            Func<object> describeState = () => null;
            void Require(bool value, string id)
            {
                checks.Add(id);
                if (!value) { report["failedCheck"] = id; report["failureState"] = describeState(); throw new InvalidOperationException(id); }
            }
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var facade = new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher);
            var host = new Host();
            ShellManagerService shell = null; WindowManager manager = null; MenuBarWindowService menuService = null;
            DesktopConfigurationService coordinator = null; MenuConfigurationIntegration integration = null; CommandService commands = null; AppGrabberService stored = null;
            bool ownsProfile = false; string stage = "setup"; GetCursorPos(out var cursor);
            try
            {
                Directory.CreateDirectory(config); Directory.CreateDirectory(Path.Combine(browse, "制作"));
                profile.EnsureDirectories(); ownsProfile = true;
                File.WriteAllText(profile.StacksFile, "<ArrayOfString />"); File.WriteAllText(profile.SettingsFile, "{\"ShowTaskbarLabels\":true}");
                const string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'/><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'><Application AllowRunAsAdmin='False'><Name>Budget-private-2026.xlsx</Name><Path>C:\\Synthetic\\Code.exe</Path><Target>C:\\Synthetic\\Code.exe</Target></Application></Category></CategoryList>";
                File.WriteAllText(profile.AppGrabberFile, xml); File.WriteAllText(profile.AppGrabberFile + ".bak", xml);
                var profiles = new[] { profile.SettingsFile, profile.StacksFile, profile.AppGrabberFile, profile.AppGrabberFile + ".bak" };
                var hashes = profiles.Select(path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))).ToArray();
                Dictionary<string, string> ProfileTree() => new[] { profile.LocalDirectory, profile.RoamingDirectory }
                    .SelectMany((root, index) => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                        .Select(path => (Key: index + ":" + Path.GetRelativePath(root, path), Hash: Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))))
                    .ToDictionary(file => file.Key, file => file.Hash, StringComparer.Ordinal);
                var profileTree = ProfileTree();
                var settings = new Settings { Language = "en_US", DefaultProgramsCategory = "制作", EnableSysTray = false, EnableDesktop = false,
                    EnableTaskbar = false, EnableMenuBarShadow = false, EnableMenuBarBlur = false, EnableDynamicDesktop = false,
                    ShowStacksRemovableDrives = false, EnableTaskbarThumbnails = false, EnableCairoMenuHotKey = false, EnableWinKey = false, DesktopDirectory = scratch };
                SyntheticSettings.Publish(settings);
                stored = new AppGrabberService(profile.AppGrabberFile);
                var catalog = DispatchProxy.Create<IAppGrabber, Catalog>(); var proxy = (Catalog)(object)catalog; proxy.Stored = stored;
                proxy.SearchApps = stored.CategoryList.Where(category => category.Type != AppCategoryType.All).SelectMany(category => category).ToList();
                var original = stored.CategoryList.Where(category => category.Type != AppCategoryType.All).SelectMany(category => category).Single();
                string appId = "catalog." + Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(original.Target))).ToLowerInvariant();
                var targets = new Targets(appId, original);
                var about = new Command("AboutCairo", "About Plan-B Windows");
                var unavailable = new Command("SyntheticUnavailable", "Unavailable action"); unavailable.Metadata.Available = false;
                var browser = new Command("OpenLocationInWindow", "Open folder") { Run = args =>
                { Require(args.Length == 1 && args[0].name == "Path" && string.Equals((string)args[0].value, browse, StringComparison.Ordinal), "exact-pinned-folder-browser-dispatch"); return true; } };
                var registered = new List<ICairoCommand> { about, unavailable, browser };
                foreach (string id in new[] { "CheckForUpdates", "OpenAppGrabber", "OpenCairoSettings", "OpenControlPanel", "ShowRunDialog", "StartTaskManager", "ExitCairo", "Sleep", "Hibernate", "Restart", "ShutDown", "Lock", "LogOff" }) registered.Add(new Command(id, id));
                host.Values[typeof(IEnumerable<ICairoCommand>)] = registered;
                commands = new(NullLogger<CommandService>.Instance, host); commands.Start();
                var actions = new ConfigurableActionService(commands, targets, new[]
                {
                    new ConfigurableCommandBinding(typeof(Command), new("shell.about", ActionScope.Shell, false, [])),
                    new ConfigurableCommandBinding(typeof(Command), new("SyntheticUnavailable", ActionScope.Shell, false, []))
                });
                host.Values[typeof(IConfigurableActionService)] = actions; host.Values[typeof(IConfigurableActionTargets)] = targets;
                var extension = new Extension("Extension One"); facade.CairoMenu.Add(extension); var placeExtension = new Extension("Workspace extension"); facade.Places.Add(placeExtension);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                shell = new(settings); manager = new(facade, NullLogger<WindowManager>.Instance, shell);
                coordinator = new(settings, manager, config); integration = new(commands, catalog, actions, targets, coordinator);
                host.Values[typeof(MenuConfigurationIntegration)] = integration;
                coordinator.StartAsync(CancellationToken.None).GetAwaiter().GetResult(); integration.CompleteStartup();
                menuService = new(facade, host, new AppBarEventService(), shell, manager, catalog, new SettingsUpdateScenario.CountingUpdater(), null, commands, settings);
                menuService.Register(); manager.InitialSetup();
                var bar = (Bar)menuService.Windows.Single(); inputBar = bar; var menu = Composed(bar); int process = Environment.ProcessId;
                string expectedDocument = null; Func<bool> expectedState = null; object hoverProbe = null;
                Func<object> nestedState = () => null;
                describeState = () => new
                {
                    diagnostic = SafeDiagnostic(coordinator.Diagnostic), deferred = Deferred(coordinator),
                    applying = Read(settings.Configuration, "IsApplying"), pendingStartup = Read(settings.Configuration, "PendingStartupCandidate") != null,
                    roots = menu.Items.Count, openRoots = menu.Items.OfType<MenuItem>().Count(item => item.IsSubmenuOpen),
                    currentDocument = DocumentIdentity(CurrentDocument), expectedDocument,
                    expectedStateMatches = expectedState?.Invoke(), hoverProbe, nested = nestedState(), lastInputReason
                };
                Require(!shell.ShellManager.Tasks.GroupedWindows.Cast<object>().Any(), "no-native-task-ingestion");
                app.Dispatcher.InvokeAsync(async () =>
                {
                    object ReadCandidate() => typeof(Settings).Assembly.GetType("CairoDesktop.Common.DesktopConfigurationCompiler")
                        .GetMethod("Read", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { config, settings.Configuration });
                    async Task Converge(object candidate)
                    {
                        Require(Read(candidate, "Success") is true, "expected-whole-menu-set-compiles");
                        expectedDocument = DocumentIdentity(Read(candidate, "Menus"));
                        var aliases = (AppNameAliases)Read(candidate, "Aliases");
                        // Snapshot records contain copied read-only hotkey
                        // arrays. Compare structural serialization in memory;
                        // reference equality cannot establish convergence.
                        string snapshot = JsonSerializer.Serialize(Read(candidate, "Snapshot"));
                        expectedState = () => DocumentIdentity(CurrentDocument) == expectedDocument && SameAliases(aliases) && JsonSerializer.Serialize(settings.Configuration.Snapshot) == snapshot;
                        // Reload tasks identify one lease, which filesystem or
                        // periodic notifications may supersede. Observe actual
                        // atomic state AND its queued current diagnostic instead.
                        await Until(() => coordinator.Diagnostic == null && !Deferred(coordinator) && Read(settings.Configuration, "IsApplying") is false && expectedState());
                        await bar.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                        Require(coordinator.Diagnostic == null && !Deferred(coordinator) && expectedState(), "valid-whole-menu-set");
                    }
                    async Task Save(string text)
                    {
                        CloseAll(menu); await ComponentScenario.Present(bar);
                        File.WriteAllText(Path.Combine(config, "menus.toml"), text);
                        var candidate = ReadCandidate(); _ = coordinator.ReloadAsync(); await Converge(candidate);
                    }
                    async Task Capture(string prefix, MenuItem root)
                    {
                        await ComponentScenario.Present(bar);
                        var popup = Popup(root);
                        Require(PresentationSource.FromVisual(popup.Child) is HwndSource source && HostedDesktopNative.WindowUnoccluded(source.Handle), prefix + "-unobstructed-popup");
                        var uia = await Uia(bar, root);
                        Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(value => value.Name + " " + value.Help)).Count == 0, prefix + "-safe-uia");
                        Require(AppNamePrivacyFixtures.FindLeaks(Rows(root).Select(Text)).Count == 0, prefix + "-safe-wpf");
                        string scale = options["resolution"] == "1366x768" ? "Low" : "High";
                        File.WriteAllText(Path.Combine(output, prefix + "-" + scale + ".uia.json"), JsonSerializer.Serialize(uia));
                        captures.Add(ProgramsRecoveryScenario.Capture(bar, (FrameworkElement)Popup(root).Child, output, prefix + "-" + scale + ".png", options));
                    }
                    try
                    {
                        stage = "default-compatibility"; await ComponentScenario.Present(bar);
                        CatalogApplicationNames.Prepare([original]); await Until(() => original.DisplayName == "Code");
                        SetForegroundWindow(bar.Handle);
                        Require(menu.Items.Count == 3 && ReferenceEquals(menu.Items[0], bar.FindName("CairoMenu")), "default-real-three-roots");
                        var cairo = (MenuItem)menu.Items[0]; cairo.IsSubmenuOpen = true; await ComponentScenario.Present(bar);
                        var defaultRows = Rows(cairo); int extIndex = Array.FindIndex(defaultRows, row => Text(row) == extension.Header);
                        Require(extIndex > 0 && Text(defaultRows[extIndex - 1]) == "OpenControlPanel" && Text(defaultRows[extIndex + 1]) == "ShowRunDialog", "extension-order-with-missing-windows-settings");
                        await Capture("menu-default", cairo); await NativeClick(defaultRows[extIndex]); await Until(() => extension.Calls == 1);
                        Require(extension.Calls == 1, "extension-native-mouse-once");
                        stage = "legacy-places"; CloseAll(menu); var places = (MenuItem)bar.FindName("PlacesMenu"); places.IsSubmenuOpen = true; await ComponentScenario.Present(bar);
                        Require(Rows(places).Length >= 4 && Text(Rows(places)[^1]) == placeExtension.Header, "complete-legacy-places-and-extension");
                        var retainedPlace = Rows(places)[^1]; await Capture("menu-places", places);
                        stage = "custom-generation";
                        string basic = "schema=1\n[[menu]]\nid='tools'\nlabel='制作_Tools'\nitems=['command:shell.about','command:shell.about','separator','command:SyntheticUnavailable','submenu:more','extensions','app:" + appId + "']\n[[menu]]\nid='more'\nlabel='More actions'\nitems=['command:shell.about','submenu:nested-programs']\n[[menu]]\nid='nested-programs'\nlabel='Nested Programs'\nsource='programs'\n[[menu]]\nid='programs'\nsource='programs'\n[[menu]]\nid='places'\nsource='places'\n[[menu]]\nid='browse'\nlabel='Workspace'\nsource='folder:work'\n[[menu]]\nid='recent'\nsource='recent'\n[[folder]]\nid='work'\nlabel='Workspace'\npath='" + browse + "'\n";
                        CloseAll(menu); await ComponentScenario.Present(bar);
                        File.WriteAllText(Path.Combine(config, "desktop.toml"), "schema=1\ntaskbar.labels=false");
                        File.WriteAllText(Path.Combine(config, "aliases.toml"), "schema=1\n[aliases.exe]\n'Code.exe'='Editor'");
                        File.WriteAllText(Path.Combine(config, "menus.toml"), basic);
                        var compiler = typeof(Settings).Assembly.GetType("CairoDesktop.Common.DesktopConfigurationCompiler");
                        var startupCandidate = compiler.GetMethod("Read", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { config, settings.Configuration });
                        Require((bool)startupCandidate.GetType().GetProperty("Success", Private).GetValue(startupCandidate), "whole-startup-candidate-static-validation");
                        typeof(SettingsConfiguration).GetProperty("PendingStartupCandidate", Private).SetValue(settings.Configuration, startupCandidate);
                        _ = coordinator.ReloadAsync(); await Until(() => Deferred(coordinator));
                        Require(settings.ShowTaskbarLabels && original.DisplayName == "Code" && ReferenceEquals(menu.Items[0], cairo), "pumped-watcher-cannot-publish-pending-startup");
                        targets.Admitted = false; integration.CompleteStartup();
                        await Until(() => coordinator.Diagnostic?.File == "menus.toml" && !Deferred(coordinator));
                        Require(coordinator.Diagnostic?.File == "menus.toml" && settings.ShowTaskbarLabels && original.DisplayName == "Code" && ReferenceEquals(menu.Items[0], cairo), "late-binding-rejection-keeps-settings-aliases-and-menu");
                        targets.Admitted = true; await Save(basic);
                        await Until(() => original.DisplayName == "Editor"); Require(!settings.ShowTaskbarLabels, "repaired-whole-generation-applies-coherently");
                        File.Delete(Path.Combine(config, "desktop.toml")); File.Delete(Path.Combine(config, "aliases.toml"));
                        var removed = ReadCandidate(); _ = coordinator.ReloadAsync(); await Converge(removed);
                        await Until(() => original.DisplayName == "Code"); Require(settings.ShowTaskbarLabels, "whole-generation-removal-restores-lower-layers");
                        retainedPlace.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, retainedPlace)); Require(placeExtension.Calls == 0, "retired-places-handler-revoked");
                        var tools = (MenuItem)menu.Items[0]; Require(Text(tools) == "制作_Tools", "literal-localized-root-caption");
                        Require(about.Metadata.Subscribers == 1, "repeated-action-one-subscription");
                        tools.IsSubmenuOpen = true; await ComponentScenario.Present(bar); var rows = Rows(tools);
                        Require(rows.Count(row => Text(row) == about.Metadata.Label) == 2, "two-real-repeated-action-controls");
                        Require(rows.Any(row => Text(row) == unavailable.Metadata.Label && !row.IsEnabled), "unavailable-configured-action-visible-disabled");
                        stage = "negative-privacy-control";
                        var safeHeader = rows[0].Header; rows[0].Header = AppNamePrivacyFixtures.Canaries[0].UnsafeProjection;
                        AutomationProperties.SetName(rows[0], AppNamePrivacyFixtures.Canaries[0].UnsafeProjection); await ComponentScenario.Present(bar);
                        Require(AppNamePrivacyFixtures.FindLeaks(Rows(tools).Select(Text)).Count > 0, "menu-wpf-negative-control");
                        Require(AppNamePrivacyFixtures.FindLeaks((await Uia(bar, tools)).Select(value => value.Name)).Count > 0, "menu-uia-negative-control");
                        rows[0].Header = safeHeader; AutomationProperties.SetName(rows[0], about.Metadata.Label);
                        stage = "native-keyboard-and-availability";
                        int before = about.Calls; await NativeKey(rows[0], 13); await Until(() => about.Calls == before + 1);
                        Require(about.Calls == before + 1 && !tools.IsSubmenuOpen, "native-enter-dismisses-and-dispatches-once");
                        tools.IsSubmenuOpen = true; await ComponentScenario.Present(bar); rows = Rows(tools);
                        about.Metadata.Set("About the desktop", false); Require(Rows(tools).Count(row => Text(row) == "About the desktop" && !row.IsEnabled) == 2, "all-repeated-occurrences-refresh");
                        about.Metadata.Set("About Plan-B Windows", true); Require(Rows(tools).Where(row => Text(row) == about.Metadata.Label).All(row => row.IsEnabled), "availability-restored");
                        var more = Rows(tools).Single(row => Text(row) == "More actions"); more.IsSubmenuOpen = true; await ComponentScenario.Present(bar);
                        var nestedPrograms = Rows(more).Single(row => Text(row) == "Nested Programs"); nestedPrograms.IsSubmenuOpen = true; await ComponentScenario.Present(bar);
                        Require(Rows(nestedPrograms)[0].Header is ProgramsMenu, "nested-programs-keeps-real-search-and-drag-control");
                        var nestedRow = Rows(more)[0]; var nestedPopup = Popup(nestedPrograms);
                        bool NestedPresented() => nestedPopup.Child is Visual child && PresentationSource.FromVisual(child) is HwndSource;
                        nestedState = () => new
                        {
                            toolsOpen = tools.IsSubmenuOpen, moreOpen = more.IsSubmenuOpen, programsOpen = nestedPrograms.IsSubmenuOpen,
                            popupOpen = nestedPopup.IsOpen, popupPresented = NestedPresented(),
                            rowFocused = nestedRow.IsKeyboardFocused, headerFocused = nestedPrograms.IsKeyboardFocused, parentFocused = more.IsKeyboardFocused,
                            rowCue = VisibleFocusCue(nestedRow), headerCue = VisibleFocusCue(nestedPrograms),
                            visibleCues = Rows(more).Count(VisibleFocusCue), parentMouseOver = more.IsMouseOver,
                            pointerReadiness = InputReadiness(more, true)
                        };
                        // The earlier extension click leaves the cursor at an
                        // unrelated row coordinate. Park on the owned parent
                        // header before measuring keyboard-only traversal.
                        stage = "nested-pointer-owned-target"; OwnInput(more);
                        var nestedPark = more.PointToScreen(new Point(more.ActualWidth / 2, more.ActualHeight / 2));
                        Require(SetCursorPos((int)nestedPark.X, (int)nestedPark.Y), "nested-parent-pointer-position");
                        stage = "nested-pointer-ready"; await Until(() => InputReadiness(more, true) == null && more.IsMouseOver);
                        await ComponentScenario.Present(bar);
                        Require(InputReadiness(more, true) == null && more.IsMouseOver, "nested-parent-owned-pointer");
                        // IsSubmenuOpen changes before the Fade popup finishes
                        // closing. Await its actual Closed event so deferred
                        // popup focus cannot race the next native key.
                        stage = "nested-popup-close";
                        var nestedClosed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        EventHandler closed = (_, _) => nestedClosed.TrySetResult(true);
                        nestedPopup.Closed += closed;
                        try
                        {
                            nestedPrograms.IsSubmenuOpen = false;
                            if (NestedPresented()) await nestedClosed.Task.WaitAsync(TimeSpan.FromSeconds(15));
                            await Until(() => !nestedPopup.IsOpen && !NestedPresented());
                        }
                        finally { nestedPopup.Closed -= closed; }
                        await ComponentScenario.Present(bar);
                        Require(!nestedPopup.IsOpen && !NestedPresented() && InputReadiness(more, true) == null, "nested-popup-closed-before-native-traversal");
                        stage = "nested-native-down";
                        await NativeKey(nestedRow, 40); await Until(() => nestedPrograms.IsKeyboardFocused);
                        await ComponentScenario.Present(bar);
                        Require(nestedPrograms.IsKeyboardFocused && VisibleFocusCue(nestedPrograms) && !VisibleFocusCue(nestedRow) && Rows(more).Count(VisibleFocusCue) == 1, "nested-header-native-down-visible-focus-cue");
                        stage = "nested-native-up";
                        await NativeKey(nestedPrograms, 38); await Until(() => nestedRow.IsKeyboardFocused);
                        await ComponentScenario.Present(bar);
                        Require(nestedRow.IsKeyboardFocused && VisibleFocusCue(nestedRow) && !VisibleFocusCue(nestedPrograms) && Rows(more).Count(VisibleFocusCue) == 1, "nested-row-native-up-visible-focus-cue");
                        stage = "nested-native-enter";
                        before = about.Calls; await NativeKey(nestedRow, 13); await Until(() => about.Calls == before + 1); Require(about.Calls == before + 1, "nested-native-enter-once");
                        stage = "focus-hover-open"; tools.IsSubmenuOpen = true;
                        MenuItem[] focusRows = null; MenuItem hovered = null;
                        bool FindHover(bool owned, bool pointer = false)
                        {
                            var current = Rows(tools); var matches = current.Where(row => Text(row) == "Code").Take(2).ToArray();
                            var candidate = matches.Length == 1 ? matches[0] : null;
                            bool presented = candidate is { IsEnabled: true, IsLoaded: true, IsVisible: true, IsMeasureValid: true, IsArrangeValid: true } && candidate.ActualWidth > 0 && candidate.ActualHeight > 0;
                            string reason = !tools.IsSubmenuOpen ? "root-closed" : !presented ? "row-not-ready" : owned ? InputReadiness(candidate, pointer) : null;
                            hoverProbe = new { rows = current.Length, matches = matches.Length, enabled = candidate?.IsEnabled, presented, owned, pointer, reason };
                            if (reason != null) return false;
                            focusRows = current; hovered = candidate; return true;
                        }
                        stage = "focus-hover-populated-row-wait"; await Until(() => FindHover(false));
                        stage = "focus-hover-presentation"; await ComponentScenario.Present(bar);
                        // Application controls are replaced on each opening.
                        // Re-read after presentation and each preflight poll;
                        // retain only the currently populated, enabled row.
                        stage = "focus-hover-owned-target-wait"; SetForegroundWindow(inputBar.Handle);
                        await Until(() => FindHover(true));
                        stage = "focus-hover-own-input"; OwnInput(hovered);
                        var hoverPoint = hovered.PointToScreen(new Point(hovered.ActualWidth / 2, hovered.ActualHeight / 2));
                        stage = "focus-hover-position";
                        Require(SetCursorPos((int)hoverPoint.X, (int)hoverPoint.Y), "independent-hover-position");
                        stage = "focus-hover-owned-pointer-wait"; await Until(() => FindHover(true, true) && hovered.IsMouseOver);
                        stage = "focus-hover-pointer-presentation"; await ComponentScenario.Present(bar);
                        stage = "focus-hover-current-pointer-check";
                        Require(FindHover(true, true) && hovered.IsMouseOver, "current-populated-owned-hover-pointer");
                        var focused = focusRows[0]; var nextFocus = focusRows[1];
                        var beforeFocusBounds = focusRows.Select(RowBounds).ToArray();
                        stage = "focus-native-down";
                        await NativeKey(focused, 40); await Until(() => nextFocus.IsKeyboardFocused); await ComponentScenario.Present(bar);
                        Require(VisibleFocusCue(nextFocus) && !VisibleFocusCue(focused) && hovered.IsMouseOver && !VisibleFocusCue(hovered), "native-down-visible-focus-under-independent-hover");
                        stage = "focus-native-up";
                        await NativeKey(nextFocus, 38); await Until(() => focused.IsKeyboardFocused); await ComponentScenario.Present(bar);
                        Require(VisibleFocusCue(focused) && !VisibleFocusCue(nextFocus) && hovered.IsMouseOver && !VisibleFocusCue(hovered), "native-up-visible-focus-under-independent-hover");
                        stage = "focus-geometry-and-capture";
                        Require(beforeFocusBounds.Zip(focusRows.Select(RowBounds), SameBounds).All(same => same), "focus-cue-keeps-row-geometry");
                        Require(hovered.Template.FindName("Border", hovered) is Border hoverBorder && ReferenceEquals(hoverBorder.Background, hovered.TryFindResource("MenuItemHoverGradient")), "independent-hover-retains-theme-background");
                        Require(focused.IsKeyboardFocused, "actual-menu-focus");
                        Require((await Uia(bar, tools)).Any(value => value.Name == about.Metadata.Label && value.Focused && !value.Offscreen), "real-focused-menu-peer");
                        await Capture("menu-composition", tools);
                        stage = "safe-popup-reload";
                        more = Rows(tools).Single(row => Text(row) == "More actions"); more.IsSubmenuOpen = true; await ComponentScenario.Present(bar);
                        Require(tools.IsSubmenuOpen && more.IsSubmenuOpen, "nested-popup-open-before-reload");
                        string revised = basic.Replace("label='制作_Tools'", "label='制作_Updated'");
                        File.WriteAllText(Path.Combine(config, "menus.toml"), revised); var revisedCandidate = ReadCandidate(); _ = coordinator.ReloadAsync();
                        await Until(() => Deferred(coordinator));
                        // The publisher has now reached Ready and is waiting;
                        // keep both real popups open across two 100ms retries.
                        await Task.Delay(220);
                        Require(ReferenceEquals(menu.Items[0], tools) && tools.IsSubmenuOpen && more.IsSubmenuOpen && Deferred(coordinator), "open-popup-defers-generation");
                        CloseAll(menu); await Converge(revisedCandidate); await Until(() => Text((MenuItem)menu.Items[0]) == "制作_Updated");
                        Require(about.Metadata.Subscribers == 1 && !ReferenceEquals(menu.Items[0], tools), "replacement-releases-old-handler");
                        before = about.Calls; focused.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, focused)); Require(about.Calls == before, "retained-old-command-revoked");
                        stage = "folder-native-input"; var folder = menu.Items.OfType<MenuItem>().Single(root => Text(root) == "Workspace");
                        folder.IsSubmenuOpen = true; await Until(() => Rows(folder).Length > 1 && Rows(folder)[0].IsEnabled); await ComponentScenario.Present(bar);
                        before = browser.Calls; await NativeKey(Rows(folder)[0], 13); await Until(() => browser.Calls == before + 1);
                        Require(browser.Calls == before + 1 && !folder.IsSubmenuOpen, "async-folder-native-enter-after-popup-dismissal-once");
                        folder.IsSubmenuOpen = true; await Until(() => Rows(folder).Length > 1 && Rows(folder)[0].IsEnabled); await ComponentScenario.Present(bar);
                        await NativeClick(Rows(folder)[0]); await Until(() => browser.Calls == before + 2); Require(browser.Calls == before + 2, "async-folder-native-mouse-once");
                        stage = "programs-search-and-drag"; CloseAll(menu); await ComponentScenario.Present(bar);
                        var currentMore = Rows((MenuItem)menu.Items[0]).Single(row => Text(row) == "More actions");
                        var currentNestedPrograms = Rows(currentMore).Single(row => Text(row) == "Nested Programs");
                        var currentPrograms = menu.Items.OfType<MenuItem>().Single(root => Text(root) == "Programs");
                        settings.EnableProgramsMenu = false;
                        Require(currentNestedPrograms.Visibility == Visibility.Collapsed && currentPrograms.Visibility == Visibility.Collapsed, "nested-and-root-programs-visibility-toggle-together");
                        settings.EnableProgramsMenu = true;
                        Require(currentNestedPrograms.Visibility == Visibility.Visible && currentPrograms.Visibility == Visibility.Visible, "nested-and-root-programs-visibility-restored");
                        Require((bool)Call(bar, "ToggleProgramsMenu"), "custom-programs-hotkey-target"); await ComponentScenario.Present(bar);
                        var programsRoot = menu.Items.OfType<MenuItem>().Single(root => Text(root) == "Programs");
                        var programs = (ProgramsMenu)Rows(programsRoot)[0].Header;
                        Require(ReferenceEquals(((TabControl)programs.FindName("categorizedProgramsList")).ItemsSource, stored.CategoryList), "programs-real-imported-source");
                        var search = (TextBox)programs.FindName("txtProgramsSearch"); search.Text = "Code"; await ComponentScenario.Present(bar);
                        await Until(() => ((ItemsControl)programs.FindName("searchResultsList")).Items.Count > 0);
                        await Capture("menu-programs", programsRoot); before = proxy.Launches;
                        await NativeKey(search, 13); await Until(() => proxy.Launches == before + 1); Require(ReferenceEquals(proxy.Launched, original), "programs-search-original-action-once");
                        var drag = Drag(new DataObject(typeof(ApplicationInfo), original), DragDropKeyStates.LeftMouseButton, programsRoot, DragDrop.DragOverEvent);
                        programsRoot.RaiseEvent(drag); Require(drag.Handled && drag.Effects == DragDropEffects.Link, "programs-original-drag-contract");
                        var drop = Drag(new DataObject(typeof(ApplicationInfo), original), DragDropKeyStates.None, programsRoot, DragDrop.DropEvent);
                        programsRoot.RaiseEvent(drop); Require(proxy.Adds == 1 && proxy.Added == original.Path, "programs-drop-original-path-no-storage-copy");
                        stage = "invalid-generation-and-omitted-root";
                        await Save(revised); var stable = menu.Items[0];
                        File.WriteAllText(Path.Combine(config, "menus.toml"), revised.Replace("command:shell.about", "command:internal-only"));
                        _ = coordinator.ReloadAsync(); await Until(() => coordinator.Diagnostic?.File == "menus.toml" && !Deferred(coordinator));
                        Require(ReferenceEquals(menu.Items[0], stable), "invalid-config-retains-known-good-controls");
                        await Save("schema=1\n[[menu]]\nid='only'\nlabel='Only actions'\nitems=['command:shell.about']");
                        Require(!(bool)Call(bar, "ToggleProgramsMenu"), "omitted-programs-hotkey-does-not-open-detached-root");
                        var stalePrograms = programs; int launchedBefore = proxy.Launches;
                        Call(stalePrograms, "LaunchFromMenu", original); Require(proxy.Launches == launchedBefore, "retired-programs-launch-revoked");
                        stage = "bar-recreation"; settings.EnableMenuBar = false; await Until(() => menuService.Windows.Count == 0);
                        Require(about.Metadata.Subscribers == 0, "closed-bar-no-command-subscriptions");
                        settings.EnableMenuBar = true; await Until(() => menuService.Windows.Count == 1);
                        bar = (Bar)menuService.Windows.Single(); inputBar = bar; menu = Composed(bar); await ComponentScenario.Present(bar);
                        Require(about.Metadata.Subscribers == 1 && Text((MenuItem)menu.Items[0]) == "Only actions", "recreated-bar-current-generation-one-handler");
                        Require((bool)Call(bar, "ToggleCairoMenu"), "main-hotkey-targets-current-root"); CloseAll(menu);
                        Require(Environment.ProcessId == process, "configuration-keeps-process");
                        Require(profiles.Select(path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))).SequenceEqual(hashes), "imported-profile-and-backup-unchanged");
                        var afterProfile = ProfileTree();
                        Require(profileTree.OrderBy(file => file.Key, StringComparer.Ordinal).SequenceEqual(afterProfile.OrderBy(file => file.Key, StringComparer.Ordinal)), "complete-profile-tree-unchanged");
                        report["profileFiles"] = profileTree.Count;
                        report["profileUnchanged"] = true; report["status"] = "passed";
                    }
                    catch (Exception error) { report["failureState"] = describeState(); report["failure"] = new { stage, detail = ComponentFailure.Describe(error) }; }
                    finally
                    {
                        try
                        {
                            foreach (var window in manager.ConfigurationWindows.Where(window => window.IsVisible).ToArray())
                            { window.AllowClose = true; window.Close(); }
                        }
                        catch (Exception error) { report["status"] = "failed"; report["closeFailure"] = ComponentFailure.Describe(error); }
                        finally { app.Shutdown(); }
                    }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception error) { report["failure"] = new { stage, detail = ComponentFailure.Describe(error) }; }
            finally
            {
                var failures = new List<string>(); void Clean(string id, Action action) { try { action(); } catch { failures.Add(id); } }
                Clean("coordinator", () => { if (coordinator != null) { using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2)); coordinator.StopAsync(stop.Token).GetAwaiter().GetResult(); } });
                Clean("menu-binding", () => integration?.Dispose());
                if (manager != null) foreach (var window in manager.ConfigurationWindows.Where(window => window.IsVisible).ToArray()) Clean("bar-close", () => { window.AllowClose = true; window.Close(); });
                Clean("menu-service", () => menuService?.Dispose()); Clean("window-manager", () => manager?.Dispose()); Clean("shell", () => shell?.Dispose());
                Clean("commands", () => commands?.Dispose()); Clean("catalog", () => stored?.Dispose());
                if (ownsProfile)
                {
                    Clean("stacks", () => { var lazy = (Lazy<StacksManager>)typeof(StacksManager).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null); if (lazy.IsValueCreated) lazy.Value.Dispose(); });
                    Clean("local-profile", () => Directory.Delete(profile.LocalDirectory, true)); Clean("roaming-profile", () => Directory.Delete(profile.RoamingDirectory, true));
                }
                Clean("scratch", () => { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); });
                SetCursorPos(cursor.X, cursor.Y); report["checks"] = checks; report["assertions"] = checks.Count; report["captures"] = captures; report["cleanupFailures"] = failures;
                if (failures.Count != 0) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "MenuComposition-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private sealed class Host : IHost, IServiceProvider
        {
            internal readonly Dictionary<Type, object> Values = new(); public IServiceProvider Services => this;
            public object GetService(Type type) => Values.GetValueOrDefault(type);
            public Task StartAsync(CancellationToken token = default) => Task.CompletedTask;
            public Task StopAsync(CancellationToken token = default) => Task.CompletedTask;
            public void Dispose() { }
        }
        private sealed class Command(string id, string label) : ICairoCommand
        {
            internal readonly Info Metadata = new(id, label); internal int Calls;
            internal Func<(string name, object value)[], bool> Run;
            public ICairoCommandInfo Info => Metadata;
            public bool Execute(params (string name, object value)[] args) { Calls++; return Run?.Invoke(args) ?? true; }
        }
        private sealed class Info(string id, string label) : ICairoCommandInfo, INotifyPropertyChanged
        {
            private PropertyChangedEventHandler changed; internal int Subscribers; internal bool Available = true;
            public string Identifier => id; public string Description => "Synthetic menu action";
            public string Label { get; private set; } = label; public bool IsAvailable => Available;
            public IReadOnlyCollection<CairoCommandParameter> Parameters => [];
            public event PropertyChangedEventHandler PropertyChanged { add { changed += value; Subscribers++; } remove { changed -= value; Subscribers--; } }
            internal void Set(string text, bool available) { Label = text; Available = available; changed?.Invoke(this, new(null)); }
        }
        private sealed class Extension(string label) : IMenuItem
        {
            internal int Calls; public string Header => label;
            public void MenuItem_Click<T>(object sender, T args) where T : EventArgs => Calls++;
        }
        private sealed class Targets(string id, ApplicationInfo original) : IConfigurableActionTargets, IWindowActionInventory
        {
            internal bool Admitted = true;
            public IReadOnlyCollection<string> CatalogReferences => Admitted ? [id] : []; public IReadOnlyCollection<string> WindowReferences => [];
            public IReadOnlyList<WindowActionReference> CaptureWindowReferences() => [];
            public bool CanLaunch(string value) => Admitted && value == id && original.Path == original.Target;
            public bool Launch(string value, Func<bool> admission) => CanLaunch(value) && admission();
            public bool CanActivate(string value) => false; public bool Activate(string value, Func<bool> admission) => false;
        }
        public class Catalog : DispatchProxy
        {
            internal AppGrabberService Stored; internal List<ApplicationInfo> SearchApps; internal int Launches, Adds; internal string Added; internal ApplicationInfo Launched;
            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (method.Name == "get_CategoryList") return Stored.CategoryList;
                if (method.Name == "GetApps") return SearchApps;
                if (method.Name == "LaunchProgram") { Launches++; Launched = (ApplicationInfo)args[0]; return null; }
                if (method.Name == "AddByPath") { Adds++; Added = args[0] as string; return null; }
                throw new InvalidOperationException("Unapproved catalog operation");
            }
        }
    }
}
