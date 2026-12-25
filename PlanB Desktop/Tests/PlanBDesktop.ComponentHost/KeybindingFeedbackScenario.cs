// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Infrastructure.ObjectModel;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;
using PlanBDesktop.Taskbar.SupportingClasses;
using PlanBDesktop.Taskbar;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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

namespace PlanBDesktop.Testing
{
    // Physical authorization is checked before this scenario is dispatched.
    // All keys and pointer input target owned synthetic surfaces. No shell
    // hotkeys, system commands, external launch targets or mouse hooks are used.
    internal static class KeybindingFeedbackScenario
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint process);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr handle, int id);
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
        private sealed class FixtureCommand(string id, Action execute) : IPlanBCommand
        {
            public IPlanBCommandInfo Info { get; } = new InfoValue(id);
            public bool Execute(params (string name, object value)[] parameters) { execute(); return true; }
        }
        private sealed class InfoValue(string id) : IPlanBCommandInfo
        {
            public string Identifier => id;
            public string Description => "Owned synthetic action";
            public string Label => "Synthetic action";
            public bool IsAvailable => true;
            public IReadOnlyCollection<PlanBCommandParameter> Parameters => Array.Empty<PlanBCommandParameter>();
        }
        private sealed class Targets : IConfigurableActionTargets
        {
            public IReadOnlyCollection<string> CatalogReferences => Array.Empty<string>();
            public IReadOnlyCollection<string> WindowReferences => Array.Empty<string>();
            public bool CanLaunch(string value) => false; public bool Launch(string value, Func<bool> admission) => false;
            public bool CanActivate(string value) => false; public bool Activate(string value, Func<bool> admission) => false;
        }
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"], scale = options["resolution"] == "1366x768" ? "Low" : "High";
            Directory.CreateDirectory(output);
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "KeybindingFeedback" };
            var checks = new List<string>(); var cleanup = new List<string>(); var observations = new List<object>();
            string stage = "setup";
            void Require(bool value, string id) { stage = id; checks.Add(id); if (!value) throw new InvalidOperationException(id); }
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var profile = ApplicationIdentity.Profile;
            IHost host = null; DesktopConfigurationService coordinator = null; DesktopBindingService keys = null;
            ShellManagerService shell = null; WindowManager manager = null; Window window = null;
            bool blockerRegistered = false, profileOwned = false; const int blockerId = 0x5816; int first = 0, second = 0, legacy = 0;
            Window syntheticTarget = null; NativePoint cursor = default; bool cursorOwned = false, middleOwned = false;
            void ReleaseBlocker()
            {
                if (!blockerRegistered) return;
                if (!UnregisterHotKey(new WindowInteropHelper(window).Handle, blockerId)) throw new InvalidOperationException("owned-native-blocker-cleanup");
                blockerRegistered = false;
            }
            string configFile = null; bool ownsInput = false;
            string modifierText = "Ctrl+Alt"; uint nativeModifiers = 3;
            void ReleaseOwnedInput() { if (ownsInput) { ReleaseKeys((nativeModifiers & 4) != 0); ownsInput = false; } }
            var initialArea = HostedDesktopNative.WorkArea();
            report["initialWorkArea"] = initialArea;
            void Observe(string eventName)
            {
                if (observations.Count >= 48) return;
                observations.Add(new { stage = eventName, at = DateTime.UtcNow.ToString("o"),
                    diagnostic = coordinator?.Diagnostic, nativeFailure = keys?.LastFailure,
                    nativeError = keys?.LastNativeErrorCode, nativeAttemptId = keys?.LastNativeAttemptId,
                    entries = BindingConfigurationState.Current.Entries.Count, bindingReady = BindingConfigurationState.Ready,
                    changingDisplays = manager?.IsSettingDisplays, ownedBarCount = manager?.ConfigurationWindows.Count,
                    area = HostedDesktopNative.WorkArea(), first, second, legacy });
            }
            try
            {
                Require(PhysicalDesktopAuthorization.IsPhysical, "physical-only-binding-scenario");
                Require(!Directory.Exists(profile.LocalDirectory) && !Directory.Exists(profile.RoamingDirectory), "fresh-profile");
                profile.EnsureDirectories(); profileOwned = true;
                var settings = new Settings { Language = "en_US", EnableTaskbar = false, EnableMenuBar = false,
                    EnablePlanBMenuHotKey = false, EnableMenuExtraClock = false, EnableMenuExtraSearch = false, EnableSysTray = false };
                SyntheticSettings.Publish(settings);
                Require(settings.Configuration != null && ReferenceEquals(settings, Settings.Instance), "synthetic-production-configuration-owner");
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                string config = Path.Combine(profile.RoamingDirectory, "config"); Directory.CreateDirectory(config);
                configFile = Path.Combine(config, "keybindings.toml");
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher);
                host = new HostBuilder().ConfigureServices((_, services) =>
                {
                    services.AddSingleton(settings); services.AddSingleton<IPlanBApplication>(facade);
                    services.AddSingleton<IPlanBCommand>(new FixtureCommand("fixture.first", () => first++));
                    services.AddSingleton<IPlanBCommand>(new FixtureCommand("fixture.second", () => second++));
                    services.AddSingleton<IPlanBCommand>(new FixtureCommand("TogglePlanBMenu", () => first++));
                    foreach (var id in new[] { "fixture.first", "fixture.second" })
                        services.AddSingleton(new ConfigurableCommandBinding(typeof(FixtureCommand), new(id, ActionScope.Shell, false, Array.Empty<ActionParameterSchema>())));
                    services.AddSingleton(new ConfigurableCommandBinding(typeof(FixtureCommand), new("shell.toggle-menu", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>())));
                    services.AddSingleton<ICommandService>(provider => new CommandService(NullLogger<CommandService>.Instance, provider.GetRequiredService<IHost>()));
                    services.AddSingleton<IConfigurableActionTargets>(new Targets());
                    services.AddSingleton<IConfigurableActionService, ConfigurableActionService>();
                    services.AddSingleton<DesktopBindingService>(); services.AddSingleton<ShellManagerService>();
                    services.AddSingleton<WindowManager>(provider => new(facade, NullLogger<WindowManager>.Instance, provider.GetRequiredService<ShellManagerService>()));
                    services.AddSingleton<IWindowManager>(provider => provider.GetRequiredService<WindowManager>());
                    services.AddSingleton<DesktopConfigurationService>(provider => new(settings, provider.GetRequiredService<IWindowManager>(), config, provider.GetRequiredService<DesktopBindingService>()));
                }).Build();
                host.Services.GetRequiredService<ICommandService>().Start();
                var accepted = host.Services.GetRequiredService<IConfigurableActionService>().Descriptors;
                report["acceptedFixtureActions"] = new[] { "fixture.first", "fixture.second", "shell.toggle-menu" }.Where(id => accepted.Any(descriptor => descriptor.Id == id)).ToArray();
                Require(new[] { "fixture.first", "fixture.second", "shell.toggle-menu" }.All(id => accepted.Any(descriptor => descriptor.Id == id)), "synthetic-fixture-actions-accepted");
                Require(!ManagedShell.Common.Helpers.EnvironmentHelper.IsAppRunningAsShell, "synthetic-host-never-registers-shell-defaults");
                keys = host.Services.GetRequiredService<DesktopBindingService>(); keys.Activate();
                coordinator = host.Services.GetRequiredService<DesktopConfigurationService>();
                shell = host.Services.GetRequiredService<ShellManagerService>(); manager = host.Services.GetRequiredService<WindowManager>();
                coordinator.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                Require(manager.ConfigurationWindows.Count == 0 && !shell.ShellManager.Tasks.GroupedWindows.Cast<object>().Any(), "no-native-shell-or-task-surfaces");
                var body = new StackPanel { Margin = new Thickness(24) };
                body.Children.Add(new TextBlock { Text = "Key bindings · 配置", FontSize = 23, Foreground = Brushes.White });
                var shortcutCaption = new TextBlock { Text = "Synthetic desktop · owned shortcuts", Foreground = Brushes.White, Margin = new Thickness(0, 12, 0, 12) };
                body.Children.Add(shortcutCaption);
                var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, MinHeight = 70, MaxWidth = 640 };
                status.SetBinding(TextBlock.TextProperty, new Binding(nameof(DesktopConfigurationService.StatusText)) { Source = coordinator });
                AutomationProperties.SetAutomationId(status, "binding-feedback"); body.Children.Add(status);
                syntheticTarget = new Window { Title = "Owned synthetic task", ShowInTaskbar = false, Width = 96, Height = 64 };
                var targetHandle = new WindowInteropHelper(syntheticTarget).EnsureHandle();
                var managedTarget = TaskbarNamesScenario.ManagedWindow(targetHandle, "Owned synthetic task", "Synthetic");
                var taskControl = new TaskButton { Settings = settings, DataContext = managedTarget, Width = 240, Height = 46,
                    Margin = new Thickness(0, 8, 0, 8), InputActionOverride = (_, _) => legacy++ };
                var mouse = (Button)taskControl.FindName("btn");
                AutomationProperties.SetAutomationId(mouse, "binding-task-gesture"); body.Children.Add(taskControl);
                var reload = new Button { Content = "Reload configuration", MinHeight = 38 };
                reload.Click += async (_, _) => await coordinator.ReloadAsync(); body.Children.Add(reload);
                body.Children.Add(new Button { Content = "Unavailable synthetic action", IsEnabled = false, MinHeight = 35, Margin = new Thickness(0, 8, 0, 0) });
                var surface = new Border { Background = Brushes.DimGray, Child = body };
                var area = SystemParameters.WorkArea;
                window = new Window { Title = "Keybinding feedback", Content = surface, ShowInTaskbar = false,
                    Width = Math.Min(740, area.Width - 40), Height = 390, Left = area.Left + 20, Top = area.Top + 35,
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize };
                window.Loaded += async (_, _) =>
                {
                    try
                    {
                        await ComponentScenario.Present(window);
                        await PhysicalInputFixture.Acquire(window, checks, observations);
                        bool Probe(uint modifiers, params uint[] virtualKeys)
                        {
                            bool available = true; var hwnd = new WindowInteropHelper(window).Handle;
                            foreach (uint virtualKey in virtualKeys)
                            {
                                int id = 0x5A00 + (int)virtualKey;
                                bool registered = RegisterHotKey(hwnd, id, modifiers | 0x4000, virtualKey);
                                int error = registered ? 0 : Marshal.GetLastWin32Error();
                                observations.Add(new { stage = "owned-valid-id-probe", id, modifiers, key = virtualKey, registered, error });
                                if (registered) Require(UnregisterHotKey(hwnd, id), "owned-probe-native-cleanup");
                                else available = false;
                            }
                            return available;
                        }
                        if (!Probe(3, 0x77, 0x78, 0x79))
                        { Require(Probe(7, 0x77, 0x78, 0x79), "alternate-owned-chord-set-available"); modifierText = "Ctrl+Shift+Alt"; nativeModifiers = 7; }
                        Require(Probe(6, 0x7A), "owned-saved-feature-chord-available"); // Ctrl+Shift+F11
                        shortcutCaption.Text = "Synthetic desktop · " + modifierText + "+F8 / F9";
                        blockerRegistered = RegisterHotKey(new WindowInteropHelper(window).Handle, blockerId, nativeModifiers, 0x79);
                        Require(blockerRegistered, "owned-startup-conflict-blocker");
                        ConfigurationDiagnostic startupFailure = null;
                        settings.Configuration.StartupDiagnostic = error => startupFailure = error;
                        var startupFiles = new Dictionary<string, TomlReadResult> { ["keybindings.toml"] = DesktopTomlReader.Parse("keybindings.toml",
                            System.Text.Encoding.UTF8.GetBytes("schema=1\n[keybindings]\n'" + modifierText + "+F10'='fixture.first'")) };
                        settings.Configuration.PendingStartupCandidate = DesktopConfigurationCompiler.Compile(startupFiles, settings.Configuration);
                        coordinator.CompleteStartupMenuConfiguration();
                        Require(startupFailure?.File == "keybindings.toml" && startupFailure.Code == "hotkey-registration-failed" &&
                            startupFailure.Line == 3 && coordinator.Diagnostic == startupFailure, "startup-native-conflict-keeps-owned-location");
                        Require(coordinator.StatusText.Contains(PlanBDesktop.Common.Localization.DisplayString.sSettings_ShortcutUnavailable) &&
                            !coordinator.StatusText.Contains(PlanBDesktop.Common.Localization.DisplayString.sSettings_ConfigurationRejected), "startup-native-conflict-explains-unavailability");
                        ReleaseBlocker();
                        await Until(() => coordinator.Diagnostic == null && BindingConfigurationState.Current.Entries.Count == 0, "startup-missing-file-recovers");
                        async Task Reload(string text, Func<bool> condition)
                        {
                            File.WriteAllText(configFile, "schema=1\n" + text);
                            var compiled = DesktopConfigurationCompiler.Read(config, settings.Configuration);
                            observations.Add(new { stage = "reload-compiled", at = DateTime.UtcNow.ToString("o"),
                                diagnostic = compiled.Diagnostic, bindingDiagnostic = compiled.BindingDiagnostic,
                                entries = compiled.Bindings?.Entries.Count });
                            Observe("reload-requested");
                            await coordinator.ReloadAsync(); Observe("reload-request-completed");
                            await Until(condition, "binding-reload"); Observe("reload-condition-met");
                        }
                        string Valid(string firstKey = "F8", string secondKey = "F9", string action = "fixture.first") =>
                            $"[keybindings]\n'{modifierText}+{firstKey}'='{action}'\n'{modifierText}+{secondKey}'='fixture.second'\n[taskbar.mouse]\n'task.middle'='fixture.first'";
                        await Reload(Valid(), () => coordinator.Diagnostic == null && BindingConfigurationState.Current.Entries.Count == 3);
                        await Pulse(0x77); Require(first == 1 && second == 0, "native-hotkey-dispatches-once");
                        BindingChord.TryParse(modifierText + "+F8", out var initialChord);
                        var activeKey = keys.NativeKey(initialChord); int stableId = activeKey.Id; bool mutationRejected = false;
                        try { activeKey.Id = stableId + 1; } catch (InvalidOperationException) { mutationRejected = true; }
                        Require(mutationRejected && activeKey.Id == stableId && activeKey.IsRegistered, "active-native-id-mutation-rejected");
                        await Pulse(0x78); Require(first == 1 && second == 1, "unrelated-hotkey-dispatches-once");
                        await Reload(Valid(action: "fixture.second"), () => coordinator.Diagnostic == null && BindingConfigurationState.Current.Entries[0].Action == "fixture.second");
                        await Pulse(0x77); Require(first == 1 && second == 2, "same-chord-action-replacement-once");
                        // A real native blocker belongs to this test, not another app.
                        blockerRegistered = RegisterHotKey(new WindowInteropHelper(window).Handle, blockerId, nativeModifiers, 0x79);
                        Require(blockerRegistered, "owned-native-blocker-registered-direct-os-path");
                        await Reload(Valid("F10"), () => coordinator.Diagnostic?.Code == "hotkey-registration-failed");
                        Require(coordinator.Diagnostic.File == "keybindings.toml" && coordinator.Diagnostic.Line == 3 && coordinator.Diagnostic.Key == "keybindings." + modifierText + "+F10", "located-os-conflict");
                        Require(keys.LastNativeAttemptId is >= 1 and <= 0xBFFF && keys.LastNativeErrorCode != 0, "native-conflict-used-supported-id");
                        Require(coordinator.StatusText.Contains(PlanBDesktop.Common.Localization.DisplayString.sSettings_ShortcutUnavailable) &&
                            !coordinator.StatusText.Contains(PlanBDesktop.Common.Localization.DisplayString.sSettings_ConfigurationRejected), "native-conflict-visible-feedback-is-not-invalid-input");
                        await Pulse(0x77); await Pulse(0x78); Require(second == 4 && first == 1, "native-conflict-restores-prior-and-unrelated-bindings");
                        reload.Focus(); await ComponentScenario.Present(window);
                        var uia = await MenuCompositionScenario.Uia(window, Array.Empty<MenuItem>());
                        Require(uia.Any(value => value.Focused && !value.Offscreen) && uia.Any(value => value.Name?.Contains("keybindings.toml") == true), "feedback-uia-focus-and-source");
                        Require(uia.Any(value => value.Name?.Contains(PlanBDesktop.Common.Localization.DisplayString.sSettings_ShortcutUnavailable) == true), "native-conflict-uia-explains-shortcut-unavailability");
                        Require(status.ActualWidth > 0 && status.ActualHeight >= 35 && status.ActualWidth <= body.ActualWidth, "feedback-bounds");
                        var prefix = "keybinding-feedback-" + scale;
                        File.WriteAllText(Path.Combine(output, prefix + ".uia.json"), JsonSerializer.Serialize(uia));
                        report[prefix] = ProgramsRecoveryScenario.Capture(window, surface, output, prefix + ".png", options);
                        ReleaseBlocker();
                        await Reload(Valid("F10"), () => coordinator.Diagnostic == null && BindingConfigurationState.Current.Entries[0].Chord?.Key == Key.F10);
                        await Pulse(0x79); Require(first == 2, "repair-and-reload-acquires-denied-chord");
                        // Real pointer input over the owned production TaskButton.
                        Require(MenuCompositionScenario.InputReadiness(window, mouse) == null, "production-task-native-input-readiness");
                        Require(GetCursorPos(out cursor), "owned-pointer-cursor-saved"); cursorOwned = true;
                        var center = mouse.PointToScreen(new Point(mouse.ActualWidth / 2, mouse.ActualHeight / 2));
                        var point = new NativePoint { X = (int)center.X, Y = (int)center.Y };
                        var hwnd = new WindowInteropHelper(window).Handle;
                        Require(WindowFromPoint(point) == hwnd && SetCursorPos(point.X, point.Y) && WindowFromPoint(point) == hwnd, "production-task-owned-pointer-hit");
                        Require((GetAsyncKeyState(0x04) & 0x8000) == 0, "native-middle-up-before-input");
                        middleOwned = true;
                        try { mouse_event(0x20, 0, 0, 0, UIntPtr.Zero); }
                        finally { mouse_event(0x40, 0, 0, 0, UIntPtr.Zero); middleOwned = false; }
                        await Task.Delay(220);
                        Require((GetAsyncKeyState(0x04) & 0x8000) == 0 && Mouse.Captured == null, "native-pointer-release-confirmed");
                        Require(first == 3 && legacy == 0, "mouse-override-dispatches-once-without-legacy-fallthrough");
                        settings.PlanBMenuHotKey = new[] { "Ctrl", "Shift", "F11" };
                        await Reload(Valid(action: "shell.toggle-menu"), () => coordinator.Diagnostic == null && BindingConfigurationState.Current.Entries[0].Action == "shell.toggle-menu");
                        BindingChord.TryParse(modifierText + "+F8", out var featureChord);
                        Require(keys.NativeKey(featureChord) == null, "disabled-feature-has-no-configured-native-binding");
                        settings.EnablePlanBMenuHotKey = true;
                        Require(keys.NativeKey(featureChord)?.IsRegistered == true, "enabled-feature-registers-configured-binding");
                        await Pulse(0x77); Require(first == 4, "enabled-feature-dispatches-once");
                        settings.EnablePlanBMenuHotKey = false;
                        Require(keys.NativeKey(featureChord) == null, "feature-disable-releases-configured-binding");
                        File.Delete(configFile); await coordinator.ReloadAsync();
                        await Until(() => ReferenceEquals(BindingConfigurationState.Current, BindingDocument.Default) && coordinator.Diagnostic == null, "confirmed-file-removal");
                        using (var probe = new HotKey(Key.F10, (HotKeyModifier)nativeModifiers | HotKeyModifier.NoRepeat, _ => { }, false))
                        { Require(probe.Register(), "removed-binding-native-chord-released"); probe.Unregister(); }
                        await Reload(Valid(), () => coordinator.Diagnostic == null && BindingConfigurationState.Current.Entries.Count == 3);
                        keys.Dispose();
                        foreach (var key in new[] { Key.F8, Key.F9 })
                        {
                            using var probe = new HotKey(key, (HotKeyModifier)nativeModifiers | HotKeyModifier.NoRepeat, _ => { }, false);
                            Require(probe.Register(), "shutdown-native-chord-released-" + key); probe.Unregister();
                        }
                        Require(initialArea.SequenceEqual(HostedDesktopNative.WorkArea()), "work-area-preserved");
                        report["status"] = "passed";
                    }
                    catch (Exception error) { Observe("native-scenario-failed"); report["failure"] = stage; report["errorType"] = error.GetType().FullName; }
                    finally
                    {
                        ReleaseOwnedInput();
                        try { ReleaseBlocker(); } catch { cleanup.Add("owned-native-blocker-cleanup"); }
                        window.Close(); app.Shutdown();
                    }
                };
                app.Run(window);
                async Task Until(Func<bool> ready, string id)
                {
                    stage = id; var end = DateTime.UtcNow.AddSeconds(12);
                    while (!ready()) { if (DateTime.UtcNow >= end) { Observe("condition-timeout-" + id); throw new TimeoutException(id); } await Task.Delay(30); }
                }
                async Task Pulse(byte key)
                {
                    BindingChord.TryParse(modifierText + "+" + KeyInterop.KeyFromVirtualKey(key), out var chord);
                    var owned = keys.NativeKey(chord);
                    Require(owned?.IsRegistered == true && owned.Id is >= 1 and <= 0xBFFF &&
                        ((uint)owned.KeyModifiers & 0xF) == nativeModifiers, "native-pulse-has-owned-supported-registration");
                    var handle = new WindowInteropHelper(window).Handle;
                    Require(GetForegroundWindow() == handle && GetWindowThreadProcessId(handle, out uint process) != 0 && process == Environment.ProcessId, "owned-native-input-foreground");
                    Require(new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x77, 0x78, 0x79 }.All(value => (GetAsyncKeyState(value) & 0x8000) == 0), "native-keys-up-before-input");
                    ownsInput = true;
                    try { keybd_event(0x11, 0, 0, UIntPtr.Zero); if ((nativeModifiers & 4) != 0) keybd_event(0x10, 0, 0, UIntPtr.Zero);
                        keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 0, UIntPtr.Zero); }
                    finally { keybd_event(key, 0, 2, UIntPtr.Zero); ReleaseOwnedInput(); }
                    await Task.Delay(220);
                    Require(new[] { 0x10, 0x11, 0x12, (int)key }.All(value => (GetAsyncKeyState(value) & 0x8000) == 0), "native-input-release-confirmed");
                }
            }
            catch (Exception error) { report["failure"] = stage; report["errorType"] = error.GetType().FullName; }
            finally
            {
                void Cleanup(string id, Action action) { try { action(); } catch { cleanup.Add(id); } }
                Cleanup("input-release", ReleaseOwnedInput);
                Cleanup("blocker", ReleaseBlocker);
                Cleanup("pointer-release", () => { if (middleOwned) { mouse_event(0x40, 0, 0, 0, UIntPtr.Zero); middleOwned = false; } });
                Cleanup("cursor", () => { if (cursorOwned && !SetCursorPos(cursor.X, cursor.Y)) throw new InvalidOperationException(); });
                Cleanup("coordinator", () => coordinator?.Dispose()); Cleanup("keys", () => keys?.Dispose());
                Cleanup("window", () => window?.Close()); Cleanup("host", () => host?.Dispose());
                Cleanup("synthetic-target", () => syntheticTarget?.Close());
                Cleanup("work-area", () => { var after = HostedDesktopNative.WorkArea(); report["finalWorkArea"] = after;
                    if (!initialArea.SequenceEqual(after)) throw new InvalidOperationException(); });
                if (profileOwned) Cleanup("profile", () => { Directory.Delete(profile.LocalDirectory, true); Directory.Delete(profile.RoamingDirectory, true); });
                BindingConfigurationState.Stage(BindingDocument.Default);
                report["checks"] = checks; report["observations"] = observations; report["cleanupFailures"] = cleanup;
                if (cleanup.Count > 0) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "KeybindingFeedback-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static void ReleaseKeys(bool shift)
        {
            foreach (byte value in new byte[] { 0x77, 0x78, 0x79, 0x12, 0x11 }) keybd_event(value, 0, 2, UIntPtr.Zero);
            if (shift) keybd_event(0x10, 0, 2, UIntPtr.Zero);
        }
    }
}
