// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class DesktopReloadReceiptTests
    {
        private static DesktopConfigurationSet Set(string source = "schema=1", string identity = "A") => new(new Dictionary<string, TomlReadResult>
        { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes(source)) with { ContentIdentity = identity } });
        private static Task Immediate(TimeSpan _, CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        [Fact]
        public async Task SuccessAndDedupReturnOnlyAnActuallyPublishedRevision()
        {
            int calls = 0;
            using var reload = new DesktopConfigurationReload(_ => Task.FromResult(Set()), (_, lease) =>
            { lease.TryPublish(() => { calls++; return null; }, out var error); return Task.FromResult(error); }, (_, _) => { }, Immediate);
            var first = await reload.RequestAsync(default); var same = await reload.RequestAsync(default);
            Assert.Equal(DesktopReloadStatus.Applied, first.Status); Assert.Equal(64, first.Revision.Length); Assert.Equal(first, same); Assert.Equal(1, calls);
        }
        [Theory]
        [InlineData("invalid")] [InlineData("unpublished")] [InlineData("apply-failed")] [InlineData("deferred")]
        public async Task RejectedOrUnacknowledgedGenerationsNeverReportSuccess(string mode)
        {
            ConfigurationReloadLease saved = null;
            using var reload = new DesktopConfigurationReload(_ => Task.FromResult(Set(mode == "invalid" ? "schema=9" : "schema=1")), (_, lease) =>
            {
                saved = lease;
                if (mode == "unpublished") return Task.FromResult<ConfigurationDiagnostic>(null);
                lease.TryPublish(() => new("desktop.toml", 1, 1, "$", mode == "deferred" ? "configuration-deferred" : "configuration-apply-failed"), out var error);
                return Task.FromResult(error);
            }, (_, _) => { }, Immediate);
            var result = await reload.RequestAsync(default);
            Assert.NotEqual(DesktopReloadStatus.Applied, result.Status); Assert.Null(result.Revision);
            if (saved != null) Assert.False(saved.TryPublish(() => throw new InvalidOperationException("late publication"), out _));
        }
        [Fact]
        public async Task CancelingQueuedPublicationPermanentlyRevokesItsLease()
        {
            var queued = new TaskCompletionSource<ConfigurationReloadLease>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool applied = false;
            using var cancel = new CancellationTokenSource();
            using var reload = new DesktopConfigurationReload(_ => Task.FromResult(Set()), async (_, lease) =>
            { queued.SetResult(lease); await release.Task; lease.TryPublish(() => { applied = true; return null; }, out var error); return error; }, (_, _) => { }, Immediate);
            var work = reload.RequestAsync(cancel.Token);
            try
            {
                var lease = await queued.Task.WaitAsync(TimeSpan.FromSeconds(5)); cancel.Cancel();
                release.SetResult(); var result = await work.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.NotEqual(DesktopReloadStatus.Applied, result.Status); Assert.False(applied);
                Assert.False(lease.TryPublish(() => { applied = true; return null; }, out _)); Assert.False(applied);
            }
            finally { release.TrySetResult(); await work.WaitAsync(TimeSpan.FromSeconds(5)); }
        }
        [Fact]
        public async Task ReentrantInvalidationCannotAcknowledgeAStaleRequest()
        {
            DesktopConfigurationReload reload = null; Task follow = null; int calls = 0;
            reload = new(_ => Task.FromResult(Set()), (_, lease) =>
            {
                lease.TryPublish(() => { if (++calls == 1) follow = reload.ReloadAsync(); return null; }, out var error);
                return Task.FromResult(error);
            }, (_, _) => { }, Immediate);
            using (reload)
            {
                var result = await reload.RequestAsync(default);
                Assert.Equal(DesktopReloadStatus.Superseded, result.Status); Assert.Null(result.Revision);
                await follow.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(DesktopReloadStatus.Applied, (await reload.RequestAsync(default)).Status);
            }
        }
        [Fact]
        public async Task ShutdownRevokesPendingAndFutureRequests()
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var reload = new DesktopConfigurationReload(async token => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); return Set(); }, (_, _) => throw new InvalidOperationException(), (_, _) => { }, Immediate);
            var work = reload.RequestAsync(default); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); reload.Dispose();
            Assert.Equal(DesktopReloadStatus.Stopped, (await work.WaitAsync(TimeSpan.FromSeconds(5))).Status);
            Assert.Equal(DesktopReloadStatus.Stopped, (await reload.RequestAsync(default)).Status);
        }
    }
}
