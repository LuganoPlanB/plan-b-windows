// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Globalization;
using System.IO;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class FolderViewSnapshotTests
    {
        private static readonly DateTime Epoch = new DateTime(2025, 1, 2, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void WeakForwarderFiltersPropertiesAndAcceptsDisplayNameAndAllNotifications()
        {
            var target = new ListenerTarget();
            var source = new NotificationSource();
            var listener = new FolderPropertyChangeListener<ListenerTarget>(target, static (owner, sender, args) => owner.Count++);
            source.PropertyChanged += listener.Handler;
            source.Raise("Icon");
            Assert.Equal(0, target.Count);
            source.Raise("DisplayName");
            source.Raise("");
            source.Raise(null);
            listener.Handler(source, null);
            Assert.Equal(4, target.Count);
            source.PropertyChanged -= listener.Handler;
            source.Raise("DisplayName");
            Assert.Equal(4, target.Count);
        }

        [Fact]
        public void WeakForwarderDetachesOnTheFirstNotificationAfterItsOwnerIsCollected()
        {
            var source = new NotificationSource();
            WeakReference owner = AddAbandonedListener(source);
            for (int i = 0; i < 5 && owner.IsAlive; i++) GC.Collect();
            Assert.False(owner.IsAlive);
            source.Raise("Icon");
            Assert.Equal(0, source.SubscriberCount);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference AddAbandonedListener(NotificationSource source)
        {
            var target = new ListenerTarget();
            var listener = new FolderPropertyChangeListener<ListenerTarget>(target, static (owner, sender, args) => owner.Count++);
            source.PropertyChanged += listener.Handler;
            return new WeakReference(target);
        }

        private sealed class ListenerTarget { internal int Count; }
        private sealed class NotificationSource : System.ComponentModel.INotifyPropertyChanged
        {
            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
            internal int SubscriberCount => PropertyChanged?.GetInvocationList().Length ?? 0;
            internal void Raise(string property) { PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(property)); }
        }

        [Fact]
        public void SnapshotReadsDistinctPathsOnceAndComparisonUsesOnlyCapturedKeys()
        {
            object a = new object(), z = new object(), missing = new object();
            int calls = 0;
            var snapshot = FolderSortSnapshot.Create(new[] {
                new FolderSortItem(z, @"C:\fixture\file.txt", "z"),
                new FolderSortItem(a, @"c:\FIXTURE\FILE.TXT", "a"),
                new FolderSortItem(missing, null, "missing")
            }, path => { calls++; return Epoch; }, () => false);
            Assert.Equal(1, calls);
            for (int i = 0; i < 20; i++)
            {
                Assert.True(snapshot.Compare(a, z) < 0);
                Assert.True(snapshot.Compare(a, missing) < 0);
                Assert.Equal(0, snapshot.Compare(a, a));
                Assert.Equal(0, snapshot.Compare(null, a));
                Assert.Equal(0, snapshot.Compare(a, new object()));
            }
            Assert.Equal(1, calls);
            Assert.False(snapshot.ContainsPath(null));
            Assert.True(snapshot.ContainsPath(@"C:\fixture\file.txt"));
        }

        [Fact]
        public void IncrementalKeysRetainSharedPathsUntilTheLastWrapperLeaves()
        {
            object a = new object(), b = new object(), c = new object(), noPath = new object();
            int calls = 0;
            Func<string, DateTime> reader = path => Epoch.AddSeconds(++calls);
            var snapshot = FolderSortSnapshot.Create(new[] { new FolderSortItem(a, "path", "a"), new FolderSortItem(b, "PATH", "b") }, reader, () => false);
            Assert.True(snapshot.Add(new[] { new FolderSortItem(a, "path", "duplicate"), new FolderSortItem(c, "path", "c"), new FolderSortItem(noPath, "", "empty") }, reader, () => false));
            Assert.Equal(1, calls);
            snapshot.Remove(new[] { a, new object(), noPath });
            Assert.True(snapshot.ContainsPath("path"));
            snapshot.Remove(new[] { b, c });
            Assert.False(snapshot.ContainsPath("path"));
            Assert.True(snapshot.Add(new[] { new FolderSortItem(a, "path", "a") }, reader, () => false));
            Assert.Equal(2, calls);
        }

        [Fact]
        public void CancelledBuildsAndAdditionsNeverPublishPartialKeys()
        {
            object item = new object();
            var input = new[] { new FolderSortItem(item, "first", "first") };
            int reads = 0;
            Assert.Null(FolderSortSnapshot.Create(input, path => { reads++; return Epoch; }, () => true));
            Assert.Equal(0, reads);
            bool cancelled = false;
            Assert.Null(FolderSortSnapshot.Create(input, path => { cancelled = true; return Epoch; }, () => cancelled));
            var snapshot = FolderSortSnapshot.Create(input, path => Epoch, () => false);
            cancelled = false;
            Assert.False(snapshot.Add(new[] { new FolderSortItem(new object(), "second", "second") }, path => { cancelled = true; return Epoch; }, () => cancelled));
            Assert.False(snapshot.ContainsPath("second"));
            Assert.True(snapshot.ContainsPath("first"));
            Assert.Null(FolderSortSnapshot.Create(Array.Empty<FolderSortItem>(), path => Epoch, () => true));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void UnavailableSnapshotKeysSortLastThenByCapturedName(int failure)
        {
            object dated = new object(), a = new object(), z = new object();
            var snapshot = FolderSortSnapshot.Create(new[] { new FolderSortItem(z, "bad-z", "z"), new FolderSortItem(a, "bad-a", "a"), new FolderSortItem(dated, "dated", "dated") }, path =>
            {
                if (path == "dated") return Epoch;
                if (failure == 0) throw new IOException();
                if (failure == 1) throw new UnauthorizedAccessException();
                throw new System.Security.SecurityException();
            }, () => false);
            Assert.True(snapshot.Compare(dated, a) < 0);
            Assert.True(snapshot.Compare(a, z) < 0);
        }

        [Fact]
        public void SnapshotPreservesCurrentCultureIgnoreCaseNameTies()
        {
            CultureInfo original = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                object first = new object(), second = new object();
                var snapshot = FolderSortSnapshot.Create(new[] { new FolderSortItem(first, "first", "I"), new FolderSortItem(second, "second", "ı") }, path => Epoch, () => false);
                Assert.Equal(Math.Sign(string.Compare("I", "ı", StringComparison.CurrentCultureIgnoreCase)), Math.Sign(snapshot.Compare(first, second)));
            }
            finally { CultureInfo.CurrentCulture = original; }
        }

        [Fact]
        public void SingleQueryReaderMatchesManagedFileDirectoryAndLongPathTimes()
        {
            string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PlanBSnapshot-" + Guid.NewGuid()));
            Directory.CreateDirectory(root);
            try
            {
                string file = Path.Combine(root, "file.txt");
                File.WriteAllText(file, "fixture");
                File.SetLastWriteTimeUtc(file, Epoch);
                Assert.Equal(File.GetLastWriteTimeUtc(file), FileTimestampReader.Read(file));
                Assert.Equal(Directory.GetLastWriteTimeUtc(root), FileTimestampReader.Read(root));
                string deep = root;
                for (int i = 0; i < 6; i++) deep = Path.Combine(deep, new string('d', 48));
                Directory.CreateDirectory(deep);
                string longFile = Path.Combine(deep, "long.txt");
                File.WriteAllText(longFile, "fixture");
                File.SetLastWriteTimeUtc(longFile, Epoch);
                Assert.True(longFile.Length > 260);
                Assert.Equal(File.GetLastWriteTimeUtc(longFile), FileTimestampReader.Read(longFile));
                Assert.Equal(DateTime.MinValue, FileTimestampReader.Read(file + "\0ignored"));
                Assert.Equal(DateTime.MinValue, FileTimestampReader.Read(Path.Combine(root, "absent.txt")));
            }
            finally
            {
                string absolute = Path.GetFullPath(root);
                if (!absolute.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Fixture escaped temporary root.");
                Directory.Delete(absolute, true);
            }
        }

        [Fact]
        public void SingleQueryReaderDistinguishesMissingFromValid1601AndMalformedTimes()
        {
            Assert.Equal(DateTime.MinValue, FileTimestampReader.Read(null));
            Assert.Equal(DateTime.MinValue, FileTimestampReader.Read(""));
            Assert.Equal(DateTime.MinValue, FileTimestampReader.Read("   "));
            Assert.Equal(DateTime.MinValue, FileTimestampReader.Decode(ulong.MaxValue));
            Assert.Equal(DateTime.FromFileTimeUtc(0), FileTimestampReader.Decode(0));
            Assert.Equal(Epoch, FileTimestampReader.Decode((ulong)Epoch.ToFileTimeUtc()));
        }
    }
}
