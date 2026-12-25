// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Infrastructure.Services;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class WindowManagerTests
    {
        [Fact]
        public void ExplorerPublicationUsesItsDeclaredDelegateAndIsolatesFailureBeforeRenewal()
        {
            // Publication itself needs no dispatcher or native owner. Exercise
            // the real manager method without constructing shell resources.
            var manager = (WindowManager)RuntimeHelpers.GetUninitializedObject(typeof(WindowManager));
            var publish = typeof(WindowManager).GetMethod("PublishTaskbarCreated", BindingFlags.NonPublic | BindingFlags.Instance);
            var trace = new List<string>(); var sender = new object(); int renewals = 0;
            manager.TaskbarCreated += (source, args) => { Assert.Same(sender, source); Assert.Same(EventArgs.Empty, args); trace.Add("first"); };
            EventHandler<EventArgs> failed = (_, _) => { trace.Add("failed"); throw new InvalidOperationException("synthetic-participant"); };
            manager.TaskbarCreated += failed;
            manager.TaskbarCreated += (_, _) => { renewals++; trace.Add("renew"); };
            publish.Invoke(manager, new[] { sender });
            Assert.Equal(new[] { "first", "failed", "renew" }, trace); Assert.Equal(1, renewals);
            Assert.True((bool)typeof(WindowManager).GetField("requiresReconciliation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(manager));
            manager.TaskbarCreated -= failed; trace.Clear();
            publish.Invoke(manager, new[] { sender });
            Assert.Equal(new[] { "first", "renew" }, trace); Assert.Equal(2, renewals);
        }
        [Fact]
        public void ThrowThenRetryRestoresFlagsAndConsumesFailure()
        {
            var state = new DisplayChangeState();
            bool closing = false;
            Assert.Throws<InvalidOperationException>(() => state.Request(WindowManagerEventReason.DisplayChange,
                value => closing = value, _ => throw new InvalidOperationException()));
            Assert.False(closing);
            Assert.False(state.IsProcessing);
            Assert.Equal(0, state.PendingCount);
            int retries = 0;
            state.Request(WindowManagerEventReason.DisplayChange, value => closing = value, _ => retries++);
            Assert.Equal(1, retries);
            Assert.False(closing);
        }

        [Fact]
        public void NestedReasonsRemainDistinctAndSameReasonCannotSpin()
        {
            var state = new DisplayChangeState();
            var reasons = new List<WindowManagerEventReason>();
            Action<WindowManagerEventReason> apply = null;
            apply = reason =>
            {
                reasons.Add(reason);
                state.Request(reason, _ => { }, apply);
                state.Request(WindowManagerEventReason.DpiChange, _ => { }, apply);
                state.Request(WindowManagerEventReason.WorkArea, _ => { }, apply);
            };
            state.Request(WindowManagerEventReason.DisplayChange, _ => { }, apply);
            Assert.Equal(new[] { WindowManagerEventReason.DisplayChange, WindowManagerEventReason.DpiChange,
                WindowManagerEventReason.WorkArea }, reasons);
            Assert.Equal(0, state.PendingCount);
        }

        [Fact]
        public void FailurePreservesOtherPendingReasons()
        {
            var state = new DisplayChangeState();
            Assert.Throws<Exception>(() => state.Request(WindowManagerEventReason.DisplayChange, _ => { }, reason =>
            {
                state.Request(WindowManagerEventReason.DpiChange, _ => { }, _ => { });
                throw new Exception();
            }));
            Assert.Equal(1, state.PendingCount);
            var reasons = new List<WindowManagerEventReason>();
            state.Request(WindowManagerEventReason.WorkArea, _ => { }, reasons.Add);
            Assert.Equal(new[] { WindowManagerEventReason.DpiChange, WindowManagerEventReason.WorkArea }, reasons);
        }

        [Fact]
        public void StateEntryFailureAlsoRestoresFlags()
        {
            var state = new DisplayChangeState();
            bool closing = true;
            Assert.Throws<Exception>(() => state.Request(WindowManagerEventReason.FirstRun, value =>
            {
                closing = value;
                if (value) throw new Exception();
            }, _ => { }));
            Assert.False(closing);
            Assert.False(state.IsProcessing);
        }

        [Fact]
        public void IdenticalTopologyIgnoresEnumerationOrder()
        {
            var a = Screen("A", 0, true); var b = Screen("B", 1920, false);
            Assert.True(DisplayTopology.Matches(new[] { a, b }, new[] { b, a }));
        }

        [Fact]
        public void ZeroScreensCompareWithoutIndexing()
        {
            Assert.False(DisplayTopology.Matches(new[] { Screen("A", 0, true) }, Array.Empty<DisplayTopology>()));
            Assert.True(DisplayTopology.Matches(Array.Empty<DisplayTopology>(), Array.Empty<DisplayTopology>()));
        }

        [Fact]
        public void PrimarySwapRequiresSetup()
        {
            Assert.False(DisplayTopology.Matches(new[] { Screen("A", 0, true), Screen("B", 1920, false) },
                new[] { Screen("A", 0, false), Screen("B", 1920, true) }));
        }

        [Fact]
        public void MixedDpiAndDpiOnlyNotificationsRefreshUnchangedPhysicalTopology()
        {
            var physical = new[] { Screen("A", 0, true), Screen("B", 1920, false) };
            var dpi = new[] { 96, 144 };
            var state = new DisplayChangeState();
            var observedWidths = new List<double>();
            Action<WindowManagerEventReason> apply = reason =>
            {
                Assert.True(DisplayTopology.Matches(physical, physical));
                if (DisplayChangeState.ShouldRefresh(reason))
                    observedWidths.Add(physical[1].Bounds.Width * 96.0 / dpi[1]);
            };
            state.Request(WindowManagerEventReason.DpiChange, _ => { }, apply);
            dpi[1] = 192;
            state.Request(WindowManagerEventReason.DpiChange, _ => { }, apply);
            state.Request(WindowManagerEventReason.WorkArea, _ => { }, apply);
            Assert.Equal(new[] { 1280.0, 960.0 }, observedWidths);
            Assert.Equal(96, dpi[0]);
            Assert.False(DisplayTopology.Matches(physical,
                new[] { Screen("A", 0, true), new DisplayTopology("B", new Rectangle(1920, 0, 2560, 1440), false) }));
        }

        [Fact]
        public void RepeatedEntryFailuresCoalesceUntilRealRequest()
        {
            var state = new DisplayChangeState();
            for (int i = 0; i < 10; i++)
                Assert.Throws<Exception>(() => state.Request(WindowManagerEventReason.DisplayChange,
                    value => { if (value) throw new Exception(); }, _ => { }));
            Assert.Equal(1, state.PendingCount);
            Assert.False(state.IsProcessing);
            int applied = 0;
            state.Request(WindowManagerEventReason.DisplayChange, _ => { }, _ => applied++);
            Assert.Equal(1, applied);
            Assert.Equal(0, state.PendingCount);
        }

        [Fact]
        public void PartialMultiServiceSetupRetriesSameTopologyWithoutDuplicateWindows()
        {
            var services = new[] { new HashSet<string>(), new HashSet<string>() };
            bool fail = true;
            Action apply = () => DisplayChangeState.AddMissing(services, "A", (service, name) => service.Contains(name), service =>
            {
                if (ReferenceEquals(service, services[1]) && fail) throw new Exception();
                Assert.True(service.Add("A"));
            });
            Assert.Throws<Exception>(apply);
            Assert.Single(services[0]); Assert.Empty(services[1]);
            fail = false;
            apply();
            apply();
            Assert.Single(services[0]); Assert.Single(services[1]);
        }

        [Fact]
        public void CacheAdapterAcceptsBothKnownNames()
        {
            LegacyCache.Seed(); ModernCache.Seed();
            Assert.True(ScreenCacheCompatibility.TryReset(typeof(LegacyCache)));
            Assert.True(ScreenCacheCompatibility.TryReset(typeof(ModernCache)));
            Assert.True(LegacyCache.Empty); Assert.True(ModernCache.Empty);
        }

        [Fact]
        public void CacheAdapterToleratesMissingOrIncompatibleField()
        {
            Assert.False(ScreenCacheCompatibility.TryReset(typeof(object)));
            Assert.False(ScreenCacheCompatibility.TryReset(typeof(IncompatibleCache)));
        }

        private static DisplayTopology Screen(string name, int x, bool primary) =>
            new DisplayTopology(name, new Rectangle(x, 0, 1920, 1080), primary);
        private class LegacyCache
        {
            private static object[] screens;
            internal static void Seed() => screens = new object[1];
            internal static bool Empty => screens == null;
        }
        private class ModernCache
        {
            private static object[] s_screens;
            internal static void Seed() => s_screens = new object[1];
            internal static bool Empty => s_screens == null;
        }
        private class IncompatibleCache { private static readonly object[] screens = new object[1]; }
    }
}
