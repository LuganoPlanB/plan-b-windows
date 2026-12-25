// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace PlanBDesktop.Common
{
    internal sealed class FolderSortItem
    {
        internal readonly object Item;
        internal readonly string Path;
        internal readonly string Name;
        internal FolderSortItem(object item, string path, string name) { Item = item; Path = path; Name = name; }
    }

    internal sealed class ReferenceItemComparer : IEqualityComparer<object>
    {
        internal static readonly ReferenceItemComparer Instance = new ReferenceItemComparer();
        public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
        public int GetHashCode(object item) { return RuntimeHelpers.GetHashCode(item); }
    }

    // Keys are immutable. The owning view changes map membership only between sort passes.
    internal sealed class FolderSortSnapshot : IComparer
    {
        private sealed class Key
        {
            internal readonly string Path, Name;
            internal readonly DateTime Modified;
            internal Key(string path, string name, DateTime modified) { Path = path; Name = name; Modified = modified; }
        }
        private readonly Dictionary<object, Key> keys;
        private readonly Dictionary<string, DateTime> dates;
        private readonly Dictionary<string, int> pathReferences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly StringComparer names;

        private FolderSortSnapshot(Dictionary<object, Key> keys, Dictionary<string, DateTime> dates, StringComparer names)
        {
            this.keys = keys; this.dates = dates; this.names = names;
        }

        internal static FolderSortSnapshot Create(IEnumerable<FolderSortItem> items, Func<string, DateTime> reader, Func<bool> cancelled)
        {
            var snapshot = new FolderSortSnapshot(new Dictionary<object, Key>(ReferenceItemComparer.Instance),
                new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase), StringComparer.CurrentCultureIgnoreCase);
            return snapshot.Add(items, reader, cancelled) ? snapshot : null;
        }

        internal bool ContainsPath(string path) { return !string.IsNullOrEmpty(path) && dates.ContainsKey(path); }

        internal bool Add(IEnumerable<FolderSortItem> items, Func<string, DateTime> reader, Func<bool> cancelled)
        {
            var nextKeys = new Dictionary<object, Key>(ReferenceItemComparer.Instance);
            var nextDates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (FolderSortItem item in items)
            {
                if (cancelled()) return false;
                if (keys.ContainsKey(item.Item) || nextKeys.ContainsKey(item.Item)) continue;
                DateTime date = DateTime.MinValue;
                if (!string.IsNullOrEmpty(item.Path) && !dates.TryGetValue(item.Path, out date) && !nextDates.TryGetValue(item.Path, out date))
                {
                    date = Read(reader, item.Path);
                    if (cancelled()) return false;
                    nextDates.Add(item.Path, date);
                }
                nextKeys.Add(item.Item, new Key(item.Path, item.Name, date));
            }
            if (cancelled()) return false;
            foreach (var date in nextDates) dates.Add(date.Key, date.Value);
            foreach (var entry in nextKeys)
            {
                keys.Add(entry.Key, entry.Value);
                if (string.IsNullOrEmpty(entry.Value.Path)) continue;
                pathReferences.TryGetValue(entry.Value.Path, out int count);
                pathReferences[entry.Value.Path] = count + 1;
            }
            return true;
        }

        internal void Remove(IEnumerable<object> removed)
        {
            foreach (object item in removed)
            {
                if (!keys.TryGetValue(item, out Key key)) continue;
                keys.Remove(item);
                if (string.IsNullOrEmpty(key.Path)) continue;
                int remaining = pathReferences[key.Path] - 1;
                if (remaining > 0) pathReferences[key.Path] = remaining;
                else { pathReferences.Remove(key.Path); dates.Remove(key.Path); }
            }
        }

        public int Compare(object x, object y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null || y == null || !keys.TryGetValue(x, out Key left) || !keys.TryGetValue(y, out Key right)) return 0;
            int result = right.Modified.CompareTo(left.Modified);
            return result != 0 ? result : names.Compare(left.Name, right.Name);
        }

        private static DateTime Read(Func<string, DateTime> reader, string path)
        {
            try { return reader(path); }
            catch (IOException) { return DateTime.MinValue; }
            catch (UnauthorizedAccessException) { return DateTime.MinValue; }
            catch (System.Security.SecurityException) { return DateTime.MinValue; }
        }
    }
}
