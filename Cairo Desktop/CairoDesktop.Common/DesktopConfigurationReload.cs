// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CairoDesktop.Common
{
    // Parsed off-dispatcher. Compilation against current preferences and native
    // publication belong to the owning UI participant, under the generation lease.
    internal sealed class DesktopConfigurationSet
    {
        internal IReadOnlyDictionary<string, TomlReadResult> Files { get; }
        internal string Identity { get; }
        internal ConfigurationDiagnostic Diagnostic { get; }
        internal bool Transient { get; }
        internal DesktopConfigurationSet(IDictionary<string, TomlReadResult> files)
        {
            Files = new ReadOnlyDictionary<string, TomlReadResult>(new Dictionary<string, TomlReadResult>(files, StringComparer.Ordinal));
            Diagnostic = Files.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value.Diagnostic).FirstOrDefault(d => d != null);
            Transient = Files.Values.Any(f => f.Diagnostic?.Code == "file-unreadable");
            Identity = string.Join("|", Files.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
                p.Key + ":" + (p.Value.Missing ? "missing" : p.Value.ContentIdentity ?? p.Value.Diagnostic?.Code ?? "unknown")));
        }
    }

    internal sealed class ConfigurationReloadLease
    {
        private readonly DesktopConfigurationReload owner;
        private readonly string identity;
        internal long Generation { get; }
        internal bool Published { get; private set; }
        internal ConfigurationReloadLease(DesktopConfigurationReload owner, long generation, string identity = null)
        { this.owner = owner; Generation = generation; this.identity = identity; }
        // Call on the UI thread after dispatch, immediately around synchronous
        // preflight/application. Invalidation and publication have one boundary.
        internal bool TryPublish(Func<ConfigurationDiagnostic> publish, out ConfigurationDiagnostic diagnostic)
        {
            bool current = owner.TryPublish(Generation, identity, publish, out diagnostic);
            Published = identity != null && current && diagnostic == null;
            return current;
        }
    }

    internal sealed class DesktopConfigurationReload : IDisposable
    {
        internal static readonly TimeSpan QuietPeriod = TimeSpan.FromMilliseconds(250);
        internal static readonly TimeSpan StabilityPeriod = TimeSpan.FromMilliseconds(250);
        private const int Attempts = 4;
        private readonly object gate = new();
        private readonly SemaphoreSlim readerGate = new(1, 1);
        private readonly HashSet<Task> running = new();
        private readonly Func<CancellationToken, Task<DesktopConfigurationSet>> read;
        private readonly Func<DesktopConfigurationSet, ConfigurationReloadLease, Task<ConfigurationDiagnostic>> publish;
        private readonly Action<ConfigurationDiagnostic, ConfigurationReloadLease> report;
        private readonly Func<TimeSpan, CancellationToken, Task> delay;
        private CancellationTokenSource pending;
        private long generation;
        private bool disposed;
        private string lastGood;
        internal Task Completion { get { lock (gate) return Task.WhenAll(running.ToArray()); } }

        internal DesktopConfigurationReload(Func<CancellationToken, Task<DesktopConfigurationSet>> read,
            Func<DesktopConfigurationSet, ConfigurationReloadLease, Task<ConfigurationDiagnostic>> publish,
            Action<ConfigurationDiagnostic, ConfigurationReloadLease> report, Func<TimeSpan, CancellationToken, Task> delay = null)
        {
            this.read = read ?? throw new ArgumentNullException(nameof(read));
            this.publish = publish ?? throw new ArgumentNullException(nameof(publish));
            this.report = report ?? throw new ArgumentNullException(nameof(report));
            this.delay = delay ?? ((span, token) => Task.Delay(span, token));
        }

        internal Task ReloadAsync()
        {
            lock (gate)
            {
                if (disposed) return Task.CompletedTask;
                pending?.Cancel();
                var cancellation = new CancellationTokenSource();
                pending = cancellation;
                long version = ++generation;
                // Even explicit reload never reads files on the caller's UI thread.
                var task = Task.Run(() => RunAsync(version, cancellation));
                running.Add(task);
                _ = task.ContinueWith(completed => { lock (gate) running.Remove(completed); },
                    CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return task;
            }
        }

        internal bool TryPublish(long version, string identity, Func<ConfigurationDiagnostic> action, out ConfigurationDiagnostic diagnostic)
        {
            lock (gate)
            {
                diagnostic = null;
                if (disposed || version != generation) return false;
                // A failed/throwing participant may have partially changed state.
                // Never suppress a restoration based on the previous identity.
                if (identity != null) lastGood = null;
                diagnostic = action();
                // Settings notifications can reentrantly invalidate this lease.
                // Its successful mutation still defines the visible identity.
                if (identity != null && diagnostic == null) lastGood = identity;
                return true;
            }
        }

        private async Task RunAsync(long version, CancellationTokenSource cancellation)
        {
            var token = cancellation.Token;
            bool entered = false;
            try
            {
                await delay(QuietPeriod, token).ConfigureAwait(false);
                await readerGate.WaitAsync(token).ConfigureAwait(false);
                entered = true;
                DesktopConfigurationSet previous = null;
                ConfigurationDiagnostic readDiagnostic = null;
                for (int attempt = 0; attempt < Attempts; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    var current = await read(token).ConfigureAwait(false);
                    readDiagnostic = current.Diagnostic;
                    token.ThrowIfCancellationRequested();
                    if (!current.Transient && previous?.Identity == current.Identity)
                    {
                        if (current.Diagnostic != null) { Notify(version, current.Diagnostic); return; }
                        lock (gate)
                        {
                            if (disposed || version != generation) return;
                            if (lastGood == current.Identity) { Report(version, null); return; }
                        }
                        var lease = new ConfigurationReloadLease(this, version, current.Identity);
                        ConfigurationDiagnostic diagnostic;
                        try { diagnostic = await publish(current, lease).ConfigureAwait(false); }
                        catch
                        {
                            // An unacknowledged or throwing publisher cannot
                            // establish which snapshot remains visible.
                            lock (gate) lastGood = null;
                            throw;
                        }
                        lock (gate)
                        {
                            if (!lease.Published || diagnostic != null) lastGood = null;
                            if (disposed || version != generation) return;
                            if (diagnostic == null && !lease.Published)
                                diagnostic = new("desktop.toml", 1, 1, "$", "configuration-not-published");
                            Report(version, diagnostic);
                        }
                        return;
                    }
                    previous = current.Transient ? null : current;
                    if (attempt + 1 < Attempts) await delay(StabilityPeriod, token).ConfigureAwait(false);
                }
                Notify(version, readDiagnostic ?? new("desktop.toml", 1, 1, "$", "configuration-not-stable"));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception) { Notify(version, new("desktop.toml", 1, 1, "$", "configuration-reload-failed")); }
            finally
            {
                if (entered) readerGate.Release();
                lock (gate) { if (ReferenceEquals(pending, cancellation)) pending = null; }
                cancellation.Dispose();
            }
        }

        private void Notify(long version, ConfigurationDiagnostic diagnostic)
        {
            lock (gate) { if (!disposed && version == generation) Report(version, diagnostic); }
        }

        // A report may queue UI work; the receiver must use its lease on that
        // dispatcher too. Diagnostics must never fault an unobserved event task.
        private void Report(long version, ConfigurationDiagnostic diagnostic)
        {
            try { report(diagnostic, new(this, version)); }
            catch { /* The next explicit reload can retry diagnostics. */ }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                ++generation;
                pending?.Cancel();
            }
            // In-flight OS reads may finish later; generation checks reject them.
            // The semaphore is retained until those reads release it.
        }
    }
}
