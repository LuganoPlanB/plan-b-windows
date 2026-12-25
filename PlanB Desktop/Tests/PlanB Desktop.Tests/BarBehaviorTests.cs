// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Common;
using PlanBDesktop.MenuBar;
using PlanBDesktop.Taskbar;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class BarBehaviorTests
    {
        [Fact]
        public void MainMenuPreservesGroupsAndExtensionSlot()
        {
            Assert.Equal(new[]
            {
                "AboutPlanB", "CheckForUpdates", "",
                "OpenAppGrabber", "OpenPlanBSettings", "OpenControlPanel", "OpenWindowsSettings", "",
                "ShowRunDialog", "StartTaskManager", "", "ExitPlanB", "",
                "Sleep", "Hibernate", "Restart", "ShutDown", "", "Lock", "LogOff"
            }, MainMenuLayout.Commands);
            Assert.Equal(7, MainMenuLayout.ExtensionIndex);
        }

        [Fact]
        public void EnablingMenuAutoHideMovesACollidingTaskbarFirst()
        {
            var settings = new Settings { TaskbarMode = 2, TaskbarEdge = AppBarEdge.Top };
            var changes = new System.Collections.Generic.List<string>();
            settings.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
            settings.EnableMenuBarAutoHide = true;

            Assert.Equal(AppBarEdge.Bottom, settings.TaskbarEdge);
            Assert.True(settings.EnableMenuBarAutoHide);
            Assert.Equal(new[] { "TaskbarEdge", "EnableMenuBarAutoHide" }, changes);
        }

        [Fact]
        public void MovingAnAutoHiddenBarIntoTheOtherDisablesMenuAutoHide()
        {
            var settings = new Settings { TaskbarMode = 2, EnableMenuBarAutoHide = true };
            settings.TaskbarEdge = AppBarEdge.Top;
            Assert.False(settings.EnableMenuBarAutoHide);
            Assert.Equal(2, settings.TaskbarMode);
        }

        [Theory]
        [InlineData(0, AppBarMode.Normal)]
        [InlineData(1, AppBarMode.None)]
        [InlineData(2, AppBarMode.AutoHide)]
        [InlineData(99, AppBarMode.Normal)]
        public void SavedModesKeepTheirMeaning(int value, AppBarMode expected)
        {
            Assert.Equal(expected, BarPlacement.TaskbarMode(value));
            Assert.Equal(AppBarMode.Normal, BarPlacement.MenuMode(false));
            Assert.Equal(AppBarMode.AutoHide, BarPlacement.MenuMode(true));
        }

        [Theory]
        [InlineData(true, 2, AppBarEdge.Top, AppBarEdge.Top, true)]
        [InlineData(true, 2, AppBarEdge.Bottom, AppBarEdge.Bottom, true)]
        [InlineData(true, 2, AppBarEdge.Top, AppBarEdge.Bottom, false)]
        [InlineData(false, 2, AppBarEdge.Top, AppBarEdge.Top, false)]
        [InlineData(true, 1, AppBarEdge.Top, AppBarEdge.Top, false)]
        public void OnlyTwoAutoHiddenBarsOnTheSameEdgeConflict(bool menu, int mode,
            AppBarEdge menuEdge, AppBarEdge taskbarEdge, bool expected) =>
            Assert.Equal(expected, BarPlacement.AutoHideConflict(menu, mode, menuEdge, taskbarEdge));

        [Theory]
        [InlineData(AppBarMode.Normal, true, false, true)]
        [InlineData(AppBarMode.Normal, false, true, true)]
        [InlineData(AppBarMode.Normal, false, false, false)]
        [InlineData(AppBarMode.None, true, true, false)]
        [InlineData(AppBarMode.AutoHide, false, true, false)]
        public void OnlyRegisteredExplorerBarsNeedReordering(AppBarMode mode,
            bool menuMoved, bool sameEdge, bool expected) =>
            Assert.Equal(expected, BarPlacement.ShouldReorderTaskbar(mode, menuMoved, sameEdge));

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, true, false)]
        public void RecoveryPreservesNativeTaskAccessAcrossBarUpdates(bool replacementEnabled,
            bool recovery, bool hidden) =>
            Assert.Equal(hidden, BarPlacement.ShouldHideExplorerTaskbar(replacementEnabled, recovery));

        [Theory]
        [InlineData(false, 1, true, true)]
        [InlineData(true, 0, false, true)]
        [InlineData(true, 1, true, false)]
        [InlineData(true, 1, false, false)]
        [InlineData(true, 2, true, true)]
        [InlineData(true, 2, false, false)]
        public void MonitorModesControlMirroring(bool multiple, int mode, bool primary, bool all) =>
            Assert.Equal(all, TaskbarFilter.ShowsAll(multiple, mode, primary));

        [Theory]
        [InlineData(true, false, false, true)]
        [InlineData(false, false, false, false)]
        [InlineData(true, false, true, false)]
        [InlineData(false, true, true, true)]
        public void OrphanWindowsFallBackToPrimary(bool primary, bool same, bool valid, bool shown) =>
            Assert.Equal(shown, TaskbarFilter.MatchesScreen(primary, same, valid));

        [Theory]
        [InlineData(true, 0, true)]
        [InlineData(false, 0, false)]
        [InlineData(false, 1, true)]
        [InlineData(false, 2, false)]
        public void OnlyOneBarReportsButtonBounds(bool primary, int mode, bool expected) =>
            Assert.Equal(expected, TaskbarFilter.ReportsButtonBounds(primary, mode));

        [Theory]
        [InlineData(0, true)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        public void OnlyProgramGroupingUsesMenuCategories(int style, bool expected) =>
            Assert.Equal(expected, TaskbarLayout.UsesProgramCategories(style));

        [Theory]
        [InlineData(IconSize.Small, 0)]
        [InlineData(IconSize.Medium, 8)]
        [InlineData(IconSize.Large, 16)]
        public void IconPaddingUsesLogicalUnits(IconSize size, int padding) =>
            Assert.Equal(padding, TaskbarLayout.IconPadding(size));

        [Theory]
        [InlineData(600, 0, 4, 140, false)]
        [InlineData(591, 1, 4, 140, true)]
        [InlineData(590, 1, 4, 139, true)]
        [InlineData(390, 2, 4, 140, false)]
        [InlineData(290, 2, 4, 129, true)]
        [InlineData(600, 0, 0, 140, false)]
        public void ButtonSizingPreservesExactFitAndGrouping(int width, int style, int windows,
            double expected, bool condensed)
        {
            var result = TaskbarLayout.FitButtons(width, 10, 5, 5, 2, windows, style, 140);
            Assert.Equal(expected, result.Width);
            Assert.Equal(condensed, result.Condensed);
        }

        [Theory]
        [InlineData(true, true, "PlanBTaskbarTopFull")]
        [InlineData(true, false, "PlanBTaskbarTop")]
        [InlineData(false, true, "PlanBTaskbarFull")]
        [InlineData(false, false, "PlanBTaskbar")]
        public void ExistingThemesKeepTheirResourceNames(bool top, bool full, string prefix) =>
            Assert.Equal(prefix, TaskbarLayout.StylePrefix(top, full));
    }
}
