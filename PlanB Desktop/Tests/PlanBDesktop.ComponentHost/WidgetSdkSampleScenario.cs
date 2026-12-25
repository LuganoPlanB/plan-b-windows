// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.MenuBarExtensions;
using PlanBDesktop.Services;
using PlanBDesktop.Testing.Physical;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;

namespace PlanBDesktop.Testing
{
    internal static class WidgetSdkSampleScenario
    {
        internal static int Run(Dictionary<string, string> options)
        {
            if (!PhysicalDesktopAuthorization.IsPhysical) throw new InvalidOperationException("physical-widget-sdk-authorization");
            var review = PhysicalDesktopPolicy.ReadReview(options["physical-review"], options["physical-review-sha256"]);
            string output = options["output-directory"], scale = options["resolution"] == "1366x768" ? "Low" : "High";
            string sampleRoot = Path.Combine(Path.GetDirectoryName(typeof(WidgetSdkSampleScenario).Assembly.Location), "sdk-sample");
            foreach (string leaf in new[] { "PlanB.SampleWidget.dll", "widget.json" })
            {
                string path = Path.Combine(sampleRoot, leaf);
                var pin = review.Files.SingleOrDefault(f => PhysicalDesktopPolicy.SamePath(PhysicalDesktopPolicy.Within(review.Workspace, f.Path), path));
                PhysicalDesktopPolicy.Require(pin != null && string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), pin.Sha256, StringComparison.OrdinalIgnoreCase), "physical-sample-file-not-reviewed");
            }
            PhysicalDesktopPolicy.Require(Directory.GetFiles(sampleRoot, "*.dll").Length == 1, "physical-sample-isolated");
            Directory.CreateDirectory(output);
            string input = Path.Combine(output, "input"), config = Path.Combine(input, "config"), configFile = Path.Combine(config, "desktop.toml");
            Directory.CreateDirectory(config);
            string original = Configuration(true, "Lugano — 制作", 60);
            File.WriteAllText(configFile, original);
            File.WriteAllText(Path.Combine(input, "settings.json"), "{\"synthetic\":true}");
            File.WriteAllText(Path.Combine(input, "PlanBAppConfig.xml"), "<CategoryList />");
            var preserved = Directory.GetFiles(input).ToDictionary(p => p, File.ReadAllBytes);
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "WidgetSdkSample" };
            var checks = new List<string>(); var cleanup = new List<string>(); var states = new List<object>();
            string active = "setup";
            void Require(bool good, string id) { active = id; if (!good) throw new InvalidOperationException(id); checks.Add(id); }
            System.Windows.Application app = null; Window window = null; ExternalWidgetRegistry registry = null;
            MenuBarWidgetService widgets = null; HorizontalRegionHost surface = null; MenuBarExtensionsShellExtension inbox = null;
            ShellManagerService shell = null; Type sampleType = null; bool cleaned = false;
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            void Cleanup(string id, Action action) { try { action(); } catch { cleanup.Add(id); } }
            void CleanupSurfaces()
            {
                if (cleaned) return; cleaned = true;
                Cleanup("inbox-stop", () => inbox?.Stop());
                Cleanup("widgets-dispose", () => widgets?.Dispose());
                Cleanup("registry-dispose", () => registry?.Dispose());
                Cleanup("surface-dispose", () => surface?.Dispose());
                Cleanup("shell-dispose", () => shell?.Dispose());
            }
            int Count(string name) => (int)sampleType.GetProperty(name, BindingFlags.Public | BindingFlags.Static).GetValue(null);
            bool Loaded() => AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PlanB.SampleWidget");
            try
            {
                Require(awareness != IntPtr.Zero, "per-monitor-v2-before-wpf");
                Require(!Loaded(), "sample-code-not-loaded-at-start");
                using (var stdout = new StringWriter())
                using (var stderr = new StringWriter())
                {
                    int code = DesktopOfflineCli.Run(new[] { "widgets", "list", "--metadata", Path.Combine(sampleRoot, "widget.json"), "--json" }, stdout, stderr);
                    Require(code == 0 && stderr.ToString() == "" && stdout.ToString().Contains("external-sample") && !Loaded(), "metadata-listing-without-code-load");
                    File.WriteAllText(Path.Combine(output, "metadata-list.json"), stdout.ToString());
                }
                using (var disabled = TrustedWidgetDiscovery.Discover(false, false, new[] { sampleRoot }))
                    Require(disabled.Registrations.Count == 0 && !Loaded(), "default-disabled-without-code-load");
                using (var recovery = TrustedWidgetDiscovery.Discover(true, true, new[] { sampleRoot }))
                    Require(recovery.Registrations.Count == 0 && !Loaded(), "recovery-bypasses-explicit-opt-in-before-load");
                registry = TrustedWidgetDiscovery.Discover(true, false, new[] { sampleRoot });
                Require(registry.Registrations.Count == 1 && registry.Diagnostics.Count == 0, "reviewed-public-only-sample-discovered");
                sampleType = registry.Registrations.Single().Create.Method.DeclaringType;
                Require(Count("ActiveInstances") == 0 && Count("ActiveTimers") == 0, "definition-has-no-live-resources");
                Require(TrustedWidgetSettings.ReadAndApply(registry, config), "initial-declarative-settings");
                app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var settings = new Settings { Language = "en_US", EnableSysTray = false, EnableMenuExtraClock = true,
                    EnableMenuExtraVolume = false, EnableMenuExtraSearch = false, EnableMenuExtraActionCenter = false,
                    };
                SyntheticSettings.Publish(settings);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher);
                shell = new(settings); widgets = new(facade, registry);
                inbox = new(facade, shell, null, settings, widgets: widgets); inbox.Start();
                surface = new HorizontalRegionHost { Height = 48 };
                surface.Configure(new[] { "clock" }, Array.Empty<string>(), new[] { "compatibility" });
                var body = new StackPanel { Margin = new Thickness(18) };
                body.Children.Add(new TextBlock { Text = "Trusted local widget — 制作", Foreground = Brushes.White, FontSize = 20, Margin = new Thickness(0, 0, 0, 12) });
                body.Children.Add(surface);
                body.Children.Add(new TextBlock { Text = "API 1 · Local UTC offset · Reviewed opt-in", Foreground = Brushes.White, Margin = new Thickness(0, 14, 0, 0) });
                var crop = new Border { Background = Brushes.DimGray, Child = body };
                var work = SystemParameters.WorkArea;
                window = new Window { Content = crop, Width = 700, Height = 190, Left = work.Left + 24, Top = work.Top + 24,
                    ShowInTaskbar = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Title = "Synthetic widget authoring" };
                var bar = new Bar(); var unused = new Grid();
                void Refresh() { Require(widgets.Refresh(bar, unused, "synthetic-primary", surface).Count == 0, "production-host-refresh"); surface.Refresh(); }
                void Configure(bool enabled, string label, int offset)
                {
                    File.WriteAllText(configFile, Configuration(enabled, label, offset));
                    byte[] expected = File.ReadAllBytes(configFile);
                    Require(TrustedWidgetSettings.ReadAndApply(registry, config), "declarative-settings-applied"); Refresh();
                    Require(File.ReadAllBytes(configFile).AsSpan().SequenceEqual(expected), "configuration-apply-never-rewrites-input");
                }
                TextBlock SampleView() => Descendants<TextBlock>(surface).Single(t => t.Text.StartsWith("Lugano", StringComparison.Ordinal) || t.Text.StartsWith("West", StringComparison.Ordinal));
                app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        window.Show(); window.Activate(); Refresh(); await ComponentScenario.Present(window);
                        var builtinClock = Descendants<Clock>(surface).Single();
                        for (int cycle = 0; cycle < 2; cycle++)
                        {
                            var view = SampleView(); int before = Count("Ticks"); await Until(() => Count("Ticks") > before);
                            Require(Count("ActiveTimers") == 1 && Count("ActiveInstances") == 1, "one-instance-and-ticking-timer-" + cycle);
                            Configure(true, "West " + cycle, -300); await ComponentScenario.Present(window);
                            Require(ReferenceEquals(view, SampleView()) && view.Text.StartsWith("West " + cycle) && ReferenceEquals(builtinClock, Descendants<Clock>(surface).Single()), "in-place-reconfigure-retains-builtin-" + cycle);
                            Configure(false, "West " + cycle, -300); await Stopped("disabled-" + cycle);
                            Require(!view.IsLoaded && view.Text == "", "disabled-view-detached-" + cycle);
                            Configure(true, "Lugano — 制作", 60); await ComponentScenario.Present(window);
                            Require(!ReferenceEquals(view, SampleView()), "reenable-has-independent-instance-" + cycle);
                            widgets.Remove(bar); widgets.Remove(bar); await Stopped("removed-twice-" + cycle);
                            Require(!Descendants<TextBlock>(surface).Any(t => t.Text.StartsWith("Lugano")), "removed-without-stale-controls-" + cycle);
                            Refresh(); await ComponentScenario.Present(window); builtinClock = Descendants<Clock>(surface).Single();
                        }
                        await Capture("");
                        int ticks = Count("Ticks"); var retained = SampleView();
                        report["restart"] = await TraySettingsNamesScenario.RestartExplorer();
                        await Until(() => Count("Ticks") > ticks); await ComponentScenario.Present(window);
                        Require(ReferenceEquals(retained, SampleView()) && Count("ActiveTimers") == 1 && Count("ActiveInstances") == 1, "explorer-restart-preserves-single-instance");
                        await Capture("-restarted");
                        widgets.Remove(bar); await Stopped("final-removal");
                        Require(File.ReadAllText(configFile) == original && preserved.All(p => File.ReadAllBytes(p.Key).AsSpan().SequenceEqual(p.Value)), "synthetic-profile-bytes-preserved");
                        Require(!Directory.Exists(ApplicationIdentity.Profile.LocalDirectory) && !Directory.Exists(ApplicationIdentity.Profile.RoamingDirectory), "canonical-profile-untouched");
                        Require(registry.Diagnostics.Count == 0, "no-hidden-widget-failures");
                        report["status"] = "passed";
                    }
                    catch (Exception error) { report["failure"] = new { check = active, type = error.GetType().Name, hresult = error.HResult }; }
                    finally { CleanupSurfaces(); Cleanup("window-close", () => window.Close()); window = null; app.Shutdown(); }
                });
                app.Run();
                async Task Until(Func<bool> ready)
                {
                    var watch = Stopwatch.StartNew();
                    while (!ready()) { if (watch.Elapsed > TimeSpan.FromSeconds(5)) throw new TimeoutException("sample timer readiness"); await Task.Delay(50); }
                }
                async Task Stopped(string id)
                {
                    Require(Count("ActiveTimers") == 0 && Count("ActiveInstances") == 0, "zero-owned-resources-" + id);
                    int before = Count("Ticks"); await Task.Delay(600);
                    Require(Count("Ticks") == before, "observed-ticks-stopped-" + id);
                    states.Add(new { stage = id, activeInstances = Count("ActiveInstances"), activeTimers = Count("ActiveTimers"), ticks = before });
                }
                async Task Capture(string suffix)
                {
                    window.Activate(); await ComponentScenario.Present(window);
                    var view = SampleView(); Keyboard.Focus(view); await ComponentScenario.Present(window);
                    Require(view.IsKeyboardFocused && view.IsVisible && view.ActualWidth >= view.MinWidth && view.ActualHeight > 0, "visible-keyboard-focus-and-layout" + suffix);
                    var uia = await ProgramsRecoveryScenario.Uia(window);
                    Require(uia.Any(row => row.Name.StartsWith("Lugano — 制作") && !row.Offscreen), "visible-localized-uia" + suffix);
                    string prefix = "widget-sdk-sample" + suffix + "-" + scale;
                    File.WriteAllText(Path.Combine(output, prefix + ".uia.json"), JsonSerializer.Serialize(uia));
                    report["capture" + suffix] = await TaskSurfaceCapture.Capture(window, crop, false, output, prefix + ".png", options);
                }
            }
            catch (Exception error) { report["failure"] = new { check = active, type = error.GetType().Name, hresult = error.HResult }; }
            finally
            {
                CleanupSurfaces();
                Cleanup("window-close", () => window?.Close());
                Cleanup("private-input-cleanup", () => { if (Directory.Exists(input)) Directory.Delete(input, true); });
                if (awareness != IntPtr.Zero) HostedDesktopNative.SetThreadDpiAwarenessContext(awareness);
                report["cleanupFailures"] = cleanup; report["checks"] = checks; report["states"] = states;
                report["coverage"] = "Reviewed physical console and production widget components; no installer or fresh guest claim.";
                if (cleanup.Count != 0) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "WidgetSdkSample-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static string Configuration(bool enabled, string label, int offset) => "schema=1\n[widget.external-sample]\nenabled=" + (enabled ? "true" : "false") + "\nlabel=\"" + label + "\"\noffset-minutes=" + offset + "\nformat=\"HH:mm:ss\"\n";
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            { var child = VisualTreeHelper.GetChild(root, i); if (child is T value) yield return value; foreach (var nested in Descendants<T>(child)) yield return nested; }
        }
        private sealed class Bar : IMenuBar
        {
            public IntPtr GetHandle() => IntPtr.Zero; public bool GetIsPrimaryDisplay() => true;
            public MenuBarDimensions GetDimensions() => new(); public void PeekDuringAutoHide(int msToPeek = 1000) { }
        }
    }
}
