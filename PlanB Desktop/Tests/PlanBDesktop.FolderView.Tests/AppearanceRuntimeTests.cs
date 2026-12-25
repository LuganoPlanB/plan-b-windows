// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Horizontal region focus")]
    public sealed class AppearanceRuntimeTests
    {
        private static Task Sta(Action action)
        {
            var result = new TaskCompletionSource();
            var thread = new Thread(() => { try { action(); result.SetResult(); } catch (Exception error) { result.SetException(error); } finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); } });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); return result.Task;
        }
        private static ResourceDictionary Resources() => new() { MergedDictionaries = { new ResourceDictionary { ["MediumFontSize"] = 12d, ["SmallFontSize"] = 10d, ["LargeFontSize"] = 14d } } };

        [Fact]
        public Task ResourceReplacementIsAtomicAndRollbackRetainsExactDictionary() => Sta(() =>
        {
            var prior = AppearanceConfigurationState.Current;
            try
            {
                var resources = Resources(); int layouts = 0;
                using var runtime = new AppearanceRuntime(resources, Dispatcher.CurrentDispatcher, () => layouts++, () => 1, () => false, false);
                AppearanceConfigurationState.Stage(new(Background: 0xff123456, FontSize: 14)); runtime.Refresh();
                var good = runtime.Overlay;
                AppearanceConfigurationState.Stage(new(Background: 0xffffffff, FontSize: 20));
                runtime.Checkpoint = () => throw new InvalidOperationException("synthetic participant fault");
                Assert.Throws<InvalidOperationException>(() => runtime.Refresh());
                Assert.Same(good, resources.MergedDictionaries[1]);
                Assert.Same(good, runtime.Overlay); Assert.Equal(1, layouts);
                runtime.Checkpoint = () => { }; runtime.Refresh();
                Assert.NotSame(good, runtime.Overlay); Assert.Equal(2, layouts);
                Assert.Equal(2, resources.MergedDictionaries.Count);
            }
            finally { AppearanceConfigurationState.Stage(prior); }
        });

        [Fact]
        public Task MetricsRefreshOnceColorsNeverResetLayoutAndTextScaleUsesBaseMetrics() => Sta(() =>
        {
            var prior = AppearanceConfigurationState.Current;
            try
            {
                int layouts = 0; double scale = 1;
                using var runtime = new AppearanceRuntime(Resources(), Dispatcher.CurrentDispatcher, () => layouts++, () => scale, () => false, false);
                AppearanceConfigurationState.Stage(AppearanceDocument.Default); runtime.Refresh();
                Assert.Equal(1, layouts); runtime.Refresh(); Assert.Equal(1, layouts);
                AppearanceConfigurationState.Stage(new(Background: 0xff123456)); runtime.Refresh(); Assert.Equal(1, layouts);
                scale = 1.25; runtime.Refresh(); Assert.Equal(2, layouts); Assert.Equal(15d, runtime.Overlay["MediumFontSize"]);
                runtime.Refresh(); Assert.Equal(2, layouts); Assert.Equal(15d, runtime.Overlay["MediumFontSize"]);
                AppearanceConfigurationState.Stage(new(FontSize: 20, Spacing: 4)); runtime.Refresh();
                Assert.Equal(25d, runtime.Overlay["MediumFontSize"]); Assert.Equal(3, layouts);
                scale = double.NaN; runtime.Refresh(); Assert.Equal(20d, runtime.Overlay["MediumFontSize"]);
            }
            finally { AppearanceConfigurationState.Stage(prior); }
        });

        [Fact]
        public Task ThemeReloadKeepsOneOverlayAboveCustomThemeAndDisposalReleasesOwner() => Sta(() =>
        {
            var prior = AppearanceConfigurationState.Current;
            try
            {
                int owners = AppearanceConfigurationState.RuntimeOwners;
                var resources = Resources();
                var runtime = new AppearanceRuntime(resources, Dispatcher.CurrentDispatcher, () => { }, () => 1, () => false, false);
                AppearanceConfigurationState.Stage(new(FontSize: 16)); runtime.Refresh();
                resources.MergedDictionaries.Add(new ResourceDictionary { ["MediumFontSize"] = 9d }); runtime.Refresh();
                Assert.Same(runtime.Overlay, resources.MergedDictionaries[2]); Assert.Equal(16d, resources["MediumFontSize"]);
                resources.MergedDictionaries.Clear(); resources.MergedDictionaries.Add(new ResourceDictionary { ["MediumFontSize"] = 11d });
                runtime.Refresh(); Assert.Equal(2, resources.MergedDictionaries.Count);
                runtime.Dispose(); runtime.Dispose(); runtime.Refresh();
                Assert.Single(resources.MergedDictionaries); Assert.Equal(owners, AppearanceConfigurationState.RuntimeOwners);
            }
            finally { AppearanceConfigurationState.Stage(prior); }
        });

        [Fact]
        public Task TransactionFailureCompensatesAppearanceAndClockTogether() => Sta(() =>
        {
            var prior = AppearanceConfigurationState.Current;
            try
            {
                using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
                using var runtime = new AppearanceRuntime(Resources(), Dispatcher.CurrentDispatcher, () => { }, () => 1, () => false, false);
                DesktopConfigurationCandidate Candidate(string text) => DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult> { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=1\n" + text)) }, owner);
                Assert.True(Candidate("appearance.font_size=14\nclock.format='HH:mm'").Apply(owner).Applied);
                var original = AppearanceConfigurationState.Current;
                var originalResources = runtime.Overlay;
                EventHandler fault = (_, _) => { if (AppearanceConfigurationState.Current.FontSize == 22) throw new InvalidOperationException("synthetic later participant"); };
                AppearanceConfigurationState.Changed += fault;
                try
                {
                    Assert.False(Candidate("appearance.font_size=22\nclock.format='ss'").Apply(owner).Applied);
                    Assert.Equal(original, AppearanceConfigurationState.Current);
                    Assert.Equal(14d, runtime.Overlay["MediumFontSize"]);
                    Assert.Same(originalResources, runtime.Overlay);
                }
                finally { AppearanceConfigurationState.Changed -= fault; }
            }
            finally { AppearanceConfigurationState.Stage(prior); }
        });

        [Fact]
        public void ActualCultureCalendarAndLongLocalizedPatternsRemainBounded()
        {
            var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
            culture.DateTimeFormat.MonthNames = new[] { new string('M', 500), "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec", "" };
            var date = new DateTime(2026, 1, 1, 23, 45, 59);
            Assert.Equal("23:45", AppearanceConfiguration.RenderClock(date, "MMMM", "HH:mm", culture));
            Assert.Equal("23:45", AppearanceConfiguration.RenderClock(date, "Q", "Q", culture));
            Assert.NotEmpty(AppearanceConfiguration.RenderClock(date, "ddd dd MMM WW", null, CultureInfo.GetCultureInfo("ar-SA")));
            Assert.Equal("23:45:59", AppearanceConfiguration.RenderClock(date, "HH:mm:ss", null, culture));
        }

        [Theory]
        [InlineData(23, 12, 28)]
        [InlineData(23, 15, 34)]
        [InlineData(40, 15, 40)]
        [InlineData(23, 32, 63)]
        public void ProductionBarMetricsPreserveConfiguredMinimumAndGrowForText(double baseline, double font, double expected) =>
            Assert.Equal(expected, AppearanceConfiguration.MinimumBarHeight(baseline, font));

        [Fact]
        public void RemovingMetricsRestoresEvenASmallExplicitBaseline()
        {
            Assert.Equal(16, AppearanceConfiguration.MinimumBarHeight(16, 12, false));
            Assert.Equal(63, AppearanceConfiguration.MinimumBarHeight(16, 32, true));
            Assert.Equal(16, AppearanceConfiguration.MinimumBarHeight(16, 32, false));
        }

        [Fact]
        public Task ProductionBarGeometryAppliesCurrentMetricsAndDecreasesOnReset() => Sta(() =>
        {
            var prior = AppearanceConfigurationState.Current;
            try
            {
                var bar = new MetricBar();
                bar.ApplyConfigurationGeometry(bar.Screen, ManagedShell.AppBar.AppBarEdge.Top, 16);
                bar.Resources["MediumFontSize"] = 32d; bar.Resources["AppearanceTextScale"] = 1d;
                AppearanceConfigurationState.Stage(AppearanceDocument.Default); bar.ApplyAppearanceMetrics();
                Assert.Equal(16, bar.RequestedHeight);
                AppearanceConfigurationState.Stage(new(FontSize: 32)); bar.ApplyAppearanceMetrics(); Assert.Equal(63, bar.RequestedHeight);
                var newlyConstructed = new MetricBar(16, 32); Assert.Equal(63, newlyConstructed.RequestedHeight);
                bar.ApplyConfigurationGeometry(bar.Screen, ManagedShell.AppBar.AppBarEdge.Top, 18); Assert.Equal(63, bar.RequestedHeight);
                bar.Resources["AppearanceMenuHeight"] = 70d; bar.ApplyAppearanceMetrics(); Assert.Equal(70, bar.RequestedHeight);
                AppearanceConfigurationState.Stage(AppearanceDocument.Default); bar.ApplyAppearanceMetrics(); Assert.Equal(18, bar.RequestedHeight);
                bar.Resources.Remove("AppearanceMenuHeight");
                bar.Resources["MediumFontSize"] = 15d; bar.Resources["AppearanceTextScale"] = 1.25d; bar.ApplyAppearanceMetrics(); Assert.Equal(34, bar.RequestedHeight);
                bar.Resources["AppearanceTextScale"] = 1d; bar.ApplyAppearanceMetrics(); Assert.Equal(18, bar.RequestedHeight);
            }
            finally { AppearanceConfigurationState.Stage(prior); }
        });

        [Fact]
        public Task SystemCallbacksAreDispatchedCoalescedAndIgnoredAfterDisposal() => Sta(() =>
        {
            var prior = AppearanceConfigurationState.Current;
            try
            {
                AppearanceConfigurationState.Stage(AppearanceDocument.Default);
                bool contrast = false;
                using var runtime = new AppearanceRuntime(Resources(), Dispatcher.CurrentDispatcher, () => { }, contrast: () => contrast);
                runtime.Refresh(); Assert.True((double)runtime.Overlay["MediumFontSize"] >= 12);
                var callback = typeof(AppearanceRuntime).GetMethod("ParametersChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                contrast = true;
                callback.Invoke(runtime, new object[] { null, new System.ComponentModel.PropertyChangedEventArgs("HighContrast") });
                callback.Invoke(runtime, new object[] { null, new System.ComponentModel.PropertyChangedEventArgs("HighContrast") });
                var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => frame.Continue = false), DispatcherPriority.ApplicationIdle); Dispatcher.PushFrame(frame);
                Assert.Same(SystemColors.WindowTextBrush, runtime.Overlay["MenuItemForeground"]);
                runtime.Dispose(); callback.Invoke(runtime, new object[] { null, new System.ComponentModel.PropertyChangedEventArgs("HighContrast") });
            }
            finally { AppearanceConfigurationState.Stage(prior); }
        });
        [Fact]
        public Task LayoutFailureRestoresResourcesAndRetriesTheRestoredMetrics() => Sta(() =>
        {
            var prior = AppearanceConfigurationState.Current;
            try
            {
                bool fail = false; int attempts = 0;
                using var runtime = new AppearanceRuntime(Resources(), Dispatcher.CurrentDispatcher, () => { attempts++; if (fail) throw new InvalidOperationException("layout fault"); }, () => 1, () => false, false);
                AppearanceConfigurationState.Stage(new(FontSize: 14)); runtime.Refresh(); var original = runtime.Overlay;
                fail = true; AppearanceConfigurationState.Stage(new(FontSize: 22)); Assert.Throws<InvalidOperationException>(() => runtime.Refresh());
                Assert.Same(original, runtime.Overlay);
                fail = false; AppearanceConfigurationState.Stage(new(FontSize: 14)); runtime.Refresh();
                Assert.Equal(14d, runtime.Overlay["MediumFontSize"]); Assert.Equal(4, attempts);
            }
            finally { AppearanceConfigurationState.Stage(prior); }
        });
        private sealed class MetricBar : PlanBDesktop.Infrastructure.ObjectModel.PlanBAppBarWindow
        {
            internal MetricBar() { }
            internal MetricBar(double baseline, double font) { Resources["MediumFontSize"] = font; SetAppearanceBaseHeight(baseline); }
            internal double RequestedHeight => DesiredHeight;
        }
    }
}
