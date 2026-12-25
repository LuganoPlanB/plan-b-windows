// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PlanBDesktop.Common;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using PlanBDesktop.Taskbar;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class BarLayoutTests
    {
        private static DesktopConfigurationCandidate Compile(string text)
        {
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            return DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult>
            { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=1\n" + text)) }, owner);
        }
        private const string Unified = "[[bar]]\nid='unified'\nreplaces=['menubar','taskbar']\nleft=['plan-b','programs','quicklaunch']\ncenter=['windows','stacks']\nright=['tray','clock','task-list']\n";
        private static readonly BarScreen[] Primary = { new("display-a", true, 1366, 768) };

        [Fact]
        public void RetainedFaultFixtureReachesNativePreparationInsteadOfDuplicateWidgetRejection()
        {
            var candidate = Compile("[[bar]]\nid='integrated'\nreplaces=['menubar','taskbar']\nsize=48\nleft=['programs','quicklaunch']\ncenter=['windows']\nright=['clock','task-list']\n[[bar]]\nid='failing'\nleft=['places']\n");
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString());
            var plan = BarLayoutPolicy.Plan(candidate.Bars, Primary);
            Assert.True(plan.Success, plan.Diagnostic?.ToString());
            Assert.Equal(2, plan.Bars.Count);
            Assert.Equal(new[] { "places" }, plan.Bars.Single(bar => bar.Id == "failing").Start);
        }

        [Fact]
        public void RetiredOverlayWidgetIsRejectedAtItsSourceKey()
        {
            var candidate = Compile("taskbar.left=['show-desktop']");
            Assert.False(candidate.Success);
            Assert.Equal("unknown-widget-or-replacement", candidate.Diagnostic.Code);
            Assert.Equal("desktop.toml", candidate.Diagnostic.File);
            Assert.Equal(2, candidate.Diagnostic.Line);
            Assert.Equal("taskbar.left", candidate.Diagnostic.Key);
        }

        [Fact]
        public void ShippedDefaultGoldenKeepsTwoOriginalBarsAndOrder()
        {
            var candidate = Compile("");
            Assert.True(candidate.Success);
            Assert.False(candidate.Bars.Explicit);
            var menu = Assert.Single(candidate.Bars.Bars, b => b.Id == "menubar");
            var tasks = Assert.Single(candidate.Bars.Bars, b => b.Id == "taskbar");
            Assert.Equal(AppBarEdge.Top, menu.Position);
            Assert.Equal(23, menu.Size);
            Assert.Equal(new[] { "plan-b", "programs", "places" }, menu.Left);
            Assert.Equal(new[] { "stacks" }, menu.Center);
            Assert.Equal(new[] { "tray", "volume", "action-center", "clock", "search", "compatibility" }, menu.Right);
            Assert.Equal(AppBarEdge.Bottom, tasks.Position);
            Assert.Equal(new[] { "quicklaunch" }, tasks.Left);
            Assert.Equal(new[] { "windows" }, tasks.Center);
            Assert.Equal(new[] { "task-list" }, tasks.Right);
            Assert.Null(candidate.BindingDiagnostic);
        }

        [Theory]
        [InlineData("menubar.left=['programs','plan-b']\nmenubar.center=[]\nmenubar.right=['clock']")]
        [InlineData("[menubar]\nleft=['programs','plan-b']\ncenter=[]\nright=['clock']")]
        [InlineData("menubar={left=['programs','plan-b'],center=[],right=['clock']}")]
        public void AllSupportedTomlFormsProduceTheSameFrozenRegions(string text)
        {
            var result = Compile(text);
            Assert.True(result.Success, result.Diagnostic?.ToString());
            var menu = result.Bars.Bars[0];
            Assert.Equal(new[] { "programs", "plan-b" }, menu.Left);
            Assert.Empty(menu.Center);
            Assert.Equal(new[] { "clock" }, menu.Right);
            Assert.Throws<NotSupportedException>(() => ((IList<string>)menu.Left)[0] = "places");
            Assert.Throws<NotSupportedException>(() => ((IList<BarDefinition>)result.Bars.Bars).Clear());
        }

        [Fact]
        public void UnifiedProfileReplacesExplicitlyAndSupportsRtlOverflowAndFlexibleStacks()
        {
            var candidate = Compile(Unified);
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString());
            Assert.Equal("unified", Assert.Single(candidate.Bars.Bars).Id);
            var plan = BarLayoutPolicy.Plan(candidate.Bars, new[] { new BarScreen("display-a", true, 64, 768) }, true);
            Assert.True(plan.Success);
            var bar = Assert.Single(plan.Bars);
            Assert.Equal(new[] { "task-list", "clock", "tray" }, bar.Start);
            Assert.Equal(new[] { "stacks", "windows" }, bar.Center);
            Assert.Equal(new[] { "quicklaunch", "programs", "plan-b" }, bar.End);
            Assert.True(bar.Overflow);
            Assert.True(bar.FlexibleStacks);
            Assert.True(bar.Reserve);
            Assert.Equal(0, bar.Offset);
        }

        [Fact]
        public void AdditionalBarsStackDeterministicallyAndAbsentMonitorFallsBackToPrimary()
        {
            var candidate = Compile("menubar.right=['tray','clock']\n[[bar]]\nid='extra'\nmonitor='absent-screen'\nsize=40\nleft=['search']");
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString());
            var plan = BarLayoutPolicy.Plan(candidate.Bars, Primary);
            Assert.True(plan.Success);
            var extra = Assert.Single(plan.Bars, p => p.Id == "extra");
            Assert.Equal("display-a", extra.Monitor);
            Assert.Equal(23, extra.Offset);
        }

        [Fact]
        public void PerScreenOverrideSelectsExactMonitorAndKeepsOtherScreensIndependent()
        {
            var candidate = Compile(Unified + "monitor='all'\n[[bar.screen]]\nmonitor='display-b'\nposition='bottom'\nsize=48\nautohide=true\nleft=['places']\ncenter=['task-list']\nright=[]");
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString());
            var plan = BarLayoutPolicy.Plan(candidate.Bars, new[] { Primary[0], new BarScreen("display-b", false, 1920, 1080) });
            Assert.True(plan.Success);
            Assert.Equal(2, plan.Bars.Count);
            Assert.Equal(AppBarEdge.Top, plan.Bars[0].Position);
            Assert.Equal(AppBarEdge.Bottom, plan.Bars[1].Position);
            Assert.Equal(48, plan.Bars[1].Size);
            Assert.True(plan.Bars[1].AutoHide);
            Assert.False(plan.Bars[1].Reserve);
            Assert.Equal(new[] { "places" }, plan.Bars[1].Start);
        }

        [Theory]
        [InlineData("menubar.left=1")]
        [InlineData("menubar.size=22")]
        [InlineData("taskbar.size=129")]
        [InlineData("menubar.size=32.0")]
        [InlineData("taskbar.monitor=false")]
        [InlineData("menubar.monitor='' ")]
        [InlineData("menubar.left=['Budget-private-2026.xlsx']")]
        [InlineData("menubar.left=['tray','tray']")]
        [InlineData("menubar.left=['tray']\nmenubar.right=['tray']")]
        [InlineData("menubar.left=['windows']")]
        [InlineData("taskbar.left=['programs']")]
        [InlineData("taskbar.center=[]\ntaskbar.right=[]")]
        [InlineData("[bar]\nid='extra'")]
        [InlineData("[[bar]]\nid='taskbar'")]
        [InlineData("[[bar]]\nid='Bad_ID'")]
        [InlineData("[[bar]]\nleft=[]")]
        [InlineData("[[bar]]\nid='extra'\nunknown=true")]
        [InlineData("[[bar]]\nid='extra'\nreplaces=['missing']")]
        [InlineData("[[bar]]\nid='extra'\nreplaces=['taskbar','taskbar']")]
        [InlineData("[[bar]]\nid='extra'\nleft=['tray']")]
        [InlineData("[[bar]]\nid='extra'\nautohide=true")]
        [InlineData("[[bar]]\nid='extra'\n[[bar]]\nid='extra'")]
        [InlineData("[[bar]]\nid='one'\nreplaces=['menubar']\n[[bar]]\nid='two'\nreplaces=['menubar']")]
        [InlineData("[[menubar.screen]]\nmonitor='all'")]
        [InlineData("[[menubar.screen]]\nsize=32")]
        [InlineData("[menubar.screen]\nmonitor='display-a'")]
        [InlineData("[[menubar.screen]]\nmonitor='display-a'\n[[menubar.screen]]\nmonitor='display-a'")]
        public void InvalidLayoutsRejectWholeCandidateWithoutPrivateValues(string text)
        {
            var candidate = Compile(text);
            Assert.False(candidate.Success);
            Assert.Null(candidate.Bars);
            Assert.Null(candidate.Overrides);
            Assert.Null(candidate.Snapshot);
            Assert.Equal("desktop.toml", candidate.Diagnostic.File);
            Assert.True(candidate.Diagnostic.Line >= 1);
            Assert.True(candidate.Diagnostic.Column >= 1);
            Assert.DoesNotContain("Budget-private", candidate.Diagnostic.ToString());
        }

        [Fact]
        public void RuntimeTopologyRejectsImpossibleDimensionsAndOverrideConflictsBeforeAnyPlan()
        {
            var document = Compile(Unified + "[[bar.screen]]\nmonitor='display-a'\nsize=128").Bars;
            Assert.Equal("no-usable-work-area", BarLayoutPolicy.Plan(document, new[] { new BarScreen("display-a", true, 64, 96) }).Diagnostic.Code);
            Assert.Equal("impossible-bar-size", BarLayoutPolicy.Plan(document, new[] { new BarScreen("display-a", true, 64, 200) }).Diagnostic.Code);
            var duplicate = Compile("[[menubar.screen]]\nmonitor='display-a'\nleft=['task-list']");
            Assert.False(duplicate.Success);
            var collision = Compile("[[menubar.screen]]\nmonitor='display-a'\nposition='bottom'\nautohide=true");
            Assert.True(collision.Success);
            Assert.Equal("autohide-edge-conflict", BarLayoutPolicy.Plan(collision.Bars, Primary).Diagnostic.Code);
            Assert.Equal("menubar.screen.autohide", BarLayoutPolicy.Plan(collision.Bars, Primary).Diagnostic.Key);
            Assert.Equal(5, BarLayoutPolicy.Plan(collision.Bars, Primary).Diagnostic.Line);
            var tray = Compile("menubar.monitor='primary'\n[[bar]]\nid='extra'\nmonitor='display-b'\nleft=['tray']");
            Assert.True(tray.Success); // valid on a present distinct monitor
            Assert.Equal("duplicate-widget-on-screen", BarLayoutPolicy.Plan(tray.Bars, Primary).Diagnostic.Code);
        }

        [Theory]
        [InlineData(16)]
        [InlineData(24)]
        [InlineData(32)]
        public void DefaultTaskHeightUsesExistingIconPadding(int size)
        {
            var candidate = Compile("taskbar.icon_size=" + size);
            Assert.True(candidate.Success);
            Assert.Equal(candidate.Snapshot.Tasks.ButtonHeight + TaskbarLayout.IconPadding(candidate.Snapshot.Tasks.IconSize),
                candidate.Bars.Bars.Single(b => b.Id == "taskbar").Size);
            Assert.False(Compile("taskbar.icon_size=" + size + "\ntaskbar.size=23").Success);
            Assert.True(Compile(Unified).Bars.Bars[0].Size >= 37);
            Assert.Equal("widget-minimum-size", Compile(Unified + "size=32").Diagnostic.Code);
        }

        [Fact]
        public void DistinctMonitorProfilesAreNotValidatedAgainstAnInventedViewport()
        {
            var candidate = Compile("menubar.monitor='primary'\n[[bar]]\nid='extra'\nmonitor='display-b'\nleft=['tray']\nsize=128");
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString());
            var plan = BarLayoutPolicy.Plan(candidate.Bars, new[] { Primary[0], new BarScreen("display-b", false, 3840, 2160) });
            Assert.True(plan.Success, plan.Diagnostic?.ToString());
            Assert.Equal(3, plan.Bars.Count);
        }

        [Fact]
        public void ReplacedAndDisabledBuiltinsStillValidateAllDeclaredFields()
        {
            Assert.False(Compile("menubar.size=999\n" + Unified).Success);
            Assert.False(Compile("menubar.left=['missing']\n" + Unified).Success);
            using var owner = new SettingsConfiguration(new Settings { EnableMenuBar = false }, null, _ => { });
            var result = DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult>
            { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=1\nmenubar.size=999")) }, owner);
            Assert.False(result.Success);
            Assert.Equal("menubar.size", result.Diagnostic.Key);
            Assert.Equal(2, result.Diagnostic.Line);
        }

        [Fact]
        public void OverrideAndRuntimeErrorsLocateTheirActualKeys()
        {
            var invalid = Compile(Unified + "[[bar.screen]]\nmonitor='display-a'\nsize=999");
            Assert.Equal("bar.screen.size", invalid.Diagnostic.Key);
            Assert.Equal(10, invalid.Diagnostic.Line);
            var candidate = Compile(Unified + "[[bar.screen]]\nmonitor='display-a'\nsize=128");
            var error = BarLayoutPolicy.Plan(candidate.Bars, new[] { new BarScreen("display-a", true, 64, 96) }).Diagnostic;
            Assert.Equal("bar.screen.size", error.Key);
            Assert.Equal(10, error.Line);
            var tray = Compile("menubar.left=['tray']").Diagnostic;
            Assert.Equal("menubar.left", tray.Key);
            Assert.Equal(2, tray.Line);
            var windows = Compile("[[bar]]\nid='extra'\nleft=['windows']").Diagnostic;
            Assert.Equal("bar.left", windows.Key);
            Assert.Equal(4, windows.Line);
            var noTasks = Compile(Unified + "[[bar.screen]]\nmonitor='display-a'\ncenter=[]\nright=[]");
            Assert.True(noTasks.Success);
            var noTasksError = BarLayoutPolicy.Plan(noTasks.Bars, Primary).Diagnostic;
            Assert.Equal("no-task-access", noTasksError.Code);
            Assert.Equal("bar.screen.center", noTasksError.Key);
            Assert.Equal(10, noTasksError.Line);
            var screens = new[] { Primary[0], new BarScreen("display-b", false, 1920, 1080) };
            var targeted = BarLayoutPolicy.Plan(Compile("taskbar.monitor='display-b'").Bars, screens).Diagnostic;
            Assert.Equal("no-task-access", targeted.Code);
            Assert.Equal("taskbar.monitor", targeted.Key);
            Assert.Equal(2, targeted.Line);
            var unifiedAway = BarLayoutPolicy.Plan(Compile(Unified + "monitor='display-b'").Bars, screens).Diagnostic;
            Assert.Equal("bar.monitor", unifiedAway.Key);
            Assert.Equal(8, unifiedAway.Line);
        }

        [Fact]
        public void BuiltinScreenOverridesRetainDefaultsAndLimitsAreBounded()
        {
            var candidate = Compile("[[menubar.screen]]\nmonitor='display-a'\nsize=40\nright=['clock']");
            Assert.True(candidate.Success);
            var plan = BarLayoutPolicy.Plan(candidate.Bars, Primary);
            Assert.True(plan.Success);
            var bar = plan.Bars.Single(p => p.Id == "menubar");
            Assert.Equal(40, bar.Size);
            Assert.Equal(new[] { "clock" }, bar.End);
            Assert.Equal(new[] { "plan-b", "programs", "places" }, bar.Start);
            Assert.False(BarLayoutPolicy.Plan(candidate.Bars, Enumerable.Range(0, 33).Select(i => new BarScreen("s" + i, i == 0, 100, 100)).ToArray()).Success);
            string many = string.Join("\n", Enumerable.Range(0, 17).Select(i => "[[bar]]\nid='extra-" + i + "'\nmonitor='display-" + i + "'\nleft=['clock']"));
            Assert.Equal("bar-count-limit", Compile(many).Diagnostic.Code);
        }

        [Theory]
        [InlineData(0, 768)]
        [InlineData(double.NaN, 768)]
        [InlineData(1366, double.PositiveInfinity)]
        public void InvalidScreenMetricsFailClosed(double width, double height)
        {
            var document = Compile(Unified).Bars;
            Assert.False(BarLayoutPolicy.Plan(document, new[] { new BarScreen("display-a", true, width, height) }).Success);
            Assert.False(BarLayoutPolicy.Plan(document, Array.Empty<BarScreen>()).Success);
            Assert.False(BarLayoutPolicy.Plan(document, new[] { new BarScreen("x", false, 100, 100) }).Success);
            Assert.False(BarLayoutPolicy.Plan(document, new[] { Primary[0], Primary[0] }).Success);
        }

        [Fact]
        public void ExplicitLayoutNeverPartiallyAppliesAndDeferredStartupRetainsLocatedDiagnostic()
        {
            var candidate = Compile(Unified + "size=64");
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            int events = 0;
            owner.Effective.PropertyChanged += (_, _) => events++;
            Assert.Equal(SettingsChangeStatus.Invalid, candidate.Apply(owner).Status);
            Assert.Equal(0, events);
            owner.PendingStartupCandidate = candidate;
            var error = owner.CompleteStartupCandidate();
            Assert.Equal(candidate.BindingDiagnostic, error);
            Assert.Equal("bar-layout-consumer-unavailable", error.Code);
            Assert.Null(owner.PendingStartupCandidate);
        }

        [Fact]
        public void StartupDefersWholeLayoutUntilRuntimeBindingAndPreservesLegacyDefaultsAndFileBytes()
        {
            string root = Path.Combine(Path.GetTempPath(), "bar-layout-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string path = Path.Combine(root, "desktop.toml");
                string text = "schema=1\ntaskbar.labels=false\n" + Unified;
                File.WriteAllText(path, text);
                var startup = new SettingsStartup(() => new(new Settings(), null, _ => throw new Exception("Unexpected save")), root);
                Assert.True(startup.Value.ShowTaskbarLabels);
                Assert.Same(startup.Value, startup.Published);
                Assert.Null(startup.Diagnostic);
                using var owner = startup.Value.Configuration;
                Assert.NotNull(owner.PendingStartupCandidate);
                Assert.Equal("bar-layout-consumer-unavailable", owner.CompleteStartupCandidate().Code);
                Assert.Equal(text, File.ReadAllText(path));
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
