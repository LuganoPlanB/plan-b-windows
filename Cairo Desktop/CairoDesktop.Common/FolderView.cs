using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Threading;
using System.Windows.Data;
using System.Windows.Threading;
using ManagedShell.ShellFolders;

namespace CairoDesktop.Common
{
    public class FolderView : IDisposable
    {
        public ICollectionView DisplayItems;
        private readonly bool isDesktop, isFileSystem;
        private readonly string path;
        private readonly Func<string, DateTime> readDateModified;
        private readonly FolderPropertyChangeListener<FolderView> fileListener;
        private readonly ConcurrentDictionary<object, int> observedFiles = new ConcurrentDictionary<object, int>(ReferenceItemComparer.Instance);
        private readonly SnapshotComparer comparer = new SnapshotComparer();
        private IEnumerable<ShellFile> sourceFiles;
        private SnapshotCollectionView view;
        private Dispatcher dispatcher;
        private DispatcherOperation pendingOperation;
        private int refreshPending, generation, disposed;
        private int publishedGeneration = -1;
        private bool needsRebuild, cleaned;
        private readonly string PublicDesktopPath = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory,
            Environment.SpecialFolderOption.DoNotVerify);

        public FolderView(ShellFolder location) : this(location, ReadDateModified) { }

        internal FolderView(ShellFolder location, Func<string, DateTime> readDateModified)
        {
            this.readDateModified = readDateModified ?? throw new ArgumentNullException(nameof(readDateModified));
            fileListener = new FolderPropertyChangeListener<FolderView>(this, static (owner, sender, args) => owner.File_PropertyChanged(sender, args));
            isDesktop = location?.IsDesktop == true;
            isFileSystem = location?.IsFileSystem == true;
            path = location?.Path;
            DisplayItems = GetCollectionView(location);
        }

        private ICollectionView GetCollectionView(ShellFolder location)
        {
            if (location == null) return CollectionViewSource.GetDefaultView(new List<ShellItem>());
            sourceFiles = location.Files;
            view = new SnapshotCollectionView(location.Files);
            dispatcher = view.Dispatcher;
            try
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) throw new InvalidOperationException("The folder dispatcher is shutting down.");
                view.BeforeRefresh = PrepareSnapshot;
                view.BeforeChange = BeforeCollectionChange;
                view.AfterChange = AfterCollectionChange;
                System.Windows.WeakEventManager<Dispatcher, EventArgs>.AddHandler(dispatcher, nameof(Dispatcher.ShutdownStarted), Dispatcher_ShutdownStarted);
                ObserveFiles(sourceFiles);
                using (view.DeferRefresh())
                {
                    view.Filter = IconsSource_Filter;
                    if (isFileSystem) view.CustomSort = comparer;
                    else view.SortDescriptions.Add(new SortDescription(nameof(ShellItem.DisplayName), ListSortDirection.Ascending));
                }
                return view;
            }
            catch { Dispose(); throw; }
        }

        private void ObserveFiles(IEnumerable files)
        {
            foreach (object item in files)
            {
                if (!(item is ShellFile file)) continue;
                if (observedFiles.AddOrUpdate(file, 1, (_, count) => count + 1) == 1)
                    file.PropertyChanged += fileListener.Handler;
            }
        }

        private void UnobserveFiles(IEnumerable files)
        {
            foreach (object item in files)
            {
                if (!(item is ShellFile file) || !observedFiles.TryGetValue(file, out int count)) continue;
                if (count > 1) observedFiles[file] = count - 1;
                else
                {
                    observedFiles.TryRemove(file, out _);
                    file.PropertyChanged -= fileListener.Handler;
                }
            }
        }

        private bool BeforeCollectionChange(NotifyCollectionChangedEventArgs change)
        {
            if (Volatile.Read(ref disposed) != 0) return false;
            int version = Interlocked.Increment(ref generation);
            if (change.Action == NotifyCollectionChangedAction.Reset)
            {
                foreach (object file in observedFiles.Keys)
                    ((ShellFile)file).PropertyChanged -= fileListener.Handler;
                observedFiles.Clear();
                ObserveFiles(sourceFiles);
                return true;
            }
            if (change.OldItems != null) UnobserveFiles(change.OldItems);
            if (change.NewItems != null) ObserveFiles(change.NewItems);
            if (!isFileSystem) return true;
            if (needsRebuild || comparer.Snapshot == null) { needsRebuild = true; QueueRefresh(); return false; }
            if (change.NewItems != null)
            {
                List<FolderSortItem> added = CaptureKeys(change.NewItems);
                bool reusedPath = false;
                foreach (FolderSortItem item in added) reusedPath |= comparer.Snapshot.ContainsPath(item.Path);
                if (!comparer.Snapshot.Add(added, readDateModified, () => IsStale(version)))
                {
                    needsRebuild = true;
                    QueueRefresh();
                    return false;
                }
                // Keep old keys through WPF's binary insertion/removal, then invalidate aliases.
                if (reusedPath || change.Action == NotifyCollectionChangedAction.Replace) QueueRefresh();
            }
            return true;
        }

        private void AfterCollectionChange(NotifyCollectionChangedEventArgs change)
        {
            if (!isFileSystem || comparer.Snapshot == null || change.OldItems == null) return;
            var retired = new List<object>();
            foreach (object item in change.OldItems)
                if (item != null && !observedFiles.ContainsKey(item)) retired.Add(item);
            comparer.Snapshot.Remove(retired);
        }

        private List<FolderSortItem> CaptureKeys(IEnumerable files)
        {
            var result = new List<FolderSortItem>();
            var captured = new HashSet<object>(ReferenceItemComparer.Instance);
            foreach (object item in files)
            {
                if (Volatile.Read(ref disposed) != 0) break;
                if (item is ShellFile file && captured.Add(item))
                    result.Add(new FolderSortItem(item, file.Path, file.DisplayName));
            }
            return result;
        }

        private bool IsStale(int version) { return Volatile.Read(ref disposed) != 0 || Volatile.Read(ref generation) != version; }

        private bool PrepareSnapshot()
        {
            if (Volatile.Read(ref disposed) != 0) return false;
            int version = Volatile.Read(ref generation);
            if (isFileSystem)
            {
                FolderSortSnapshot snapshot = FolderSortSnapshot.Create(CaptureKeys(sourceFiles), readDateModified, () => IsStale(version));
                if (snapshot == null) { needsRebuild = true; QueueRefresh(); return false; }
                comparer.Snapshot = snapshot;
            }
            publishedGeneration = version;
            needsRebuild = false;
            return true;
        }

        private void File_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // Worker callbacks inspect identity only. Shell getters stay on the view thread.
            if (Volatile.Read(ref disposed) != 0 || sender == null || !observedFiles.ContainsKey(sender)) return;
            Interlocked.Increment(ref generation);
            QueueRefresh();
        }

        private void QueueRefresh()
        {
            if (Volatile.Read(ref disposed) != 0 || dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished ||
                Interlocked.Exchange(ref refreshPending, 1) != 0) return;
            try
            {
                pendingOperation = dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(() =>
                {
                    pendingOperation = null;
                    Interlocked.Exchange(ref refreshPending, 0);
                    if (Volatile.Read(ref disposed) == 0 && (needsRebuild || Volatile.Read(ref generation) != publishedGeneration))
                        view.Refresh();
                }));
            }
            catch (InvalidOperationException) { Interlocked.Exchange(ref refreshPending, 0); }
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref disposed, 1);
            Interlocked.Increment(ref generation);
            pendingOperation?.Abort();
            if (dispatcher == null || dispatcher.CheckAccess()) Cleanup();
            else if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                try { dispatcher.BeginInvoke(new Action(Cleanup)); }
                catch (InvalidOperationException) { }
            }
        }

        private void Dispatcher_ShutdownStarted(object sender, EventArgs e) { Dispose(); }

        private void Cleanup()
        {
            if (cleaned) return;
            cleaned = true;
            if (dispatcher != null) System.Windows.WeakEventManager<Dispatcher, EventArgs>.RemoveHandler(dispatcher, nameof(Dispatcher.ShutdownStarted), Dispatcher_ShutdownStarted);
            foreach (object file in observedFiles.Keys)
                ((ShellFile)file).PropertyChanged -= fileListener.Handler;
            observedFiles.Clear();
            sourceFiles = null;
            view?.Close();
            comparer.Snapshot = null;
        }

        private bool IconsSource_Filter(object obj)
        {
            if (obj is ShellFile file)
            {
                if (isDesktop)
                {
                    // the desktop folder includes some links to other folders which are also in the Places menu
                    if (!file.Path.StartsWith(path) && !file.Path.StartsWith(PublicDesktopPath))
                    {
                        return false;
                    }

                    // in newer Windows 11 builds, the Desktop also lists itself
                    if (file.Path == path)
                    {
                        return false;
                    }
                }

                if (file.Path == @"::{21EC2020-3AEA-1069-A2DD-08002B30309D}\::{98F2AB62-0E29-4E4C-8EE7-B542E66740B1}")
                {
                    // this is a mystery item in Control Panel
                    return false;
                }
            }

            return true;
        }

        internal static DateTime ReadDateModified(string itemPath) { return FileTimestampReader.Read(itemPath); }

        private sealed class SnapshotComparer : IComparer
        {
            internal FolderSortSnapshot Snapshot;
            public int Compare(object x, object y) { return Snapshot?.Compare(x, y) ?? 0; }
        }

        private sealed class SnapshotCollectionView : ListCollectionView
        {
            internal Func<bool> BeforeRefresh;
            internal Func<NotifyCollectionChangedEventArgs, bool> BeforeChange;
            internal Action<NotifyCollectionChangedEventArgs> AfterChange;
            private bool closed;
            internal SnapshotCollectionView(IList source) : base(source) { }
            protected override void RefreshOverride()
            {
                if (closed || (BeforeRefresh != null && !BeforeRefresh())) return;
                base.RefreshOverride();
            }
            protected override void ProcessCollectionChanged(NotifyCollectionChangedEventArgs args)
            {
                if (closed || (BeforeChange != null && !BeforeChange(args))) return;
                base.ProcessCollectionChanged(args);
                AfterChange?.Invoke(args);
            }
            internal void Close()
            {
                closed = true;
                BeforeRefresh = null; BeforeChange = null; AfterChange = null;
                DetachFromSourceCollection();
            }
        }
    }
}
