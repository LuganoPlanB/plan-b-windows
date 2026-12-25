// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace PlanBDesktop.Testing
{
    // This exact file runs with original and current production assemblies.
    // Each event calls the production ApplicationInfo label getter used by the
    // corresponding Programs binding. No cached label or test resolver substitutes.
    internal static class DesktopComparisonWorkload
    {
        internal static int RunPhysical(Dictionary<string, string> options, string assemblyPrefix = "PlanBDesktop")
        {
            if (!PhysicalDesktopAuthorization.IsPhysical) throw new InvalidOperationException("physical-comparison-authorization");
            string output = options["output-directory"]; Directory.CreateDirectory(output);
            PublishSettings(assemblyPrefix);
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "DesktopComparison", ["cleanupFailures"] = Array.Empty<string>() };
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Dispatcher.InvokeAsync(async () =>
            {
                try { await Run(output, options["binary-directory"], app, assemblyPrefix); report["status"] = "passed"; report["checks"] = new[] { "production-getter-cold", "production-getter-warm", "observed-frames", "exact-workload-counts" }; }
                catch (Exception error) { report["failureType"] = error.GetType().Name; }
                finally { app.Shutdown(); }
            });
            app.Run();
            File.WriteAllText(Path.Combine(output, "DesktopComparison-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report));
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static void PublishSettings(string assemblyPrefix)
        {
            var common = Assembly.Load(assemblyPrefix + ".Common"); var type = common.GetType(assemblyPrefix + ".Common.Settings", true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var startupField = type.GetField("_startup", flags);
            if (startupField != null)
            {
                var startup = startupField.GetValue(null); var published = startup.GetType().GetField("published", BindingFlags.Instance | BindingFlags.NonPublic);
                if (published.GetValue(startup) != null) throw new InvalidOperationException("settings-loaded-before-isolation");
                var settings = Activator.CreateInstance(type);
                Activator.CreateInstance(common.GetType(assemblyPrefix + ".Common.SettingsConfiguration", true), settings, Array.Empty<string>(),
                    typeof(DesktopComparisonWorkload).GetMethod(nameof(IgnoreSave), BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(type).Invoke(null, null));
                published.SetValue(startup, settings); type.GetProperty("Language").SetValue(settings, "en_US");
            }
            else
            {
                var instance = type.GetField("instance", flags); var initializing = type.GetField("_isInitializing", flags);
                if (instance == null || initializing == null || instance.GetValue(null) != null) throw new InvalidOperationException("historical-settings-bootstrap");
                initializing.SetValue(null, true); var settings = Activator.CreateInstance(type); instance.SetValue(null, settings);
                type.GetProperty("Language").SetValue(settings, "en_US");
            }
        }
        private static Action<T> IgnoreSave<T>() => _ => { };
        internal static async Task Run(string output, string binaries, System.Windows.Application app, string assemblyPrefix = "PlanBDesktop")
        {
            var assembly = Assembly.LoadFrom(Path.Combine(binaries, assemblyPrefix + ".AppGrabber.dll"));
            var type = assembly.GetType(assemblyPrefix + ".AppGrabber.ApplicationInfo", true);
            var label = type.GetProperty("DisplayName") ?? type.GetProperty("Name");
            var definitions = new[] { "explorer.exe", "Code.exe", "firefox.exe", "chrome.exe", "msedge.exe", "WindowsTerminal.exe", "WINWORD.EXE", "EXCEL.EXE", "POWERPNT.EXE", "Unavailable.exe" };
            var panel = new StackPanel { Margin = new Thickness(12) };
            var text = Enumerable.Range(0, 20).Select(_ => new TextBlock { Foreground = Brushes.White }).ToArray();
            foreach (var row in text) panel.Children.Add(row);
            var work = SystemParameters.WorkArea;
            var window = new Window { Content = panel, Background = Brushes.DimGray, Width = 480, Height = Math.Min(600, work.Height - 30),
                Left = work.Left + 20, Top = work.Top + 15, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            var samples = new List<object>(); var phases = new List<object>();
            var descriptors = new List<object>();
            int frames = 0; EventHandler render = (_, _) => frames++;
            CompositionTarget.Rendering += render;
            try
            {
                window.Show();
                foreach (string phase in new[] { "cold", "warm" })
                {
                    int frameStart = frames, reads = 0, constructions = 0;
                    var watch = Stopwatch.StartNew();
                    for (int i = 0; phase == "cold" && i < 20; i++)
                    {
                        var descriptor = Activator.CreateInstance(type); constructions++;
                        type.GetProperty("Name").SetValue(descriptor, "Budget-private-2026.xlsx tab-CANARY");
                        type.GetProperty("Path").SetValue(descriptor, @"C:\Synthetic\" + definitions[i % definitions.Length]);
                        type.GetProperty("Target").SetValue(descriptor, @"C:\Synthetic\" + definitions[i % definitions.Length]);
                        descriptors.Add(descriptor);
                    }
                    var latency = new List<double>();
                    for (int cycle = 0; cycle < 50; cycle++)
                    {
                        var elapsed = Stopwatch.StartNew();
                        for (int i = 0; i < descriptors.Count; i++)
                        {
                            text[i].Text = label.GetValue(descriptors[i]) as string; reads++;
                            string expected = label.Name == "Name" ? "Budget-private-2026.xlsx tab-CANARY" : new[] { "Explorer", "Code", "Firefox", "Chrome", "Edge", "Terminal", "Word", "Excel", "PowerPoint", "Unavailable" }[i % 10];
                            if (text[i].Text != expected) throw new InvalidOperationException("comparison-production-label-mismatch");
                        }
                        await app.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Render);
                        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
                        latency.Add(elapsed.Elapsed.TotalMilliseconds);
                        await Task.Delay(20);
                        using var process = Process.GetCurrentProcess(); process.Refresh();
                        samples.Add(new { phase, cycle, labelReads = reads, dispatcherMs = latency[^1], process.PrivateMemorySize64, managedBytes = GC.GetTotalMemory(false), frames });
                    }
                    if (reads != 1000 || constructions != (phase == "cold" ? 20 : 0) || frames == frameStart) throw new InvalidOperationException("comparison-workload-not-executed");
                    phases.Add(new { phase, constructions, labelReads = reads, renderedFrames = frames - frameStart, elapsedMs = watch.Elapsed.TotalMilliseconds,
                        dispatcherMaxMs = latency.Max(), dispatcherMedianMs = latency.OrderBy(v => v).ElementAt(25) });
                }
                File.WriteAllText(Path.Combine(output, "desktop-comparison.json"), JsonSerializer.Serialize(new {
                    status = "passed", workload = "20 descriptors x 50 production label getter calls per cold/warm phase; 20ms frame opportunity",
                    workloadSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", definitions)))),
                    process = Environment.ProcessId, productionGetter = type.FullName + "." + label.Name,
                    binarySha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location))), phases, samples,
                    limitations = "Label-getter/render workload only; no full desktop startup, reload or native metadata operation parity. Cold means first descriptor batch in this process, not filesystem cache eviction."
                }, new JsonSerializerOptions { WriteIndented = true }));
            }
            finally { CompositionTarget.Rendering -= render; window.Close(); }
        }
    }
}
