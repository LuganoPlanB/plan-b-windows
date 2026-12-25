// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Controls;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class ExternalWidgetAuthoringTests
    {
        [Theory]
        [InlineData("schema=2")]
        [InlineData("schema=1\nunknown=true")]
        [InlineData("schema=1\n[wrong.external-test]")]
        [InlineData("schema=1\n[[widget.external-test]]")]
        [InlineData("schema=1\n[widget.external-test]\nenabled=1")]
        [InlineData("schema=1\n[widget.external-test]\ntext=1")]
        [InlineData("schema=1\n[widget.external-test]\ntext=['bad']")]
        [InlineData("schema=1\n[widget.external-test]\nnumber=2147483648")]
        [InlineData("schema=1\n[widget.external-test]\ntext.extra='bad'")]
        [InlineData("schema=1\n[widget.unknown]")]
        [InlineData("schema=1\n[widget.external-test]\nunknown=true")]
        [InlineData("schema=1\n[widget.external-test]\ntext='one'\ntext='two'")]
        public void InvalidDeclarativeSnapshotRetainsTheLastValidatedSettings(string toml)
        {
            using var registry = new ExternalWidgetRegistry(); registry.Add(1, () => new Definition());
            Assert.True(Apply(registry, "schema=1\n[widget.external-test]\ntext='retained'"));
            Assert.False(Apply(registry, toml));
            Assert.Equal("retained", registry.Placement("external-test").Settings["text"]);
            Assert.Single(registry.Diagnostics);
        }

        [Fact]
        public void SettingsEnablementDefaultsAndTypedValuesCannotGrantDiscoveryTrust()
        {
            using var absent = new ExternalWidgetRegistry();
            Assert.False(Apply(absent, "schema=1\n[widget.external-test]\nenabled=true")); Assert.Empty(absent.Registrations);
            using var registry = new ExternalWidgetRegistry(); registry.Add(1, () => new Definition());
            Assert.True(Apply(registry, "schema=1\n[widget.external-test]\ntext='configured'\nnumber=4\nflag=true\nenabled=false"));
            Assert.Null(registry.Placement("external-test"));
            Assert.True(Apply(registry, "schema=1\n[widget.external-test]\nenabled=true\nnumber=4\nflag=true"));
            var settings = registry.Placement("external-test").Settings;
            Assert.Equal("default", settings["text"]); Assert.Equal(4, settings["number"]); Assert.Equal(true, settings["flag"]);
            Assert.True(TrustedWidgetSettings.Apply(registry, new(Missing: true)));
            Assert.Null(registry.Placement("external-test").Settings);
        }

        [Fact]
        public void MissingFileRestoresDefaultsAndBadFileIsNeverRewritten()
        {
            string root = Path.Combine(Path.GetTempPath(), "widget-settings-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            try
            {
                using var registry = new ExternalWidgetRegistry(); registry.Add(1, () => new Definition());
                Assert.True(TrustedWidgetSettings.ReadAndApply(registry, root));
                string path = Path.Combine(root, "desktop.toml"); File.WriteAllText(path, "schema=1\n[widget.external-test]\ntext='saved'");
                Assert.True(TrustedWidgetSettings.ReadAndApply(registry, root));
                byte[] malformed = Encoding.UTF8.GetBytes("schema=2"); File.WriteAllBytes(path, malformed);
                Assert.False(TrustedWidgetSettings.ReadAndApply(registry, root)); Assert.Equal(malformed, File.ReadAllBytes(path));
                Assert.Equal("saved", registry.Placement("external-test").Settings["text"]);
                File.Delete(path); Assert.True(TrustedWidgetSettings.ReadAndApply(registry, root));
                Assert.Null(registry.Placement("external-test").Settings);
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void MetadataCliReadsAnExplicitSidecarWithoutOpeningAdjacentAssemblies()
        {
            string root = Path.Combine(Path.GetTempPath(), "widget-metadata-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            try
            {
                File.WriteAllBytes(Path.Combine(root, "widget.json"), SampleMetadata()); File.WriteAllText(Path.Combine(root, "malformed.dll"), "not executable");
                var before = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "PlanB.SampleWidget").ToArray();
                using var stdout = new StringWriter(); using var stderr = new StringWriter();
                Assert.Equal(0, DesktopOfflineCli.Run(new[] { "widgets", "list", "--metadata", Path.Combine(root, "widget.json"), "--json" }, stdout, stderr));
                using var json = JsonDocument.Parse(stdout.ToString()); Assert.Equal("external-sample", json.RootElement.GetProperty("Id").GetString());
                Assert.Empty(stderr.ToString()); Assert.Equal(before, AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "PlanB.SampleWidget").ToArray());
                File.WriteAllText(Path.Combine(root, "widget.json"), "{\"private\":\"tab-CANARY\"}");
                stdout.GetStringBuilder().Clear();
                Assert.Equal(3, DesktopOfflineCli.Run(new[] { "widgets", "list", "--metadata", Path.Combine(root, "widget.json") }, stdout, stderr));
                Assert.Empty(stdout.ToString()); Assert.DoesNotContain("CANARY", stderr.ToString());
            }
            finally { Directory.Delete(root, true); }
        }

        [Theory]
        [InlineData("id", "external-sample", "clock")]
        [InlineData("apiVersion", "1", "0")]
        [InlineData("multiplicity", "PerMonitor", "SingleProcess")]
        [InlineData("placements", "MenuBar", "Taskbar")]
        [InlineData("settings", "string", "unknown")]
        public void InvalidMetadataIsRejectedWithoutAnyAssemblyAccess(string field, string original, string replacement)
        {
            string json = Encoding.UTF8.GetString(SampleMetadata());
            // Version is numeric; other mutations replace exact synthetic tokens.
            json = field == "apiVersion" ? json.Replace("\"apiVersion\": 1", "\"apiVersion\": 0") : json.Replace(original, replacement);
            Assert.ThrowsAny<Exception>(() => ExternalWidgetMetadata.Parse(Encoding.UTF8.GetBytes(json)));
        }

        [Fact]
        public void MetadataBoundsDuplicateFieldsAndAllSettingTypesUseOneDataContract()
        {
            var metadata = ExternalWidgetMetadata.Parse(SampleMetadata()); Assert.Equal(1, metadata.ApiVersion); Assert.Equal(3, metadata.Settings.Count);
            string json = Encoding.UTF8.GetString(SampleMetadata());
            Assert.ThrowsAny<Exception>(() => ExternalWidgetMetadata.Parse(Encoding.UTF8.GetBytes(json.Replace("\"id\":", "\"id\":\"external-duplicate\",\"id\":"))));
            Assert.ThrowsAny<Exception>(() => ExternalWidgetMetadata.Parse(new byte[65537]));
            Assert.ThrowsAny<Exception>(() => ExternalWidgetMetadata.Parse(Encoding.UTF8.GetBytes(json.Replace("\"format\"", "\"label\""))));
            string boolean = json.Replace("\"offset-minutes\": { \"type\": \"int\", \"default\": 60 }", "\"flag\": { \"type\": \"bool\", \"default\": true }");
            Assert.Equal(true, ExternalWidgetMetadata.Parse(Encoding.UTF8.GetBytes(boolean)).Settings["flag"].Default);
            Assert.ThrowsAny<Exception>(() => ExternalWidgetMetadata.Parse(Encoding.UTF8.GetBytes(json.Replace("\"external-sample\"", "null"))));
            Assert.ThrowsAny<Exception>(() => ExternalWidgetMetadata.Parse(Encoding.UTF8.GetBytes("null")));
        }

        [Theory]
        [InlineData("C:\\Private\\Docs\\Budget-private-2026.xlsx")]
        [InlineData("file:///private/tab-CANARY")]
        [InlineData("https://private.example/canary")]
        [InlineData("private\u202eexe")]
        public void MetadataDefaultsCannotEchoPrivatePathsOrSpoofingText(string unsafeText)
        {
            string json = Encoding.UTF8.GetString(SampleMetadata()).Replace("\"Sample clock\"", JsonSerializer.Serialize(unsafeText));
            Assert.ThrowsAny<Exception>(() => ExternalWidgetMetadata.Parse(Encoding.UTF8.GetBytes(json)));
        }

        [Theory]
        [InlineData("CON")]
        [InlineData("widget.json:private")]
        [InlineData("widget.json.")]
        [InlineData("widget.json::$DATA")]
        public void MetadataCliRefusesDevicesStreamsAndNoncanonicalLeavesBeforeOpening(string leaf)
        {
            using var stdout = new StringWriter(); using var stderr = new StringWriter();
            string path = Path.Combine(Path.GetTempPath(), leaf);
            Assert.Equal(3, DesktopOfflineCli.Run(new[] { "widgets", "list", "--metadata", path }, stdout, stderr));
            Assert.Empty(stdout.ToString()); Assert.DoesNotContain(path, stderr.ToString());
        }

        [Fact]
        public Task PublicSampleReconfiguresDisablesAndRemovesTwiceWithStoppedTimerTicks() => MenuSourcesTests.OnSta(async () =>
        {
            string sampleRoot = Path.Combine(AppContext.BaseDirectory, "sdk-sample");
            using var registry = TrustedWidgetDiscovery.Discover(true, false, new[] { sampleRoot });
            var registration = Assert.Single(registry.Registrations); Type type = registration.Create.Method.DeclaringType;
            int Count(string name) => (int)type.GetProperty(name).GetValue(null);
            using var host = new WidgetHostService(registry.Registrations); var target = new Host();
            for (int cycle = 0; cycle < 2; cycle++)
            {
                Assert.True(Apply(registry, "schema=1\n[widget.external-sample]\nlabel='Local'\noffset-minutes=-300\nformat='HH:mm'"));
                Assert.Empty(host.ReconcileWidgets(target, new[] { registry.Placement("external-sample") }));
                var view = Assert.IsType<TextBlock>(Assert.Single(host.Views("bar"))); Assert.StartsWith("Local ", view.Text);
                Assert.Equal(1, Count("ActiveInstances")); Assert.Equal(1, Count("ActiveTimers"));
                int before = Count("Ticks"); await Task.Delay(600); Assert.True(Count("Ticks") > before);
                Assert.True(Apply(registry, "schema=1\n[widget.external-sample]\nlabel='Changed'\nformat='HH:mm:ss'"));
                Assert.Empty(host.ReconcileWidgets(target, new[] { registry.Placement("external-sample") }));
                Assert.Same(view, Assert.Single(host.Views("bar"))); Assert.StartsWith("Changed ", view.Text);
                Assert.True(Apply(registry, "schema=1\n[widget.external-sample]\nenabled=false"));
                Assert.Null(registry.Placement("external-sample")); Assert.Empty(host.ReconcileWidgets(target, Array.Empty<WidgetPlacement>()));
                await Stopped();
                Assert.True(Apply(registry, "schema=1")); Assert.Empty(host.ReconcileWidgets(target, new[] { registry.Placement("external-sample") }));
                Assert.NotSame(view, Assert.Single(host.Views("bar")));
                host.Unmount("bar"); host.Unmount("bar"); await Stopped();
            }
            Assert.True(Apply(registry, "schema=1\n[widget.external-sample]\nformat='unsupported'"));
            Assert.Single(host.ReconcileWidgets(target, new[] { registry.Placement("external-sample") }));
            Assert.Empty(host.Views("bar")); await Stopped();
            async Task Stopped() { Assert.Equal(0, Count("ActiveInstances")); Assert.Equal(0, Count("ActiveTimers")); int ticks = Count("Ticks"); await Task.Delay(600); Assert.Equal(ticks, Count("Ticks")); }
        });

        [Fact]
        public void MetadataCliCannotFollowARedirectedAncestor()
        {
            string root = Path.Combine(Path.GetTempPath(), "widget-redirect-" + Guid.NewGuid().ToString("N"));
            string real = Path.Combine(root, "real"), link = Path.Combine(root, "redirect"); Directory.CreateDirectory(real);
            try
            {
                File.WriteAllBytes(Path.Combine(real, "widget.json"), SampleMetadata());
                using var process = Process.Start(new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true, ArgumentList = { "/d", "/c", "mklink", "/J", link, real } });
                Assert.True(process.WaitForExit(10000)); Assert.Equal(0, process.ExitCode);
                using var stdout = new StringWriter(); using var stderr = new StringWriter();
                Assert.NotEqual(0, DesktopOfflineCli.Run(new[] { "widgets", "list", "--metadata", Path.Combine(link, "widget.json") }, stdout, stderr));
                Assert.Empty(stdout.ToString()); Assert.DoesNotContain(real, stderr.ToString());
            }
            finally { if (Directory.Exists(link)) Directory.Delete(link); Directory.Delete(root, true); }
        }

        private static bool Apply(ExternalWidgetRegistry registry, string text) => TrustedWidgetSettings.Apply(registry, DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes(text)));
        private static byte[] SampleMetadata() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "sdk-sample", "widget.json"));
        private sealed class Definition : IExternalWidget
        {
            public WidgetDescriptor Descriptor => new("external-test", new[] { WidgetLocation.MenuBar }, WidgetMultiplicity.PerMonitor,
                new Dictionary<string, WidgetSetting> { ["text"] = new(typeof(string), "default"), ["number"] = new(typeof(int), 0), ["flag"] = new(typeof(bool), false) });
            public WidgetInstance Create(WidgetContext context) => throw new Exception("configuration cannot execute factory");
        }
        private sealed class Host : IWidgetHost
        {
            public string BarId => "bar"; public string MonitorId => "synthetic"; public WidgetLocation Location => WidgetLocation.MenuBar;
            public bool HasService(Type type) => false; public bool CanAttach(object view) => true;
            public void Attach(object view) { } public void Detach(object view) { }
        }
    }
}
