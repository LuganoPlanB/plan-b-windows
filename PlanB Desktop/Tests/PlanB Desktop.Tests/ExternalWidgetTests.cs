// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Infrastructure.ObjectModel;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class ExternalWidgetTests
    {
        [Theory]
        [InlineData(null)] [InlineData(0)] [InlineData(2)] [InlineData("1")]
        public void MissingOrUnsupportedVersionCannotConstructCode(object version)
        {
            using var registry = new ExternalWidgetRegistry();
            registry.Add(version, () => throw new Exception("must not execute"));
            Assert.Empty(registry.Registrations);
            Assert.Contains("ApiVersion", Assert.Single(registry.Diagnostics));
        }

        [Fact]
        public void DuplicateReservedAndUnsupportedDescriptorsCannotDisplaceAcceptedCode()
        {
            using var registry = new ExternalWidgetRegistry();
            registry.Add(1, () => new Definition("external-good"));
            registry.Add(1, () => new Definition("external-good"));
            registry.Add(1, () => new Definition("clock"));
            registry.Add(1, () => new Definition("external-task", WidgetLocation.Taskbar));
            registry.Add(1, () => new Definition("external-service", service: typeof(IMenuBar)));
            registry.Add(1, () => new Definition("external-many", multiplicity: WidgetMultiplicity.PerPlacement));
            registry.Add(1, () => null);
            Assert.Single(registry.Registrations); Assert.Single(registry.Diagnostics);
        }

        [Fact]
        public void InitializationAndCleanupFailuresDoNotStopOtherDefinitionsOrOwners()
        {
            var registry = new ExternalWidgetRegistry(); int cleaned = 0;
            registry.Add(1, () => throw new Exception("tab-CANARY"));
            registry.Add(1, () => new Definition("external-good"));
            registry.Own(new Cleanup(() => cleaned++));
            registry.Own(new Cleanup(() => throw new Exception("Budget-private-2026.xlsx")));
            registry.Dispose(); registry.Dispose();
            Assert.Equal(1, cleaned); Assert.Empty(registry.Registrations);
            Assert.Equal(2, registry.Diagnostics.Count);
            Assert.DoesNotContain("CANARY", string.Join("", registry.Diagnostics));
            Assert.Throws<ObjectDisposedException>(() => registry.Add(1, () => null));
        }

        [Theory]
        [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, true)]
        public void DiscoveryGatePrecedesEvenDirectoryEnumeration(bool optedIn, bool recovery)
        {
            using var registry = TrustedWidgetDiscovery.Discover(optedIn, recovery, Forbidden());
            Assert.Empty(registry.Registrations); Assert.Empty(registry.Diagnostics);
        }
        private static IEnumerable<string> Forbidden() { yield return null; throw new Exception("Directory enumeration must be bypassed"); }

        [Theory]
        [InlineData("/trustedwidgets=true", true)] [InlineData("/TRUSTEDWIDGETS=TRUE", true)]
        [InlineData("trustedwidgets=true", false)] [InlineData("/trustedwidgets=false", false)]
        public void OnlyExplicitLaunchArgumentGrantsTrust(string argument, bool expected) =>
            Assert.Equal(expected, TrustedWidgetDiscovery.IsOptedIn(new[] { argument }));

        [Fact]
        public void AbsentOrMalformedAssemblyCannotBreakDiscovery()
        {
            Assert.False(TrustedWidgetDiscovery.IsOptedIn(null));
            string directory = Path.Combine(Path.GetTempPath(), "planb-sdk-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllText(Path.Combine(directory, "malformed.dll"), "synthetic malformed assembly");
                using var registry = TrustedWidgetDiscovery.Discover(true, false, new[] { directory, directory + "-missing" });
                Assert.Empty(registry.Registrations); Assert.Single(registry.Diagnostics);
            }
            finally { Directory.Delete(directory, true); }
        }

        [Fact]
        public Task ProductionHostIsolatesFaultsAndPreservesBuiltinsAcrossDisableAndReenable() => MenuSourcesTests.OnSta(() =>
        {
            using var registry = new ExternalWidgetRegistry();
            var good = new Definition("external-good"); var bad = new Definition("external-bad") { FailAttach = true, FailCleanup = true };
            registry.Add(1, () => good); registry.Add(1, () => bad);
            var app = new Facade(); var builtin = new Builtin(); app.MenuBarExtensions.Add(builtin);
            var secondBuiltin = new Builtin("volume"); app.MenuBarExtensions.Add(secondBuiltin);
            using var widgets = new MenuBarWidgetService(app, registry);
            using var surface = new HorizontalRegionHost();
            surface.Configure(Array.Empty<string>(), Array.Empty<string>(), new[] { "clock", "compatibility" });
            var bar = new Bar(); var panel = new Grid();
            Assert.Empty(widgets.Refresh(bar, panel, "synthetic", surface));
            Assert.Equal(1, good.Creates); Assert.Equal(1, bad.Disposes); Assert.Equal(1, builtin.Starts);
            Assert.Equal(2, widgets.TrackedViewCount);
            var secondBar = new Bar(); var secondPanel = new Grid();
            using var secondSurface = new HorizontalRegionHost();
            secondSurface.Configure(Array.Empty<string>(), Array.Empty<string>(), new[] { "volume", "compatibility" });
            Assert.Empty(widgets.Refresh(secondBar, secondPanel, "synthetic", secondSurface));
            Assert.Equal(1, good.Creates); // PerMonitor conflict never invalidates built-in placement.
            Assert.Equal(1, secondBuiltin.Starts); Assert.Equal(1, builtin.Starts);
            widgets.Remove(secondBar);
            Assert.Equal(1, secondBuiltin.Stops);
            surface.Configure(Array.Empty<string>(), Array.Empty<string>(), new[] { "clock" });
            Assert.Empty(widgets.Refresh(bar, panel, "synthetic", surface));
            Assert.Equal(1, good.Disposes); Assert.Equal(1, builtin.Starts);
            Assert.Equal(1, widgets.TrackedViewCount);
            surface.Configure(Array.Empty<string>(), Array.Empty<string>(), new[] { "clock", "compatibility" });
            Assert.Empty(widgets.Refresh(bar, panel, "synthetic", surface)); Assert.Equal(2, good.Creates);
            widgets.Remove(bar); Assert.Equal(2, good.Disposes); Assert.Equal(1, builtin.Stops);
            Assert.Equal(0, widgets.TrackedViewCount);
            return Task.CompletedTask;
        });

        [Fact]
        public Task PublicOnlySampleDiscoversAndMountsWithoutHostSourceChanges() => MenuSourcesTests.OnSta(() =>
        {
            string assembly = Path.Combine(AppContext.BaseDirectory, "sdk-sample", "PlanB.SampleWidget.dll");
            Assert.True(File.Exists(assembly), "Test build must copy the public-only sample into sdk-sample.");
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(assembly), "*.dll"));
            using var registry = TrustedWidgetDiscovery.Discover(true, false, new[] { Path.GetDirectoryName(assembly) });
            Assert.Empty(registry.Diagnostics);
            Assert.Equal("external-sample", Assert.Single(registry.Registrations).Descriptor.Id);
            using var widgets = new MenuBarWidgetService(new Facade(), registry);
            var panel = new Grid(); var bar = new Bar();
            Assert.Empty(widgets.Refresh(bar, panel, "synthetic"));
            Assert.StartsWith("Sample clock ", Assert.IsType<TextBlock>(Assert.Single(panel.Children.Cast<object>())).Text);
            Assert.Equal(180, Assert.IsType<TextBlock>(panel.Children[0]).MinWidth);
            widgets.Remove(bar); Assert.Empty(panel.Children);
            return Task.CompletedTask;
        });

        [Fact]
        public Task SchemaDefaultsAndUpdatesUseTheExistingHostValidationBoundary() => MenuSourcesTests.OnSta(() =>
        {
            using var registry = new ExternalWidgetRegistry(); var definition = new Definition("external-settings");
            registry.Add(1, () => definition);
            using var host = new WidgetHostService(registry.Registrations); var target = new Host();
            Assert.Throws<ArgumentException>(() => host.MountWidgets(target, new[] { new WidgetPlacement("one", "external-settings", new Dictionary<string, object> { ["text"] = 1 }) }));
            Assert.Equal(0, definition.Creates);
            host.MountWidgets(target, new[] { new WidgetPlacement("one", "external-settings") });
            Assert.Equal("default", Assert.IsType<TextBlock>(Assert.Single(host.Views("bar"))).Text);
            host.Update("bar", "one", new Dictionary<string, object> { ["text"] = "updated" });
            Assert.Equal("updated", Assert.IsType<TextBlock>(Assert.Single(host.Views("bar"))).Text);
            host.Unmount("bar"); Assert.Equal(1, definition.Disposes);
            return Task.CompletedTask;
        });

        private sealed class Host : IWidgetHost
        {
            public string BarId => "bar"; public string MonitorId => "synthetic";
            public WidgetLocation Location => WidgetLocation.MenuBar;
            public bool HasService(Type type) => false; public bool CanAttach(object view) => true;
            public void Attach(object view) { } public void Detach(object view) { }
        }

        [Fact]
        public void RuntimeDiagnosticsAreDeduplicatedAndSinkFailureCannotStopTheHost()
        {
            int calls = 0;
            using var registry = new ExternalWidgetRegistry(message => { calls++; throw new Exception("synthetic logger"); });
            for (int i = 0; i < 100; i++) registry.Report("same failure");
            Assert.Equal(1, calls); Assert.Single(registry.Diagnostics);
            for (int i = 0; i < 100; i++) registry.Report("synthetic " + i);
            Assert.Equal(64, registry.Diagnostics.Count); Assert.Equal(64, calls);
        }

        [Theory]
        [InlineData(true)] [InlineData(false)]
        public Task ReusedInstancesAndViewsNeverDisposeOrOverwriteTheOriginalOwner(bool reuseInstance) => MenuSourcesTests.OnSta(() =>
        {
            using var registry = new ExternalWidgetRegistry();
            var definition = new Definition("external-reuse") { ReuseInstance = reuseInstance, SharedView = new TextBlock() };
            registry.Add(1, () => definition);
            using var widgets = new MenuBarWidgetService(new Facade(), registry);
            var first = new Bar(); var second = new Bar(); var left = new Grid(); var right = new Grid();
            Assert.Empty(widgets.Refresh(first, left, "one")); var original = Assert.Single(left.Children.Cast<object>());
            Assert.Empty(widgets.Refresh(second, right, "two")); Assert.Empty(right.Children);
            Assert.Same(original, Assert.Single(left.Children.Cast<object>())); Assert.Equal(0, definition.Disposes);
            Assert.Single(registry.Diagnostics); Assert.Equal(1, widgets.TrackedViewCount);
            widgets.Remove(second); widgets.Remove(first); Assert.Equal(1, definition.Disposes);
            return Task.CompletedTask;
        });

        [Fact]
        public Task LateLegacyCollisionRetiresExternalBeforeClaimingItsId() => MenuSourcesTests.OnSta(() =>
        {
            using var registry = new ExternalWidgetRegistry(); var definition = new Definition("external-collision"); registry.Add(1, () => definition);
            var app = new Facade(); using var widgets = new MenuBarWidgetService(app, registry); var bar = new Bar(); var panel = new Grid();
            Assert.Empty(widgets.Refresh(bar, panel, "synthetic"));
            app.MenuBarExtensions.Add(new Builtin("external-collision"));
            Assert.Empty(widgets.Refresh(bar, panel, "synthetic")); Assert.Single(panel.Children);
            Assert.Equal(1, definition.Disposes); Assert.Single(registry.Diagnostics);
            return Task.CompletedTask;
        });

        private sealed class Cleanup(Action cleanup) : IDisposable { public void Dispose() => cleanup(); }
        private sealed class Definition(string id, WidgetLocation location = WidgetLocation.MenuBar, Type service = null,
            WidgetMultiplicity multiplicity = WidgetMultiplicity.PerMonitor) : IExternalWidget
        {
            internal int Creates, Disposes; internal bool FailAttach, FailCleanup, ReuseInstance;
            internal TextBlock SharedView; private WidgetInstance cached;
            public WidgetDescriptor Descriptor => new(id, new[] { location }, multiplicity,
                new Dictionary<string, WidgetSetting> { ["text"] = new(typeof(string), "default") },
                service == null ? null : new[] { service });
            public WidgetInstance Create(WidgetContext context) { Creates++; return ReuseInstance ? cached ??= new Instance(this) : new Instance(this); }
            private sealed class Instance(Definition owner) : WidgetInstance
            {
                private readonly TextBlock view = owner.SharedView ?? new(); public override object View => view;
                protected override void OnAttach(WidgetContext context) { if (owner.FailAttach) throw new Exception("synthetic"); OnUpdate(context); }
                protected override void OnUpdate(WidgetContext context) => view.Text = (string)context.Settings["text"];
                protected override void OnDetach() => view.Text = "";
                protected override void OnDispose() { owner.Disposes++; if (owner.FailCleanup) throw new Exception("synthetic"); }
            }
        }
        private sealed class Builtin(string id = "clock") : UserControlMenuBarExtension
        {
            internal int Starts, Stops;
            public override WidgetDescriptor WidgetDescriptor => Describe(id);
            public override UserControl StartControl(IMenuBar host) { Starts++; return new UserControl(); }
            public override void StopControl(IMenuBar host, UserControl control) => Stops++;
        }
        private sealed class Bar : IMenuBar
        {
            public IntPtr GetHandle() => IntPtr.Zero; public bool GetIsPrimaryDisplay() => true;
            public MenuBarDimensions GetDimensions() => new(); public void PeekDuringAutoHide(int msToPeek = 1000) { }
        }
        private sealed class Facade : IPlanBApplication
        {
            public List<IMenuItem> PlanBMenu { get; } = new(); public List<IMenuItem> Places { get; } = new();
            public List<IShellExtension> Extensions { get; } = new(); public List<IMenuBarExtension> MenuBarExtensions { get; } = new();
            public string AppVersion => "Synthetic"; public bool IsShuttingDown => false;
            public void Dispatch(Action action) => action(); public void ExitPlanB() { } public void RestartPlanB() { } public int Run() => 0;
        }
    }
}
