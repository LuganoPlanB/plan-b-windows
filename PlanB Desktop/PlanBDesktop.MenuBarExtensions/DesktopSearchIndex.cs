// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using ManagedShell.Interop;
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;

namespace PlanBDesktop.MenuBarExtensions
{
    internal sealed class DesktopSearchIndex : IDisposable
    {
        private readonly SemaphoreSlim writer = new(1, 1);
        private readonly CancellationTokenSource lifetime = new();
        private readonly CancellationToken stopping;
        private readonly Timer updates;
        private readonly Timer saves;
        private readonly string root;
        private readonly string[] priorityFolders;
        private readonly string cacheDirectory;
        private readonly DesktopSearchCache cache;
        private readonly bool writeLogs;
        private readonly HashSet<string> pending = new(DesktopSearchInventory.Paths);
        private readonly HashSet<string> interruptedWatches = new(DesktopSearchInventory.Paths);
        private readonly List<FileSystemWatcher> watchers = new();
        private ImmutableDictionary<string, SearchFolder> snapshot;
        private bool restoreAttempted;
        private bool reconcilePending;
        private bool savePending;
        private volatile bool building;
        private long updatesDue;
        private int updating;
        private int disposed;

        internal DesktopSearchIndex() : this(
            VolumeRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), PriorityFolders(), true,
            Path.Combine(ApplicationIdentity.Profile.LocalDirectory, "SearchCache")) { }

        internal DesktopSearchIndex(string root, IEnumerable<string> priorityFolders = null, bool writeLogs = false,
            string cacheDirectory = null)
        {
            this.root = root;
            this.priorityFolders = priorityFolders?.Where(path => !string.IsNullOrEmpty(path) && DesktopSearchInventory.Within(path, root))
                .Select(Path.TrimEndingDirectorySeparator).Distinct(DesktopSearchInventory.Paths).ToArray() ?? Array.Empty<string>();
            this.writeLogs = writeLogs;
            this.cacheDirectory = cacheDirectory;
            cache = cacheDirectory == null ? null : new DesktopSearchCache(cacheDirectory, root);
            stopping = lifetime.Token;
            updates = new Timer(_ => Refresh());
            saves = new Timer(_ => Save());
        }

        internal bool IsBuilt => Volatile.Read(ref snapshot) != null;
        internal bool IsBuilding => building;
        internal event Action Changed;

        internal static string VolumeRoot(string profile)
        {
            string drive = Path.GetPathRoot(profile);
            return drive is { Length: 3 } && char.IsAsciiLetter(drive[0]) && drive[1] == ':' && drive[2] == '\\'
                ? drive : @"C:\";
        }

        private static IEnumerable<string> PriorityFolders()
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            yield return KnownFolders.GetPath(KnownFolder.Downloads);
        }

        internal async Task RestoreAsync()
        {
            if (IsBuilt || cache == null)
                return;
            await writer.WaitAsync(stopping).ConfigureAwait(false);
            try
            {
                if (restoreAttempted || IsBuilt)
                    return;
                restoreAttempted = true;
                await Task.Run(() =>
                {
                    var existing = cache.Read(stopping);
                    if (existing == null)
                        return;
                    StartWatches();
                    lock (pending) reconcilePending = true;
                    Publish(existing);
                    ScheduleUpdates();
                }, stopping).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsCacheError(ex))
            {
                Warn(root, "The saved search index could not be loaded. A new build is available.");
            }
            finally { writer.Release(); }
        }

        internal async Task BuildAsync()
        {
            await writer.WaitAsync(stopping).ConfigureAwait(false);
            try
            {
                if (IsBuilt)
                    return;
                building = true;
                await Task.Run(() =>
                {
                    StartWatches();
                    try
                    {
                        var seed = LibffsswSearchSeed.Scan(root, cacheDirectory, IsPriority, Warn, stopping);
                        Publish(seed);
                        lock (pending) reconcilePending = true;
                        ScheduleUpdates();
                        WriteCache(seed);
                        Info(root, "Drive index built.");
                    }
                    catch (Exception ex)
                    {
                        StopWatches();
                        if (!stopping.IsCancellationRequested)
                            Warn(root, $"Drive index build did not finish ({ex.GetType().Name}).");
                        throw;
                    }
                }, stopping).ConfigureAwait(false);
            }
            finally
            {
                building = false;
                writer.Release();
            }
        }

        internal async Task<DesktopSearchPage> SearchAsync(string term, int limit, CancellationToken cancellationToken)
        {
            var current = Volatile.Read(ref snapshot) ?? throw new InvalidOperationException("Build the search index first.");
            stopping.ThrowIfCancellationRequested();
            using var request = CancellationTokenSource.CreateLinkedTokenSource(stopping, cancellationToken);
            return await Task.Run(() => DesktopSearchInventory.Find(current, root, term, limit, request.Token),
                request.Token).ConfigureAwait(false);
        }

        private void Publish(ImmutableDictionary<string, SearchFolder> next)
        {
            stopping.ThrowIfCancellationRequested();
            Volatile.Write(ref snapshot, next);
            Changed?.Invoke();
        }

        private void StartWatches()
        {
            StartWatch(root);
            foreach (string folder in priorityFolders)
                if (!DesktopSearchInventory.Paths.Equals(folder, root))
                    StartWatch(folder);
        }

        private void StartWatch(string folder)
        {
            if (DesktopSearchInventory.ReadStamp(folder) == null)
                return;

            FileSystemWatcher watcher = null;
            try
            {
                watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    InternalBufferSize = 64 * 1024
                };
                watcher.Created += (_, e) => QueueParent(e.FullPath);
                watcher.Deleted += (_, e) => QueueParent(e.FullPath);
                watcher.Renamed += (_, e) => { QueueParent(e.OldFullPath); QueueParent(e.FullPath); };
                watcher.Error += (_, _) => RecordWatchInterruption(folder);
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            }
            catch (Exception ex) when (DesktopSearchInventory.IsFileAccessError(ex) || ex is System.ComponentModel.Win32Exception)
            {
                watcher?.Dispose();
                Warn(folder, $"Could not watch for changes ({ex.GetType().Name}).");
            }
        }

        private void StopWatches()
        {
            foreach (var watcher in watchers)
                watcher.Dispose();
            watchers.Clear();
        }

        private void QueueParent(string path)
        {
            lock (pending)
            {
                if (stopping.IsCancellationRequested || !DesktopSearchInventory.Within(path, root) ||
                    cacheDirectory != null && DesktopSearchInventory.Within(path, cacheDirectory))
                    return;

                string parent = Path.GetDirectoryName(path);
                if (parent == null || !DesktopSearchInventory.Within(parent, root))
                    return;

                pending.Add(parent);
                if (Volatile.Read(ref snapshot)?.ContainsKey(path) == true)
                    pending.Add(path);
                if (IsBuilt)
                    ScheduleUpdates();
            }
        }

        private void RecordWatchInterruption(string folder)
        {
            lock (pending)
            {
                if (stopping.IsCancellationRequested)
                    return;
                interruptedWatches.Add(folder);
                reconcilePending = true;
                if (IsBuilt)
                    ScheduleUpdates();
            }
        }

        private bool IsPriority(string path) => priorityFolders.Any(folder =>
            DesktopSearchInventory.Within(path, folder) || DesktopSearchInventory.Within(folder, path));

        private void ScheduleUpdates()
        {
            lock (pending)
            {
                if (stopping.IsCancellationRequested || (!reconcilePending && pending.Count == 0))
                    return;
                int delay = reconcilePending ? 1 : pending.Any(IsPriority) ? 250 : 1200;
                long due = Environment.TickCount64 + delay;
                if (updatesDue != 0 && updatesDue <= due)
                    return;
                updatesDue = due;
                updates.Change(delay, Timeout.Infinite);
            }
        }

        private async void Refresh()
        {
            lock (pending) updatesDue = 0;
            if (Interlocked.Exchange(ref updating, 1) != 0)
                return;
            try
            {
                await writer.WaitAsync(stopping).ConfigureAwait(false);
                try { ApplyChanges(); }
                finally { writer.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (DesktopSearchInventory.IsFileAccessError(ex))
            {
                Warn(root, "Search index reconciliation could not finish.");
            }
            finally
            {
                Volatile.Write(ref updating, 0);
                ScheduleUpdates();
            }
        }

        private void ApplyChanges()
        {
            string[] changes;
            string[] interruptions;
            bool reconcile;
            lock (pending)
            {
                changes = pending.ToArray();
                interruptions = interruptedWatches.ToArray();
                reconcile = reconcilePending;
                pending.Clear();
                interruptedWatches.Clear();
                reconcilePending = false;
            }
            foreach (string folder in interruptions)
                Warn(folder, "Change notification coverage was interrupted. Folder metadata will be checked again.");

            var current = Volatile.Read(ref snapshot);
            if (current == null || !reconcile && changes.Length == 0)
                return;
            var previous = current;
            if (reconcile)
                current = DesktopSearchInventory.Reconcile(root, cacheDirectory, current, IsPriority, Warn, stopping);

            var next = current.ToBuilder();
            foreach (string folder in changes.OrderByDescending(IsPriority).ThenBy(path => path.Length))
                DesktopSearchInventory.RefreshFolder(next, folder, root, cacheDirectory, Warn, stopping);

            if (!next.ContainsKey(root))
            {
                Warn(root, "The profile drive could not be reconciled.");
                return;
            }
            if (next.Count == previous.Count && next.All(item =>
                previous.TryGetValue(item.Key, out var previousFolder) && ReferenceEquals(previousFolder, item.Value)))
                return;

            Publish(next.ToImmutable());
            lock (pending)
            {
                if (!stopping.IsCancellationRequested && cache != null && !savePending)
                {
                    savePending = true;
                    saves.Change(TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan);
                }
            }
        }

        private async void Save()
        {
            try
            {
                await writer.WaitAsync(stopping).ConfigureAwait(false);
                try
                {
                    lock (pending) savePending = false;
                    var current = Volatile.Read(ref snapshot);
                    if (current != null)
                        WriteCache(current);
                }
                finally { writer.Release(); }
            }
            catch (OperationCanceledException) { }
        }

        private void WriteCache(ImmutableDictionary<string, SearchFolder> current)
        {
            try { cache?.Write(current, stopping); }
            catch (Exception ex) when (IsCacheError(ex))
            {
                Warn(root, "The search index could not be saved.");
            }
        }

        private static bool IsCacheError(Exception ex) =>
            DesktopSearchInventory.IsFileAccessError(ex) || ex is ArgumentException or InvalidDataException;

        private void Warn(string folder, string message)
        {
            if (writeLogs) DesktopSearchLog.Write("WARNING", folder, message);
        }

        private void Info(string folder, string message)
        {
            if (writeLogs) DesktopSearchLog.Write("INFO", folder, message);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            lifetime.Cancel();
            lock (pending)
            {
                updates.Dispose();
                saves.Dispose();
            }
            _ = Task.Run(async () =>
            {
                await writer.WaitAsync().ConfigureAwait(false);
                try
                {
                    StopWatches();
                    Volatile.Write(ref snapshot, null);
                    lifetime.Dispose();
                }
                finally { writer.Release(); }
            });
        }
    }
}
