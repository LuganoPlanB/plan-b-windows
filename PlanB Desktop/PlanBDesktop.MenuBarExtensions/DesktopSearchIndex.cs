// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using Microsoft.Win32.SafeHandles;
using ManagedShell.Interop;
using System.ComponentModel;
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PlanBDesktop.MenuBarExtensions
{
    internal sealed record DesktopSearchMatch(string Name, string Path);
    internal sealed record DesktopSearchPage(IReadOnlyList<DesktopSearchMatch> Matches, bool HasMore);

    internal sealed class DesktopSearchIndex : IDisposable
    {
        private const int Ok = 0;
        private const int BufferTooSmall = 4;
        private const int Cancelled = 5;
        private const int Partial = 7;

        private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
        private readonly SemaphoreSlim gate = new(1, 1);
        private readonly CancellationTokenSource lifetime = new();
        private readonly CancellationToken stopping;
        private readonly Timer timer;
        private readonly string root;
        private readonly string[] priorityFolders;
        private readonly bool writeLogs;

        // A more specific scope hides any older ancestor snapshot at that path.
        // A scope can replace it with a directory snapshot or an individual entry.
        private readonly SortedSet<string> replaced = new(Paths);
        private readonly Dictionary<string, IndexHandle> snapshots = new(Paths);
        private readonly Dictionary<string, DesktopSearchMatch> entries = new(Paths);
        private readonly HashSet<string> pending = new(Paths);
        private readonly HashSet<string> interruptedWatches = new(Paths);
        private readonly List<FileSystemWatcher> watchers = new();
        private volatile bool built;
        private volatile bool building;
        private long refreshDue;
        private int updating;
        private int disposed;

        internal DesktopSearchIndex() : this(
            VolumeRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            PriorityFolders(), true) { }

        internal DesktopSearchIndex(string root, IEnumerable<string> priorityFolders = null, bool writeLogs = false)
        {
            this.root = root;
            this.priorityFolders = priorityFolders?.Where(path => !string.IsNullOrEmpty(path) && Within(path, root))
                .Select(Path.TrimEndingDirectorySeparator).Distinct(Paths).ToArray() ?? Array.Empty<string>();
            this.writeLogs = writeLogs;
            stopping = lifetime.Token;
            timer = new Timer(_ => RefreshChangedFolders());
        }

        internal bool IsBuilt => built;
        internal bool IsBuilding => building;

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

        internal async Task BuildAsync()
        {
            await gate.WaitAsync(stopping).ConfigureAwait(false);
            try
            {
                if (built)
                    return;
                building = true;
                await Task.Run(Build, stopping).ConfigureAwait(false);
            }
            finally
            {
                building = false;
                gate.Release();
            }
        }

        private void Build()
        {
            try
            {
                Require(Native.GetAbiVersion(out uint version));
                if (version != 2)
                    throw new InvalidOperationException("Unsupported libffssw ABI.");
                StartWatch(root);
                foreach (string folder in priorityFolders)
                    StartWatch(folder);

                // Scan each top-level subtree separately so a coverage warning
                // names the folder being scanned and a failure leaves its peers searchable.
                var warnings = new HashSet<string>(Paths);
                foreach (string path in Directory.EnumerateFileSystemEntries(root).OrderByDescending(IsPriority))
                {
                    stopping.ThrowIfCancellationRequested();
                    ReplacePath(path, warnings);
                }
                LogSkippedFolders(warnings);

                built = true;
                Info(root, "Drive index built.");
                SchedulePending();
            }
            catch (Exception ex)
            {
                if (!stopping.IsCancellationRequested)
                    Warn(root, ex is DllNotFoundException
                        ? "Could not load libffssw. Check that the Microsoft Visual C++ x64 Redistributable is installed."
                        : $"Drive index build did not finish ({ex.GetType().Name}).");
                foreach (var watcher in watchers)
                    watcher.Dispose();
                watchers.Clear();
                ClearSnapshots();
                throw;
            }
        }

        internal async Task<DesktopSearchPage> SearchAsync(string term, int limit, CancellationToken cancellationToken)
        {
            stopping.ThrowIfCancellationRequested();
            using var request = CancellationTokenSource.CreateLinkedTokenSource(stopping, cancellationToken);
            await gate.WaitAsync(request.Token).ConfigureAwait(false);
            try
            {
                if (!built)
                    throw new InvalidOperationException("Build the search index first.");
                return await Task.Run(() =>
                {
                    ApplyChanges();
                    request.Token.ThrowIfCancellationRequested();
                    var matches = entries.Values.Where(match => match.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                        .Concat(snapshots
                            .SelectMany(pair => FindInScope(pair.Key, pair.Value, term, limit + 1, request.Token)))
                        .OrderBy(match => match.Name, StringComparer.Ordinal)
                        .ThenBy(match => match.Path, Paths)
                        .Take(limit + 1).ToArray();
                    return new DesktopSearchPage(matches.Take(limit).ToArray(), matches.Length > limit);
                }, request.Token).ConfigureAwait(false);
            }
            finally { gate.Release(); }
        }

        private void StartWatch(string folder)
        {
            FileSystemWatcher watcher = null;
            try
            {
                if (!Directory.Exists(folder) || HasReparseAncestor(folder))
                    return;

                watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    InternalBufferSize = 64 * 1024
                };
                watcher.Created += (_, e) => Queue(e.FullPath);
                watcher.Deleted += (_, e) => Queue(e.FullPath);
                watcher.Renamed += (_, e) => { Queue(e.OldFullPath); Queue(e.FullPath); };
                watcher.Error += (_, _) => RecordWatchInterruption(folder);
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            }
            catch (Exception ex) when (IsFileAccessError(ex))
            {
                watcher?.Dispose();
                Warn(folder, $"Could not watch for changes ({ex.GetType().Name}).");
            }
        }

        private void Queue(string path)
        {
            lock (pending)
            {
                if (stopping.IsCancellationRequested || !Within(path, root) || Paths.Equals(path, root))
                    return;
                pending.Add(path);
                if (built)
                    SchedulePending();
            }
        }

        private void RecordWatchInterruption(string folder)
        {
            lock (pending)
            {
                if (stopping.IsCancellationRequested)
                    return;
                interruptedWatches.Add(folder);
                // Only a scoped priority watcher can be reconciled without a new drive scan.
                if (!Paths.Equals(folder, root))
                    pending.Add(folder);
                if (built)
                    SchedulePending();
            }
        }

        private void SchedulePending()
        {
            lock (pending)
            {
                if (stopping.IsCancellationRequested || (pending.Count == 0 && interruptedWatches.Count == 0))
                    return;
                int delay = pending.Any(IsPriority) ? 250 : 1200;
                long due = Environment.TickCount64 + delay;
                if (refreshDue != 0 && refreshDue <= due)
                    return;
                refreshDue = due;
                timer.Change(delay, Timeout.Infinite);
            }
        }

        private async void RefreshChangedFolders()
        {
            lock (pending) refreshDue = 0;
            if (Interlocked.Exchange(ref updating, 1) != 0)
                return;
            try
            {
                await gate.WaitAsync(stopping).ConfigureAwait(false);
                try { ApplyChanges(); }
                finally { gate.Release(); }
            }
            catch (OperationCanceledException) { }
            finally
            {
                Volatile.Write(ref updating, 0);
                SchedulePending();
            }
        }

        private void ApplyChanges()
        {
            string[] changes;
            string[] interruptions;
            lock (pending)
            {
                changes = pending.ToArray();
                interruptions = interruptedWatches.ToArray();
                pending.Clear();
                interruptedWatches.Clear();
            }
            foreach (string folder in interruptions)
                Warn(folder, "Change notification coverage was interrupted. Subsequent changes will still be processed.");

            // A parent refresh covers any pending child changes in the same batch.
            var refreshed = new HashSet<string>(Paths);
            var warnings = new HashSet<string>(Paths);
            foreach (string path in changes.OrderByDescending(IsPriority).ThenBy(path => path.Length))
            {
                stopping.ThrowIfCancellationRequested();
                if (HasAncestor(path, refreshed))
                    continue;

                if (!ReplacePath(path, warnings))
                    refreshed.Add(path);
            }
            LogSkippedFolders(warnings);
        }

        // Returns whether more-specific changes could still need independent processing.
        private bool ReplacePath(string path, HashSet<string> warnings)
        {
            RemoveScope(path);
            // In ordinal order, names beginning with the directory separator
            // fall between a trailing backslash and the following character.
            foreach (string child in replaced.GetViewBetween(path + '\\', path + ']')
                .Where(child => Within(child, path)).ToArray())
                RemoveScope(child);
            replaced.Add(path);

            try
            {
                if (HasReparseAncestor(Path.GetDirectoryName(path)))
                    return false;
                var attributes = File.GetAttributes(path);
                entries[path] = new DesktopSearchMatch(Path.GetFileName(path), path);
                if ((attributes & FileAttributes.Directory) == 0)
                    return false;
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    Warn(path, "Skipped traversal of this reparse folder.");
                    return false;
                }

                int status = Native.OpenFolder(path, (nuint)path.Length, _ => stopping.IsCancellationRequested ? 1 : 0,
                    IntPtr.Zero, out IndexHandle snapshot, out ulong skipped);
                if ((status == Ok || status == Partial) && !snapshot.IsInvalid)
                {
                    snapshots[path] = snapshot;
                    if (status == Partial || skipped != 0)
                        Warn(path, $"Incomplete scan. Omitted entries or directory listings: {skipped}.");
                    return false;
                }

                snapshot.Dispose();
                stopping.ThrowIfCancellationRequested();
                Warn(path, $"Could not scan this folder (libffssw status {status}).");
                return true;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (Exception ex) when (IsFileAccessError(ex))
            {
                warnings.Add(Path.GetDirectoryName(path) ?? root);
                return true;
            }
        }

        private void RemoveScope(string path)
        {
            if (snapshots.Remove(path, out var snapshot))
                snapshot.Dispose();
            entries.Remove(path);
            replaced.Remove(path);
        }

        private void LogSkippedFolders(HashSet<string> folders)
        {
            foreach (string folder in folders)
                Warn(folder, "Skipped one or more entries because their attributes could not be read.");
        }

        private IEnumerable<DesktopSearchMatch> FindInScope(string folder, IndexHandle index, string term, int limit,
            CancellationToken cancellationToken)
        {
            int status = Native.CreateQuery(index, term, (nuint)term.Length, 1, out QueryHandle query);
            using (query)
            {
                Require(status);
                using var registration = cancellationToken.Register(() => Native.CancelQuery(query));
                var ids = new uint[32];
                var pathBuffer = new StringBuilder(512);
                int seen = 0;
                while (seen < limit)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    status = Native.QueryNext(query, ids, (nuint)ids.Length, out nuint written);
                    if (status == Cancelled)
                        cancellationToken.ThrowIfCancellationRequested();
                    Require(status);
                    if (written == 0)
                        yield break;
                    for (int i = 0; i < (int)written; i++)
                    {
                        status = Native.PathCopy(query, ids[i], pathBuffer, (nuint)pathBuffer.Capacity, out nuint needed);
                        if (status == BufferTooSmall)
                        {
                            pathBuffer.EnsureCapacity(checked((int)needed));
                            status = Native.PathCopy(query, ids[i], pathBuffer, (nuint)pathBuffer.Capacity, out _);
                        }
                        Require(status);
                        string path = Path.Join(folder, pathBuffer.ToString());
                        if (HasMoreSpecificScope(path, folder))
                            continue;
                        yield return new DesktopSearchMatch(Path.GetFileName(path), path);
                        if (++seen == limit)
                            yield break;
                    }
                }
            }
        }

        private bool HasMoreSpecificScope(string path, string folder)
        {
            for (string current = path; current != null && !Paths.Equals(current, folder); current = Path.GetDirectoryName(current))
                if (replaced.Contains(current))
                    return true;
            return false;
        }

        private static bool HasAncestor(string path, HashSet<string> parents)
        {
            for (string current = Path.GetDirectoryName(path); current != null; current = Path.GetDirectoryName(current))
                if (parents.Contains(current))
                    return true;
            return false;
        }

        private bool HasReparseAncestor(string path)
        {
            for (string current = path; current != null && Within(current, root); current = Path.GetDirectoryName(current))
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    return true;
            return false;
        }

        private bool IsPriority(string path) => priorityFolders.Any(folder => Within(path, folder) || Within(folder, path));

        private static bool Within(string path, string parent) => Paths.Equals(path, parent) ||
            path.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);

        private static bool IsFileAccessError(Exception ex) =>
            ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or Win32Exception;

        private void Warn(string folder, string message)
        {
            if (writeLogs) DesktopSearchLog.Write("WARNING", folder, message);
        }

        private void Info(string folder, string message)
        {
            if (writeLogs) DesktopSearchLog.Write("INFO", folder, message);
        }

        private void ClearSnapshots()
        {
            foreach (var snapshot in snapshots.Values)
                snapshot.Dispose();
            snapshots.Clear();
            replaced.Clear();
            entries.Clear();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            lifetime.Cancel();
            lock (pending) timer.Dispose();
            _ = Task.Run(async () =>
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    foreach (var watcher in watchers)
                        watcher.Dispose();
                    ClearSnapshots();
                    lifetime.Dispose();
                }
                finally { gate.Release(); }
            });
        }

        private static void Require(int status)
        {
            if (status != Ok)
                throw new InvalidOperationException($"libffssw returned status {status}.");
        }
        private sealed class IndexHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public IndexHandle() : base(true) { }
            protected override bool ReleaseHandle() { Native.ReleaseIndex(handle); return true; }
        }

        private sealed class QueryHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public QueryHandle() : base(true) { }
            protected override bool ReleaseHandle() { Native.ReleaseQuery(handle); return true; }
        }

        private static class Native
        {
            private const string Library = "ffssw.dll";
            private const DllImportSearchPath Locations =
                DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32;

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            internal delegate int ScanCancel(IntPtr context);

            [DefaultDllImportSearchPaths(Locations)]
            [DllImport(Library, EntryPoint = "ffssw_get_abi_version", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int GetAbiVersion(out uint version);

            [DefaultDllImportSearchPaths(Locations)]
            [DllImport(Library, EntryPoint = "ffssw_open_folder", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
            internal static extern int OpenFolder(string root, nuint length, ScanCancel cancel, IntPtr context,
                out IndexHandle index, out ulong skipped);

            [DefaultDllImportSearchPaths(Locations)]
            [DllImport(Library, EntryPoint = "ffssw_query_create", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
            internal static extern int CreateQuery(IndexHandle index, string term, nuint length, uint mode, out QueryHandle query);

            [DefaultDllImportSearchPaths(Locations)]
            [DllImport(Library, EntryPoint = "ffssw_query_next", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int QueryNext(QueryHandle query, [Out] uint[] ids, nuint capacity, out nuint written);

            [DefaultDllImportSearchPaths(Locations)]
            [DllImport(Library, EntryPoint = "ffssw_query_cancel", CallingConvention = CallingConvention.Cdecl)]
            internal static extern void CancelQuery(QueryHandle query);

            [DefaultDllImportSearchPaths(Locations)]
            [DllImport(Library, EntryPoint = "ffssw_path_copy", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
            internal static extern int PathCopy(QueryHandle query, uint id, StringBuilder path, nuint capacity, out nuint needed);

            [DefaultDllImportSearchPaths(Locations)]
            [DllImport(Library, EntryPoint = "ffssw_index_release", CallingConvention = CallingConvention.Cdecl)]
            internal static extern void ReleaseIndex(IntPtr index);

            [DefaultDllImportSearchPaths(Locations)]
            [DllImport(Library, EntryPoint = "ffssw_query_release", CallingConvention = CallingConvention.Cdecl)]
            internal static extern void ReleaseQuery(IntPtr query);
        }
    }
}
