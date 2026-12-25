// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    // The WPF adapter is the sole consumer; tests replace this native boundary.
    internal interface ITaskPreviewNative
    {
        IntPtr Register(IntPtr destination, IntPtr source);
        void Unregister(IntPtr thumbnail);
        void Refresh(IntPtr thumbnail);
        void Peek(bool enabled, IntPtr source, IntPtr taskbar);
    }

    /// <summary>Owns every native image/Peek call. Reconfiguration revokes the old
    /// registration before a new identity can acquire one. Suppression is synchronous.</summary>
    internal sealed class TaskPreviewSession : IDisposable
    {
        private readonly ITaskPreviewNative native;
        private IntPtr destination, source, thumbnail, peekTaskbar;
        private long identity;
        private bool allowed, peeking, disposed, failed;
        internal bool CleanupUncertain { get; private set; }
        internal TaskPreviewSession(ITaskPreviewNative native) => this.native = native ?? throw new ArgumentNullException(nameof(native));
        internal bool IsRegistered => thumbnail != IntPtr.Zero;
        internal bool HasFailed => failed;
        internal void Configure(bool permit, IntPtr destination, IntPtr source, long identity)
        {
            if (disposed) return;
            permit &= !CleanupUncertain && destination != IntPtr.Zero && source != IntPtr.Zero && identity > 0;
            if (!permit || this.destination != destination || this.source != source || this.identity != identity)
            { Release(); failed = false; }
            permit &= !CleanupUncertain;
            this.destination = destination; this.source = source; this.identity = identity; allowed = permit;
            if (!allowed || thumbnail != IntPtr.Zero || failed) return;
            try { thumbnail = native.Register(destination, source); }
            catch (Exception) { failed = true; CleanupUncertain = true; }
            if (thumbnail == IntPtr.Zero) failed = true;
            allowed &= !failed;
        }
        internal void Refresh()
        {
            if (!allowed || CleanupUncertain || !IsRegistered || disposed) return;
            try { native.Refresh(thumbnail); }
            catch (Exception) { Release(); allowed = false; failed = true; }
        }
        internal void SetPeek(bool enabled, IntPtr taskbar)
        {
            if (!enabled) { EndPeek(); return; }
            if (!allowed || CleanupUncertain || !IsRegistered || disposed || peeking) return;
            peekTaskbar = taskbar;
            peeking = true;
            try { native.Peek(true, source, taskbar); }
            catch (Exception) { Release(); allowed = false; failed = true; }
        }
        private void EndPeek()
        {
            if (!peeking) return;
            peeking = false;
            try { native.Peek(false, source, peekTaskbar); }
            catch (Exception) { CleanupUncertain = true; }
        }
        private void Release()
        {
            EndPeek();
            var old = thumbnail; thumbnail = IntPtr.Zero;
            if (old == IntPtr.Zero) return;
            try { native.Unregister(old); }
            catch (Exception) { CleanupUncertain = true; } // tear down destination; never acquire another image here
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; allowed = false; Release();
        }
    }
}
