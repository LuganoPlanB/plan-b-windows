// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Infrastructure.DependencyInjection;
using PlanBDesktop.Commands;
using PlanBDesktop.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class ScriptFeasibilityTests
    {
        [Theory]
        [InlineData(0, 0, "Off 00:00")]
        [InlineData(539, 0, "Off 08:59")]
        [InlineData(540, 0, "Work 09:00")]
        [InlineData(1019, 0, "Work 16:59")]
        [InlineData(1020, 0, "Off 17:00")]
        [InlineData(1439, 0, "Off 23:59")]
        [InlineData(1439, 60, "Off 00:59")]
        [InlineData(0, -60, "Off 23:00")]
        public Task FixedCorpusUsesProductionTomlAndPublicCompiledWidget(int minute, int offset, string expected) => MenuSourcesTests.OnSta(() =>
        {
            // Literal expected values are independent of the compiled calculation.
            using var literal = Registry(new ClockWidget(false, () => minute));
            using var derived = Registry(new ClockWidget(true, () => minute));
            Assert.True(Apply(literal, $"label='{expected}'\noffset-minutes={offset}\nformat='HH:mm'"));
            Assert.True(Apply(derived, $"offset-minutes={offset}\nformat='HH:mm'"));
            using var first = new WidgetHostService(literal.Registrations);
            using var second = new WidgetHostService(derived.Registrations);
            var target = new Host();
            Assert.Empty(first.ReconcileWidgets(target, new[] { literal.Placement("external-gap") }));
            Assert.Empty(second.ReconcileWidgets(target, new[] { derived.Placement("external-gap") }));
            Assert.Equal(expected, Text(first)); Assert.Equal(expected, Text(second));
            return Task.CompletedTask;
        });

        [Fact]
        public Task StaticTomlCannotReactToChangedTimeButCompiledWidgetCan() => MenuSourcesTests.OnSta(() =>
        {
            int minute = 539;
            var fixedWidget = new ClockWidget(false, () => minute);
            var dynamicWidget = new ClockWidget(true, () => minute);
            using var literal = Registry(fixedWidget); using var derived = Registry(dynamicWidget);
            Assert.True(Apply(literal, "label='Off 08:59'")); Assert.True(Apply(derived, "offset-minutes=0"));
            using var first = new WidgetHostService(literal.Registrations); using var second = new WidgetHostService(derived.Registrations);
            var target = new Host();
            first.MountWidgets(target, new[] { literal.Placement("external-gap") });
            second.MountWidgets(target, new[] { derived.Placement("external-gap") });
            minute = 540; fixedWidget.Last.Refresh(); dynamicWidget.Last.Refresh();
            Assert.Equal("Off 08:59", Text(first)); Assert.Equal("Work 09:00", Text(second));
            return Task.CompletedTask;
        });

        [Theory]
        [InlineData("label=1")]
        [InlineData("offset-minutes='60'")]
        [InlineData("format=false")]
        [InlineData("enabled='true'")]
        [InlineData("expression='os.execute(\"CANARY\")'")]
        [InlineData("filesystem='CANARY'")]
        [InlineData("network='CANARY'")]
        [InlineData("process='CANARY'")]
        [InlineData("reflection='CANARY'")]
        [InlineData("host='CANARY'")]
        public void InvalidTypesAndForbiddenCapabilitiesRetainSnapshotWithoutConstruction(string field)
        {
            var widget = new ClockWidget(false, () => 0); using var registry = Registry(widget);
            Assert.True(Apply(registry, "label='retained'"));
            Assert.False(Apply(registry, field));
            Assert.Equal("retained", registry.Placement("external-gap").Settings["label"]);
            Assert.Equal(0, widget.Created);
            Assert.DoesNotContain("CANARY", string.Join("", registry.Diagnostics));
        }

        [Theory]
        [InlineData(-1, 0, "HH:mm")]
        [InlineData(1440, 0, "HH:mm")]
        [InlineData(0, -841, "HH:mm")]
        [InlineData(0, 841, "HH:mm")]
        [InlineData(0, 0, "execute")]
        public Task InvalidSemanticInputFailsBeforePublishingAView(int minute, int offset, string format) => MenuSourcesTests.OnSta(() =>
        {
            using var registry = Registry(new ClockWidget(true, () => minute));
            Assert.True(Apply(registry, $"offset-minutes={offset}\nformat='{format}'"));
            using var host = new WidgetHostService(registry.Registrations);
            Assert.Single(host.ReconcileWidgets(new Host(), new[] { registry.Placement("external-gap") }));
            Assert.Empty(host.Views("bar"));
            return Task.CompletedTask;
        });

        [Fact]
        public void ParserBudgetsRejectOversizedDeepAndExcessiveDataBeforeConstruction()
        {
            var widget = new ClockWidget(false, () => 0); using var registry = Registry(widget);
            Assert.True(Apply(registry, "label='retained'"));
            foreach (string input in new[] {
                new string(' ', DesktopTomlReader.MaximumBytes + 1),
                "schema=1\na=" + new string('[', 17) + "0" + new string(']', 17),
                "schema=1\na=[" + string.Join(",", new int[513]) + "]" })
            {
                var read = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes(input));
                Assert.False(read.Success); Assert.False(TrustedWidgetSettings.Apply(registry, read));
                Assert.Equal("retained", registry.Placement("external-gap").Settings["label"]);
            }
            Assert.Equal(0, widget.Created);
        }

        [Theory]
        [InlineData("shell.eval")]
        [InlineData("shell.execute")]
        [InlineData("lua.evaluate")]
        public void CurrentActionServiceDoesNotExposeAnInterpreter(string id)
        {
            using var host = new HostBuilder().ConfigureServices((_, services) =>
            {
                services.AddInfrastructureServices(new ConfigurationBuilder().Build());
                services.AddDesktopActions();
                services.AddSingleton<IPlanBCommand, AboutPlanBCommand>();
            }).Build();
            host.Services.GetRequiredService<ICommandService>().Start();
            var actions = host.Services.GetRequiredService<IConfigurableActionService>();
            Assert.Contains(actions.Descriptors, descriptor => descriptor.Id == "shell.about");
            var request = new ActionRequest(id, new ActionContext(ActionScope.Shell), Array.Empty<ActionArgument>());
            Assert.False(actions.Validate(request)); Assert.False(actions.Invoke(request));
        }

        [Fact]
        public Task BoundedRepetitionCancellationAndDisableReleaseOutput() => MenuSourcesTests.OnSta(() =>
        {
            using var cancellation = new CancellationTokenSource();
            var widget = new ClockWidget(true, () => 540, cancellation.Token);
            using var registry = Registry(widget); using var host = new WidgetHostService(registry.Registrations);
            var target = new Host(); host.MountWidgets(target, new[] { registry.Placement("external-gap") });
            for (int i = 0; i < 128; i++) { widget.Last.Refresh(); Assert.Equal("Work 09:00", Text(host)); }
            var view = widget.Last;
            cancellation.Cancel(); Assert.Throws<OperationCanceledException>(() => view.Refresh());
            Assert.True(Apply(registry, "enabled=false")); Assert.Null(registry.Placement("external-gap"));
            Assert.Empty(host.ReconcileWidgets(target, Array.Empty<WidgetPlacement>()));
            Assert.Empty(host.Views("bar")); Assert.Equal("", ((TextBlock)view.View).Text);
            host.Unmount("bar"); host.Unmount("bar");
            Assert.Equal(1, widget.Created);
            return Task.CompletedTask;
        });

        [Fact]
        public Task CheckedInEquivalentUsesTheRealSampleAndCannotActivateIt() => MenuSourcesTests.OnSta(async () =>
        {
            byte[] example = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "script-feasibility", "desktop.toml"));
            string root = Path.Combine(Path.GetTempPath(), "script-equivalent-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string path = Path.Combine(root, "desktop.toml"); File.WriteAllBytes(path, example);
                string sample = Path.Combine(AppContext.BaseDirectory, "sdk-sample");
                using (var disabled = TrustedWidgetDiscovery.Discover(false, false, new[] { sample }))
                {
                    Assert.False(TrustedWidgetSettings.ReadAndApply(disabled, root)); Assert.Empty(disabled.Registrations);
                }
                using (var recovery = TrustedWidgetDiscovery.Discover(true, true, new[] { sample }))
                {
                    Assert.False(TrustedWidgetSettings.ReadAndApply(recovery, root)); Assert.Empty(recovery.Registrations);
                }
                using var registry = TrustedWidgetDiscovery.Discover(true, false, new[] { sample });
                Assert.Single(registry.Registrations);
                Assert.True(TrustedWidgetSettings.ReadAndApply(registry, root));
                Assert.Equal("Work", registry.Placement("external-sample").Settings["label"]);
                Assert.Equal(0, registry.Placement("external-sample").Settings["offset-minutes"]);
                Assert.Equal("HH:mm", registry.Placement("external-sample").Settings["format"]);
                using var host = new WidgetHostService(registry.Registrations); var target = new Host();
                string before = DateTimeOffset.UtcNow.ToString("HH:mm", CultureInfo.InvariantCulture);
                Assert.Empty(host.ReconcileWidgets(target, new[] { registry.Placement("external-sample") }));
                string after = DateTimeOffset.UtcNow.ToString("HH:mm", CultureInfo.InvariantCulture);
                Assert.Contains(Text(host), new[] { "Work " + before, "Work " + after });
                Assert.Equal(example, File.ReadAllBytes(path));
                var retained = Assert.Single(host.Views("bar"));
                // Manual data replacement provides the equivalent label without a script.
                File.WriteAllText(path, Encoding.UTF8.GetString(example).Replace("label = \"Work\"", "label = \"Off\""));
                Assert.True(TrustedWidgetSettings.ReadAndApply(registry, root));
                Assert.Empty(host.ReconcileWidgets(target, new[] { registry.Placement("external-sample") }));
                Assert.Same(retained, Assert.Single(host.Views("bar"))); Assert.StartsWith("Off ", Text(host));
                File.WriteAllText(path, "schema=1\n[widget.external-sample]\nenabled=false");
                Assert.True(TrustedWidgetSettings.ReadAndApply(registry, root));
                Assert.Null(registry.Placement("external-sample"));
                Assert.Empty(host.ReconcileWidgets(target, Array.Empty<WidgetPlacement>())); Assert.Empty(host.Views("bar"));
                Type type = registry.Registrations[0].Create.Method.DeclaringType;
                int Count(string name) => (int)type.GetProperty(name).GetValue(null);
                Assert.Equal(0, Count("ActiveTimers")); Assert.Equal(0, Count("ActiveInstances"));
                int ticks = Count("Ticks"); await Task.Delay(600); Assert.Equal(ticks, Count("Ticks"));
            }
            finally { Directory.Delete(root, true); }
        });

        private static bool Apply(ExternalWidgetRegistry registry, string fields) => TrustedWidgetSettings.Apply(registry,
            DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=1\n[widget.external-gap]\n" + fields)));
        private static ExternalWidgetRegistry Registry(ClockWidget widget)
        { var registry = new ExternalWidgetRegistry(); registry.Add(1, () => widget); Assert.Single(registry.Registrations); return registry; }
        private static string Text(WidgetHostService host) => Assert.IsType<TextBlock>(Assert.Single(host.Views("bar"))).Text;

        // Developer-only compiled example: public API types only, never exported or shipped.
        private sealed class ClockWidget(bool derive, Func<int> minute, CancellationToken cancellation = default) : IExternalWidget
        {
            public int Created { get; private set; }
            public ClockInstance Last { get; private set; }
            public WidgetDescriptor Descriptor => new("external-gap", new[] { WidgetLocation.MenuBar }, WidgetMultiplicity.PerMonitor,
                new Dictionary<string, WidgetSetting> { ["label"] = new(typeof(string), "Off 00:00"),
                    ["offset-minutes"] = new(typeof(int), 0), ["format"] = new(typeof(string), "HH:mm") });
            public WidgetInstance Create(WidgetContext context) { Created++; return Last = new(derive, minute, cancellation); }
        }
        private sealed class ClockInstance(bool derive, Func<int> minute, CancellationToken cancellation) : WidgetInstance
        {
            private readonly TextBlock view = new();
            private WidgetContext context;
            public override object View => view;
            protected override void OnAttach(WidgetContext value) => OnUpdate(value);
            protected override void OnUpdate(WidgetContext value) { context = value; Refresh(); }
            public void Refresh()
            {
                cancellation.ThrowIfCancellationRequested();
                int input = minute(), offset = (int)context.Settings["offset-minutes"];
                if (input < 0 || input > 1439 || offset < -840 || offset > 840 || (string)context.Settings["format"] != "HH:mm")
                    throw new ArgumentException("Unsupported fixed clock input.");
                int local = (input + offset + 1440) % 1440;
                view.Text = derive ? FormattableString.Invariant($"{(local >= 540 && local < 1020 ? "Work" : "Off")} {local / 60:00}:{local % 60:00}") : (string)context.Settings["label"];
            }
            protected override void OnDetach() => view.Text = "";
        }
        private sealed class Host : IWidgetHost
        {
            public string BarId => "bar"; public string MonitorId => "synthetic"; public WidgetLocation Location => WidgetLocation.MenuBar;
            public bool HasService(Type type) => false; public bool CanAttach(object view) => true;
            public void Attach(object view) { } public void Detach(object view) { }
        }
    }
}
