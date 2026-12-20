// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using CairoDesktop.Common;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using Xunit;

namespace CairoDesktop.Tests
{
    public class FeatureSettingsTests
    {
        [Fact]
        public void DefaultsProjectExistingPreferencesWithoutNotifications()
        {
            var settings = new Settings();
            var events = new List<string>();
            settings.PropertyChanged += (_, e) => events.Add(e.PropertyName);
            var snapshot = FeatureSettings.Capture(settings);
            Assert.True(snapshot.Bars.MenuEnabled);
            Assert.True(snapshot.Bars.TaskbarEnabled);
            Assert.False(snapshot.Bars.MenuAutoHide);
            Assert.Equal(AppBarEdge.Top, snapshot.Bars.MenuEdge);
            Assert.Equal(AppBarEdge.Bottom, snapshot.Bars.TaskbarEdge);
            Assert.Equal(TaskbarDisplayMode.Reserved, snapshot.Bars.TaskbarMode.Known);
            Assert.False(snapshot.Bars.MenuMultiMonitor);
            Assert.False(snapshot.Bars.TaskbarMultiMonitor);
            Assert.False(snapshot.Bars.FullWidth);
            Assert.Equal(250, snapshot.Bars.AutoHideDelayMs);
            Assert.Equal(TaskGroupingMode.Programs, snapshot.Tasks.Grouping.Known);
            Assert.Equal(TaskMonitorMode.PerMonitor, snapshot.Tasks.Monitors.Known);
            Assert.True(snapshot.Tasks.Labels);
            Assert.True(snapshot.Tasks.Badges);
            Assert.Equal(140, snapshot.Tasks.ButtonWidth);
            Assert.Equal(29, snapshot.Tasks.ButtonHeight);
            Assert.Equal(IconSize.Medium, snapshot.Tasks.IconSize);
            Assert.Equal("All", snapshot.Tasks.DefaultCategory);
            Assert.Equal(ProgramsLayoutMode.Right, snapshot.Tasks.ProgramsLayout.Known);
            Assert.Equal(MiddleClickMode.Launch, snapshot.Input.MiddleClick.Known);
            Assert.True(snapshot.Input.WinKey);
            Assert.True(snapshot.Input.OverlayHotKeyEnabled);
            Assert.True(snapshot.Input.MenuHotKeyEnabled);
            Assert.Equal(new[] { "Win", "Shift", "D" }, snapshot.Input.OverlayHotKey);
            Assert.Equal(new[] { "Win", "Shift", "Z" }, snapshot.Input.MenuHotKey);
            Assert.Equal("Default", snapshot.Appearance.Theme);
            Assert.Equal(settings.Language, snapshot.Appearance.Language);
            Assert.Equal(IconSize.ExtraLarge, snapshot.Appearance.DesktopIconSize);
            Assert.Equal(DesktopLabelMode.Below, snapshot.Appearance.DesktopLabel.Known);
            Assert.Equal("windowsDefaultBackground", snapshot.Appearance.BackgroundType.Raw);
            Assert.Equal(DesktopBackgroundMode.Windows, snapshot.Appearance.BackgroundType.Known);
            Assert.Equal(CairoWallpaperStyle.Stretch, snapshot.Appearance.ImageStyle.Known);
            Assert.Equal(CairoWallpaperStyle.Stretch, snapshot.Appearance.BingStyle.Known);
            Assert.True(snapshot.Appearance.MenuShadow);
            Assert.True(snapshot.Appearance.MenuBlur);
            Assert.True(snapshot.Privacy.TaskPreviews);
            Assert.Empty(events);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(99)]
        public void NumericModesRetainRawValuesAndNameOnlySupportedValues(int value)
        {
            var settings = new Settings
            {
                TaskbarMode = value, TaskbarGroupingStyle = value, TaskbarMultiMonMode = value,
                TaskbarMiddleClick = value, ProgramsMenuLayout = value, DesktopLabelPosition = value,
                CairoBackgroundImageStyle = value, BingWallpaperStyle = value
            };
            var snapshot = FeatureSettings.Capture(settings);
            Check(snapshot.Bars.TaskbarMode, value);
            Check(snapshot.Tasks.Grouping, value);
            Check(snapshot.Tasks.Monitors, value);
            Check(snapshot.Input.MiddleClick, value);
            Check(snapshot.Tasks.ProgramsLayout, value);
            Check(snapshot.Appearance.DesktopLabel, value);
            Check(snapshot.Appearance.ImageStyle, value);
            Check(snapshot.Appearance.BingStyle, value);
        }

        private static void Check<T>(SavedMode<T> mode, int raw) where T : struct, Enum
        {
            Assert.Equal(raw, mode.Raw);
            Assert.Equal(Enum.IsDefined(typeof(T), raw), mode.Known.HasValue);
            if (mode.Known.HasValue) Assert.Equal(raw, Convert.ToInt32(mode.Known.Value));
        }

        [Theory]
        [InlineData("windowsDefaultBackground", DesktopBackgroundMode.Windows)]
        [InlineData("cairoImageWallpaper", DesktopBackgroundMode.Image)]
        [InlineData("cairoVideoWallpaper", DesktopBackgroundMode.Video)]
        [InlineData("bingWallpaper", DesktopBackgroundMode.Bing)]
        [InlineData("colorWallpaper", DesktopBackgroundMode.Color)]
        [InlineData("WindowsDefaultBackground", null)]
        [InlineData("CAIROIMAGEWALLPAPER", null)]
        [InlineData("unknown-background", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void BackgroundIdentifiersAreExactAndUnknownValuesKeepWindowsFallback(string raw, DesktopBackgroundMode? known)
        {
            var settings = new Settings { DesktopBackgroundType = raw };
            var events = new List<string>();
            settings.PropertyChanged += (_, e) => events.Add(e.PropertyName);
            var mode = FeatureSettings.Capture(settings).Appearance.BackgroundType;
            Assert.Equal(raw, mode.Raw);
            Assert.Equal(known, mode.Known);
            Assert.Equal(known ?? DesktopBackgroundMode.Windows, mode.Effective);
            Assert.Equal(raw, settings.DesktopBackgroundType);
            Assert.Empty(events);
        }

        [Fact]
        public void CapturedValuesAndHotkeysAreDetachedFromMutablePreferences()
        {
            var settings = new Settings();
            var snapshot = FeatureSettings.Capture(settings);
            settings.DesktopOverlayHotKey[2] = "X";
            settings.CairoMenuHotKey[2] = "Y";
            settings.Theme = "SyntheticTheme";
            settings.TaskbarButtonWidth = 301;
            settings.EnableTaskbarThumbnails = false;
            Assert.Equal("D", snapshot.Input.OverlayHotKey[2]);
            Assert.Equal("Z", snapshot.Input.MenuHotKey[2]);
            Assert.Equal("Default", snapshot.Appearance.Theme);
            Assert.Equal(140, snapshot.Tasks.ButtonWidth);
            Assert.True(snapshot.Privacy.TaskPreviews);
            Assert.Throws<NotSupportedException>(() => ((IList<string>)snapshot.Input.MenuHotKey)[0] = "Alt");
            settings.CairoMenuHotKey = null;
            Assert.Null(FeatureSettings.Capture(settings).Input.MenuHotKey);
            Assert.Throws<ArgumentNullException>(() => FeatureSettings.Capture(null));
            Assert.Throws<ArgumentNullException>(() => BarSettings.Capture(null));
        }

        [Theory]
        [InlineData("enable-menu", "TaskbarEdge,EnableMenuBarAutoHide")]
        [InlineData("enable-task", "EnableMenuBarAutoHide,TaskbarMode")]
        [InlineData("move-menu", "EnableMenuBarAutoHide,MenuBarEdge")]
        [InlineData("move-task", "EnableMenuBarAutoHide,TaskbarEdge")]
        public void ConflictNotificationsKeepDependencyFirstAndExposeLegacyIntermediateState(string edit, string expected)
        {
            var settings = new Settings { TaskbarMode = edit == "enable-task" ? 0 : 2 };
            if (edit.StartsWith("enable", StringComparison.Ordinal)) settings.TaskbarEdge = AppBarEdge.Top;
            if (edit != "enable-menu") settings.EnableMenuBarAutoHide = true;
            var events = new List<string>();
            var states = new List<BarSettings>();
            settings.PropertyChanged += (_, e) => { events.Add(e.PropertyName); states.Add(BarSettings.Capture(settings)); };
            switch (edit)
            {
                case "enable-menu": settings.EnableMenuBarAutoHide = true; break;
                case "enable-task": settings.TaskbarMode = 2; break;
                case "move-menu": settings.MenuBarEdge = AppBarEdge.Bottom; break;
                case "move-task": settings.TaskbarEdge = AppBarEdge.Top; break;
            }
            Assert.Equal(expected.Split(','), events);
            Assert.False(states[0].MenuAutoHide);
            if (edit == "enable-menu") Assert.Equal(AppBarEdge.Bottom, states[0].TaskbarEdge);
            if (edit == "enable-task") Assert.Equal(0, states[0].TaskbarMode.Raw);
            if (edit == "move-menu") Assert.Equal(AppBarEdge.Top, states[0].MenuEdge);
            if (edit == "move-task") Assert.Equal(AppBarEdge.Bottom, states[0].TaskbarEdge);
            Assert.False(BarPlacement.AutoHideConflict(settings.EnableMenuBarAutoHide, settings.TaskbarMode,
                settings.MenuBarEdge, settings.TaskbarEdge));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OppositeEditOrderRetainsAsymmetricCompatibility(bool menuFirst)
        {
            var settings = new Settings { TaskbarEdge = AppBarEdge.Top };
            var events = new List<string>();
            settings.PropertyChanged += (_, e) => events.Add(e.PropertyName);
            if (menuFirst) { settings.EnableMenuBarAutoHide = true; settings.TaskbarMode = 2; }
            else { settings.TaskbarMode = 2; settings.EnableMenuBarAutoHide = true; }
            Assert.Equal(menuFirst ? new[] { "EnableMenuBarAutoHide", "EnableMenuBarAutoHide", "TaskbarMode" }
                : new[] { "TaskbarMode", "TaskbarEdge", "EnableMenuBarAutoHide" }, events);
            Assert.Equal(!menuFirst, settings.EnableMenuBarAutoHide);
            Assert.Equal(menuFirst ? AppBarEdge.Top : AppBarEdge.Bottom, settings.TaskbarEdge);
        }

        [Theory]
        [InlineData(AppBarEdge.Top)]
        [InlineData(AppBarEdge.Bottom)]
        public void OrderedPolicyIsReadOnlyAndMatchesActualSynchronousAdapter(AppBarEdge edge)
        {
            var settings = new Settings { MenuBarEdge = edge, TaskbarEdge = edge, TaskbarMode = 2 };
            var before = BarSettings.Capture(settings);
            var plan = BarSettingsPolicy.Change(before, BarSetting.MenuAutoHide, 1);
            Assert.Collection(plan,
                c => Assert.Equal(BarSetting.TaskbarEdge, c.Setting),
                c => Assert.Equal(new BarSettingChange(BarSetting.MenuAutoHide, 1), c));
            Assert.Throws<NotSupportedException>(() => ((IList<BarSettingChange>)plan).Clear());
            Assert.Equal(before, BarSettings.Capture(settings));
            settings.EnableMenuBarAutoHide = true;
            Assert.Equal((AppBarEdge)plan[0].Value, settings.TaskbarEdge);
            Assert.Empty(BarSettingsPolicy.Change(BarSettings.Capture(settings), BarSetting.MenuAutoHide, 1));
        }

        [Fact]
        public void InvalidAndRepeatedEditsDoNotNotifyOrRewriteUnknownModes()
        {
            var settings = new Settings { TaskbarMode = 99 };
            var events = new List<string>();
            settings.PropertyChanged += (_, e) => events.Add(e.PropertyName);
            settings.TaskbarMode = 99;
            settings.TaskbarEdge = AppBarEdge.Bottom;
            settings.MenuBarEdge = AppBarEdge.Top;
            settings.MenuBarEdge = AppBarEdge.Left;
            settings.TaskbarEdge = AppBarEdge.Right;
            settings.TaskbarEdge = (AppBarEdge)99;
            settings.EnableMenuBarAutoHide = false;
            var state = BarSettings.Capture(settings);
            Assert.Empty(BarSettingsPolicy.Change(state, (BarSetting)99, 1));
            Assert.Empty(BarSettingsPolicy.Change(state, BarSetting.MenuAutoHide, 7));
            Assert.Throws<ArgumentNullException>(() => BarSettingsPolicy.Change(null, BarSetting.MenuEdge, 0));
            Assert.Equal(99, state.TaskbarMode.Raw);
            Assert.Null(state.TaskbarMode.Known);
            Assert.Empty(events);
        }
    }
}
