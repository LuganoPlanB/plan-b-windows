// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;

namespace PlanBDesktop.Infrastructure.Services
{
    /// <summary>One UI element's icon-owner lifetime. Status text and cached paths
    /// are deliberately absent. Current-owner checks also cover unnotified HWND changes.</summary>
    public sealed class TrayOwnerName : INotifyPropertyChanged, IDisposable
    {
        private readonly WindowMetadataService metadata;
        private readonly Func<IntPtr> currentOwner;
        private readonly SynchronizationContext dispatcher;
        private readonly AppNameResolver resolver;
        private ApplicationNameState state;
        private WindowLabelSession session;
        private IntPtr owner;
        private bool disposed;
        public event PropertyChangedEventHandler PropertyChanged;
        public TrayOwnerName(WindowMetadataService metadata, Func<IntPtr> currentOwner, SynchronizationContext dispatcher, AppNameResolver resolver)
        {
            this.metadata = metadata;
            this.currentOwner = currentOwner ?? throw new ArgumentNullException(nameof(currentOwner));
            this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            this.resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
            CheckOwner();
        }
        private string Placeholder => resolver.Resolve(new AppNameInput()).Label;
        public string DisplayName => !disposed && currentOwner() == owner ? state?.Name.Label ?? Placeholder : Placeholder;
        public Task Pending { get; private set; } = Task.CompletedTask;
        public void CheckOwner()
        {
            if (disposed) return;
            IntPtr now = currentOwner();
            if (state != null && now == owner) return;
            Clear(); owner = now;
            state = new ApplicationNameState(resolver);
            state.PropertyChanged += StateChanged;
            if (owner != IntPtr.Zero && metadata != null)
            {
                session = metadata.CreateSession(state, owner, dispatcher, resolver);
                Pending = Refresh();
            }
            Changed();
        }
        public void RefreshIdentity()
        {
            if (disposed) return;
            CheckOwner();
            if (session != null && Pending.IsCompleted) Pending = Refresh(false);
        }
        private async Task Refresh(bool resetPlaceholder = true)
        {
            try { await session.RefreshAsync(CultureInfo.CurrentUICulture, resetPlaceholder).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }
        private void StateChanged(object sender, PropertyChangedEventArgs e)
        {
            if (disposed || !ReferenceEquals(sender, state)) return;
            if (currentOwner() != owner) CheckOwner();
            else Changed();
        }
        private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
        private void Clear()
        {
            if (state != null) state.PropertyChanged -= StateChanged;
            session?.Dispose(); session = null;
            state?.Invalidate(); state = null;
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; Clear(); Changed();
        }
    }
}
