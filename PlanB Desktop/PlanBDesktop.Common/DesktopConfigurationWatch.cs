// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PlanBDesktop.Common
{
    // Application-lifetime adapter. Config and its selected palette directory
    // are subscribed, never profile ancestors. Safe reattachment discovers a missing directory
    // and reconciles lost notifications/overflow without trusting event payloads.
    internal sealed class DesktopConfigurationWatch : IDisposable
    {
        private readonly object gate = new();
        private readonly DesktopConfigurationFiles files;
        private readonly DesktopConfigurationReload reload;
        private readonly CancellationTokenSource stop = new();
        private readonly Func<TimeSpan, CancellationToken, Task> delay;
        private FileSystemWatcher watcher;
        private FileSystemWatcher paletteWatcher;
        private bool disposed;
        internal Task Completion { get; }

        internal DesktopConfigurationWatch(string root,
            Func<DesktopConfigurationSet, ConfigurationReloadLease, Task<ConfigurationDiagnostic>> publish,
            Action<ConfigurationDiagnostic, ConfigurationReloadLease> report,
            Func<TimeSpan, CancellationToken, Task> delay = null)
        {
            files = new DesktopConfigurationFiles(root);
            this.delay = delay ?? ((span, token) => Task.Delay(span, token));
            reload = new DesktopConfigurationReload(_ => Task.FromResult(files.ReadSet()), publish, report, delay);
            Completion = Task.Run(ObserveAsync);
        }

        internal Task ReloadAsync() => reload.ReloadAsync();
        internal Task<DesktopReloadResult> RequestAsync(CancellationToken token) => reload.RequestAsync(token);
        internal Task OverflowAsync() => reload.ReloadAsync();

        internal static bool IsKnownChange(string name) => name != null &&
            DesktopTomlReader.FileNames.Contains(name, StringComparer.OrdinalIgnoreCase);

        private void Changed(string name, string oldName)
        {
            if (IsKnownChange(name) || IsKnownChange(oldName)) _ = ReloadAsync();
        }

        private async Task ObserveAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    lock (gate)
                    {
                        if (disposed) return;
                        watcher?.Dispose();
                        paletteWatcher?.Dispose();
                        watcher = null;
                        paletteWatcher = null;
                        try { watcher = files.Watch(Changed, () => { _ = OverflowAsync(); }); }
                        catch (Exception error) when (error is IOException or Win32Exception or UnauthorizedAccessException or ArgumentException)
                        { /* Safe reader reports the error; never follow a redirect to subscribe. */ }
                        try { paletteWatcher = files.WatchSelectedPalette(() => { _ = ReloadAsync(); }, () => { _ = OverflowAsync(); }); }
                        catch (Exception error) when (error is IOException or Win32Exception or UnauthorizedAccessException or ArgumentException)
                        { /* Polling discovers a missing directory without following redirects. */ }
                    }
                    // Awaiting the bounded reload prevents polling from
                    // invalidating a slow but otherwise coherent generation.
                    await ReloadAsync().ConfigureAwait(false);
                    await delay(TimeSpan.FromSeconds(2), stop.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally { await reload.Completion.ConfigureAwait(false); }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                stop.Cancel();
                watcher?.Dispose();
                paletteWatcher?.Dispose();
                watcher = null;
                reload.Dispose();
            }
        }
    }
}
