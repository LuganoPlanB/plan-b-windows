// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class HotKeyIdPoolTests
    {
        [Fact]
        public void InactiveIdSetterRemainsCompatibleWithoutNativeRegistration()
        {
            using var key = new HotKey(System.Windows.Input.Key.F8, HotKeyModifier.Ctrl, _ => { }, false);
            key.Id = 123; Assert.Equal(123, key.Id); Assert.False(key.IsRegistered);
        }
        [Fact]
        public void SupportedIdsAreIndependentOfModifiersAndExhaustionIsBounded()
        {
            var pool = new HotKeyIdPool(3); var ids = new HashSet<int>();
            foreach (int key in new[] { 0x77, 0x78, 0x79 })
            { Assert.True(pool.TryAcquire(new object(), key, 0x4003, id => { Assert.InRange(id, 1, 0xBFFF); return true; }, out int id)); Assert.True(ids.Add(id)); }
            Assert.False(pool.TryAcquire(new object(), 0x7a, 3, _ => throw new Exception("Exhausted"), out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => new HotKeyIdPool(0)); Assert.Throws<ArgumentOutOfRangeException>(() => new HotKeyIdPool(0xC000));
        }
        [Fact]
        public void NativeFailureReturnsReservationAndRepeatFlagCannotDuplicateChord()
        {
            var pool = new HotKeyIdPool(1); var owner = new object();
            Assert.False(pool.TryAcquire(owner, 0x77, 3, _ => false, out _));
            Assert.Throws<InvalidOperationException>(() => pool.TryAcquire(owner, 0x77, 3, _ => throw new InvalidOperationException(), out _));
            Assert.True(pool.TryAcquire(owner, 0x77, 0x4003, _ => true, out int id));
            Assert.False(pool.TryAcquire(new object(), 0x77, 3, _ => throw new Exception("Duplicate chord"), out _));
            Assert.False(pool.TryAcquire(owner, 0x78, 3, _ => throw new Exception("Duplicate owner"), out _));
            Assert.False(pool.Release(new object(), id, _ => throw new Exception("Wrong owner")));
            Assert.True(pool.Release(owner, id, _ => true));
        }
        [Fact]
        public void FailedCleanupPinsIdAndStaleReleaseCannotAffectReusedLease()
        {
            var pool = new HotKeyIdPool(1); var first = new object(); var next = new object();
            Assert.True(pool.TryAcquire(first, 0x77, 3, _ => true, out int old));
            Assert.False(pool.Release(first, old, _ => false));
            Assert.False(pool.TryAcquire(next, 0x78, 3, _ => throw new Exception("Still owned"), out _));
            Assert.True(pool.Release(first, old, _ => true));
            Assert.True(pool.TryAcquire(next, 0x78, 3, _ => true, out int reused)); Assert.Equal(old, reused);
            Assert.False(pool.Release(first, old, _ => throw new Exception("Stale owner"))); Assert.True(pool.Release(next, reused, _ => true));
        }
        [Theory]
        [InlineData(0, 3)][InlineData(256, 3)][InlineData(0x77, 0x10)]
        public void InvalidInputsNeverReachNativeRegistration(int key, uint modifiers) =>
            Assert.False(new HotKeyIdPool().TryAcquire(new object(), key, modifiers, _ => throw new Exception(), out _));
        [Fact]
        public void QueuedMessageMustMatchCurrentChordAfterIdReuse()
        {
            var pool = new HotKeyIdPool(1); var retired = new object();
            Assert.True(pool.TryAcquire(retired, 0x77, 3, _ => true, out int first));
            Assert.True(pool.Release(retired, first, _ => true));
            Assert.True(pool.TryAcquire(new object(), 0x78, 3, _ => true, out int reused)); Assert.Equal(first, reused);
            long old = (0x77L << 16) | 3;
            Assert.True(HotKeyIdPool.MatchesMessage(0x77, 0x4003, old));
            Assert.False(HotKeyIdPool.MatchesMessage(0x78, 0x4003, old));
            Assert.False(HotKeyIdPool.MatchesMessage(0x77, 0x4007, old));
        }
    }
}
