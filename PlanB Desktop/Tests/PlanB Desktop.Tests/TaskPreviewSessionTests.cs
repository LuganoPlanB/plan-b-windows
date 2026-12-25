// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using PlanBDesktop.Taskbar.SupportingClasses;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class TaskPreviewSessionTests
    {
        [Theory]
        [InlineData(false, 1, 2, 1)]
        [InlineData(true, 0, 2, 1)]
        [InlineData(true, 1, 0, 1)]
        [InlineData(true, 1, 2, 0)]
        [InlineData(true, 1, 2, -1)]
        public void SuppressionOrUnknownIdentityMakesZeroNativeCalls(bool allowed, int destination, int source, long revision)
        {
            var native = new Native(); using var session = new TaskPreviewSession(native);
            session.Configure(allowed, (IntPtr)destination, (IntPtr)source, revision);
            session.Refresh(); session.SetPeek(true, (IntPtr)3); session.SetPeek(false, (IntPtr)3);
            Assert.Empty(native.Calls); Assert.False(session.IsRegistered);
        }
        [Fact]
        public void DisableStopsPeekAndReleasesBeforeFreshReenable()
        {
            var native = new Native(); using var session = new TaskPreviewSession(native);
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1);
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1);
            session.Refresh(); session.SetPeek(true, (IntPtr)3); session.SetPeek(true, (IntPtr)3);
            Assert.Equal(new[] { "register", "refresh", "peek-on" }, native.Calls);
            session.Configure(false, (IntPtr)1, (IntPtr)2, 1);
            Assert.Equal(new[] { "register", "refresh", "peek-on", "peek-off", "unregister" }, native.Calls);
            int calls = native.Calls.Count;
            session.Refresh(); session.SetPeek(true, (IntPtr)3);
            Assert.Equal(calls, native.Calls.Count);
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1);
            Assert.True(session.IsRegistered); Assert.Equal("register", native.Calls[^1]);
        }
        [Theory]
        [InlineData(1, 2, 2)]
        [InlineData(1, 3, 1)]
        [InlineData(4, 2, 1)]
        public void ReplacementRevokesBeforeAcquiringEvenWithSameSourceAndLabel(int destination, int source, long revision)
        {
            var native = new Native(); using var session = new TaskPreviewSession(native);
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1); session.SetPeek(true, (IntPtr)3);
            session.Configure(true, (IntPtr)destination, (IntPtr)source, revision);
            Assert.Equal(new[] { "register", "peek-on", "peek-off", "unregister", "register" }, native.Calls);
        }
        [Theory]
        [InlineData("register")]
        [InlineData("register-zero")]
        [InlineData("refresh")]
        [InlineData("peek-on")]
        public void NativeFailureFailsClosedAndDoesNotRetryFromStaleCallbacks(string failure)
        {
            var native = new Native { Failure = failure }; using var session = new TaskPreviewSession(native);
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1);
            session.Refresh(); session.SetPeek(true, (IntPtr)3);
            Assert.False(session.IsRegistered);
            if (failure == "refresh" || failure == "peek-on") Assert.Contains("unregister", native.Calls);
            if (failure == "peek-on") Assert.Contains("peek-off", native.Calls);
            int calls = native.Calls.Count;
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1); session.Refresh(); session.SetPeek(true, (IntPtr)3);
            Assert.Equal(calls, native.Calls.Count);
            session.Configure(false, IntPtr.Zero, IntPtr.Zero, 0); native.Failure = null;
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1); Assert.Equal(failure != "register", session.IsRegistered);
        }
        [Fact]
        public void DisposeAndFailedCleanupReleaseExactlyOnceAndCannotReopen()
        {
            var native = new Native(); var session = new TaskPreviewSession(native);
            Assert.Throws<ArgumentNullException>(() => new TaskPreviewSession(null));
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1); session.SetPeek(true, (IntPtr)3);
            native.Failure = "cleanup";
            session.Dispose(); session.Dispose();
            Assert.False(session.IsRegistered);
            Assert.Equal(new[] { "register", "peek-on", "peek-off", "unregister" }, native.Calls);
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1); session.Refresh(); session.SetPeek(true, (IntPtr)3);
            Assert.Equal(4, native.Calls.Count);
        }
        [Fact]
        public void ThrowingCleanupPoisonsReconfigurationAndPreventsOverlappingImages()
        {
            var native = new Native(); using var session = new TaskPreviewSession(native);
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1);
            native.Failure = "cleanup";
            session.Configure(true, (IntPtr)1, (IntPtr)2, 2);
            Assert.True(session.CleanupUncertain); Assert.False(session.IsRegistered);
            native.Failure = null;
            session.Configure(false, IntPtr.Zero, IntPtr.Zero, 0);
            session.Configure(true, (IntPtr)3, (IntPtr)4, 3); session.Refresh(); session.SetPeek(true, (IntPtr)5);
            Assert.Equal(new[] { "register", "unregister" }, native.Calls);
        }

        [Fact]
        public void PermissionRequiresGlobalCompositionCapacityMembershipAndKnownIdentity()
        {
            using var policy = new TaskPreviewPolicy(); var window = new object();
            Assert.True(policy.Allows(window, true, true, 1, true, true));
            Assert.True(policy.Allows(window, true, true, 5, true, true));
            Assert.False(policy.Allows(window, false, true, 1, true, true));
            Assert.False(policy.Allows(window, true, false, 1, true, true));
            Assert.False(policy.Allows(window, true, true, 1, false, true));
            Assert.False(policy.Allows(window, true, true, 1, true, false));
            foreach (int count in new[] { -1, 0, 6, int.MaxValue }) Assert.False(policy.Allows(window, true, true, count, true, true));
            policy.SetSuppressed(window, true); Assert.False(policy.Allows(window, true, true, 1, true, true));
        }

        [Fact]
        public void FailedPeekCleanupBlocksNativeWorkBeforeAdapterTearsDownDestination()
        {
            var native = new Native(); using var session = new TaskPreviewSession(native);
            session.Configure(true, (IntPtr)1, (IntPtr)2, 1); session.SetPeek(true, (IntPtr)3);
            native.Failure = "cleanup"; session.SetPeek(false, (IntPtr)3);
            Assert.True(session.CleanupUncertain);
            int calls = native.Calls.Count;
            session.Refresh(); session.SetPeek(true, (IntPtr)3);
            Assert.Equal(calls, native.Calls.Count);
            native.Failure = null;
            session.Configure(true, (IntPtr)4, (IntPtr)5, 2);
            Assert.False(session.IsRegistered); Assert.Equal("unregister", native.Calls[^1]);
            Assert.Equal(calls + 1, native.Calls.Count);
        }

        [Fact]
        public void PolicyUsesWindowReferenceAndDisposalFailsClosed()
        {
            var first = new SameHandle(7); var second = new SameHandle(7);
            var policy = new TaskPreviewPolicy(); int changes = 0;
            policy.PropertyChanged += (_, _) => changes++;
            Assert.True(policy.IsSuppressed(null)); Assert.False(policy.IsSuppressed(first));
            Assert.Throws<ArgumentNullException>(() => policy.SetSuppressed(null, true));
            policy.SetSuppressed(first, true); policy.SetSuppressed(first, true);
            Assert.True(policy.IsSuppressed(first)); Assert.False(policy.IsSuppressed(second)); Assert.Equal(1, changes);
            policy.SetSuppressed(first, false); Assert.False(policy.IsSuppressed(first));
            policy.SetSuppressed(first, true); policy.Forget(first); Assert.False(policy.IsSuppressed(first));
            policy.Dispose(); policy.Dispose(); policy.SetSuppressed(first, false);
            Assert.True(policy.IsSuppressed(first)); Assert.True(policy.IsSuppressed(second)); Assert.Equal(4, changes);
        }
        private sealed record SameHandle(int Handle);
        private sealed class Native : ITaskPreviewNative
        {
            internal readonly List<string> Calls = new List<string>();
            internal string Failure;
            public IntPtr Register(IntPtr destination, IntPtr source)
            { Calls.Add("register"); if (Failure == "register") throw new InvalidOperationException(); return Failure == "register-zero" ? IntPtr.Zero : (IntPtr)99; }
            public void Unregister(IntPtr thumbnail)
            { Calls.Add("unregister"); if (Failure == "cleanup") throw new InvalidOperationException(); }
            public void Refresh(IntPtr thumbnail)
            { Calls.Add("refresh"); if (Failure == "refresh") throw new InvalidOperationException(); }
            public void Peek(bool enabled, IntPtr source, IntPtr taskbar)
            { Calls.Add(enabled ? "peek-on" : "peek-off"); if (Failure == (enabled ? "peek-on" : "cleanup")) throw new InvalidOperationException(); }
        }
    }
}
