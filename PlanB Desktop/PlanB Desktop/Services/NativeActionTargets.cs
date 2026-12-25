// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Infrastructure.Services;
using ManagedShell.WindowsTasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

namespace PlanBDesktop.Services
{
    // UI-owned native adapters. Enumeration does not initialize task tracking,
    // create windows, perform discovery or launch anything.
    internal sealed class NativeActionTargets : DesktopActionTargets
    {
        private readonly NativeWindowSource source;
        public NativeActionTargets(IHost host, IConfiguredApplicationLauncher launcher)
            : this(host, launcher, new NativeWindowSource(host)) { }
        private NativeActionTargets(IHost host, IConfiguredApplicationLauncher launcher, NativeWindowSource source)
            : base(() => Catalog(host), source.Capture, launcher) => this.source = source;

        public override void Dispose() { source.Dispose(); base.Dispose(); }

        private static bool OnUi => System.Windows.Application.Current?.Dispatcher.CheckAccess() == true;
        private static IEnumerable<ApplicationInfo> Catalog(IHost host)
        {
            if (!OnUi) return Array.Empty<ApplicationInfo>();
            var categories = host.Services.GetRequiredService<IAppGrabber>().CategoryList;
            return categories == null || categories.Count > 128 ? Array.Empty<ApplicationInfo>() : categories.SelectMany(category => category).Take(1025).ToArray();
        }

        private sealed class NativeWindowSource : IDisposable
        {
            private readonly IHost host;
            private INotifyCollectionChanged changes;
            private WindowActionLifetime lifetime;
            internal NativeWindowSource(IHost host) => this.host = host;
            private ApplicationWindow[] Current() => host.Services.GetRequiredService<ShellManagerService>()
                .ShellManager.Tasks.GroupedWindows.Cast<ApplicationWindow>().Take(257).ToArray();
            internal IEnumerable<WindowActionCandidate> Capture()
            {
                if (!OnUi) return Array.Empty<WindowActionCandidate>();
                if (changes == null)
                {
                    changes = host.Services.GetRequiredService<ShellManagerService>().ShellManager.Tasks.GroupedWindows as INotifyCollectionChanged;
                    if (changes == null) return Array.Empty<WindowActionCandidate>();
                    lifetime = new WindowActionLifetime(changes);
                }
                var capturedGeneration = lifetime.Generation;
                var windows = Current();
                if (windows.Length > 256) return Array.Empty<WindowActionCandidate>();
                var result = new List<WindowActionCandidate>();
                foreach (var window in windows)
                {
                    var handle = window.Handle;
                    var revision = Revision(handle);
                    if (revision == null) continue;
                    result.Add(new WindowActionCandidate(window, capturedGeneration + ":" + revision, () =>
                    {
                        if (!OnUi || !lifetime.IsCurrent(capturedGeneration) || window.Handle != handle || Revision(handle) != revision) return false;
                        var current = Current();
                        if (current.Length > 256 || !current.Any(item => ReferenceEquals(item, window))) return false;
                        window.BringToFront();
                        return true;
                    }));
                }
                return lifetime.IsCurrent(capturedGeneration) ? result : Array.Empty<WindowActionCandidate>();
            }
            public void Dispose()
            {
                lifetime?.Dispose();
                lifetime = null;
                changes = null;
            }
        }

        private static string Revision(IntPtr window)
        {
            try
            {
                if (window == IntPtr.Zero || !IsWindow(window)) return null;
                GetWindowThreadProcessId(window, out uint pid);
                if (pid == 0) return null;
                using var process = Process.GetProcessById(checked((int)pid));
                return window.ToInt64() + ":" + pid + ":" + process.StartTime.ToUniversalTime().Ticks;
            }
            catch (Exception) { return null; }
        }

        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    }

    internal sealed class ConfiguredApplicationLauncher : IConfiguredApplicationLauncher
    {
        public ConfiguredApplicationLauncher() { }
        public bool Launch(ConfiguredApplicationTarget target)
        {
            // CreateProcess semantics. No shell verb, runas, shortcut resolution,
            // command string, retry, profile mutation or elevation fallback.
            if (target == null || !FileMetadataLookup.TryImagePath(target.Executable, out _)) return false;
            try
            {
                using var process = Process.Start(new ProcessStartInfo(target.Executable)
                {
                    UseShellExecute = false,
                    WorkingDirectory = System.IO.Path.GetDirectoryName(target.Executable)
                });
                return process != null;
            }
            catch (Exception) { return false; }
        }
    }
}
