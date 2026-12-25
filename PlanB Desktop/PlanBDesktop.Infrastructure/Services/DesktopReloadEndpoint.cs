// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;
using Microsoft.Extensions.Hosting;

namespace PlanBDesktop.Infrastructure.Services
{
    // Explicitly registered only by the production Program composition root.
    public sealed class DesktopReloadEndpoint : IHostedService, IDisposable
    {
        private DesktopReloadServer server;
        private readonly object gate = new();
        private bool stopped;
        private Task stopping = Task.CompletedTask;
        private readonly Func<CancellationToken, Task<DesktopReloadResult>> reload;
        private readonly string name;
        public DesktopReloadEndpoint(DesktopConfigurationService configuration) : this(configuration.ReloadRequestedAsync) { }
        internal DesktopReloadEndpoint(Func<CancellationToken, Task<DesktopReloadResult>> reload, string name = null)
        { this.reload = reload; this.name = name; }
        public Task StartAsync(CancellationToken token)
        {
            lock (gate)
            {
                if (server != null || stopped || token.IsCancellationRequested) return Task.CompletedTask;
                try { server = new DesktopReloadServer(reload, name); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                { LifecycleRecovery.Current?.Record("reload endpoint unavailable", error.GetType().Name); }
            }
            return Task.CompletedTask;
        }
        public Task StopAsync(CancellationToken token)
        {
            lock (gate)
            {
                stopped = true;
                if (server != null) { var owned = server; server = null; stopping = owned.DisposeAsync().AsTask(); }
                return stopping;
            }
        }
        public void Dispose() => StopAsync(CancellationToken.None).GetAwaiter().GetResult();
    }
}
