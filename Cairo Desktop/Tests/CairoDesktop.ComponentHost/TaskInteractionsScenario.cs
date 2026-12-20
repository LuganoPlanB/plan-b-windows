// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CairoDesktop.AppGrabber;
using CairoDesktop.Common;
using CairoDesktop.Taskbar;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Tests.Fixtures;

namespace CairoDesktop.Testing
{
    // Program.Guard runs before construction. Native launch/close/pin callbacks
    // are replaced at the final adapter boundary, never by bypassing handlers.
    internal static class TaskInteractionsScenario
    {
        private sealed class ScenarioFailure : Exception
        { internal string CheckId { get; } internal ScenarioFailure(string id) => CheckId = id; }
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        private static void Call(object owner, string method, params object[] args) => owner.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(owner, args);
        private static void Down(UIElement target, MouseButton button) => target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, button) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        private static void Middle(UIElement target) { Down(target, MouseButton.Middle); target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle) { RoutedEvent = Mouse.MouseUpEvent }); }
        private static void Click(Button target) { Down(target, MouseButton.Left); target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        private static void SendKey(UIElement target, Key key, Window host, bool preview = true) => target.RaiseEvent(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(host), Environment.TickCount, key) { RoutedEvent = preview ? Keyboard.PreviewKeyDownEvent : Keyboard.KeyDownEvent });

        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "TaskInteractions" };
            var checks = new List<string>();
            void Require(bool value, string id) { checks.Add(id); if (!value) throw new ScenarioFailure(id); }
            var actions = new List<(TaskInputAction Action, object Target)>();
            Action<TaskInputAction, object> count = (action, target) => actions.Add((action, target));
            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Window host = null;
            var native = new List<Window>();
            AppGrabberService catalog = null;
            string scratch = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "TaskInteractions-" + Guid.NewGuid().ToString("N"));
            string stage = "setup";
            bool success = false;
            var profile = CairoDesktop.Common.ApplicationIdentity.Profile;
            var profilePaths = new[] { profile.SettingsFile, profile.AppGrabberFile, profile.StacksFile }.SelectMany(p => new[] { p, p + ".bak" }).ToArray();
            string Hash(string p) => File.Exists(p) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))) : null;
            var profileBefore = profilePaths.Select(p => Hash(p)).ToArray();
            GetCursorPos(out var cursor);
            try
            {
                typeof(Settings).GetField("_isInitializing", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
                var settings = new Settings { Language = "en_US", EnableTaskbarThumbnails = false, TaskbarMiddleClick = 0 };
                typeof(Settings).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, settings);
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                Directory.CreateDirectory(scratch);
                stage = "synthetic-catalog";
                string path = Path.Combine(scratch, "CairoAppConfig.xml");
                File.WriteAllText(path, "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'><Application AllowRunAsAdmin='False'><Name>Budget-private-2026.xlsx</Name><Path>synthetic.lnk</Path><Target>Code.exe</Target></Application><Application AllowRunAsAdmin='False'><Name>tab-CANARY</Name><Path>other.lnk</Path><Target>firefox.exe</Target></Application></Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/></CategoryList>");
                catalog = new AppGrabberService(path);
                var icon = new DrawingImage(new GeometryDrawing(Brushes.DodgerBlue, new Pen(Brushes.White, 1), new RectangleGeometry(new Rect(1, 1, 14, 14)))); icon.Freeze();
                foreach (var item in catalog.QuickLaunch) item.Icon = icon;
                var proxy = DispatchProxy.Create<IAppGrabber, InteractionCatalogProxy>();
                ((InteractionCatalogProxy)(object)proxy).Service = catalog;
                var windows = new List<ManagedShell.WindowsTasks.ApplicationWindow>();
                stage = "synthetic-windows";
                for (int i = 0; i < 2; i++)
                {
                    var target = new Window { Title = "Budget-private-2026.xlsx", ShowInTaskbar = false, Width = 96, Height = 64 };
                    var handle = new WindowInteropHelper(target).EnsureHandle(); native.Add(target);
                    windows.Add(TaskbarNamesScenario.ManagedWindow(handle, "tab-CANARY", "Synthetic"));
                    windows.Last().Icon = icon;
                }
                var members = new ObservableCollection<object>(windows.Cast<object>());
                var group = new TaskGroup(new ReadOnlyObservableCollection<object>(members));
                stage = "task-button-single";
                var single = new TaskButton { Settings = settings, DataContext = windows[0], Width = 220, Height = 46, Margin = new Thickness(6), InputActionOverride = count };
                stage = "task-button-group";
                var grouped = new TaskButton { Settings = settings, DataContext = group, Width = 220, Height = 46, Margin = new Thickness(6), InputActionOverride = count };
                stage = "task-thumbnail";
                var thumbnail = new TaskThumbnail { DataContext = windows[1], Margin = new Thickness(6), InputActionOverride = count };
                stage = "shortcut-buttons";
                var pin = new QuickLaunchButton { Settings = settings, InputCatalog = proxy, DataContext = catalog.QuickLaunch.First(), Width = 50, Height = 46, Margin = new Thickness(6), InputActionOverride = count };
                var disabled = new QuickLaunchButton { Settings = settings, InputCatalog = proxy, DataContext = catalog.QuickLaunch.First(), Width = 50, Height = 46, Margin = new Thickness(6), IsEnabled = false, InputActionOverride = count };
                AutomationProperties.SetAutomationId(single, "interaction-single"); AutomationProperties.SetAutomationId(grouped, "interaction-group");
                AutomationProperties.SetAutomationId(thumbnail, "interaction-thumbnail"); AutomationProperties.SetAutomationId(pin, "interaction-pin");
                AutomationProperties.SetAutomationId(disabled, "interaction-disabled");
                var heading = new TextBlock { Text = "制作 — Task and shortcut interactions", Foreground = Brushes.White, Margin = new Thickness(6) };
                var rows = new StackPanel(); rows.Children.Add(heading); rows.Children.Add(single); rows.Children.Add(grouped); rows.Children.Add(thumbnail);
                var pins = new StackPanel { Orientation = Orientation.Horizontal }; pins.Children.Add(pin); pins.Children.Add(disabled); rows.Children.Add(pins);
                var surface = new Border { Background = (Brush)application.Resources["MenuBackgroundGradient"], Padding = new Thickness(12), Child = rows };
                var area = SystemParameters.WorkArea;
                host = new Window { Title = "Task interactions", ShowInTaskbar = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    Left = area.Left + 24, Top = area.Top + 24, Width = 620, Height = Math.Min(630, area.Height - 48), Content = surface };
                host.Loaded += async (_, _) =>
                {
                    try
                    {
                        await ComponentScenario.Present(host);
                        var singleButton = (Button)single.FindName("btn"); var groupButton = (Button)grouped.FindName("btn"); var pinButton = (Button)pin.FindName("btn");
                        stage = "privacy-negative-control";
                        heading.Text = "Budget-private-2026.xlsx"; await ComponentScenario.Present(host);
                        Require(AppNamePrivacyFixtures.FindLeaks(new[] { heading.Text }).Count > 0, "wpf-negative-control-detected");
                        Require(AppNamePrivacyFixtures.FindLeaks((await ProgramsRecoveryScenario.Uia(host)).Select(v => v.Name)).Count > 0, "uia-negative-control-detected");
                        heading.Text = "制作 — Task and shortcut interactions";
                        stage = "launch-and-scope";
                        int before = actions.Count; Middle(singleButton);
                        Require(actions.Count == before + 1 && actions.Last().Action == TaskInputAction.LaunchInstance && ReferenceEquals(actions.Last().Target, windows[0]), "task-middle-launch-once-original-target");
                        settings.TaskbarMiddleClick = 1; before = actions.Count; Middle(groupButton);
                        Require(actions.Count == before + 2 && actions.Skip(before).All(v => v.Action == TaskInputAction.CloseGroup) && actions.Skip(before).Select(v => v.Target).SequenceEqual(windows), "group-close-each-original-once");
                        before = actions.Count; Middle((Border)thumbnail.Content);
                        Require(actions.Count == before + 1 && actions.Last().Action == TaskInputAction.CloseWindow && ReferenceEquals(actions.Last().Target, windows[1]), "thumbnail-close-own-window-only");
                        before = actions.Count; Click(pinButton);
                        Require(actions.Count == before + 1 && actions.Last().Action == TaskInputAction.LaunchShortcut && ReferenceEquals(actions.Last().Target, pin.DataContext), "shortcut-launch-original-reference-once");
                        stage = "keyboard-group-cancel";
                        before = actions.Count; SendKey(groupButton, Key.Enter, host);
                        await Wait(() => grouped.ThumbWindow?.IsVisible == true, "group-navigation-open");
                        await Wait(() => grouped.ThumbWindow?.IsKeyboardFocusWithin == true, "group-caption-focus");
                        Require(actions.Count == before && grouped.ThumbWindow.IsKeyboardFocusWithin, "group-keyboard-focus-no-launch");
                        grouped.DispatchInput(TaskGesture.Cancel); await ComponentScenario.Present(host);
                        Require(grouped.ThumbWindow == null, "group-cancel-closes-navigation");
                        before = actions.Count; Down(singleButton, MouseButton.Middle); SendKey(singleButton, Key.Escape, host);
                        singleButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle) { RoutedEvent = Mouse.MouseUpEvent });
                        Require(actions.Count == before, "cancelled-press-does-not-close");
                        Middle(singleButton); before = actions.Count;
                        groupButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle) { RoutedEvent = Mouse.MouseUpEvent });
                        ((Border)thumbnail.Content).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle) { RoutedEvent = Mouse.MouseUpEvent });
                        Require(actions.Count == before, "unmatched-middle-up-no-action");
                        Down(singleButton, MouseButton.Right);
                        singleButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle) { RoutedEvent = Mouse.MouseUpEvent });
                        Require(actions.Count == before, "different-button-press-cannot-authorize-middle");
                        stage = "stale-press-and-menu";
                        before = actions.Count; Down(singleButton, MouseButton.Middle); single.DataContext = windows[1];
                        singleButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle) { RoutedEvent = Mouse.MouseUpEvent });
                        Require(actions.Count == before, "rebound-press-cannot-close-replacement");
                        Call(single, "ContextMenu_Opening", singleButton, new RoutedEventArgs()); single.DataContext = windows[0];
                        Call(single, "miNewWindow_Click", singleButton, new RoutedEventArgs());
                        Require(actions.Count == before, "open-menu-cannot-launch-replacement");
                        var originalPin = pin.DataContext;
                        Down(pinButton, MouseButton.Left); pin.DataContext = catalog.QuickLaunch.Last(); pinButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Require(actions.Count == before, "shortcut-rebound-press-cannot-launch");
                        pin.DataContext = originalPin;
                        Call(pin, "ContextMenu_Opened", pinButton.ContextMenu, new RoutedEventArgs()); pin.DataContext = catalog.QuickLaunch.Last();
                        Call(pin, "programsMenu_Open", pinButton, new RoutedEventArgs());
                        Call(pin, "programsMenu_OpenAsAdmin", pinButton, new RoutedEventArgs());
                        Call(pin, "programsMenu_Remove", pinButton, new RoutedEventArgs());
                        Require(actions.Count == before && ((InteractionCatalogProxy)(object)proxy).Mutations.Count == 0, "shortcut-rebound-menu-no-side-effects");
                        pin.DataContext = originalPin;
                        typeof(QuickLaunchButton).GetField("_releaseAfterDrag", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(pin, true);
                        pinButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Require(actions.Count == before, "shortcut-drag-release-suppressed");
                        SendKey(pinButton, Key.Enter, host); Require(actions.Count == before + 1, "shortcut-keyboard-recovers-after-drag");
                        stage = "hover-and-drag";
                        host.Activate(); var away = heading.PointToScreen(new Point(5, 5)); SetCursorPos((int)away.X, (int)away.Y); await ComponentScenario.Present(host);
                        var point = groupButton.PointToScreen(new Point(groupButton.ActualWidth / 2, groupButton.ActualHeight / 2));
                        Require(SetCursorPos((int)point.X, (int)point.Y), "move-within-owned-synthetic-surface");
                        await Wait(() => grouped.ThumbWindow?.IsVisible == true, "real-delayed-hover-opens-group-captions");
                        grouped.DispatchInput(TaskGesture.Cancel); SetCursorPos((int)away.X, (int)away.Y); await ComponentScenario.Present(host);
                        before = actions.Count; Call(single, "btn_DragEnter", singleButton, null);
                        await Wait(() => actions.Count > before, "real-delayed-drag-activation");
                        Call(single, "btn_DragLeave", singleButton, null);
                        Require(actions.Count == before + 1 && actions.Last().Action == TaskInputAction.ActivateWindow, "drag-timer-activates-once");
                        before = actions.Count; Call(single, "btn_DragEnter", singleButton, null); Call(single, "btn_DragLeave", singleButton, null);
                        await Task.Delay((int)SystemParameters.MouseHoverTime.TotalMilliseconds + 100);
                        Require(actions.Count == before, "cancelled-drag-timer-no-action");
                        stage = "uia-and-lifecycle";
                        var singleInvoke = (IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(singleButton).GetPattern(PatternInterface.Invoke);
                        before = actions.Count; singleInvoke.Invoke(); single.DataContext = windows[1]; await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before, "queued-task-uia-rebind-cancelled"); single.DataContext = windows[0];
                        var pinInvoke = (IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(pinButton).GetPattern(PatternInterface.Invoke);
                        pinInvoke.Invoke(); pin.DataContext = catalog.QuickLaunch.Last(); await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before, "queued-shortcut-uia-rebind-cancelled"); pin.DataContext = originalPin;
                        pinInvoke.Invoke(); await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before + 1, "current-shortcut-uia-invokes-once");
                        var peer = UIElementAutomationPeer.CreatePeerForElement(thumbnail);
                        var invoke = (IInvokeProvider)peer.GetPattern(PatternInterface.Invoke);
                        before = actions.Count; invoke.Invoke(); thumbnail.DataContext = windows[0]; await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before, "queued-uia-rebind-cancelled");
                        invoke.Invoke(); thumbnail.IsEnabled = false; thumbnail.IsEnabled = true; await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before, "queued-uia-disable-cancelled");
                        stage = "thumbnail-close-uia";
                        var closeButton = (Button)thumbnail.FindName("closeButton"); closeButton.Visibility = Visibility.Visible;
                        thumbnail.DataContext = windows[1]; await ComponentScenario.Present(host);
                        var closeInvoke = (IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(closeButton).GetPattern(PatternInterface.Invoke);
                        before = actions.Count; closeInvoke.Invoke(); await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before + 1 && actions.Last().Action == TaskInputAction.CloseWindow && ReferenceEquals(actions.Last().Target, windows[1]), "close-uia-original-target-once");
                        before = actions.Count; closeInvoke.Invoke(); thumbnail.DataContext = windows[0]; await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before, "close-uia-rebind-cancelled");
                        closeInvoke.Invoke(); thumbnail.IsEnabled = false; thumbnail.IsEnabled = true; await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before, "close-uia-owner-disable-cancelled");
                        closeInvoke.Invoke(); closeButton.IsEnabled = false; closeButton.IsEnabled = true; await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before, "close-uia-button-disable-cancelled");
                        int thumbnailIndex = rows.Children.IndexOf(thumbnail);
                        closeInvoke.Invoke(); rows.Children.Remove(thumbnail); await ComponentScenario.Present(host);
                        Require(actions.Count == before && !thumbnail.IsLoaded, "close-uia-unload-cancelled");
                        rows.Children.Insert(thumbnailIndex, thumbnail); await ComponentScenario.Present(host);
                        closeButton.Visibility = Visibility.Visible;
                        closeInvoke.Invoke(); await Dispatcher.Yield(DispatcherPriority.Background);
                        Require(actions.Count == before + 1 && ReferenceEquals(actions.Last().Target, windows[0]), "close-uia-reload-current-target-once");
                        before = actions.Count; Click(closeButton);
                        Require(actions.Count == before + 1 && actions.Last().Action == TaskInputAction.CloseWindow, "close-pointer-once");
                        before = actions.Count; SendKey(closeButton, Key.Enter, host);
                        Require(actions.Count == before + 1 && actions.Last().Action == TaskInputAction.CloseWindow, "close-keyboard-once");
                        closeButton.Visibility = Visibility.Hidden;
                        // Force a failing final collaborator, then exercise the same live control again.
                        single.InputActionOverride = (_, _) => throw new InvalidOperationException(); Middle(singleButton);
                        single.InputActionOverride = count; before = actions.Count; Middle(singleButton);
                        Require(actions.Count == before + 1, "dispatch-failure-recovers");
                        var oldSession = (TaskInputSession)typeof(TaskButton).GetField("_input", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(single);
                        var stale = oldSession.Capture(); rows.Children.Remove(single); await ComponentScenario.Present(host);
                        before = actions.Count; Require(!single.DispatchInput(TaskGesture.NewInstance, stale), "unloaded-no-action");
                        rows.Children.Insert(1, single); await ComponentScenario.Present(host);
                        Require(!single.DispatchInput(TaskGesture.NewInstance, stale) && actions.Count == before, "reloaded-session-rejects-old-ticket");
                        stage = "capture";
                        host.Activate(); singleButton.Focus(); await ComponentScenario.Present(host);
                        var uia = await ProgramsRecoveryScenario.Uia(host);
                        Require(uia.Any(v => v.Focused && !v.Offscreen), "visible-keyboard-focus");
                        Require(uia.Any(v => !v.Enabled && !v.Offscreen), "visible-disabled-shortcut");
                        Require(uia.Any(v => v.Name.Contains("制作")), "localized-heading");
                        Require(AppNamePrivacyFixtures.FindLeaks(uia.SelectMany(v => new[] { v.Name, v.Help })).Count == 0, "safe-uia-with-synthetic-canaries");
                        string scale = options["expected-dpi"] == "96" ? "Low" : "High";
                        File.WriteAllText(Path.Combine(output, "task-interactions-" + scale + ".uia.json"), JsonSerializer.Serialize(uia, new JsonSerializerOptions { WriteIndented = true }));
                        report["capture"] = ProgramsRecoveryScenario.Capture(host, surface, output, "task-interactions-" + scale + ".png", options);
                        report["actions"] = actions.GroupBy(v => v.Action).ToDictionary(v => v.Key.ToString(), v => v.Count());
                        report["checks"] = checks; report["status"] = "passed"; success = true;
                    }
                    catch (Exception error) { report["failure"] = new { stage, checkId = (error as ScenarioFailure)?.CheckId ?? stage + "-exception", type = error.GetType().FullName, error.HResult, diagnostic = ComponentFailure.Describe(error) }; }
                    finally { grouped.ThumbWindow?.Close(); host.Close(); application.Shutdown(); }
                };
                stage = "host-show"; host.Show(); application.Run();
            }
            catch (Exception error) { report["failure"] = new { stage, checkId = (error as ScenarioFailure)?.CheckId ?? stage + "-exception", type = error.GetType().FullName, error.HResult, diagnostic = ComponentFailure.Describe(error) }; }
            finally
            {
                try { foreach (var target in native) target.Close(); catalog?.Dispose(); if (Directory.Exists(scratch)) Directory.Delete(scratch, true); }
                catch (Exception error) { success = false; report["cleanupFailure"] = error.GetType().FullName; }
                SetCursorPos(cursor.X, cursor.Y);
                bool profileUnchanged = profileBefore.SequenceEqual(profilePaths.Select(p => Hash(p)));
                report["profileUnchanged"] = profileUnchanged;
                if (!profileUnchanged) { success = false; report["failure"] = new { stage = "cleanup", checkId = "profile-write-detected" }; }
                if (!success) report["status"] = "failed";
                report["checks"] = checks;
                report["assertions"] = checks.Count;
                File.WriteAllText(Path.Combine(output, "TaskInteractions-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return success ? 0 : 1;
        }
        private static async Task Wait(Func<bool> ready, string id)
        {
            var clock = Stopwatch.StartNew();
            while (!ready()) { if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new ScenarioFailure(id); await Task.Delay(20); }
        }
    }

    public class InteractionCatalogProxy : LauncherCatalogProxy
    {
        internal readonly List<string> Mutations = new();
        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name.StartsWith("get_", StringComparison.Ordinal) || method.Name == "GetApps") return base.Invoke(method, args);
            Mutations.Add(method.Name); return null;
        }
    }
}
