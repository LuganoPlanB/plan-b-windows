// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class DesktopConfigurationWatchTests : IAsyncLifetime
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "PlanB-Reload-" + Guid.NewGuid());
        private string Root => Path.Combine(directory, "config");
        private string Desktop => Path.Combine(Root, "desktop.toml");
        private readonly SemaphoreSlim reports = new(0);
        private readonly SettingsConfiguration owner = new(new Settings(), null, _ => throw new Exception("Unexpected profile write"));
        private DesktopConfigurationWatch watch;
        private ConfigurationDiagnostic diagnostic;
        private int publications;
        private FeatureSettings snapshot;
        private bool Labels => Volatile.Read(ref snapshot).Tasks.Labels;
        private readonly TaskCompletionSource pollingBlocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task InitializeAsync() { snapshot = owner.Snapshot; Directory.CreateDirectory(directory); return Task.CompletedTask; }
        public async Task DisposeAsync()
        {
            if (watch != null) { watch.Dispose(); await watch.Completion.WaitAsync(TimeSpan.FromSeconds(15)); }
            owner.Dispose();
            Directory.Delete(directory, true);
        }
        private void Start(bool blockPolling = false)
        {
            watch = new(Root, (set, lease) =>
            {
                lease.TryPublish(() =>
                {
                    var candidate = DesktopConfigurationCompiler.Compile(set.Files, owner);
                    if (candidate.Success)
                    {
                        Assert.True(owner.Apply(candidate.Overrides).Applied);
                        Interlocked.Increment(ref publications);
                        Volatile.Write(ref snapshot, owner.Snapshot);
                    }
                    return candidate.Diagnostic;
                }, out var result);
                return Task.FromResult(result);
            }, (result, lease) => lease.TryPublish(() =>
            {
                diagnostic = result;
                reports.Release();
                return null;
            }, out _), blockPolling ? (span, token) =>
            {
                if (span != TimeSpan.FromSeconds(2)) return Task.Delay(span, token);
                pollingBlocked.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, token);
            } : null);
        }
        private async Task Until(Func<bool> condition)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!condition()) await reports.WaitAsync(timeout.Token);
        }
        private void Write(string text)
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Desktop, text);
        }

        [Fact]
        public async Task MissingDirectoryLaterCreatedIsDiscoveredWithoutAncestorSubscription()
        {
            Start();
            await Until(() => Volatile.Read(ref publications) == 1);
            Assert.False(Directory.Exists(Root));
            Write("schema=1\ntaskbar.labels=false");
            await Until(() => !Labels);
            Assert.Null(diagnostic);
        }

        [Fact]
        public async Task RenameReplacementInvalidRepairAndRemovalPreserveBaseProfileBytes()
        {
            string profile = Path.Combine(directory, "settings.json");
            File.WriteAllText(profile, "synthetic-base-profile");
            byte[] original = SHA256.HashData(File.ReadAllBytes(profile));
            Write("schema=1\ntaskbar.labels=false");
            Start();
            await Until(() => !Labels);
            string replacement = Path.Combine(Root, "editor.tmp");
            File.WriteAllText(replacement, "schema=1\ntaskbar.labels=true");
            File.Move(replacement, Desktop, overwrite: true);
            await Until(() => Labels);
            File.WriteAllText(Desktop, "schema=1\ntaskbar.labels='Budget-private-2026.xlsx");
            byte[] invalid = File.ReadAllBytes(Desktop);
            await Until(() => diagnostic != null);
            Assert.True(owner.Effective.ShowTaskbarLabels);
            Assert.Equal(invalid, File.ReadAllBytes(Desktop));
            Assert.DoesNotContain("Budget-private", diagnostic.ToString());
            Write("schema=1\ntaskbar.labels=false");
            await Until(() => !Labels && diagnostic == null);
            File.Delete(Desktop);
            await Until(() => Labels);
            Assert.Equal(SettingsOrigin.BuiltIn, owner.GetProvenance(nameof(Settings.ShowTaskbarLabels)).Origin);
            Assert.Equal(original, SHA256.HashData(File.ReadAllBytes(profile)));
        }

        [Fact]
        public async Task LostEventManualReloadAndNoOpNeedNoProfileWrites()
        {
            Write("schema=1\ntaskbar.labels=false");
            Start();
            await Until(() => !Labels);
            int before = Volatile.Read(ref publications);
            await watch.ReloadAsync();
            Assert.Equal(before, Volatile.Read(ref publications));
            File.WriteAllText(Path.Combine(Root, "ignored.txt"), "synthetic ignored data");
            await watch.ReloadAsync();
            Assert.Equal(before, Volatile.Read(ref publications));
            Assert.False(owner.Effective.ShowTaskbarLabels);
            Write("schema=1\ntaskbar.labels=true");
            await watch.OverflowAsync();
            await Until(() => Labels && diagnostic == null);
        }

        [Fact]
        public async Task SharingFailureKeepsLastGoodThenRetryAfterReleaseSucceeds()
        {
            Write("schema=1\ntaskbar.labels=false");
            Start();
            await Until(() => !Labels);
            using (var locked = File.Open(Desktop, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                await watch.ReloadAsync();
                await Until(() => diagnostic != null);
                Assert.False(owner.Effective.ShowTaskbarLabels);
            }
            Write("schema=1\ntaskbar.labels=true");
            await watch.ReloadAsync();
            await Until(() => Labels && diagnostic == null);
            Assert.Null(diagnostic);
        }

        [Fact]
        public async Task NativeApprovedChangeAndRenamePublishWhilePollingIsBlocked()
        {
            Write("schema=1\ntaskbar.labels=false");
            Start(blockPolling: true);
            await pollingBlocked.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(Labels);
            // No manual reload or polling can observe any following edit.
            Write("schema=1\ntaskbar.labels=true");
            await Until(() => Labels && diagnostic == null);
            string staged = Path.Combine(Root, "editor.tmp");
            File.WriteAllText(staged, "schema=1\ntaskbar.labels=false");
            File.Move(staged, Desktop, overwrite: true);
            await Until(() => !Labels && diagnostic == null);
            File.Move(Desktop, staged);
            await Until(() => Labels); // approved old-name rename out confirms removal
            File.Move(staged, Desktop);
            await Until(() => !Labels); // approved new-name rename in
            Assert.True(pollingBlocked.Task.IsCompletedSuccessfully);
        }

        [Fact]
        public void SubscriptionRejectsFileAndDirectoryRedirectsAndUnapprovedKinds()
        {
            Directory.CreateDirectory(Root);
            var files = new DesktopConfigurationFiles(Root);
            // Opening a watcher must release every pin on success and failure.
            using (var subscribed = files.Watch((_, _) => { }, () => { }))
                Assert.False(subscribed.IncludeSubdirectories);
            Directory.Move(Root, Root + "-target");
            Directory.CreateSymbolicLink(Root, Root + "-target");
            Assert.Throws<IOException>(() => files.Watch((_, _) => { }, () => { }));
            Directory.Delete(Root);
            File.WriteAllText(Root, "synthetic unexpected file");
            Assert.Throws<IOException>(() => files.Watch((_, _) => { }, () => { }));
            Assert.Throws<ArgumentException>(() => new DesktopConfigurationFiles(@"\\server\share\config"));
        }

        [Fact]
        public async Task BadLastFileCannotPartiallyApplyAndDisposalReleasesWatchHandles()
        {
            Write("schema=1\ntaskbar.labels=false");
            File.WriteAllText(Path.Combine(Root, "rules.toml"), "schema=1\n[[rules]]\ngroup='Editors'");
            Start();
            await Until(() => diagnostic != null);
            Assert.Equal("empty-match", diagnostic.Code);
            Assert.True(owner.Effective.ShowTaskbarLabels);
            Assert.Equal(0, Volatile.Read(ref publications));
            File.Delete(Path.Combine(Root, "rules.toml"));
            await Until(() => !Labels);
            watch.Dispose();
            await watch.Completion.WaitAsync(TimeSpan.FromSeconds(15));
            int before = Volatile.Read(ref publications);
            Write("schema=1\ntaskbar.labels=true");
            await watch.ReloadAsync();
            Assert.Equal(before, Volatile.Read(ref publications));
            Directory.Move(Root, Root + "-closed");
        }

        [Fact]
        public void FileSetIdentityUsesBytesAndMissingPresenceRatherThanTimestamps()
        {
            Write("schema=1\ntaskbar.labels=false");
            var files = new DesktopConfigurationFiles(Root);
            var first = files.ReadSet();
            DateTime stamp = File.GetLastWriteTimeUtc(Desktop);
            Write("schema=1\ntaskbar.labels=true ");
            File.SetLastWriteTimeUtc(Desktop, stamp);
            Assert.NotEqual(first.Identity, files.ReadSet().Identity);
            File.Delete(Desktop);
            Assert.NotEqual(first.Identity, files.ReadSet().Identity);
        }
    }
}
