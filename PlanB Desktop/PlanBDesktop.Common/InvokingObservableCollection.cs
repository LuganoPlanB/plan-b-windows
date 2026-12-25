// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System.Collections.ObjectModel;
using System.Windows.Threading;

namespace PlanBDesktop.Common {
    // Code lifted from here: http://www.beacosta.com/blog/?m=200609

    /// <summary>
    /// ObservableCollection class that can be updated on a separate thread.
    /// </summary>
    public class InvokingObservableCollection<T> : ObservableCollection<T> {
        private Dispatcher dispatcherUIThread;

        private delegate void SetItemCallback(int index, T item);
        private delegate void RemoveItemCallback(int index);
        private delegate void ClearItemsCallback();
        private delegate void InsertItemCallback(int index, T item);
        private delegate void MoveItemCallback(int oldIndex, int newIndex);

        public InvokingObservableCollection(Dispatcher dispatcher) {
            this.dispatcherUIThread = dispatcher;
        }

        protected override void SetItem(int index, T item) {
            if (dispatcherUIThread.CheckAccess()) {
                base.SetItem(index, item);
            } else {
                dispatcherUIThread.Invoke(DispatcherPriority.Background,
                    new SetItemCallback(SetItem), index, new object[] { item });
            }
        }

        protected override void RemoveItem(int index) {
            if (dispatcherUIThread.CheckAccess()) {
                base.RemoveItem(index);
            } else {
                dispatcherUIThread.Invoke(DispatcherPriority.Background,
                    new RemoveItemCallback(RemoveItem), index);
            }
        }

        protected override void ClearItems() {
            if (dispatcherUIThread.CheckAccess()) {
                base.ClearItems();
            } else {
                dispatcherUIThread.Invoke(DispatcherPriority.Background,
                    new ClearItemsCallback(ClearItems));
            }
        }

        protected override void InsertItem(int index, T item) {
            if (dispatcherUIThread.CheckAccess()) {
                base.InsertItem(index, item);
            } else {
                dispatcherUIThread.Invoke(DispatcherPriority.Background,
                    new InsertItemCallback(InsertItem), index, new object[] { item });
            }
        }

        protected override void MoveItem(int oldIndex, int newIndex) {
            if (dispatcherUIThread.CheckAccess()) {
                base.MoveItem(oldIndex, newIndex);
            } else {
                dispatcherUIThread.Invoke(DispatcherPriority.Background,
                    new MoveItemCallback(MoveItem), oldIndex, new object[] { newIndex });
            }
        }
    }
}
