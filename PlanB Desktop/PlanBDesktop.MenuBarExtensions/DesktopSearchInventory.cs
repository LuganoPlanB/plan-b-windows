// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace PlanBDesktop.MenuBarExtensions
{
    internal readonly record struct SearchFolderStamp(long LastWrite, long Change, ulong Volume, ulong IdLow, ulong IdHigh)
    {
        internal bool SameFolder(SearchFolderStamp other) => Volume == other.Volume && IdLow == other.IdLow && IdHigh == other.IdHigh;
    }

    internal readonly record struct SearchChild(string Name, bool Descend);
    internal sealed record SearchFolder(SearchFolderStamp? Stamp, SearchChild[] Children);
    internal sealed record DesktopSearchMatch(string Name, string Path);
    internal sealed record DesktopSearchPage(IReadOnlyList<DesktopSearchMatch> Matches, bool HasMore);

    internal static class DesktopSearchInventory
    {
        internal static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

        private static readonly EnumerationOptions Enumeration = new()
        {
            AttributesToSkip = 0,
            IgnoreInaccessible = false,
            BufferSize = 64 * 1024
        };

        private static readonly IComparer<DesktopSearchMatch> MatchOrder = Comparer<DesktopSearchMatch>.Create((left, right) =>
        {
            int byName = StringComparer.Ordinal.Compare(left.Name, right.Name);
            return byName != 0 ? byName : StringComparer.Ordinal.Compare(left.Path, right.Path);
        });

        internal static bool Within(string path, string folder) => Paths.Equals(path, folder) ||
            path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);

        internal static bool IsFileAccessError(Exception error) =>
            error is IOException or UnauthorizedAccessException or System.Security.SecurityException;

        // Publication is immutable. A warm check can reuse the old directory
        // records while queries continue to search the prior generation.
        internal static ImmutableDictionary<string, SearchFolder> Reconcile(string root, string excluded,
            ImmutableDictionary<string, SearchFolder> previous, Func<string, bool> priority,
            Action<string, string> warn, CancellationToken token)
        {
            var next = ImmutableDictionary.CreateBuilder<string, SearchFolder>(Paths);
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.TryPop(out string folder))
            {
                token.ThrowIfCancellationRequested();
                if (excluded != null && Within(folder, excluded))
                    continue;

                previous.TryGetValue(folder, out SearchFolder old);
                var value = ReadFolder(folder, excluded, old, warn, token);
                if (value == null)
                    continue;
                next.Add(folder, value);
                var children = value.Children.Where(entry => entry.Descend).Select(entry => Path.Join(folder, entry.Name));
                foreach (string child in children.OrderBy(priority))
                    pending.Push(child);
            }
            return next.ToImmutable();
        }

        // A notification identifies a listing to reconcile. Existing subtrees
        // keep their snapshots; only a newly visible subtree needs a walk.
        internal static void RefreshFolder(ImmutableDictionary<string, SearchFolder>.Builder inventory, string folder,
            string root, string excluded, Action<string, string> warn, CancellationToken token)
        {
            if (excluded != null && Within(folder, excluded))
                return;
            token.ThrowIfCancellationRequested();
            inventory.TryGetValue(folder, out SearchFolder old);
            if (!Paths.Equals(folder, root) && !inventory.ContainsKey(Path.GetDirectoryName(folder)))
                return;

            var current = ReadFolder(folder, excluded, null, warn, token);
            if (current == null)
            {
                RemoveTree(inventory, folder);
                return;
            }

            if (old?.Stamp is SearchFolderStamp previousStamp && current.Stamp is SearchFolderStamp newStamp &&
                !previousStamp.SameFolder(newStamp))
            {
                RemoveTree(inventory, folder);
                foreach (var item in Reconcile(folder, excluded, inventory.ToImmutable(), _ => false, warn, token))
                    inventory[item.Key] = item.Value;
                return;
            }

            inventory[folder] = current;
            var descendants = current.Children.Where(child => child.Descend).Select(child => child.Name).ToHashSet(Paths);
            if (old != null)
                foreach (var child in old.Children.Where(child => child.Descend && !descendants.Contains(child.Name)))
                    RemoveTree(inventory, Path.Join(folder, child.Name));

            foreach (string name in descendants)
            {
                string child = Path.Join(folder, name);
                if (inventory.ContainsKey(child))
                    continue;
                var added = Reconcile(child, excluded, inventory.ToImmutable(), _ => false, warn, token);
                foreach (var item in added)
                    inventory[item.Key] = item.Value;
            }
        }

        private static void RemoveTree(ImmutableDictionary<string, SearchFolder>.Builder inventory, string folder)
        {
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.TryPop(out string current))
            {
                if (!inventory.TryGetValue(current, out SearchFolder value))
                    continue;
                inventory.Remove(current);
                foreach (var child in value.Children.Where(child => child.Descend))
                    pending.Push(Path.Join(current, child.Name));
            }
        }

        internal static SearchFolder ReadFolder(string folder, string excluded, SearchFolder cached,
            Action<string, string> warn, CancellationToken token)
        {
            var before = ReadStamp(folder, out int error);
            if (before == null)
            {
                if (error is not (2 or 3))
                    warn(folder, "Skipped this folder because its listing is unavailable.");
                return null;
            }
            if (cached?.Stamp == before)
                return cached;

            try
            {
                var entries = new List<SearchChild>();
                foreach (var child in new FileSystemEnumerable<SearchChild>(folder,
                    (ref FileSystemEntry entry) => new SearchChild(entry.FileName.ToString(),
                        entry.IsDirectory && (entry.Attributes & FileAttributes.ReparsePoint) == 0), Enumeration))
                {
                    token.ThrowIfCancellationRequested();
                    if (excluded == null || !Paths.Equals(Path.Join(folder, child.Name), excluded))
                        entries.Add(child);
                }
                var after = ReadStamp(folder);
                return new SearchFolder(before == after ? before : null, entries.ToArray());
            }
            catch (Exception ex) when (IsFileAccessError(ex))
            {
                warn(folder, "Skipped this folder because its listing could not be read.");
                return null;
            }
        }

        internal static DesktopSearchPage Find(ImmutableDictionary<string, SearchFolder> snapshot,
            string root, string term, int limit, CancellationToken token)
        {
            var results = new SortedSet<DesktopSearchMatch>(MatchOrder);
            var visibility = new Dictionary<string, bool>(Paths);
            foreach (var (folder, value) in snapshot)
            {
                token.ThrowIfCancellationRequested();
                foreach (var child in value.Children)
                {
                    if (!child.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (results.Count > limit && StringComparer.Ordinal.Compare(child.Name, results.Max.Name) > 0)
                        continue;

                    var match = new DesktopSearchMatch(child.Name, Path.Join(folder, child.Name));
                    if (!DirectoryVisible(folder, root, visibility) || !Path.Exists(match.Path))
                        continue;
                    if (results.Add(match) && results.Count > limit + 1)
                        results.Remove(results.Max);
                }
            }
            return new DesktopSearchPage(results.Take(limit).ToArray(), results.Count > limit);
        }

        private static bool DirectoryVisible(string folder, string root, Dictionary<string, bool> verified)
        {
            if (verified.TryGetValue(folder, out bool visible))
                return visible;
            visible = Paths.Equals(folder, root) ||
                DirectoryVisible(Path.GetDirectoryName(folder), root, verified);
            visible = visible && ReadStamp(folder) != null;
            verified[folder] = visible;
            return visible;
        }

        internal static SearchFolderStamp? ReadStamp(string path) => ReadStamp(path, out _);

        private static SearchFolderStamp? ReadStamp(string path, out int error)
        {
            using var handle = CreateFileW(@"\\?\" + path, 0x81, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            error = handle.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
            if (handle.IsInvalid || !ReadBasic(handle, 0, out var basic, Marshal.SizeOf<BasicInfo>()) ||
                (basic.Attributes & 0x410) != 0x10 ||
                !ReadId(handle, 18, out var id, Marshal.SizeOf<IdentityInfo>()))
                return null;
            return new SearchFolderStamp(basic.Write, basic.Change, id.Volume, id.Low, id.High);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicInfo
        {
            internal long Created, Access, Write, Change;
            internal uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IdentityInfo
        {
            internal ulong Volume, Low, High;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
            uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReadBasic(SafeFileHandle handle, int kind, out BasicInfo info, int bytes);

        [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReadId(SafeFileHandle handle, int kind, out IdentityInfo info, int bytes);
    }
}
