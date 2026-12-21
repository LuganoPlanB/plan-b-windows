// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Taskbar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Xunit;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;

namespace CairoDesktop.Tests
{
    [CollectionDefinition("Bar layout runtime", DisableParallelization = true)]
    public sealed class BarLayoutRuntimeCollection { }

    [Collection("Bar layout runtime")]
    public class HorizontalBarTests
    {
        private static BarLayoutDocument CompileLayout(string text, Settings preferences = null)
        {
            using var owner = new SettingsConfiguration(preferences ?? new Settings(), null, _ => { });
            var candidate = DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult>
            { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=1\n" + text)) }, owner);
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString()); return candidate.Bars;
        }
        [Fact]
        public void DormantOriginalsReappearAndReprojectOnlyInheritedPreferences()
        {
            var document = CompileLayout("[menubar]\nleft=['programs']\nsize=40", new Settings { EnableTaskbar = false });
            Assert.DoesNotContain(document.Bars, b => b.Id == "taskbar"); Assert.Equal(2, document.Originals.Count);
            var preferences = new Settings { EnableTaskbar = true, TaskbarButtonHeight = 34, TaskbarIconSize = IconSize.Large,
                EnableTaskbarMultiMon = false, MenuBarEdge = AppBarEdge.Bottom, TaskbarEdge = AppBarEdge.Top, TaskbarMode = 2 };
            var projected = BarLayoutPolicy.Project(document, FeatureSettings.Capture(preferences));
            var task = projected.Bars.Single(b => b.Id == "taskbar"); var menu = projected.Bars.Single(b => b.Id == "menubar");
            Assert.Equal(50, task.Size); Assert.True(task.AutoHide); Assert.Equal("primary", task.Monitor); Assert.Equal(AppBarEdge.Top, task.Position);
            Assert.Equal(40, menu.Size); Assert.Equal(AppBarEdge.Bottom, menu.Position); Assert.Equal(new[] { "programs" }, menu.Left);
            preferences.EnableMenuBar = false;
            Assert.Single(BarLayoutPolicy.Project(document, FeatureSettings.Capture(preferences)).Bars);
            preferences.EnableTaskbar = false;
            Assert.Empty(BarLayoutPolicy.Project(document, FeatureSettings.Capture(preferences)).Bars);
            Assert.Null(BarLayoutPolicy.Project(null, FeatureSettings.Capture(preferences)));
        }
        [Fact]
        public void AuthoredFieldsAndExplicitReplacementsSurvivePreferenceProjection()
        {
            var original = CompileLayout("[menubar]\nposition='bottom'\nautohide=true\nmonitor='screen-x'\nsize=40", new Settings { EnableTaskbar = false });
            var preferences = new Settings { EnableTaskbar = false, EnableMenuBarAutoHide = false, MenuBarEdge = AppBarEdge.Top };
            var menu = BarLayoutPolicy.Project(original, FeatureSettings.Capture(preferences)).Bars.Single();
            Assert.Equal(AppBarEdge.Bottom, menu.Position); Assert.True(menu.AutoHide); Assert.Equal("screen-x", menu.Monitor); Assert.Equal(40, menu.Size);
            var custom = CompileLayout("[[bar]]\nid='unified'\nreplaces=['menubar','taskbar']\ncenter=['windows']");
            preferences.EnableTaskbar = true; preferences.TaskbarIconSize = IconSize.Large; preferences.TaskbarButtonHeight = 45;
            var projected = BarLayoutPolicy.Project(custom, FeatureSettings.Capture(preferences));
            Assert.Equal("unified", Assert.Single(projected.Bars).Id); Assert.Equal(61, projected.Bars[0].Size);
            var fixedSize = CompileLayout("[[bar]]\nid='unified'\nreplaces=['menubar','taskbar']\nsize=40\ncenter=['windows']");
            projected = BarLayoutPolicy.Project(fixedSize, FeatureSettings.Capture(preferences));
            var invalid = BarLayoutPolicy.Plan(projected, new[] { new BarScreen("screen", true, 1366, 768) });
            Assert.Equal("widget-minimum-size", invalid.Diagnostic.Code); Assert.Equal("bar.size", invalid.Diagnostic.Key);
        }
        [Fact]
        public void ExplorerFallbackRequiresAnExplicitPlatformCapability()
        {
            var document = CompileLayout("menubar.left=['programs']", new Settings { EnableTaskbar = false });
            var screens = new[] { new BarScreen("screen", true, 1366, 768) };
            Assert.Equal("no-task-access", BarLayoutPolicy.Plan(document, screens).Diagnostic.Code);
            Assert.True(BarLayoutPolicy.Plan(document, screens, explorerTaskAccess: true).Success);
            var defaults = CompileLayout("") with { Originals = null, Replaced = null };
            var preferences = new Settings { TaskbarMode = 1 };
            var projected = BarLayoutPolicy.Project(defaults, FeatureSettings.Capture(preferences));
            Assert.False(projected.Bars.Single(b => b.Id == "taskbar").Reserve);
        }
        [Fact]
        public void PrestageValidationUsesTheProposedIconSizeAndLayoutTogether()
        {
            var previous = BarConfigurationState.Current;
            using var owner = new SettingsConfiguration(new Settings { TaskbarIconSize = IconSize.Large }, null, _ => { });
            FeatureSettings observed = null;
            using var binding = BarConfigurationState.BindProjected((document, proposed) =>
            {
                observed = proposed;
                return BarLayoutPolicy.Plan(BarLayoutPolicy.Project(document, proposed ?? owner.Snapshot), new[] { new BarScreen("screen", true, 1366, 768) }).Diagnostic;
            }, _ => { }, () => new Boundary());
            try
            {
                const string text = "schema=1\ntaskbar.icon_size=16\n[[bar]]\nid='unified'\nreplaces=['menubar','taskbar']\nsize=32\ncenter=['windows']";
                var candidate = DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult>
                { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes(text)) }, owner);
                Assert.True(candidate.Success); Assert.Null(candidate.BindingDiagnostic);
                Assert.Equal(IconSize.Small, observed.Tasks.IconSize); Assert.Equal(IconSize.Large, owner.Effective.TaskbarIconSize);
                Assert.True(candidate.Apply(owner).Applied); Assert.Equal(IconSize.Small, owner.Effective.TaskbarIconSize);
            }
            finally { BarConfigurationState.Stage(previous); }
        }
        [Fact]
        public void RegionsBalanceCenterBetweenEdgesAndNeverOverlap()
        {
            var items = new[] { new RegionMeasure("left", 0, 50), new RegionMeasure("center", 1, 60), new RegionMeasure("right", 2, 70) };
            var allocations = HorizontalRegionLayout.Allocate(items, 300);
            Assert.Equal(new RegionAllocation("left", 0, 50, false), allocations[0]);
            Assert.Equal(new RegionAllocation("center", 110, 60, false), allocations[1]);
            Assert.Equal(new RegionAllocation("right", 230, 70, false), allocations[2]);
        }
        [Fact]
        public void FlexibleRegionsUseOnlyRemainingSpaceAndOverflowRetainsTokens()
        {
            var fit = HorizontalRegionLayout.Allocate(new[] { new RegionMeasure("start", 0, 50), new RegionMeasure("stacks", 1, 600, true), new RegionMeasure("end", 2, 40) }, 300);
            Assert.Equal(210, fit[1].Width); Assert.Equal(50, fit[1].Left); Assert.Equal(260, fit[2].Left);
            var overflow = HorizontalRegionLayout.Allocate(new[] { new RegionMeasure("start", 0, 60), new RegionMeasure("end", 2, 60) }, 100);
            Assert.False(overflow[0].Overflow); Assert.True(overflow[1].Overflow); Assert.Equal("end", overflow[1].Token);
            Assert.All(HorizontalRegionLayout.Allocate(new[] { new RegionMeasure("one", 0, 60) }, 10), a => Assert.True(a.Overflow));
            Assert.Empty(HorizontalRegionLayout.Allocate(Array.Empty<RegionMeasure>(), 0));
        }
        [Theory]
        [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(-1)]
        public void InvalidGeometryNeverProducesAnAllocation(double value)
        {
            Assert.Throws<ArgumentException>(() => HorizontalRegionLayout.Allocate(Array.Empty<RegionMeasure>(), value));
            Assert.Throws<ArgumentException>(() => HorizontalRegionLayout.Allocate(new[] { new RegionMeasure("x", 0, value) }, 100));
            Assert.Throws<ArgumentException>(() => HorizontalRegionLayout.Allocate(new[] { new RegionMeasure("x", 3, 10) }, 100));
            Assert.Throws<ArgumentException>(() => HorizontalRegionLayout.Allocate(new[] { new RegionMeasure("x", 0, 10), new RegionMeasure("x", 1, 10) }, 100));
        }
        [Theory]
        [InlineData(0, false, false, true, true)]
        [InlineData(1, true, false, false, true)]
        [InlineData(1, false, true, true, true)]
        [InlineData(1, true, false, true, false)]
        [InlineData(1, false, false, false, false)]
        [InlineData(2, true, false, true, true)]
        [InlineData(2, false, true, true, true)]
        [InlineData(2, false, false, true, false)]
        public void ConfiguredTaskHostsKeepOrphansReachableWithoutAPrimaryWindowsWidget(int mode, bool fallback, bool same, bool represented, bool expected)
            => Assert.Equal(expected, TaskbarFilter.ShowsConfigured(mode, fallback, same, represented));

        [Fact]
        public void BindingValidationAndDisposalDoNotAcquireViewsOrLeakAConsumer()
        {
            var before = BarConfigurationState.Current;
            int calls = 0;
            try
            {
                var document = new BarLayoutDocument(Array.Empty<BarDefinition>(), true);
                var rejected = new ConfigurationDiagnostic("desktop.toml", 4, 1, "bar.size", "synthetic-rejection");
                using var first = BarConfigurationState.Bind(_ => rejected, _ => calls++, () => new Boundary());
                Assert.Same(rejected, BarConfigurationState.Validate(document));
                using var second = BarConfigurationState.Bind(_ => null, _ => calls += 10, () => new Boundary());
                Assert.True(BarConfigurationState.BindingReady); Assert.Null(BarConfigurationState.Validate(document)); Assert.Equal(0, calls);
                first.Dispose(); second.Dispose();
                Assert.False(BarConfigurationState.BindingReady);
                Assert.Equal("bar-layout-consumer-unavailable", BarConfigurationState.Validate(document).Code);
                Assert.Throws<ArgumentNullException>(() => BarConfigurationState.Bind(null, _ => { }, () => null));
                Assert.Throws<ArgumentNullException>(() => BarConfigurationState.Bind(_ => null, null, () => null));
                Assert.Throws<ArgumentNullException>(() => BarConfigurationState.Bind(_ => null, _ => { }, null));
            }
            finally { BarConfigurationState.Stage(before); }
        }
        [Theory]
        [InlineData(false)] [InlineData(true)]
        public void SettingsAndLayoutPublishAndCompensateWithinOneBoundary(bool fail)
        {
            var previous = BarConfigurationState.Current;
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            var trace = new List<string>(); var boundary = new Boundary(trace);
            BarLayoutDocument observed = previous;
            using var binding = BarConfigurationState.Bind(_ => null, document =>
            {
                observed = document; trace.Add(BarConfigurationState.IsRestoring ? "restore" : "apply");
                Assert.True(BarConfigurationState.IsTransitioning);
                if (fail && !BarConfigurationState.IsRestoring) throw new InvalidOperationException("synthetic-participant");
            }, () => boundary);
            try
            {
                const string text = "schema=1\ntaskbar.labels=false\n[[bar]]\nid='unified'\nreplaces=['menubar','taskbar']\nleft=['programs']\ncenter=['windows']";
                var candidate = DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult> { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes(text)) }, owner);
                Assert.True(candidate.Success); Assert.Null(candidate.BindingDiagnostic);
                Assert.Equal(!fail, candidate.Apply(owner).Applied);
                Assert.Equal(fail, owner.Effective.ShowTaskbarLabels);
                Assert.Same(fail ? previous : candidate.Bars, observed);
                Assert.Equal(fail ? new[] { "apply", "restore", "dispose-rollback" } : new[] { "apply", "commit", "dispose-commit" }, trace);
                Assert.False(BarConfigurationState.IsTransitioning); Assert.False(BarConfigurationState.IsRestoring);
            }
            finally { BarConfigurationState.Stage(previous); }
        }

        [Fact]
        public Task RegionReorderPreservesRealViewsBindingsAndUnrelatedFocus() => MenuSourcesTests.OnSta(async () =>
        {
            using var surface = new HorizontalRegionHost { Width = 400, Height = 40 };
            surface.Configure(new[] { "programs", "places" }, Array.Empty<string>(), Array.Empty<string>());
            var first = new Button { Content = "Programs", Width = 80 };
            var second = new Button { Content = "Places", Width = 80, IsEnabled = false };
            second.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(Button.Visibility)) { Source = first });
            surface.Attach("first", "programs", first); surface.Attach("second", "places", second);
            var outside = new TextBox { Text = "Owned focus fixture" };
            var panel = new StackPanel(); panel.Children.Add(outside); panel.Children.Add(surface);
            var window = new Window { Width = 500, Height = 150, Content = panel, ShowInTaskbar = false };
            try
            {
                window.Show(); await Task.Delay(20); window.Activate(); outside.Focus();
                surface.Configure(new[] { "places" }, Array.Empty<string>(), new[] { "programs" }); surface.UpdateLayout();
                Assert.Same(outside, Keyboard.FocusedElement); Assert.False(second.IsEnabled);
                Assert.True(BindingOperations.IsDataBound(second, UIElement.VisibilityProperty));
                first.Visibility = Visibility.Collapsed; surface.Refresh();
                Assert.Equal(Visibility.Collapsed, second.Visibility); Assert.Equal(Visibility.Collapsed, first.Visibility);
                first.Visibility = Visibility.Visible; surface.Refresh(); Assert.Equal(Visibility.Visible, second.Visibility);
                Assert.True(first.IsDescendantOf(surface));
            }
            finally { window.Close(); }
        });
        [Theory]
        [InlineData(false)] [InlineData(true)]
        public void UnboundPreferenceTransitionsKeepLegacyListenersActiveIncludingCompensation(bool fail)
        {
            Assert.False(BarConfigurationState.BindingReady);
            var settings = new Settings { EnableTaskbar = true };
            using var owner = new SettingsConfiguration(settings, null, _ => { });
            owner.Transition = new();
            var observed = new List<bool>(); bool suppressed = false;
            settings.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(Settings.EnableTaskbar)) return;
                suppressed |= BarConfigurationState.IsTransitioning;
                observed.Add(settings.EnableTaskbar);
                if (fail && !settings.EnableTaskbar) throw new InvalidOperationException("synthetic-legacy-participant");
            };
            settings.EnableTaskbar = false;
            Assert.False(suppressed);
            Assert.Equal(fail ? new[] { false, true } : new[] { false }, observed);
            Assert.Equal(fail ? SettingsChangeStatus.Failed : SettingsChangeStatus.Applied, owner.LastEdit.Status);
            Assert.Equal(fail, settings.EnableTaskbar);
            Assert.False(BarConfigurationState.IsTransitioning);
            owner.Transition = null;
        }
        private sealed class Boundary(List<string> trace = null) : ISettingsTransitionBoundary
        {
            private bool committed;
            public void Commit() { committed = true; trace?.Add("commit"); }
            public void Dispose() => trace?.Add(committed ? "dispose-commit" : "dispose-rollback");
        }
    }
}
