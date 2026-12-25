// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Taskbar.SupportingClasses;
using System;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class TaskNameLifetimeTests
    {
        [Fact]
        public void PinsStayLazyAndTaskPresentationsShareOneOwner()
        {
            int creates = 0, destroys = 0;
            using var lifetime = new TaskNameLifetime<object>(() => { creates++; return new(); }, _ => destroys++, () => false);
            Assert.Null(lifetime.Current); Assert.Equal(0, creates);
            var first = lifetime.Acquire(); var second = lifetime.Acquire();
            Assert.Same(first.Value, second.Value); Assert.Equal(1, creates); Assert.Equal(2, lifetime.Users);
            first.Dispose(); Assert.Equal(0, destroys); Assert.Same(second.Value, lifetime.Current);
            second.Dispose(); Assert.Null(lifetime.Current); Assert.Equal(1, destroys); Assert.Equal(0, lifetime.Users);
        }
        [Fact]
        public void LegacyDemandRetainsNamesUntilDisabled()
        {
            bool legacy = true; int destroys = 0;
            using var lifetime = new TaskNameLifetime<object>(() => new(), _ => destroys++, () => legacy);
            var owner = lifetime.Ensure(); lifetime.Trim(); Assert.Same(owner, lifetime.Current);
            using (lifetime.Acquire()) { } Assert.Equal(0, destroys);
            legacy = false; lifetime.Trim(); Assert.Null(lifetime.Current); Assert.Equal(1, destroys);
        }
        [Fact]
        public void TransactionCanTransferAndRestoreLeasesWithoutReplacingNames()
        {
            int creates = 0, destroys = 0;
            using var lifetime = new TaskNameLifetime<object>(() => { creates++; return new(); }, _ => destroys++, () => false);
            var first = lifetime.Acquire(); var owner = first.Value;
            var hold = lifetime.Hold(); first.Dispose(); Assert.Same(owner, lifetime.Current);
            var restored = lifetime.Acquire(); Assert.Same(owner, restored.Value);
            hold.Dispose(); Assert.Same(owner, lifetime.Current); Assert.Equal(1, creates);
            restored.Dispose(); Assert.Equal(1, destroys);
        }
        [Fact]
        public void FailedPresentationReleasesNamesWhenRollbackHoldEnds()
        {
            bool timer = false; int destroys = 0;
            using var lifetime = new TaskNameLifetime<object>(() => { timer = true; return new(); }, _ => { timer = false; destroys++; }, () => false);
            var hold = lifetime.Hold(); var failed = lifetime.Acquire(); failed.Dispose();
            Assert.Equal(0, lifetime.Users); Assert.True(timer); Assert.NotNull(lifetime.Current);
            hold.Dispose(); Assert.False(timer); Assert.Null(lifetime.Current); Assert.Equal(0, lifetime.Holds); Assert.Equal(1, destroys);
        }
        [Fact]
        public void NestedHoldsAndRepeatedDisposalReleaseExactlyOnce()
        {
            int destroys = 0;
            using var lifetime = new TaskNameLifetime<object>(() => new(), _ => destroys++, () => false);
            var first = lifetime.Hold(); var second = lifetime.Hold(); lifetime.Ensure();
            first.Dispose(); first.Dispose(); Assert.Equal(1, lifetime.Holds); Assert.Equal(0, destroys);
            second.Dispose(); second.Dispose(); Assert.Equal(0, lifetime.Holds); Assert.Equal(1, destroys);
        }
        [Fact]
        public void CreationFailureDoesNotPublishAnOwnerOrUserAndCanRetry()
        {
            bool fail = true;
            using var lifetime = new TaskNameLifetime<object>(() => fail ? throw new InvalidOperationException() : new(), _ => { }, () => false);
            Assert.Throws<InvalidOperationException>(() => lifetime.Acquire()); Assert.Null(lifetime.Current); Assert.Equal(0, lifetime.Users);
            fail = false; using var lease = lifetime.Acquire(); Assert.NotNull(lease.Value);
        }
        [Fact]
        public void NullFactoryResultCannotBecomeAnActiveLease()
        {
            bool empty = true;
            using var lifetime = new TaskNameLifetime<object>(() => empty ? null : new(), _ => { }, () => false);
            Assert.Throws<InvalidOperationException>(() => lifetime.Acquire()); Assert.Equal(0, lifetime.Users);
            empty = false; using var lease = lifetime.Acquire(); Assert.Same(lease.Value, lifetime.Current);
        }
        [Fact]
        public void OwnerDisposalRevokesOnceAndLaterLeaseCleanupIsHarmless()
        {
            int destroys = 0;
            var lifetime = new TaskNameLifetime<object>(() => new(), _ => destroys++, () => true);
            var lease = lifetime.Acquire(); var hold = lifetime.Hold(); lifetime.Dispose(); lifetime.Dispose();
            lease.Dispose(); hold.Dispose(); Assert.Equal(1, destroys); Assert.Equal(0, lifetime.Users); Assert.Equal(0, lifetime.Holds);
            Assert.Throws<ObjectDisposedException>(() => lifetime.Ensure()); Assert.Throws<ObjectDisposedException>(() => lifetime.Acquire()); Assert.Throws<ObjectDisposedException>(() => lifetime.Hold());
        }
        [Fact]
        public void ThrowingRetirementDoesNotRepublishOrDoubleDisposeTheOwner()
        {
            int destroys = 0;
            var lifetime = new TaskNameLifetime<object>(() => new(), _ => { destroys++; throw new InvalidOperationException(); }, () => false);
            var lease = lifetime.Acquire(); Assert.Throws<InvalidOperationException>(() => lease.Dispose());
            Assert.Null(lifetime.Current); Assert.Equal(0, lifetime.Users); lease.Dispose(); lifetime.Dispose(); Assert.Equal(1, destroys);
        }
        [Fact]
        public void RestoredLegacyDemandKeepsOwnerAfterFailedDisable()
        {
            bool legacy = true; int destroys = 0;
            using var lifetime = new TaskNameLifetime<object>(() => new(), _ => destroys++, () => legacy);
            var owner = lifetime.Ensure(); var hold = lifetime.Hold(); legacy = false; lifetime.Trim();
            legacy = true; hold.Dispose(); Assert.Same(owner, lifetime.Current); Assert.Equal(0, destroys);
            legacy = false; lifetime.Trim(); Assert.Equal(1, destroys);
        }
    }
}
