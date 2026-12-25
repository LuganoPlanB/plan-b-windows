// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.ComponentModel;
using ManagedShell.ShellFolders;

namespace PlanBDesktop.Common
{
    // One forwarder per view keeps source subscriptions cheap without rooting the view.
    internal sealed class FolderPropertyChangeListener<TOwner> where TOwner : class
    {
        private readonly WeakReference<TOwner> owner;
        private readonly Action<TOwner, object, PropertyChangedEventArgs> callback;
        internal readonly PropertyChangedEventHandler Handler;

        internal FolderPropertyChangeListener(TOwner owner, Action<TOwner, object, PropertyChangedEventArgs> callback)
        {
            this.owner = new WeakReference<TOwner>(owner);
            this.callback = callback;
            Handler = Changed;
        }

        private void Changed(object sender, PropertyChangedEventArgs args)
        {
            if (!owner.TryGetTarget(out TOwner target))
            {
                if (sender is INotifyPropertyChanged source) source.PropertyChanged -= Handler;
                return;
            }
            if (args != null && !string.IsNullOrEmpty(args.PropertyName) && args.PropertyName != nameof(ShellItem.DisplayName)) return;
            callback(target, sender, args);
        }
    }
}
