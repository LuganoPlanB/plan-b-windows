// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Threading;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class FolderViewInitialAddTests
    {
        [Fact]
        public void EmptyEnumerationResetBeforeTheFirstAddPreservesInitialBuffering()
        {
            Sta(() => {
                var source = new ObservableCollection<object>(); var view = Create(source);
                int resets = 0;
                ((INotifyCollectionChanged)view).CollectionChanged += (_, args) => { if (args.Action == NotifyCollectionChangedAction.Reset) resets++; };
                // ManagedShell.ShellFolder.Enumerate begins with Files.Clear(), even empty.
                source.Clear();
                Assert.Equal(1, resets);
                source.Add("a"); source.Add("b");
                Assert.Equal(1, view.Count);
                PumpUntil(() => view.Count == 2);
                view.Close();
            });
        }

        [Fact]
        public void BindingAnEmptyInitialViewBeforeItsFirstAddPreservesFrameBuffering()
        {
            Sta(() => {
                var source = new ObservableCollection<object>(); var view = Create(source);
                var control = new System.Windows.Controls.ItemsControl { ItemsSource = view };
                source.Add("a"); source.Add("b");
                Assert.Equal(1, view.Count);
                PumpUntil(() => view.Count == 2);
                control.ItemsSource = null; view.Close();
            });
        }

        [Fact]
        public void FirstItemIsImmediateAndFrameReplayPreservesAddIdentityCurrencyAndDuplicates()
        {
            Sta(() => {
                var source = new ObservableCollection<object>();
                var view = Create(source);
                object first = "c", duplicate = "a";
                var events = new List<object>();
                NotifyCollectionChangedEventHandler added = (_, args) => { Assert.Equal(NotifyCollectionChangedAction.Add, args.Action); events.Add(args.NewItems[0]); };
                ((INotifyCollectionChanged)view).CollectionChanged += added;
                source.Add(first);
                Assert.Equal(1, view.Count);
                var selection = new System.Windows.Controls.ListBox { ItemsSource = view, SelectedItem = first };
                view.MoveCurrentTo(first);
                source.Add(duplicate); source.Add("b"); source.Add(duplicate);
                Assert.Equal(1, view.Count);
                PumpUntil(() => view.Count == 4);
                Assert.Equal(new[] { "a", "a", "b", "c" }, view.Cast<string>());
                Assert.Same(first, view.CurrentItem);
                Assert.Same(first, selection.SelectedItem);
                Assert.Same(duplicate, events[1]); Assert.Same(duplicate, events[3]);
                ((INotifyCollectionChanged)view).CollectionChanged -= added;
                source.RemoveAt(3);
                Assert.Equal(new[] { "a", "b", "c" }, view.Cast<string>());
                Assert.Same(first, selection.SelectedItem);
                selection.ItemsSource = null;
                view.Close();
            });
        }

        [Theory]
        [InlineData("remove")]
        [InlineData("replace")]
        [InlineData("move")]
        [InlineData("reset")]
        [InlineData("insert")]
        [InlineData("refresh")]
        public void InterruptedInitialBufferRebuildsActualSourceAndRestoresSynchronousUpdates(string mutation)
        {
            Sta(() => {
                var source = new ObservableCollection<object>(); var view = Create(source);
                source.Add("c"); source.Add("a"); source.Add("b");
                switch (mutation) {
                    case "remove": source.RemoveAt(1); break;
                    case "replace": source[1] = "z"; break;
                    case "move": source.Move(1, 0); break;
                    case "reset": source.Clear(); break;
                    case "insert": source.Insert(0, "z"); break;
                    default: view.Refresh(); break;
                }
                Assert.Equal(source.Cast<string>().OrderBy(x => x, StringComparer.Ordinal), view.Cast<string>());
                source.Add("d"); Assert.Equal(source.Count, view.Count);
                PumpFor(100);
                Assert.Equal(source.Count, view.Count);
                view.Close();
            });
        }

        [Fact]
        public void RefreshCapturesChangedKeysBeforeDiscardingPendingEvents()
        {
            Sta(() => {
                var source = new ObservableCollection<object>(); var keys = new Dictionary<object, string>();
                var view = new FolderCollectionView(source);
                view.BeforeRefresh = () => { foreach (object item in source) keys[item] = item.ToString(); return true; };
                view.BeforeChange = args => { if (args.NewItems != null) foreach (object item in args.NewItems) keys[item] = item.ToString(); return true; };
                view.CustomSort = Comparer<object>.Create((a, b) => StringComparer.Ordinal.Compare(keys[a], keys[b]));
                view.BeginInitialAdds();
                source.Add("z"); source.Add("a");
                keys["z"] = "0";
                view.Refresh();
                Assert.Equal(new[] { "a", "z" }, view.Cast<string>());
                view.Close();
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ReentrantRemovalOrDisposalDuringReplayCannotDeliverObsoleteAdds(bool dispose)
        {
            Sta(() => {
                var source = new ObservableCollection<object>(); var view = Create(source);
                source.Add("c"); source.Add("a"); source.Add("b");
                bool handled = false;
                var delivered = new List<object>();
                ((INotifyCollectionChanged)view).CollectionChanged += (_, args) => {
                    if (args.Action == NotifyCollectionChangedAction.Add) delivered.Add(args.NewItems[0]);
                    if (handled) return; handled = true;
                    if (dispose) view.Close(); else source.Remove("b");
                };
                PumpUntil(() => handled);
                PumpFor(100);
                Assert.Equal(new object[] { "a" }, delivered);
                Assert.Equal(new[] { "a", "c" }, view.Cast<string>());
                view.Close();
            });
        }

        [Fact]
        public void QuietIntervalEndsBufferingButAnIdleTurnBetweenAddsDoesNot()
        {
            Sta(() => {
                var source = new ObservableCollection<object>(); var view = Create(source);
                source.Add("a");
                var idle = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => idle.Continue = false));
                Dispatcher.PushFrame(idle);
                source.Add("b");
                Assert.Equal(1, view.Count);
                PumpUntil(() => view.Count == 2);
                PumpFor(350);
                source.Add("c"); Assert.Equal(3, view.Count);
                view.Close();
            });
        }

        [Fact]
        public void DefaultAndPopulatedViewsStaySynchronousAndClosedViewsIgnoreChanges()
        {
            Sta(() => {
                var source = new ObservableCollection<object> { "a" };
                var view = new FolderCollectionView(source) { CustomSort = StringComparer.Ordinal }; view.BeginInitialAdds();
                source.Add("b"); source.Add("c"); Assert.Equal(3, view.Count);
                view.Close(); source.Add("d"); view.Refresh(); view.BeginInitialAdds();
                Assert.Equal(3, view.Count);
                var ordinary = new FolderCollectionView(new ObservableCollection<object>());
                var list = (ObservableCollection<object>)ordinary.SourceCollection;
                list.Add("a"); list.Add("b"); Assert.Equal(2, ordinary.Count); ordinary.Close();
            });
        }

        [Fact]
        public void ShutdownStopsPendingReplayWithoutDeliveringMoreItems()
        {
            Sta(() => {
                var source = new ObservableCollection<object>(); var view = Create(source);
                source.Add("a"); source.Add("b");
                Dispatcher.CurrentDispatcher.InvokeShutdown();
                Assert.Equal(1, view.Count);
                view.Close();
            });
        }

        [Fact]
        public void PendingInitialTimerDoesNotRootAnAbandonedViewOnALiveDispatcher()
        {
            Sta(() => {
                WeakReference abandoned = Abandon();
                for (int i = 0; i < 5 && abandoned.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); PumpFor(40); GC.Collect(); }
                Assert.False(abandoned.IsAlive);
                Assert.False(Dispatcher.CurrentDispatcher.HasShutdownStarted);
            });
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference Abandon()
        {
            var source = new ObservableCollection<object>();
            var view = Create(source); source.Add("a"); source.Add("b"); return new WeakReference(view);
        }

        private static FolderCollectionView Create(ObservableCollection<object> source)
        {
            var view = new FolderCollectionView(source) { CustomSort = StringComparer.Ordinal };
            view.BeginInitialAdds(); return view;
        }
        private static void PumpFor(int milliseconds)
        {
            var timer = Stopwatch.StartNew(); PumpUntil(() => timer.ElapsedMilliseconds >= milliseconds);
        }
        private static void PumpUntil(Func<bool> complete)
        {
            var watch = Stopwatch.StartNew();
            while (!complete()) {
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "Dispatcher condition timed out.");
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
            }
        }
        private static void Sta(Action action)
        {
            Exception failure = null;
            var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } finally { if (!Dispatcher.CurrentDispatcher.HasShutdownStarted) Dispatcher.CurrentDispatcher.InvokeShutdown(); } });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "STA test did not finish.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
