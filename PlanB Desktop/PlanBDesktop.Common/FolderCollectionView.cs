// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows.Data;
using System.Windows.Threading;

namespace PlanBDesktop.Common
{
    // Only an internally owned, initially empty asynchronous desktop opts in.
    // Preserve individual Add notifications, but deliver a frame's additions together.
    internal sealed class FolderCollectionView : ListCollectionView
    {
        internal Func<bool> BeforeRefresh;
        internal Func<NotifyCollectionChangedEventArgs, bool> BeforeChange;
        internal Action<NotifyCollectionChangedEventArgs> AfterChange;
        private readonly List<NotifyCollectionChangedEventArgs> pending = new List<NotifyCollectionChangedEventArgs>();
        private DispatcherTimer timer;
        private DispatcherOperation quietOperation;
        private bool closed, initialAdds, firstAdded, initialEmptyReset;
        private int revision;
        private long lastAdd;

        internal FolderCollectionView(IList source) : base(source) { }

        internal void BeginInitialAdds()
        {
            if (!closed && SourceCollection is IList source && source.Count == 0) initialAdds = true;
        }

        protected override void RefreshOverride()
        {
            if (!initialEmptyReset || firstAdded) StopInitialAdds();
            if (closed || (BeforeRefresh != null && !BeforeRefresh())) return;
            base.RefreshOverride();
        }

        protected override void ProcessCollectionChanged(NotifyCollectionChangedEventArgs args)
        {
            if (closed || (BeforeChange != null && !BeforeChange(args))) return;
            if (initialAdds)
            {
                if (!firstAdded && args.Action == NotifyCollectionChangedAction.Reset &&
                    SourceCollection is IList empty && empty.Count == 0 && Count == 0)
                {
                    // ManagedShell starts asynchronous enumeration by clearing its
                    // empty collection. Preserve that Reset without ending startup.
                    initialEmptyReset = true;
                    try { Forward(args); }
                    finally { initialEmptyReset = false; }
                    return;
                }
                if (args.Action != NotifyCollectionChangedAction.Add || args.NewItems.Count != 1 ||
                    !(SourceCollection is IList source) || args.NewStartingIndex != source.Count - 1)
                {
                    // The source already contains this mutation. Rebuild rather than replay
                    // stale queued positions or objects that a watcher may have disposed.
                    Refresh();
                    return;
                }
                lastAdd = Stopwatch.GetTimestamp();
                EnsureTimer();
                if (firstAdded) { pending.Add(args); return; }
                firstAdded = true;
            }
            Forward(args);
        }

        private void Forward(NotifyCollectionChangedEventArgs args)
        {
            base.ProcessCollectionChanged(args);
            if (!closed) AfterChange?.Invoke(args);
        }

        private void EnsureTimer()
        {
            if (timer != null) return;
            var weak = new WeakReference<FolderCollectionView>(this);
            timer = new DispatcherTimer(DispatcherPriority.DataBind, Dispatcher) { Interval = TimeSpan.FromMilliseconds(33) };
            EventHandler tick = null;
            tick = (sender, args) =>
            {
                if (weak.TryGetTarget(out FolderCollectionView owner)) owner.FlushInitialAdds();
                else { var abandoned = (DispatcherTimer)sender; abandoned.Stop(); abandoned.Tick -= tick; }
            };
            timer.Tick += tick;
            timer.Start();
        }

        private void FlushInitialAdds()
        {
            if (closed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) { StopInitialAdds(); return; }
            int version = revision;
            var batch = pending.ToArray();
            pending.Clear();
            foreach (NotifyCollectionChangedEventArgs change in batch)
            {
                if (closed || revision != version) return;
                Forward(change);
            }
            // Background collection inserts can be separated by idle callbacks. A real
            // quiet interval, not a single idle turn, ends this bounded startup policy.
            if (pending.Count == 0 && quietOperation == null && (Stopwatch.GetTimestamp() - lastAdd) / (double)Stopwatch.Frequency >= .250)
            {
                long observedAdd = lastAdd;
                var weak = new WeakReference<FolderCollectionView>(this);
                quietOperation = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
                {
                    if (!weak.TryGetTarget(out FolderCollectionView owner)) return;
                    owner.quietOperation = null;
                    if (owner.lastAdd == observedAdd && owner.pending.Count == 0) owner.StopInitialAdds();
                }));
            }
        }

        private void StopInitialAdds()
        {
            initialAdds = false;
            revision++;
            pending.Clear();
            quietOperation?.Abort();
            quietOperation = null;
            timer?.Stop();
            timer = null;
        }

        internal void Close()
        {
            closed = true;
            StopInitialAdds();
            BeforeRefresh = null; BeforeChange = null; AfterChange = null;
            DetachFromSourceCollection();
        }
    }
}
