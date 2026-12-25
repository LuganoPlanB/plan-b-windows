// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class WidgetHostTests
    {
        private static WidgetDescriptor Descriptor(string id = "clock", WidgetMultiplicity multiplicity = WidgetMultiplicity.PerPlacement) =>
            new(id, new[] { WidgetLocation.MenuBar }, multiplicity,
                new Dictionary<string, WidgetSetting> { ["enabled"] = new(typeof(bool), true) }, new[] { typeof(IDisposable) }, 12, 8);
        private static WidgetPlacement Place(string instance = "one", string widget = "clock") => new(instance, widget);
        private static WidgetRegistration Registration(Widget widget, string id = "clock", WidgetMultiplicity multiplicity = WidgetMultiplicity.PerPlacement) =>
            new(Descriptor(id, multiplicity), _ => widget);

        [Fact]
        public void ValidationIsControlFreeAndSnapshotsDescriptorInputs()
        {
            int calls = 0;
            var schema = new Dictionary<string, WidgetSetting> { ["text"] = new(typeof(string), "default"), ["count"] = new(typeof(int), 1) };
            var locations = new List<WidgetLocation> { WidgetLocation.MenuBar };
            var descriptor = new WidgetDescriptor("test", locations, settings: schema);
            schema.Clear(); locations.Clear();
            using var service = new WidgetHostService(new[] { new WidgetRegistration(descriptor, _ => { calls++; return new Widget(); }) });
            service.Validate(new Host(), new[] { Place(widget: "test") });
            Assert.Equal(0, calls); Assert.Equal(2, descriptor.Settings.Count);
            Assert.Equal(1, descriptor.ValidateSettings(null)["count"]);
            Assert.Equal("custom", descriptor.ValidateSettings(new Dictionary<string, object> { ["text"] = "custom" })["text"]);
            Assert.Equal(12, Descriptor().MinimumWidth); Assert.Equal(8, Descriptor().MinimumHeight);
        }

        [Fact]
        public void RepeatedMountUpdateAndUnmountHaveOneLifetime()
        {
            var widget = new Widget(); var host = new Host();
            var placements = new[] { Place() };
            using var service = new WidgetHostService(new[] { Registration(widget) });
            service.MountWidgets(host, placements); service.MountWidgets(host, placements);
            Assert.Equal(1, widget.Starts); Assert.Single(host.Views);
            service.Update(host.BarId, "one", new Dictionary<string, object> { ["enabled"] = false });
            service.Update(host.BarId, "one", new Dictionary<string, object> { ["enabled"] = false });
            Assert.False((bool)widget.Context.Settings["enabled"]); Assert.Equal(1, widget.Updates);
            service.Unmount(host.BarId); service.Unmount(host.BarId);
            widget.Detach(); widget.Dispose(); service.Dispose(); service.Dispose();
            Assert.Equal(1, widget.Stops); Assert.Equal(1, widget.Disposals); Assert.Empty(host.Views);
            Assert.Throws<ObjectDisposedException>(() => service.Validate(host, placements));
            Assert.Throws<ObjectDisposedException>(() => widget.Attach(new(host, new Dictionary<string, object>())));
            Assert.Throws<ObjectDisposedException>(() => widget.Update(new(host, new Dictionary<string, object>())));
        }

        [Fact]
        public void RejectsCollisionsLocationsServicesSettingsAndUnknownWidgetsBeforeCreating()
        {
            int calls = 0;
            using var service = new WidgetHostService(new[] { new WidgetRegistration(Descriptor(), _ => { calls++; return new Widget(); }) });
            Assert.Throws<ArgumentException>(() => service.Validate(new Host(), new[] { Place(), Place() }));
            Assert.Throws<ArgumentException>(() => service.Validate(new Host { Location = WidgetLocation.Taskbar }, new[] { Place() }));
            Assert.Throws<ArgumentException>(() => service.Validate(new Host { Services = false }, new[] { Place() }));
            Assert.Throws<ArgumentException>(() => service.Validate(new Host(), new[] { Place(widget: "unknown") }));
            Assert.Throws<ArgumentException>(() => service.Validate(new Host(), new[] { new WidgetPlacement("INVALID", "clock") }));
            foreach (var settings in new[] { new Dictionary<string, object> { ["unknown"] = true }, new() { ["enabled"] = "true" }, new() { ["enabled"] = null } })
                Assert.Throws<ArgumentException>(() => service.Validate(new Host(), new[] { new WidgetPlacement("one", "clock", settings) }));
            Assert.Throws<ArgumentException>(() => service.Validate(new Host { BarId = "" }, new[] { Place() }));
            Assert.Throws<ArgumentException>(() => service.Validate(new Host(), new WidgetPlacement[] { null }));
            Assert.Throws<ArgumentException>(() => service.Validate(new Host(), null));
            Assert.Equal(0, calls);
            Assert.Throws<ArgumentException>(() => new WidgetHostService(new[] { Registration(new()), Registration(new()) }));
            Assert.Throws<ArgumentNullException>(() => new WidgetHostService(null));
            Assert.Throws<ArgumentException>(() => new WidgetHostService(new WidgetRegistration[] { null }));
        }

        [Fact]
        public void DescriptorRejectsInvalidMetadataAndKeepsTypedDefaults()
        {
            foreach (var id in new[] { null, "", "Clock", "a.b", new string('a', 81) })
                Assert.Throws<ArgumentException>(() => new WidgetDescriptor(id, new[] { WidgetLocation.MenuBar }));
            Assert.Throws<ArgumentException>(() => new WidgetDescriptor("test", null));
            Assert.Throws<ArgumentException>(() => new WidgetDescriptor("test", Array.Empty<WidgetLocation>()));
            Assert.Throws<ArgumentException>(() => new WidgetDescriptor("test", new[] { (WidgetLocation)99 }));
            Assert.Throws<ArgumentException>(() => new WidgetDescriptor("test", new[] { WidgetLocation.MenuBar }, (WidgetMultiplicity)99));
            foreach (var size in new[] { -1d, double.NaN, double.PositiveInfinity })
                Assert.Throws<ArgumentException>(() => new WidgetDescriptor("test", new[] { WidgetLocation.MenuBar }, minimumWidth: size));
            foreach (var setting in new[] { new WidgetSetting(typeof(object), new object()), new(typeof(int), "x"), new(typeof(string), null), null })
                Assert.Throws<ArgumentException>(() => new WidgetDescriptor("test", new[] { WidgetLocation.MenuBar }, settings: new Dictionary<string, WidgetSetting> { ["key"] = setting }));
            Assert.Throws<ArgumentException>(() => new WidgetDescriptor("test", new[] { WidgetLocation.MenuBar }, requiredServices: new Type[] { null }));
        }

        [Theory]
        [InlineData(WidgetMultiplicity.SingleProcess)]
        [InlineData(WidgetMultiplicity.PerMonitor)]
        public void SingletonConflictsArePreflightedAndClaimsAreReleased(WidgetMultiplicity multiplicity)
        {
            var instances = new List<Widget>();
            using var service = new WidgetHostService(new[] { new WidgetRegistration(Descriptor(multiplicity: multiplicity), _ => { var widget = new Widget(); instances.Add(widget); return widget; }) });
            var host = new Host();
            Assert.Throws<ArgumentException>(() => service.Validate(host, new[] { Place(), Place("two") }));
            service.MountWidgets(host, new[] { Place() });
            Assert.Throws<ArgumentException>(() => service.MountWidgets(new Host { BarId = "second" }, new[] { Place() }));
            var second = new Host { BarId = "second", MonitorId = "other" };
            if (multiplicity == WidgetMultiplicity.SingleProcess)
                Assert.Throws<ArgumentException>(() => service.Validate(second, new[] { Place() }));
            else service.MountWidgets(second, new[] { Place() });
            service.Unmount(host.BarId);
            service.MountWidgets(new Host(), new[] { Place() });
            Assert.True(instances.Count >= 2);
        }

        [Fact]
        public void PerPlacementCreatesSeparateViewsOnTwoBarsAndRejectsReplacingLiveHost()
        {
            var instances = new List<Widget>();
            using var service = new WidgetHostService(new[] { new WidgetRegistration(Descriptor(), _ => { var widget = new Widget(); instances.Add(widget); return widget; }) });
            var host = new Host();
            service.MountWidgets(host, new[] { Place(), Place("two") });
            service.MountWidgets(new Host { BarId = "second", MonitorId = "second" }, new[] { Place() });
            Assert.Equal(3, instances.Select(widget => widget.View).Distinct().Count());
            Assert.Throws<InvalidOperationException>(() => service.MountWidgets(new Host(), new[] { Place(), Place("two") }));
            Assert.Throws<InvalidOperationException>(() => service.MountWidgets(host, new[] { Place() }));
            Assert.Throws<ArgumentException>(() => service.Update(host.BarId, "missing", null));
            Assert.Throws<ArgumentException>(() => service.Update(host.BarId, "one", new Dictionary<string, object> { ["enabled"] = 1 }));
        }

        [Fact]
        public void FailingFactoryRollsBackEarlierWidgetsAndPermitsRetry()
        {
            var first = new Widget(); bool fail = true;
            using var service = new WidgetHostService(new[] { Registration(first), new WidgetRegistration(Descriptor("bad"), _ => fail ? throw new InvalidOperationException("factory") : new Widget()) });
            var host = new Host();
            Assert.Throws<InvalidOperationException>(() => service.MountWidgets(host, new[] { Place(), Place("two", "bad") }));
            Assert.Empty(host.Views); Assert.Equal(0, first.Resources); Assert.Equal(1, first.Disposals);
            fail = false; service.MountWidgets(host, new[] { Place(widget: "bad") }); Assert.Single(host.Views);
        }

        [Fact]
        public void PartialAttachFailureCleansResourcesAndReentrantMountIsRejected()
        {
            var first = new Widget(); var bad = new Widget { FailStart = true };
            using var service = new WidgetHostService(new[] { Registration(first), Registration(bad, "bad") });
            var host = new Host();
            first.DuringStart = () => Assert.Throws<InvalidOperationException>(() => service.MountWidgets(new Host { BarId = "reentrant" }, new[] { Place() }));
            Assert.Throws<InvalidOperationException>(() => service.MountWidgets(host, new[] { Place(), Place("two", "bad") }));
            Assert.Empty(host.Views); Assert.Equal(0, first.Resources); Assert.Equal(0, bad.Resources);
            Assert.Equal(1, bad.Stops); Assert.Equal(1, bad.Disposals);
        }

        [Fact]
        public void HostAttachFailureAfterParentingIsCompensated()
        {
            var widget = new Widget(); var host = new Host { FailAttach = true };
            using var service = new WidgetHostService(new[] { Registration(widget) });
            Assert.Throws<InvalidOperationException>(() => service.MountWidgets(host, new[] { Place() }));
            Assert.Empty(host.Views); Assert.Equal(0, widget.Resources); Assert.Equal(1, widget.Disposals);
        }

        [Fact]
        public void ReusedInstancesAndViewsDoNotStealExistingOwnership()
        {
            var widget = new Widget();
            using var service = new WidgetHostService(new[] { Registration(widget) });
            var host = new Host(); service.MountWidgets(host, new[] { Place() });
            Assert.Throws<InvalidOperationException>(() => service.MountWidgets(new Host { BarId = "other" }, new[] { Place() }));
            Assert.Equal(0, widget.Disposals); Assert.Single(host.Views);
            var original = new Widget();
            var wrapper = new Widget { ViewObject = original.View };
            using var shared = new WidgetHostService(new[] { Registration(original), Registration(wrapper, "wrapper") });
            var other = new Host(); shared.MountWidgets(other, new[] { Place() });
            Assert.Throws<InvalidOperationException>(() => shared.MountWidgets(new Host { BarId = "second" }, new[] { Place(widget: "wrapper") }));
            Assert.Single(other.Views); Assert.Equal(1, wrapper.Disposals);
        }

        [Fact]
        public void AlreadyParentedViewsAreRejectedWithoutDetachingTheirExternalParent()
        {
            var widget = new Widget(); var host = new Host { ParentAvailable = false };
            using var service = new WidgetHostService(new[] { Registration(widget) });
            Assert.Throws<InvalidOperationException>(() => service.MountWidgets(host, new[] { Place() }));
            Assert.Equal(0, host.Detaches); Assert.Equal(0, widget.Starts); Assert.Equal(1, widget.Disposals);
        }

        [Fact]
        public void CleanupContinuesAfterErrorsAndDisposalIsIdempotent()
        {
            var first = new Widget { FailStop = true }; var second = new Widget { FailDispose = true };
            var host = new Host { FailDetach = true };
            var service = new WidgetHostService(new[] { Registration(first), Registration(second, "second") });
            service.MountWidgets(host, new[] { Place(), Place("two", "second") });
            var error = Assert.Throws<AggregateException>(() => service.Unmount(host.BarId));
            Assert.Equal(4, error.InnerExceptions.Count); Assert.Empty(host.Views);
            Assert.Equal(0, first.Resources); Assert.Equal(0, second.Resources);
            Assert.Equal(1, first.Disposals); Assert.Equal(1, second.Disposals);
            service.Unmount(host.BarId); service.Dispose(); service.Dispose();
        }

        [Fact]
        public void NullFactoryResultsAndNullViewsRollback()
        {
            using var noInstance = new WidgetHostService(new[] { new WidgetRegistration(Descriptor(), _ => null) });
            Assert.Throws<InvalidOperationException>(() => noInstance.MountWidgets(new Host(), new[] { Place() }));
            var widget = new Widget { ViewObject = null };
            using var noView = new WidgetHostService(new[] { Registration(widget) });
            Assert.Throws<InvalidOperationException>(() => noView.MountWidgets(new Host(), new[] { Place() }));
            Assert.Equal(1, widget.Disposals);
            Assert.Throws<InvalidOperationException>(() => new Widget().Update(new(new Host(), new Dictionary<string, object>())));
        }

        [Fact]
        public void FailedMountPreservesExistingBarsAndReportsAllCleanupErrors()
        {
            var stable = new Widget(); var bad = new Widget { FailStart = true, FailStop = true };
            using var service = new WidgetHostService(new[] { Registration(stable), Registration(bad, "bad") });
            var existing = new Host(); service.MountWidgets(existing, new[] { Place() });
            var failed = new Host { BarId = "other" };
            var errors = Assert.Throws<AggregateException>(() => service.MountWidgets(failed, new[] { Place(widget: "bad") }));
            Assert.Equal(2, errors.InnerExceptions.Count); Assert.Single(existing.Views);
            Assert.Equal(0, bad.Resources); Assert.Equal(1, bad.Disposals); Assert.Equal(0, stable.Disposals);
        }

        [Fact]
        public void DisposeCleansAllBarsEvenWhenOneFails()
        {
            var instances = new List<Widget>();
            var service = new WidgetHostService(new[] { new WidgetRegistration(Descriptor(), _ => { var widget = new Widget { FailDispose = true }; instances.Add(widget); return widget; }) });
            var first = new Host(); var second = new Host { BarId = "second" };
            service.MountWidgets(first, new[] { Place() }); service.MountWidgets(second, new[] { Place() });
            Assert.Equal(2, Assert.Throws<AggregateException>(() => service.Dispose()).InnerExceptions.Count);
            Assert.Empty(first.Views); Assert.Empty(second.Views); Assert.True(instances.All(widget => widget.Disposals == 1 && widget.Resources == 0));
            service.Dispose();
        }

        [Fact]
        public void LifecycleRejectsOtherThreadsAndRepeatedAttachIsIdempotent()
        {
            using var service = new WidgetHostService(new[] { Registration(new()) });
            Exception failure = null;
            var thread = new System.Threading.Thread(() =>
            { try { service.Validate(new Host(), new[] { Place() }); } catch (Exception ex) { failure = ex; } });
            thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
            Assert.True(failure is InvalidOperationException);
            var widget = new Widget(); var context = new WidgetContext(new Host(), new Dictionary<string, object>());
            widget.Attach(context); widget.Attach(context); widget.Detach(); widget.Detach(); widget.Dispose();
            Assert.Equal(1, widget.Starts); Assert.Equal(1, widget.Stops); Assert.Equal(1, widget.Disposals);
        }

        [Fact]
        public void FactoriesCannotMutateTheValidatedLayoutOrSettings()
        {
            var first = new Widget(); var second = new Widget();
            var settings = new Dictionary<string, object> { ["enabled"] = true };
            var placements = new[] { Place(), new WidgetPlacement("two", "second", settings) };
            using var service = new WidgetHostService(new[]
            {
                new WidgetRegistration(Descriptor(multiplicity: WidgetMultiplicity.SingleProcess), _ =>
                {
                    placements[1] = Place(); // Would bypass both instance-ID and singleton checks.
                    settings["enabled"] = false;
                    return first;
                }),
                Registration(second, "second")
            });
            var host = new Host(); service.MountWidgets(host, placements);
            Assert.Equal(2, host.Views.Count); Assert.Equal(1, first.Starts); Assert.Equal(1, second.Starts);
            Assert.True((bool)second.Context.Settings["enabled"]);
            service.Unmount(host.BarId); Assert.Equal(0, first.Resources); Assert.Equal(0, second.Resources);
        }

        [Fact]
        public void ReconcileRetainsUnchangedWidgetsReordersAndIsolatesFactoryFaults()
        {
            var stable = new Widget(); var clocks = new List<Widget>();
            bool fail = true;
            using var service = new WidgetHostService(new[] { Registration(stable),
                new WidgetRegistration(Descriptor("extra"), _ => { var w = new Widget(); clocks.Add(w); return w; }),
                new WidgetRegistration(Descriptor("bad"), _ => fail ? throw new InvalidOperationException("factory") : new Widget()) });
            var host = new Host();
            Assert.Empty(service.ReconcileWidgets(host, new[] { Place(), Place("two", "extra") }));
            var clock = clocks.Single();
            var faults = service.ReconcileWidgets(host, new[] { Place("two", "extra"), Place("bad", "bad"), Place() });
            Assert.Single(faults); Assert.Equal("bad", faults[0].InstanceId);
            Assert.Equal(2, service.Views(host.BarId).Count); Assert.True(ReferenceEquals(clock.View, service.Views(host.BarId)[0]));
            Assert.Equal(1, stable.Starts); Assert.Equal(1, clock.Starts); Assert.Equal(0, clock.Stops);
            service.ReconcileWidgets(host, new[] { Place() });
            Assert.Equal(1, clock.Disposals); Assert.Equal(1, stable.Starts); Assert.Equal(0, stable.Disposals);
            fail = false;
            Assert.Empty(service.ReconcileWidgets(host, new[] { Place(), Place("bad", "bad") }));
            Assert.Equal(2, service.Views(host.BarId).Count);
            service.Unmount(host.BarId); Assert.Empty(service.Views(host.BarId));
        }

        [Fact]
        public void ReconcilePreflightsWholeSnapshotAndPreservesPreviousMountOnInvalidLayout()
        {
            var widget = new Widget(); using var service = new WidgetHostService(new[] { Registration(widget) });
            var host = new Host(); service.ReconcileWidgets(host, new[] { Place() });
            Assert.Throws<ArgumentException>(() => service.ReconcileWidgets(host, new[] { Place(), Place() }));
            Assert.Throws<InvalidOperationException>(() => service.ReconcileWidgets(new Host(), new[] { Place() }));
            Assert.Equal(1, widget.Starts); Assert.Equal(0, widget.Stops); Assert.Single(host.Views);
        }

        [Fact]
        public void ReconcileSnapshotsCallbacksAndCleansPartialStartsWithoutLosingStableViews()
        {
            var stable = new Widget(); var bad = new Widget { FailStart = true, FailStop = true };
            var placements = new[] { Place(), Place("bad", "bad") };
            using var service = new WidgetHostService(new[] { Registration(stable), Registration(bad, "bad") });
            stable.DuringStart = () => placements[1] = Place();
            var host = new Host(); var errors = service.ReconcileWidgets(host, placements);
            Assert.Single(errors); Assert.Equal("bad", errors[0].InstanceId);
            Assert.True(errors[0].Error is AggregateException); Assert.Single(service.Views(host.BarId));
            Assert.Equal(1, stable.Starts); Assert.Equal(0, stable.Disposals); Assert.Equal(0, bad.Resources); Assert.Equal(1, bad.Disposals);
        }

        [Fact]
        public void ReconcileUpdatesOnlyChangedSettingsAndReportsRemovalFailures()
        {
            var widget = new Widget { FailStop = true };
            using var service = new WidgetHostService(new[] { Registration(widget) });
            var host = new Host(); service.ReconcileWidgets(host, new[] { Place() });
            var changed = new[] { new WidgetPlacement("one", "clock", new Dictionary<string, object> { ["enabled"] = false }) };
            Assert.Empty(service.ReconcileWidgets(host, changed)); Assert.Empty(service.ReconcileWidgets(host, changed));
            Assert.Equal(1, widget.Updates);
            Assert.Single(service.ReconcileWidgets(host, Array.Empty<WidgetPlacement>()));
            Assert.Empty(service.Views(host.BarId)); Assert.Equal(1, widget.Disposals); Assert.Equal(0, widget.Resources);
        }

        [Fact]
        public void LateRegistrationsCannotReplaceAnOwnedDefinitionOrBypassPreflight()
        {
            using var service = new WidgetHostService(Array.Empty<WidgetRegistration>());
            var widget = new Widget(); service.Register(Registration(widget));
            Assert.Throws<ArgumentException>(() => service.Register(Registration(new())));
            Assert.Throws<ArgumentException>(() => service.Register(null));
            var host = new Host(); Assert.Empty(service.ReconcileWidgets(host, new[] { Place() }));
            Assert.Equal(1, widget.Starts);
        }

        [Fact]
        public void RetiringDefinitionReleasesEveryMonitorBeforeSameIdReplacement()
        {
            var created = new List<Widget>();
            using var service = new WidgetHostService(new[] { new WidgetRegistration(Descriptor(), _ => { var widget = new Widget(); created.Add(widget); return widget; }) });
            var first = new Host(); var second = new Host { BarId = "second", MonitorId = "second" };
            service.ReconcileWidgets(first, new[] { Place() }); service.ReconcileWidgets(second, new[] { Place() });
            service.RetireRegistration("clock"); service.RetireRegistration("clock");
            Assert.Empty(first.Views); Assert.Empty(second.Views); Assert.True(created.All(w => w.Disposals == 1 && w.Resources == 0));
            var replacement = new Widget(); service.Register(Registration(replacement));
            Assert.Empty(service.ReconcileWidgets(first, new[] { Place() })); Assert.Equal(1, replacement.Starts);
        }

        private sealed class Host : IWidgetHost
        {
            public string BarId { get; set; } = "bar";
            public string MonitorId { get; set; } = "monitor";
            public WidgetLocation Location { get; set; } = WidgetLocation.MenuBar;
            public bool Services = true, ParentAvailable = true, FailAttach, FailDetach;
            public int Detaches;
            public readonly List<object> Views = new();
            public bool HasService(Type type) => Services;
            public bool CanAttach(object view) => ParentAvailable && !Views.Contains(view);
            public void Attach(object view) { Views.Add(view); if (FailAttach) throw new InvalidOperationException("host attach"); }
            public void Detach(object view) { Detaches++; Views.Remove(view); if (FailDetach) throw new InvalidOperationException("host detach"); }
        }

        private sealed class Widget : WidgetInstance
        {
            public object ViewObject = new();
            public override object View => ViewObject;
            public int Starts, Updates, Stops, Disposals, Resources;
            public bool FailStart, FailStop, FailDispose;
            public Action DuringStart;
            public WidgetContext Context;
            protected override void OnAttach(WidgetContext context)
            { Context = context; Starts++; Resources++; DuringStart?.Invoke(); if (FailStart) throw new InvalidOperationException("start"); }
            protected override void OnUpdate(WidgetContext context) { Context = context; Updates++; }
            protected override void OnDetach() { Stops++; Resources--; if (FailStop) throw new InvalidOperationException("stop"); }
            protected override void OnDispose() { Disposals++; if (FailDispose) throw new InvalidOperationException("dispose"); }
        }
    }
}
