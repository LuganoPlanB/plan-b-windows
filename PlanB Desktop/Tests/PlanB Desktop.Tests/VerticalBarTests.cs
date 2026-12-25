// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using ManagedShell.AppBar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Bar layout runtime")]
    public class VerticalBarTests
    {
        private const string Launcher = "taskbar.left=[]\ntaskbar.right=[]\n[[bar]]\nid='launcher'\nposition='left'\nsize=64\nleft=['quicklaunch']\nright=['task-list']\n";
        private static DesktopConfigurationCandidate Compile(string text)
        {
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            return DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult>
            { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=1\n" + text)) }, owner);
        }
        [Theory]
        [InlineData("left", AppBarEdge.Left)] [InlineData("right", AppBarEdge.Right)]
        public void LauncherRedistributesRealWidgetsAndPreservesOriginalModesAndTaskAccess(string position, AppBarEdge expected)
        {
            var candidate = Compile(Launcher.Replace("position='left'", $"position='{position}'"));
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString());
            var screens = new[] { new BarScreen("display-a", true, 1366, 768) };
            var plan = BarLayoutPolicy.Plan(candidate.Bars, screens);
            Assert.True(plan.Success, plan.Diagnostic?.ToString()); Assert.Equal(3, plan.Bars.Count);
            Assert.Equal(AppBarEdge.Top, plan.Bars.Single(p => p.Id == "menubar").Position);
            Assert.Equal(AppBarEdge.Bottom, plan.Bars.Single(p => p.Id == "taskbar").Position);
            Assert.Equal(new[] { "windows" }, plan.Bars.Single(p => p.Id == "taskbar").Center);
            var launcher = plan.Bars.Single(p => p.Id == "launcher");
            Assert.Equal(expected, launcher.Position); Assert.Equal(64, launcher.Size); Assert.True(launcher.Reserve); Assert.False(launcher.AutoHide);
            Assert.Equal(new[] { "quicklaunch" }, launcher.Start); Assert.Equal(new[] { "task-list" }, launcher.End);
            Assert.Equal(plan.Bars.SelectMany(p => p.Start.Concat(p.Center).Concat(p.End)).Count(), plan.Bars.SelectMany(p => p.Start.Concat(p.Center).Concat(p.End)).Distinct().Count());
            var rtl = BarLayoutPolicy.Plan(candidate.Bars, screens, true).Bars.Single(p => p.Id == "launcher");
            Assert.Equal(launcher.Start, rtl.Start); Assert.Equal(launcher.End, rtl.End);
        }
        [Theory]
        [InlineData("menubar.position='left'", "invalid-value-or-type", "menubar.position", 2)]
        [InlineData("taskbar.position='right'", "invalid-value-or-type", "taskbar.position", 2)]
        [InlineData("[[bar]]\nid='side'\nposition='left'\nsize=64\nleft=['clock']", "unsupported-vertical-widget", "bar.left", 6)]
        [InlineData("[[bar]]\nid='side'\nposition='right'\nsize=64\nleft=['windows']", "unsupported-vertical-widget", "bar.left", 6)]
        [InlineData("[[bar]]\nid='side'\nposition='left'\nsize=64\nautohide=true\nleft=['quicklaunch']", "unsupported-vertical-autohide", "bar.autohide", 6)]
        [InlineData("[[bar]]\nid='side'\nposition='left'\nsize=23\nleft=['task-list']", "widget-minimum-size", "bar.size", 5)]
        public void IncompatibleSideDefinitionsAreLocatedBeforeRegistration(string text, string code, string key, int line)
        {
            var result = Compile(text); Assert.False(result.Success);
            Assert.Equal(code, result.Diagnostic.Code); Assert.Equal(key, result.Diagnostic.Key); Assert.Equal(line, result.Diagnostic.Line);
        }
        [Theory]
        [InlineData("programs")] [InlineData("plan-b")] [InlineData("places")] [InlineData("stacks")] [InlineData("menu")]
        [InlineData("tray")] [InlineData("volume")] [InlineData("action-center")] [InlineData("clock")] [InlineData("search")] [InlineData("compatibility")]
        public void EveryHorizontalOnlyWidgetIsRejectedOnASide(string widget)
        {
            var result = Compile($"[[bar]]\nid='side'\nposition='left'\nsize=64\nleft=['{widget}']");
            Assert.Equal("unsupported-vertical-widget", result.Diagnostic.Code);
        }
        [Theory]
        [InlineData("menubar.autohide=true")] [InlineData("taskbar.autohide=true")]
        public void CrossAxisAutoHideCannotCoverReservedControls(string setting)
        {
            var result = Compile(setting + "\n" + Launcher);
            Assert.False(result.Success); Assert.Equal("autohide-cross-axis-conflict", result.Diagnostic.Code);
            Assert.Equal(setting.Split('=')[0], result.Diagnostic.Key); Assert.Equal(2, result.Diagnostic.Line);
        }
        [Fact]
        public void ActiveMonitorOverridesAndAbsentMonitorFallbackAreValidatedAgainstActualTopology()
        {
            var candidate = Compile("menubar.monitor='all'\n" + Launcher + "[[menubar.screen]]\nmonitor='display-b'\nautohide=true");
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString());
            var a = new BarScreen("display-a", true, 1366, 768); var b = new BarScreen("display-b", false, 1920, 1080);
            Assert.True(BarLayoutPolicy.Plan(candidate.Bars, new[] { a, b }).Success);
            var both = candidate.Bars with { Bars = candidate.Bars.Bars.Select(bar => bar.Id == "launcher" ? bar with { Monitor = "display-b" } : bar).ToArray() };
            var conflict = BarLayoutPolicy.Plan(both, new[] { a, b });
            Assert.Equal("autohide-cross-axis-conflict", conflict.Diagnostic.Code); Assert.Equal("menubar.screen.autohide", conflict.Diagnostic.Key); Assert.Equal(13, conflict.Diagnostic.Line);
            var overrideCandidate = Compile("taskbar.monitor='all'\ntaskbar.right=[]\n[[bar]]\nid='launcher'\nposition='left'\nsize=64\nleft=['task-list']\n[[bar.screen]]\nmonitor='display-b'\nposition='right'\nleft=['quicklaunch']");
            Assert.True(overrideCandidate.Success, overrideCandidate.Diagnostic?.ToString());
            var all = overrideCandidate.Bars with { Bars = overrideCandidate.Bars.Bars.Select(bar => bar.Id == "launcher" ? bar with { Monitor = "all" } : bar).ToArray() };
            var overridden = BarLayoutPolicy.Plan(all, new[] { a, b });
            Assert.Equal("duplicate-widget-on-screen", overridden.Diagnostic.Code); Assert.Equal("bar.screen.left", overridden.Diagnostic.Key); Assert.Equal(12, overridden.Diagnostic.Line);
            var missing = both with { Bars = both.Bars.Select(bar => bar.Id == "launcher" ? bar with { Monitor = "absent" } : bar).ToArray() };
            Assert.True(BarLayoutPolicy.Plan(missing, new[] { a, b }).Success);
        }
        [Fact]
        public void VerticalOverflowUsesScreenHeightAndAxisBudgetsRemainIndependent()
        {
            var candidate = Compile(Launcher.Replace("left=['quicklaunch']", "left=['quicklaunch','task-list']").Replace("right=['task-list']", "right=[]"));
            Assert.True(candidate.Success);
            var plan = BarLayoutPolicy.Plan(candidate.Bars, new[] { new BarScreen("display-a", true, 1920, 104) });
            Assert.True(plan.Success, plan.Diagnostic?.ToString());
            // Horizontal defaults consume 60 DIP vertically; side width uses a separate budget.
            Assert.False(plan.Bars.Single(p => p.Id == "launcher").Overflow);
            var side = candidate.Bars with { Bars = candidate.Bars.Bars.Where(b => b.Id == "launcher").Select(b => b with { Left = new[] { "quicklaunch", "task-list" }, Right = Array.Empty<string>() }).ToArray() };
            var tiny = BarLayoutPolicy.Plan(side, new[] { new BarScreen("display-a", true, 1920, 63) });
            Assert.True(tiny.Success); Assert.True(Assert.Single(tiny.Bars).Overflow);
            Assert.Equal("no-usable-work-area", BarLayoutPolicy.Plan(side, new[] { new BarScreen("display-a", true, 80, 768) }).Diagnostic.Code);
        }
        [Theory]
        [InlineData("original", "unsupported-original-orientation")]
        [InlineData("autohide", "unsupported-vertical-autohide")]
        [InlineData("widget", "unsupported-vertical-widget")]
        [InlineData("size", "widget-minimum-size")]
        [InlineData("edge", "invalid-value-or-type")]
        public void RuntimeProjectionCannotBypassSideCompatibility(string change, string code)
        {
            var candidate = Compile(Launcher); Assert.True(candidate.Success);
            var definitions = candidate.Bars.Bars.Select(bar => change == "original" && bar.Id == "taskbar" ? bar with { Position = AppBarEdge.Left } :
                bar.Id != "launcher" ? bar : change switch
                {
                    "autohide" => bar with { AutoHide = true }, "widget" => bar with { Left = new[] { "clock" } },
                    "size" => bar with { Size = 23 }, "edge" => bar with { Position = (AppBarEdge)99 }, _ => bar
                }).ToArray();
            var plan = BarLayoutPolicy.Plan(candidate.Bars with { Bars = definitions }, new[] { new BarScreen("display-a", true, 1366, 768) });
            Assert.Equal(code, plan.Diagnostic.Code); Assert.Empty(plan.Bars);
        }
        [Theory]
        [InlineData(AppBarEdge.Left, -1536, -800, 96, 864)]
        [InlineData(AppBarEdge.Right, -96, -800, 96, 864)]
        [InlineData(AppBarEdge.Top, -1536, -800, 1536, 96)]
        [InlineData(AppBarEdge.Bottom, -1536, -32, 1536, 96)]
        public void NativeFramesUsePhysicalPixelsAtNegativeOriginsAndMixedDpi(AppBarEdge edge, double left, double top, double width, double height)
        {
            var physical = BarGeometry.Frame(new(-1536, -800, 1536, 864), edge, 64, 1.5);
            Assert.Equal(new BarRectangle(left, top, width, height), physical);
            var other = BarGeometry.Frame(new(0, 0, 1366, 768), edge, 64, 1);
            Assert.Equal(64, BarGeometry.IsVertical(edge) ? other.Width : other.Height);
        }
        [Theory]
        [InlineData(AppBarEdge.Left, -1521, -800)] [InlineData(AppBarEdge.Right, -111, -800)]
        [InlineData(AppBarEdge.Top, -1536, -785)] [InlineData(AppBarEdge.Bottom, -1536, -47)]
        public void SameEdgeOffsetsAreDpiConvertedOnce(AppBarEdge edge, double left, double top)
        {
            var frame = BarGeometry.Frame(new(-1536, -800, 1536, 864), edge, 64, 1.5, 10);
            Assert.Equal(left, frame.Left); Assert.Equal(top, frame.Top);
        }
        [Theory]
        [InlineData(AppBarEdge.Left, 180, 90)] [InlineData(AppBarEdge.Right, 180, 90)]
        [InlineData(AppBarEdge.Top, 240, 30)] [InlineData(AppBarEdge.Bottom, 240, 30)]
        public void PopupRoomFacesUsableSpaceAndClampsTinyScreens(AppBarEdge edge, double width, double height)
        {
            var screen = new BarRectangle(-240, -90, 240, 90);
            var owner = BarGeometry.Frame(screen, edge, 60, 1);
            Assert.Equal((width, height), BarGeometry.PopupRoom(screen, owner, edge));
            Assert.Equal((450d, 400d), BarGeometry.PopupRoom(new(-1920, 0, 1920, 1080), BarGeometry.Frame(new(-1920, 0, 1920, 1080), edge, 64, 1), edge));
        }
        [Theory]
        [InlineData(0, 1, 0)] [InlineData(64, 0, 0)] [InlineData(64, -1, 0)]
        [InlineData(double.NaN, 1, 0)] [InlineData(64, double.PositiveInfinity, 0)] [InlineData(64, 1, -1)]
        [InlineData(64, 1, double.NaN)] [InlineData(0.1, 1, 0)] [InlineData(64, 1, 1900)]
        public void InvalidFramesFailBeforeNativeMutation(double size, double dpi, double offset)
            => Assert.Throws<ArgumentException>(() => BarGeometry.Frame(new(0, 0, 1920, 1080), AppBarEdge.Left, size, dpi, offset));
        [Fact]
        public void InvalidScreensOwnersAndEdgesAreRejectedAndRoundingIsStable()
        {
            Assert.Throws<ArgumentException>(() => BarGeometry.Frame(new(0, 0, 0, 1080), AppBarEdge.Left, 64, 1));
            Assert.Throws<ArgumentException>(() => BarGeometry.Frame(new(double.NaN, 0, 1920, 1080), AppBarEdge.Left, 64, 1));
            Assert.Throws<ArgumentException>(() => BarGeometry.Frame(new(0, 0, 1920, 1080), (AppBarEdge)99, 64, 1));
            Assert.Throws<ArgumentException>(() => BarGeometry.PopupRoom(new(0, 0, 1920, 1080), new(-1, 0, 64, 1080), AppBarEdge.Left));
            Assert.Throws<ArgumentException>(() => BarGeometry.PopupRoom(new(0, 0, 1920, 1080), new(0, 0, 64, 0), AppBarEdge.Left));
            Assert.Equal(46, BarGeometry.Frame(new(0, 0, 1920, 1080), AppBarEdge.Right, 37, 1.25).Width);
        }
    }
}
