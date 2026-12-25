// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class DesktopConfigurationReloadTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
        private static DesktopConfigurationSet Set(string text = "schema=1", string identity = "valid") =>
            new(new Dictionary<string, TomlReadResult> { ["desktop.toml"] =
                DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes(text)) with { ContentIdentity = identity } });
        private static DesktopConfigurationSet Missing() => new(new Dictionary<string, TomlReadResult>
            { ["desktop.toml"] = new(Missing: true) });
        private static DesktopConfigurationSet Unreadable() => new(new Dictionary<string, TomlReadResult>
            { ["desktop.toml"] = DesktopTomlReader.Error("desktop.toml", "file-unreadable") });

        private sealed class Clock
        {
            private readonly ConcurrentQueue<TaskCompletionSource> waits = new();
            private readonly SemaphoreSlim ready = new(0);
            internal Task Delay(TimeSpan _, CancellationToken token)
            {
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var registration = token.Register(() => completion.TrySetCanceled(token));
                waits.Enqueue(completion);
                ready.Release();
                return Finish();
                async Task Finish() { try { await completion.Task; } finally { registration.Dispose(); } }
            }
            internal async Task Tick()
            {
                while (true)
                {
                    await ready.WaitAsync().WaitAsync(Timeout);
                    Assert.True(waits.TryDequeue(out var completion));
                    if (completion.TrySetResult()) return;
                }
            }
        }

        private sealed class Rig : IDisposable
        {
            internal readonly Clock Clock = new();
            internal readonly DesktopConfigurationReload Reload;
            internal Func<CancellationToken, Task<DesktopConfigurationSet>> Read;
            internal DesktopConfigurationSet Current = Set();
            internal Func<ConfigurationDiagnostic> Apply = () => null;
            internal int Reads, Publications;
            internal ConfigurationDiagnostic Diagnostic;
            internal Rig()
            {
                Read = _ => Task.FromResult(Current);
                Reload = new DesktopConfigurationReload(token => { Interlocked.Increment(ref Reads); return Read(token); },
                    (_, lease) =>
                    {
                        lease.TryPublish(() => { Publications++; return Apply(); }, out var diagnostic);
                        return Task.FromResult(diagnostic);
                    }, (diagnostic, lease) => lease.TryPublish(() => { Diagnostic = diagnostic; return null; }, out _), Clock.Delay);
            }
            internal async Task Stable()
            {
                var work = Reload.ReloadAsync();
                try { await Clock.Tick(); await Clock.Tick(); await work.WaitAsync(Timeout); }
                finally { if (!work.IsCompleted) Reload.Dispose(); await work.WaitAsync(Timeout); }
            }
            public void Dispose() => Reload.Dispose();
        }

        [Fact]
        public async Task CompletedReloadStillNeedsQueuedDiagnosticDeliveryAndRecoveryRejectsOldReports()
        {
            var clock = new Clock();
            var invalid = Set("schema=1\ntaskbar.labels=[", "invalid");
            var current = invalid;
            var reports = new Queue<Action>();
            ConfigurationDiagnostic observed = null;
            using var reload = new DesktopConfigurationReload(_ => Task.FromResult(current), (_, lease) =>
            {
                lease.TryPublish(() => null, out var diagnostic);
                return Task.FromResult(diagnostic);
            }, (diagnostic, lease) => reports.Enqueue(() => lease.TryPublish(() => { observed = diagnostic; return null; }, out _)), clock.Delay);
            var work = reload.ReloadAsync();
            try
            {
                await clock.Tick(); await clock.Tick(); await work.WaitAsync(Timeout);
                Assert.Null(observed); Assert.Single(reports);
                var invalidReport = reports.Dequeue(); invalidReport();
                Assert.Equal(invalid.Diagnostic, observed);
                current = Set(); work = reload.ReloadAsync();
                invalidReport(); // the superseded report cannot update this generation
                await clock.Tick(); await clock.Tick(); await work.WaitAsync(Timeout);
                Assert.Equal(invalid.Diagnostic, observed); Assert.Single(reports);
                reports.Dequeue()(); Assert.Null(observed);
                invalidReport(); Assert.Null(observed);
            }
            finally { reload.Dispose(); await work.WaitAsync(Timeout); }
        }

        [Fact]
        public async Task BurstCoalescesBeforeReadingAndNoOpDoesNotRepublish()
        {
            using var rig = new Rig();
            var tasks = new List<Task>();
            for (int i = 0; i < 20; i++) tasks.Add(rig.Reload.ReloadAsync());
            try
            {
                await rig.Clock.Tick(); await rig.Clock.Tick();
                await Task.WhenAll(tasks).WaitAsync(Timeout);
                Assert.Equal(2, rig.Reads);
                Assert.Equal(1, rig.Publications);
                await rig.Stable();
                Assert.Equal(1, rig.Publications);
            }
            finally { rig.Dispose(); await Task.WhenAll(tasks).WaitAsync(Timeout); }
        }

        [Fact]
        public async Task MalformedThenRepairToPreviousClearsDiagnosticWithoutRepublishing()
        {
            using var rig = new Rig();
            await rig.Stable();
            rig.Current = Set("schema=1\nsecret='Budget-private-2026.xlsx", "invalid");
            await rig.Stable();
            Assert.NotNull(rig.Diagnostic);
            Assert.DoesNotContain("Budget-private", rig.Diagnostic.ToString());
            Assert.Equal(1, rig.Publications);
            rig.Current = Set();
            await rig.Stable();
            Assert.Null(rig.Diagnostic);
            Assert.Equal(1, rig.Publications);
        }

        [Fact]
        public async Task FailedApplyNeverBecomesLastGoodAndExplicitReloadRetries()
        {
            using var rig = new Rig();
            rig.Apply = () => new("desktop.toml", 2, 1, "taskbar.labels", "apply-failed");
            await rig.Stable();
            Assert.Equal("apply-failed", rig.Diagnostic.Code);
            rig.Apply = () => null;
            await rig.Stable();
            Assert.Null(rig.Diagnostic);
            Assert.Equal(2, rig.Publications);
            await rig.Stable();
            Assert.Equal(2, rig.Publications);
        }

        [Fact]
        public async Task RenameGapDoesNotRestoreButConfirmedDeletionRestoresLowerLayer()
        {
            using var rig = new Rig();
            await rig.Stable();
            rig.Current = Missing();
            var work = rig.Reload.ReloadAsync();
            try
            {
                await rig.Clock.Tick(); // quiet: missing first probe
                await rig.Clock.Tick(); // first stability: replacement is observed on next probe
                // Reading is deliberately controlled instead of relying on timer ordering.
                await work.WaitAsync(Timeout);
                Assert.Equal(2, rig.Publications); // confirmed removal after two missing probes
                rig.Current = Set(identity: "replacement");
                await rig.Stable();
                Assert.Equal(3, rig.Publications);
                int reads = 0;
                rig.Read = _ => Task.FromResult(++reads == 1 ? Missing() : rig.Current);
                work = rig.Reload.ReloadAsync();
                await rig.Clock.Tick(); await rig.Clock.Tick(); await rig.Clock.Tick();
                await work.WaitAsync(Timeout);
                Assert.Equal(3, rig.Publications); // one missing observation was never published
            }
            finally { rig.Dispose(); await work.WaitAsync(Timeout); }
        }

        [Fact]
        public async Task ChangingSetAndSharingFailuresHaveBoundedRetries()
        {
            using var rig = new Rig();
            rig.Current = Unreadable();
            var work = rig.Reload.ReloadAsync();
            try
            {
                for (int i = 0; i < 4; i++) await rig.Clock.Tick();
                await work.WaitAsync(Timeout);
                Assert.Equal(4, rig.Reads);
                Assert.Equal("file-unreadable", rig.Diagnostic.Code);
                Assert.Equal(0, rig.Publications);
                int reads = 0;
                rig.Read = _ => Task.FromResult(++reads == 1 ? Unreadable() : Set());
                work = rig.Reload.ReloadAsync();
                await rig.Clock.Tick(); await rig.Clock.Tick(); await rig.Clock.Tick();
                await work.WaitAsync(Timeout);
                Assert.Equal(1, rig.Publications);
                Assert.Null(rig.Diagnostic);
                rig.Read = _ => Task.FromResult(Set(identity: (++reads).ToString()));
                work = rig.Reload.ReloadAsync();
                for (int i = 0; i < 4; i++) await rig.Clock.Tick();
                await work.WaitAsync(Timeout);
                Assert.Equal(1, rig.Publications);
                Assert.Equal("configuration-not-stable", rig.Diagnostic.Code);
            }
            finally { rig.Dispose(); await work.WaitAsync(Timeout); }
        }

        [Fact]
        public async Task ChangesBetweenWholeSetProbesCannotPublishMixedFiles()
        {
            using var rig = new Rig();
            int reads = 0;
            var badLast = new DesktopConfigurationSet(new Dictionary<string, TomlReadResult>
            {
                ["desktop.toml"] = Set().Files["desktop.toml"],
                ["rules.toml"] = DesktopTomlReader.Parse("rules.toml", Encoding.UTF8.GetBytes("schema=2")) with { ContentIdentity = "bad-last" }
            });
            rig.Read = _ => Task.FromResult(++reads == 1 ? Set() : badLast);
            var work = rig.Reload.ReloadAsync();
            try
            {
                await rig.Clock.Tick(); await rig.Clock.Tick(); await rig.Clock.Tick();
                await work.WaitAsync(Timeout);
                Assert.Equal(0, rig.Publications);
                Assert.Equal("rules.toml", rig.Diagnostic.File);
            }
            finally { rig.Dispose(); await work.WaitAsync(Timeout); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task LateReadAfterInvalidationOrShutdownCannotPublish(bool shutdown)
        {
            using var rig = new Rig();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<DesktopConfigurationSet>(TaskCreationOptions.RunContinuationsAsynchronously);
            rig.Read = _ => { entered.TrySetResult(); return release.Task; }; // OS read ignores cancellation
            Task first = rig.Reload.ReloadAsync(), second = Task.CompletedTask;
            try
            {
                await rig.Clock.Tick(); await entered.Task.WaitAsync(Timeout);
                if (shutdown) rig.Dispose();
                else { rig.Read = _ => Task.FromResult(Set(identity: "latest")); second = rig.Reload.ReloadAsync(); }
                release.TrySetResult(Set(identity: "stale"));
                await first.WaitAsync(Timeout);
                Assert.Equal(0, rig.Publications);
                if (!shutdown)
                {
                    await rig.Clock.Tick(); await rig.Clock.Tick(); await second.WaitAsync(Timeout);
                    Assert.Equal(1, rig.Publications);
                }
                else await rig.Reload.ReloadAsync().WaitAsync(Timeout);
            }
            finally { release.TrySetResult(Set()); rig.Dispose(); await Task.WhenAll(first, second).WaitAsync(Timeout); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task QueuedUiCompletionUsesLeaseAfterDispatchAndRejectsStaleGeneration(bool shutdown)
        {
            var clock = new Clock();
            var queued = new TaskCompletionSource<ConfigurationReloadLease>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int mutations = 0, calls = 0;
            using var reload = new DesktopConfigurationReload(_ => Task.FromResult(Set()), async (set, lease) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    queued.TrySetResult(lease);
                    await release.Task;
                    Assert.False(lease.TryPublish(() => { mutations++; return null; }, out _));
                }
                else Assert.True(lease.TryPublish(() => { mutations++; return null; }, out _));
                return null;
            }, (_, _) => { }, clock.Delay);
            Task work = reload.ReloadAsync(), next = Task.CompletedTask;
            try
            {
                await clock.Tick(); await clock.Tick();
                await queued.Task.WaitAsync(Timeout);
                if (shutdown) reload.Dispose();
                else next = reload.ReloadAsync();
                release.TrySetResult();
                await work.WaitAsync(Timeout);
                Assert.Equal(0, mutations);
                if (!shutdown)
                {
                    await clock.Tick(); await clock.Tick(); await next.WaitAsync(Timeout);
                    Assert.Equal(1, mutations);
                }
            }
            finally { reload.Dispose(); release.TrySetResult(); await Task.WhenAll(work, next).WaitAsync(Timeout); }
        }

        [Fact]
        public async Task PublisherMustAcknowledgeActualPublicationAndThrowingCallbacksCanRetry()
        {
            var clock = new Clock();
            int calls = 0;
            ConfigurationDiagnostic last = null;
            using var reload = new DesktopConfigurationReload(_ => Task.FromResult(Set()), (set, lease) =>
            {
                calls++;
                if (calls == 1) throw new InvalidOperationException("synthetic");
                if (calls > 2) lease.TryPublish(() => null, out _);
                return Task.FromResult<ConfigurationDiagnostic>(null);
            }, (d, _) => last = d, clock.Delay);
            for (int i = 1; i <= 3; i++)
            {
                var work = reload.ReloadAsync();
                try { await clock.Tick(); await clock.Tick(); await work.WaitAsync(Timeout); }
                finally { if (!work.IsCompleted) reload.Dispose(); await work.WaitAsync(Timeout); }
                Assert.Equal(i, calls);
                if (i == 1) Assert.Equal("configuration-reload-failed", last.Code);
                else if (i == 2) Assert.Equal("configuration-not-published", last.Code);
                else Assert.Null(last);
            }
        }

        [Fact]
        public async Task ReportingFailureDoesNotFaultEventTasksOrPreventFutureReload()
        {
            int reports = 0;
            using var reload = new DesktopConfigurationReload(_ => Task.FromResult(Set()), (set, lease) =>
            {
                lease.TryPublish(() => null, out var diagnostic);
                return Task.FromResult(diagnostic);
            }, (_, _) => { reports++; throw new InvalidOperationException("synthetic reporter"); },
                (_, token) => Task.CompletedTask);
            await reload.ReloadAsync().WaitAsync(Timeout);
            await reload.ReloadAsync().WaitAsync(Timeout);
            Assert.Equal(2, reports);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ReturnToPreviousDuringSuccessfulPublicationRestoresActualVisibleState(bool reentrant)
        {
            var clock = new Clock();
            var mutated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            DesktopConfigurationSet current = Set(identity: "A");
            string visible = null;
            int publications = 0;
            Task restore = Task.CompletedTask;
            DesktopConfigurationReload reload = null;
            reload = new DesktopConfigurationReload(_ => Task.FromResult(current), async (set, lease) =>
            {
                lease.TryPublish(() =>
                {
                    visible = set.Identity;
                    publications++;
                    if (set.Identity.EndsWith(":B") && reentrant)
                    {
                        current = Set(identity: "A");
                        restore = reload.ReloadAsync();
                    }
                    return null;
                }, out var diagnostic);
                if (set.Identity.EndsWith(":B"))
                {
                    mutated.TrySetResult();
                    await release.Task;
                }
                return diagnostic;
            }, (_, lease) => lease.TryPublish(() => null, out _), clock.Delay);
            Task first = reload.ReloadAsync(), second = Task.CompletedTask;
            try
            {
                await clock.Tick(); await clock.Tick(); await first.WaitAsync(Timeout);
                Assert.EndsWith(":A", visible);
                current = Set(identity: "B");
                second = reload.ReloadAsync();
                await clock.Tick(); await clock.Tick(); await mutated.Task.WaitAsync(Timeout);
                Assert.EndsWith(":B", visible); // mutation occurred before callback completion
                if (!reentrant) { current = Set(identity: "A"); restore = reload.ReloadAsync(); }
                release.TrySetResult();
                await second.WaitAsync(Timeout);
                await clock.Tick(); await clock.Tick(); await restore.WaitAsync(Timeout);
                Assert.EndsWith(":A", visible);
                Assert.Equal(3, publications);
                var noOp = reload.ReloadAsync();
                await clock.Tick(); await clock.Tick(); await noOp.WaitAsync(Timeout);
                Assert.Equal(3, publications); // diagnostic leases did not replace the identity
            }
            finally
            {
                reload.Dispose(); release.TrySetResult();
                await Task.WhenAll(first, second, restore, reload.Completion).WaitAsync(Timeout);
            }
        }

        [Theory]
        [InlineData("unacknowledged")]
        [InlineData("throw-after-success")]
        [InlineData("throw-in-action")]
        [InlineData("failed-action")]
        public async Task UncertainPublicationCannotSuppressRestoration(string failure)
        {
            var clock = new Clock();
            DesktopConfigurationSet current = Set(identity: "A");
            string visible = null;
            int publications = 0;
            using var reload = new DesktopConfigurationReload(_ => Task.FromResult(current), (set, lease) =>
            {
                if (set.Identity.EndsWith(":B") && failure == "unacknowledged")
                { visible = set.Identity; return Task.FromResult<ConfigurationDiagnostic>(null); }
                lease.TryPublish(() =>
                {
                    visible = set.Identity;
                    publications++;
                    if (set.Identity.EndsWith(":B"))
                    {
                        if (failure == "throw-in-action") throw new InvalidOperationException("synthetic");
                        if (failure == "failed-action") return new("desktop.toml", 1, 1, "$", "apply-failed");
                    }
                    return null;
                }, out var diagnostic);
                if (set.Identity.EndsWith(":B") && failure == "throw-after-success") throw new InvalidOperationException("synthetic");
                return Task.FromResult(diagnostic);
            }, (_, lease) => lease.TryPublish(() => null, out _), clock.Delay);
            foreach (string identity in new[] { "A", "B", "A" })
            {
                current = Set(identity: identity);
                var work = reload.ReloadAsync();
                try { await clock.Tick(); await clock.Tick(); await work.WaitAsync(Timeout); }
                finally { if (!work.IsCompleted) reload.Dispose(); await work.WaitAsync(Timeout); }
                Assert.EndsWith(":" + identity, visible);
            }
            Assert.Equal(failure == "unacknowledged" ? 2 : 3, publications);
        }

        [Fact]
        public async Task PersistentUnreadableLastFileRetainsSafeLocatedDiagnostic()
        {
            using var rig = new Rig();
            var expected = new ConfigurationDiagnostic("rules.toml", 1, 1, "$", "file-unreadable");
            rig.Current = new(new Dictionary<string, TomlReadResult>
            {
                ["desktop.toml"] = Set().Files["desktop.toml"],
                ["rules.toml"] = new(Diagnostic: expected)
            });
            var work = rig.Reload.ReloadAsync();
            try
            {
                for (int i = 0; i < 4; i++) await rig.Clock.Tick();
                await work.WaitAsync(Timeout);
                Assert.Equal(expected, rig.Diagnostic);
                Assert.Equal(0, rig.Publications);
            }
            finally { rig.Dispose(); await work.WaitAsync(Timeout); }
        }

        [Theory]
        [InlineData("desktop.toml", true)]
        [InlineData("DESKTOP.TOML", true)]
        [InlineData("aliases.toml", true)]
        [InlineData("settings.json", false)]
        [InlineData("../desktop.toml", false)]
        [InlineData("nested/desktop.toml", false)]
        [InlineData(null, false)]
        public void OnlyKnownLeafEventsTriggerReload(string name, bool expected) =>
            Assert.Equal(expected, DesktopConfigurationWatch.IsKnownChange(name));
    }
}
