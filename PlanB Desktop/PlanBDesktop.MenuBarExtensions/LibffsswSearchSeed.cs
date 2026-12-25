// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PlanBDesktop.MenuBarExtensions
{
    internal static class LibffsswSearchSeed
    {
        private const int Ok = 0;
        private const int BufferTooSmall = 4;
        private const int Cancelled = 5;
        private const int Partial = 7;

        internal static ImmutableDictionary<string, SearchFolder> Scan(string root, string excluded,
            Func<string, bool> priority, Action<string, string> warn, CancellationToken token)
        {
            Require(Native.GetAbiVersion(out uint version));
            if (version != 2)
                throw new InvalidOperationException("Unsupported libffssw ABI.");

            var inventory = ImmutableDictionary.CreateBuilder<string, SearchFolder>(DesktopSearchInventory.Paths);
            var drive = DesktopSearchInventory.ReadFolder(root, excluded, null, warn, token)
                ?? throw new IOException("The profile drive could not be enumerated.");
            inventory.Add(root, drive);
            foreach (string folder in drive.Children.Where(child => child.Descend)
                .Select(child => Path.Join(root, child.Name)).OrderByDescending(priority))
                ScanFolder(folder, excluded, inventory, warn, token);

            return inventory.ToImmutable();
        }

        private static void ScanFolder(string folder, string excluded,
            ImmutableDictionary<string, SearchFolder>.Builder inventory, Action<string, string> warn, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            long scanStarted = DateTime.UtcNow.ToFileTimeUtc();
            int status = Native.OpenFolder(folder, (nuint)folder.Length, _ => token.IsCancellationRequested ? 1 : 0,
                IntPtr.Zero, out IndexHandle index, out ulong skipped);

            using (index)
            {
                token.ThrowIfCancellationRequested();
                if (status is not (Ok or Partial) || index.IsInvalid)
                {
                    warn(folder, $"Could not scan this folder (libffssw status {status}).");
                    return;
                }
                if (status == Partial || skipped != 0)
                    warn(folder, $"Incomplete scan. Omitted entries or directory listings: {skipped}.");

                var directories = new Dictionary<string, List<SearchChild>>(DesktopSearchInventory.Paths)
                {
                    [folder] = new List<SearchChild>()
                };
                foreach (string path in Paths(index, folder, directoriesOnly: true, token))
                    if (excluded == null || !DesktopSearchInventory.Within(path, excluded))
                        directories.TryAdd(path, new List<SearchChild>());

                foreach (string path in Paths(index, folder, directoriesOnly: false, token))
                {
                    if (excluded != null && DesktopSearchInventory.Within(path, excluded))
                        continue;
                    if (directories.TryGetValue(Path.GetDirectoryName(path), out var children))
                        children.Add(new SearchChild(Path.GetFileName(path), directories.ContainsKey(path)));
                }

                foreach (var (path, children) in directories)
                {
                    token.ThrowIfCancellationRequested();
                    var stamp = DesktopSearchInventory.ReadStamp(path);
                    if (stamp is { } observed && (observed.LastWrite >= scanStarted || observed.Change >= scanStarted))
                        stamp = null;
                    inventory[path] = new SearchFolder(stamp, children.ToArray());
                }
            }
        }

        private static IEnumerable<string> Paths(IndexHandle index, string folder, bool directoriesOnly, CancellationToken token)
        {
            QueryHandle query;
            int status = directoriesOnly
                ? Native.CreateQueryEx(index, new QueryOptions { Size = 48, Flags = 2 }, out query)
                : Native.CreateQuery(index, "", 0, 0, out query);
            using (query)
            {
                Require(status);
                using var registration = token.Register(() => Native.CancelQuery(query));
                var ids = new uint[256];
                var pathBuffer = new StringBuilder(512);
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    status = Native.QueryNext(query, ids, (nuint)ids.Length, out nuint written);
                    if (status == Cancelled)
                        token.ThrowIfCancellationRequested();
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
                        yield return Path.Join(folder, pathBuffer.ToString());
                    }
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct QueryOptions
        {
            internal uint Size, Flags, Mode, Reserved;
            internal IntPtr Terms;
            internal uint TermCount, Combination;
            internal IntPtr Extension;
            internal nuint ExtensionLength;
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
            [DllImport(Library, EntryPoint = "ffssw_query_create_ex", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int CreateQueryEx(IndexHandle index, in QueryOptions options, out QueryHandle query);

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
