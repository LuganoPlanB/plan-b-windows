// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PlanBDesktop.Common;
using ManagedShell.ShellFolders;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class FolderViewTests
    {
        private readonly Xunit.Abstractions.ITestOutputHelper output;
        public FolderViewTests(Xunit.Abstractions.ITestOutputHelper output) { this.output = output; }
        private static readonly DateTime Epoch = new DateTime(2025, 1, 2, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void FilesAndDirectoriesAreSortedByTimeBeforeName()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    directory.AddFile("a-old.txt", Epoch);
                    directory.AddFile("z-new.txt", Epoch.AddSeconds(2));
                    string subdirectory = Path.Combine(directory.Path, "b-middle");
                    Directory.CreateDirectory(subdirectory);
                    Directory.SetLastWriteTimeUtc(subdirectory, Epoch.AddSeconds(1));
                    using (var folder = directory.Open())
                    {
                        var view = new FolderView(folder);
                        Assert.Equal(new[] { "z-new.txt", "b-middle", "a-old.txt" }, Names(view));
                    }
                }
            });
        }

        [Fact]
        public void EqualTimestampsAreSortedByName()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    directory.AddFile("z.txt", Epoch);
                    directory.AddFile("a.txt", Epoch);
                    using (var folder = directory.Open())
                    {
                        Assert.Equal(new[] { "a.txt", "z.txt" }, Names(new FolderView(folder)));
                    }
                }
            });
        }

        [Fact]
        public void RefreshReadsNewTimestampsInsteadOfCachedDates()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string oldFile = directory.AddFile("a.txt", Epoch);
                    directory.AddFile("z.txt", Epoch.AddSeconds(2));
                    using (var folder = directory.Open())
                    {
                        var view = new FolderView(folder);
                        Assert.Equal(new[] { "z.txt", "a.txt" }, Names(view));
                        File.SetLastWriteTimeUtc(oldFile, Epoch.AddSeconds(4));
                        view.DisplayItems.Refresh();
                        Assert.Equal(new[] { "a.txt", "z.txt" }, Names(view));
                    }
                }
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ShellRefreshResortsEvenWhenTheNameIsUnchanged(bool workerThread)
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string oldFile = directory.AddFile("a.txt", Epoch);
                    directory.AddFile("z.txt", Epoch.AddSeconds(2));
                    using (var folder = directory.Open())
                    {
                        var view = new FolderView(folder);
                        Assert.Equal(new[] { "z.txt", "a.txt" }, Names(view));
                        ShellFile file = folder.Files.Single(item => item.Path == oldFile);
                        string name = file.DisplayName;
                        File.SetLastWriteTimeUtc(oldFile, Epoch.AddSeconds(4));
                        if (workerThread)
                            Task.Run(() => file.Refresh()).GetAwaiter().GetResult();
                        else
                            file.Refresh();

                        WaitFor(() => Names(view).First() == "a.txt");
                        Assert.Equal(name, file.DisplayName);
                    }
                }
            });
        }

        [Fact]
        public void MissingFilesSortLastAndRecreatedPathsUseTheirNewTimestamp()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string newest = directory.AddFile("z.txt", Epoch.AddSeconds(2));
                    directory.AddFile("a.txt", Epoch);
                    using (var folder = directory.Open())
                    {
                        var view = new FolderView(folder);
                        Assert.Equal(new[] { "z.txt", "a.txt" }, Names(view));
                        // Watchers are disabled here so the view still contains the vanished item.
                        File.Delete(newest);
                        view.DisplayItems.Refresh();
                        Assert.Equal(new[] { "a.txt", "z.txt" }, Names(view));
                        directory.AddFile("z.txt", Epoch.AddSeconds(4));
                        view.DisplayItems.Refresh();
                        Assert.Equal(new[] { "z.txt", "a.txt" }, Names(view));
                    }
                }
            });
        }

        [Fact]
        public void AddedAndResetItemsContinueToReceiveTimestampUpdates()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    directory.AddFile("z.txt", Epoch.AddSeconds(2));
                    using (var folder = directory.Open())
                    {
                        var view = new FolderView(folder);
                        string path = directory.AddFile("a.txt", Epoch);
                        var added = new ShellFile(folder, path);
                        folder.Files.Add(added);
                        Assert.Equal(new[] { "z.txt", "a.txt" }, Names(view));
                        File.SetLastWriteTimeUtc(path, Epoch.AddSeconds(4));
                        added.Refresh();
                        WaitFor(() => Names(view).First() == "a.txt");

                        ShellFile[] files = folder.Files.ToArray();
                        folder.Files.Clear();
                        Assert.Empty(Names(view));
                        foreach (ShellFile file in files)
                            folder.Files.Add(file);

                        File.SetLastWriteTimeUtc(path, Epoch);
                        added.Refresh();
                        WaitFor(() => Names(view).First() == "z.txt");
                        folder.Files.Remove(added);
                        added.Dispose();
                        Assert.Equal(new[] { "z.txt" }, Names(view));
                    }
                }
            });
        }

        [Fact]
        public void ExistingFileWatcherResortsTheViewAfterAWrite()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string oldFile = directory.AddFile("a.txt", Epoch);
                    directory.AddFile("z.txt", Epoch.AddSeconds(2));
                    using (var folder = directory.Open(watchChanges: true))
                    {
                        var view = new FolderView(folder);
                        Assert.Equal(new[] { "z.txt", "a.txt" }, Names(view));
                        File.AppendAllText(oldFile, "updated");
                        WaitFor(() => Names(view).First() == "a.txt");
                    }
                }
            });
        }

        [Fact]
        public void TwoViewsOfTheSameFolderHaveIndependentSorting()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    directory.AddFile("a.txt", Epoch);
                    directory.AddFile("z.txt", Epoch.AddSeconds(2));
                    using (var folder = directory.Open())
                    {
                        var first = new FolderView(folder);
                        var second = new FolderView(folder);
                        Assert.NotSame(first.DisplayItems, second.DisplayItems);
                        first.DisplayItems.Filter = item => false;
                        Assert.Empty(Names(first));
                        Assert.Equal(new[] { "z.txt", "a.txt" }, Names(second));
                    }
                }
            });
        }

        [Fact]
        public void NullLocationProducesAnEmptyView()
        {
            RunOnSta(() => Assert.Empty(Names(new FolderView(null))));
        }

        [Fact]
        public void MetadataReaderSeamCountsRealRefreshReadsWithoutChangingOrder()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    directory.AddFile("z.txt", Epoch);
                    directory.AddFile("a.txt", Epoch);
                    string subdirectory = Path.Combine(directory.Path, "middle");
                    Directory.CreateDirectory(subdirectory);
                    Directory.SetLastWriteTimeUtc(subdirectory, Epoch.AddSeconds(1));
                    using (var folder = directory.Open())
                    {
                        var reads = new System.Collections.Generic.List<string>();
                        var view = new FolderView(folder, path => { reads.Add(path); return FolderView.ReadDateModified(path); });
                        reads.Clear();
                        view.DisplayItems.Refresh();
                        Assert.Equal(new[] { "middle", "a.txt", "z.txt" }, Names(view));
                        Assert.NotEmpty(reads);
                        Assert.Equal(folder.Files.Select(file => file.Path).OrderBy(path => path), reads.Distinct().OrderBy(path => path));
                    }
                }
            });
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void UnavailableMetadataSortsLastThenByUnchangedDisplayName(int failure)
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    directory.AddFile("dated.txt", Epoch);
                    directory.AddFile("z-unavailable.txt", Epoch.AddSeconds(3));
                    directory.AddFile("a-unavailable.txt", Epoch.AddSeconds(2));
                    using (var folder = directory.Open())
                    {
                        string[] originalNames = folder.Files.Select(file => file.DisplayName).ToArray();
                        var view = new FolderView(folder, path =>
                        {
                            if (Path.GetFileName(path).Contains("unavailable"))
                            {
                                if (failure == 0) throw new IOException("Simulated metadata race.");
                                if (failure == 1) throw new UnauthorizedAccessException("Simulated unavailable path.");
                                throw new System.Security.SecurityException("Simulated restricted path.");
                            }
                            return FolderView.ReadDateModified(path);
                        });
                        Assert.Equal(new[] { "dated.txt", "a-unavailable.txt", "z-unavailable.txt" }, Names(view));
                        Assert.Equal(originalNames, folder.Files.Select(file => file.DisplayName));
                    }
                }
            });
        }

        [Fact]
        public void ExistingFileWatcherUpdatesRenamedItemsWithoutLosingOrder()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string renamed = directory.AddFile("z.txt", Epoch);
                    directory.AddFile("middle.txt", Epoch);
                    using (var folder = directory.Open(watchChanges: true))
                    {
                        var view = new FolderView(folder);
                        Assert.Equal(new[] { "middle.txt", "z.txt" }, Names(view));
                        File.Move(renamed, Path.Combine(directory.Path, "a.txt"));
                        WaitFor(() => Names(view).SequenceEqual(new[] { "a.txt", "middle.txt" }));
                    }
                }
            });
        }

        [Fact]
        public void ExistingFileWatcherRemovesDeletedItems()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string deleted = directory.AddFile("new.txt", Epoch.AddSeconds(2));
                    directory.AddFile("old.txt", Epoch);
                    using (var folder = directory.Open(watchChanges: true))
                    {
                        var view = new FolderView(folder);
                        File.Delete(deleted);
                        WaitFor(() => Names(view).SequenceEqual(new[] { "old.txt" }));
                    }
                }
            });
        }

        private static string[] Names(FolderView view)
        {
            return view.DisplayItems.Cast<ShellFile>().Select(file => Path.GetFileName(file.Path)).ToArray();
        }

        [Fact]
        public void RemovingOneDuplicateReferenceKeepsBothViewsObservedAndReadsEachPathOnce()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string a = directory.AddFile("a.txt", Epoch);
                    directory.AddFile("b.txt", Epoch.AddSeconds(1));
                    directory.AddFile("c.txt", Epoch.AddSeconds(2));
                    using (var folder = directory.Open())
                    {
                        int firstReads = 0, secondReads = 0;
                        using (var first = new FolderView(folder, path => { firstReads++; return FolderView.ReadDateModified(path); }))
                        using (var second = new FolderView(folder, path => { secondReads++; return FolderView.ReadDateModified(path); }))
                        {
                            ShellFile retained = folder.Files.Single(file => file.Path == a);
                            File.SetLastWriteTimeUtc(a, Epoch.AddSeconds(4));
                            retained.Refresh();
                            WaitFor(() => Names(first).First() == "a.txt" && Names(second).First() == "a.txt");
                            folder.Files.Add(retained);
                            folder.Files.RemoveAt(folder.Files.Count - 1);
                            File.SetLastWriteTimeUtc(a, Epoch.AddSeconds(-1));
                            retained.Refresh();
                            WaitFor(() => Names(first).Last() == "a.txt" && Names(second).Last() == "a.txt");
                            folder.Files.Add(retained);
                            firstReads = secondReads = 0;
                            first.DisplayItems.Refresh();
                            second.DisplayItems.Refresh();
                            Assert.Equal(3, firstReads);
                            Assert.Equal(3, secondReads);
                            Assert.Equal(4, Names(first).Length);
                            folder.Files.RemoveAt(folder.Files.Count - 1);
                        }
                    }
                }
            });
        }

        [Fact]
        public void DistinctWrappersShareOneTimestampReadAndRetainIndependentNotifications()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string a = directory.AddFile("a.txt", Epoch);
                    directory.AddFile("b.txt", Epoch.AddSeconds(1));
                    using (var folder = directory.Open())
                    {
                        int reads = 0;
                        using (var view = new FolderView(folder, path => { reads++; return FolderView.ReadDateModified(path); }))
                        using (var alias = new ShellFile(folder, a))
                        {
                            folder.Files.Add(alias);
                            reads = 0;
                            view.DisplayItems.Refresh();
                            Assert.Equal(2, reads);
                            folder.Files.Remove(alias);
                            File.SetLastWriteTimeUtc(a, Epoch.AddSeconds(3));
                            folder.Files.Single(file => file.Path == a).Refresh();
                            WaitFor(() => Names(view).SequenceEqual(new[] { "a.txt", "b.txt" }));
                        }
                    }
                }
            });
        }

        [Fact]
        public void IncrementalInsertReplaceMoveAndRemovePrepareKeysBeforeWpfComparison()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    directory.AddFile("old.txt", Epoch);
                    using (var folder = directory.Open())
                    {
                        int reads = 0;
                        using (var view = new FolderView(folder, path => { reads++; return FolderView.ReadDateModified(path); }))
                        {
                            var inserted = new ShellFile(folder, directory.AddFile("inserted.txt", Epoch.AddSeconds(2)));
                            reads = 0;
                            folder.Files.Insert(0, inserted);
                            Assert.Equal(new[] { "inserted.txt", "old.txt" }, Names(view));
                            Assert.Equal(1, reads);
                            var replacement = new ShellFile(folder, directory.AddFile("replacement.txt", Epoch.AddSeconds(4)));
                            reads = 0;
                            folder.Files[0] = replacement;
                            Assert.Equal(new[] { "replacement.txt", "old.txt" }, Names(view));
                            Assert.Equal(1, reads);
                            inserted.Dispose();
                            reads = 0;
                            folder.Files.Move(0, 1);
                            Assert.Equal(new[] { "replacement.txt", "old.txt" }, Names(view));
                            Assert.Equal(0, reads);
                            folder.Files.Remove(replacement);
                            Assert.Equal(new[] { "old.txt" }, Names(view));
                            Assert.Equal(0, reads);
                            replacement.Dispose();
                        }
                    }
                }
            });
        }

        [Fact]
        public void WorkerPropertyBurstCoalescesAndDisposedCallbacksDoNoMetadataWork()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string a = directory.AddFile("a.txt", Epoch);
                    directory.AddFile("b.txt", Epoch.AddSeconds(1));
                    using (var folder = directory.Open())
                    {
                        int reads = 0;
                        var view = new FolderView(folder, path => { reads++; return FolderView.ReadDateModified(path); });
                        ShellFile file = folder.Files.Single(item => item.Path == a);
                        reads = 0;
                        File.SetLastWriteTimeUtc(a, Epoch.AddSeconds(4));
                        Task.Run(() => { for (int i = 0; i < 30; i++) file.Refresh(); }).GetAwaiter().GetResult();
                        Assert.Equal(0, reads);
                        WaitFor(() => Names(view).First() == "a.txt");
                        Assert.Equal(2, reads);
                        reads = 0;
                        Task.Run(() => file.Refresh()).GetAwaiter().GetResult();
                        view.Dispose();
                        PumpIdle();
                        file.Refresh();
                        view.DisplayItems.Refresh();
                        PumpIdle();
                        Assert.Equal(0, reads);
                    }
                }
            });
        }

        [Fact]
        public void SlowInvalidatedRefreshDiscardsItsPartialFrameAndPublishesLatestKeys()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    string a = directory.AddFile("a.txt", Epoch);
                    directory.AddFile("b.txt", Epoch.AddSeconds(1));
                    using (var folder = directory.Open())
                    {
                        ShellFile changed = folder.Files.Single(file => file.Path == a);
                        int reads = 0;
                        bool invalidate = false;
                        using (var view = new FolderView(folder, path =>
                        {
                            reads++;
                            if (invalidate)
                            {
                                invalidate = false;
                                Thread.Sleep(10);
                                File.SetLastWriteTimeUtc(a, Epoch.AddSeconds(4));
                                for (int i = 0; i < 20; i++) changed.Refresh();
                            }
                            return FolderView.ReadDateModified(path);
                        }))
                        {
                            reads = 0;
                            invalidate = true;
                            view.DisplayItems.Refresh();
                            Assert.Equal(1, reads);
                            Assert.Equal("b.txt", Names(view).First());
                            WaitFor(() => Names(view).First() == "a.txt");
                            Assert.Equal(3, reads);
                        }
                    }
                }
            });
        }

        [Fact]
        public void AbandonedViewDoesNotRetainItsReaderThroughDispatcherShutdown()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    directory.AddFile("a.txt", Epoch);
                    WeakReference reader = CreateAbandonedReader(directory);
                    for (int i = 0; i < 5 && reader.IsAlive; i++)
                    {
                        GC.Collect();
                        PumpIdle();
                        GC.Collect();
                    }
                    Assert.False(reader.IsAlive);
                }
            });
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference CreateAbandonedReader(TestDirectory directory)
        {
            using (var folder = directory.Open())
            {
                object sentinel = new object();
                var view = new FolderView(folder, path => { GC.KeepAlive(sentinel); return FolderView.ReadDateModified(path); });
                var weak = new WeakReference(sentinel);
                GC.KeepAlive(view);
                return weak;
            }
        }

        [Fact]
        public void BufferedInitialAddsCaptureKeysOnceAndPropertyRefreshInterruptsThePendingFrame()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                using (var folder = directory.Open())
                {
                    int reads = 0;
                    using (var view = new FolderView(folder, path => { reads++; return FolderView.ReadDateModified(path); }, true))
                    {
                        string a = directory.AddFile("a.txt", Epoch);
                        string b = directory.AddFile("b.txt", Epoch.AddSeconds(1));
                        var first = new ShellFile(folder, a);
                        var second = new ShellFile(folder, b);
                        folder.Files.Add(first); folder.Files.Add(second);
                        Assert.Single(Names(view));
                        Assert.Equal(2, reads);
                        File.SetLastWriteTimeUtc(a, Epoch.AddSeconds(2));
                        first.Refresh();
                        WaitFor(() => Names(view).SequenceEqual(new[] { "a.txt", "b.txt" }));
                        Assert.Equal(4, reads);
                        folder.Files.Add(first);
                        folder.Files.RemoveAt(folder.Files.Count - 1);
                        File.SetLastWriteTimeUtc(a, Epoch.AddSeconds(-1));
                        first.Refresh();
                        WaitFor(() => Names(view).SequenceEqual(new[] { "b.txt", "a.txt" }));
                    }
                }
            });
        }

        [Fact]
        public void RealAsyncEnumerationRetainsItsInitialResetAndBatchesAppendEvents()
        {
            RunOnSta(() =>
            {
                using (var directory = new TestDirectory())
                {
                    for (int i = 0; i < 24; i++) directory.AddFile(i.ToString("D2") + ".txt", Epoch.AddSeconds(i));
                    using (var folder = new ShellFolder(directory.Path, IntPtr.Zero, true, false))
                    {
                        var source = folder.Files;
                        int reads = 0, resets = 0, adds = 0, appendAdds = 0, delayedAdds = 0, forwarded = 0;
                        using (var view = new FolderView(folder, path => { reads++; return FolderView.ReadDateModified(path); }, true))
                        {
                            ((System.Collections.Specialized.INotifyCollectionChanged)view.DisplayItems).CollectionChanged += (_, args) => {
                                if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add) forwarded++;
                            };
                            source.CollectionChanged += (_, args) => {
                                if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) resets++;
                                if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)
                                {
                                    adds++;
                                    if (args.NewStartingIndex == source.Count - 1) appendAdds++;
                                    if (view.DisplayItems.Cast<ShellFile>().Count() < source.Count) delayedAdds++;
                                }
                            };
                            WaitFor(() => source.Count == 24 && view.DisplayItems.Cast<ShellFile>().Count() == 24);
                            Assert.Equal(1, resets);
                            Assert.Equal(24, adds);
                            Assert.Equal(24, appendAdds);
                            Assert.Equal(24, forwarded);
                            Assert.True(delayedAdds > 0);
                            Assert.Equal(24, reads);
                            Assert.Equal(Enumerable.Range(0, 24).Reverse().Select(i => i.ToString("D2") + ".txt"), Names(view));
                            output.WriteLine("Real async initial enumeration: resets={0}, adds={1}, appendAdds={2}, delayedAdds={3}, forwardedAdds={4}, metadataReads={5}", resets, adds, appendAdds, delayedAdds, forwarded, reads);
                        }
                    }
                }
            });
        }

        private static void PumpIdle()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        private static void WaitFor(Func<bool> condition)
        {
            var frame = new DispatcherFrame();
            var elapsed = Stopwatch.StartNew();
            var timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(10)
            };
            timer.Tick += (sender, args) =>
            {
                if (condition() || elapsed.Elapsed > TimeSpan.FromSeconds(10))
                    frame.Continue = false;
            };
            timer.Start();
            try
            {
                Dispatcher.PushFrame(frame);
                Assert.True(condition(), "The folder view did not reach the expected order within 10 seconds.");
            }
            finally
            {
                timer.Stop();
            }
        }

        private static void RunOnSta(Action action)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { action(); }
                catch (Exception exception) { failure = exception; }
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread timed out.");
            if (failure != null)
                ExceptionDispatchInfo.Capture(failure).Throw();
        }

        private sealed class TestDirectory : IDisposable
        {
            public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PlanBFolderView-" + Guid.NewGuid());

            public TestDirectory() { Directory.CreateDirectory(Path); }

            public string AddFile(string name, DateTime modifiedUtc)
            {
                string path = System.IO.Path.Combine(Path, name);
                File.WriteAllText(path, "test");
                File.SetLastWriteTimeUtc(path, modifiedUtc);
                return path;
            }

            public ShellFolder Open(bool watchChanges = false)
            {
                return new ShellFolder(Path, IntPtr.Zero, false, watchChanges);
            }

            public void Dispose() { Directory.Delete(Path, true); }
        }
    }
}
