// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Threading.Tasks;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Tests.Fixtures;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class TrayOwnerNameTests
    {
        [Fact]
        public void MissingOwnerAndRepeatedDisposalRemainNeutral()
        {
            var ui = new QueuedNameContext();
            using var name = new TrayOwnerName(null, () => IntPtr.Zero, ui, new AppNameResolver());
            Assert.Equal("Application", name.DisplayName);
            name.CheckOwner(); name.RefreshIdentity(); name.Dispose(); name.Dispose();
            Assert.Equal("Application", name.DisplayName); Assert.True(name.Pending.IsCompleted);
            Assert.Throws<ArgumentNullException>(() => new TrayOwnerName(null, null, ui, new AppNameResolver()));
            Assert.Throws<ArgumentNullException>(() => new TrayOwnerName(null, () => IntPtr.Zero, null, new AppNameResolver()));
            Assert.Throws<ArgumentNullException>(() => new TrayOwnerName(null, () => IntPtr.Zero, ui, null));
        }
        [Fact]
        public async Task SilentOwnerChangeRejectsQueuedOldDeliveryAndRebinds()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext(); IntPtr owner = new(7);
            using var name = new TrayOwnerName(rig.Service, () => owner, ui, new AppNameResolver());
            Assert.Equal("Application", name.DisplayName);
            await name.Pending.WaitAsync(TimeSpan.FromSeconds(10));
            owner = IntPtr.Zero;
            Assert.Equal("Application", name.DisplayName);
            ui.Drain(); Assert.Equal("Application", name.DisplayName);
            owner = new IntPtr(8); rig.State.Aumid = "Example_abc!Write";
            name.CheckOwner(); await name.Pending.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Write", name.DisplayName);
        }
        [Fact]
        public async Task UnchangedOwnerCallbacksDoNotReadStatusOrScheduleMetadata()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            using var name = new TrayOwnerName(rig.Service, () => new IntPtr(7), ui, new AppNameResolver());
            await name.Pending.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            int calls = rig.State.PackageRevisionReads;
            for (int i = 0; i < 50; i++) name.CheckOwner();
            Assert.Equal(calls, rig.State.PackageRevisionReads); Assert.Equal("Draw", name.DisplayName);
        }
        [Fact]
        public async Task SameHandleIdentityRefreshAndShutdownCannotPublishOldMetadata()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            using var name = new TrayOwnerName(rig.Service, () => new IntPtr(7), ui, new AppNameResolver());
            await name.Pending.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
            Assert.Equal("Draw", name.DisplayName);
            rig.State.Aumid = "Example_abc!Write";
            name.RefreshIdentity(); await name.Pending.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain(true);
            Assert.Equal("Write", name.DisplayName);
            name.RefreshIdentity(); await name.Pending.WaitAsync(TimeSpan.FromSeconds(10));
            name.Dispose(); ui.Drain(true); Assert.Equal("Application", name.DisplayName);
            name.CheckOwner(); name.RefreshIdentity(); Assert.Equal("Application", name.DisplayName);
        }
        [Fact]
        public async Task RejectedDispatcherAndStoppedMetadataLeaveSafePlaceholder()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext { Reject = true };
            using var name = new TrayOwnerName(rig.Service, () => new IntPtr(7), ui, new AppNameResolver());
            await name.Pending.WaitAsync(TimeSpan.FromSeconds(10)); Assert.Equal("Application", name.DisplayName);
            rig.Host.StopApplication(); name.RefreshIdentity(); await name.Pending.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("Application", name.DisplayName);
        }
    }
}
