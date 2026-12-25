// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Text.Json;
using PlanBDesktop.Common;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class SettingsConfigurationTests
    {
        [Fact]
        public void NormalProfileKeepsSynchronousDependentSavesAndNotificationOrder()
        {
            var settings = new Settings { TaskbarMode = 2, TaskbarEdge = AppBarEdge.Top };
            var saved = new List<FeatureSettings>();
            using var configuration = new SettingsConfiguration(settings, new[] { nameof(Settings.TaskbarMode) },
                value => saved.Add(FeatureSettings.Capture(value)));
            var events = new List<string>();
            settings.PropertyChanged += (_, e) => events.Add(e.PropertyName);
            settings.EnableMenuBarAutoHide = true;
            Assert.Equal(new[] { "TaskbarEdge", "EnableMenuBarAutoHide" }, events);
            Assert.Equal(2, saved.Count);
            Assert.False(saved[0].Bars.MenuAutoHide);
            Assert.True(saved[1].Bars.MenuAutoHide);
            Assert.Equal(AppBarEdge.Bottom, saved[0].Bars.TaskbarEdge);
            Assert.Equal(SettingsOrigin.SettingsJson, configuration.GetProvenance(nameof(Settings.TaskbarMode)).Origin);
            Assert.Equal(SettingsOrigin.BuiltIn, configuration.GetProvenance(nameof(Settings.Theme)).Origin);
            Assert.Null(configuration.GetProvenance(null));
            Assert.Null(configuration.GetProvenance("unknown"));
            Assert.Same(settings, configuration.Effective);
        }

        [Fact]
        public void DesktopFontPersistsThroughSettingsConfigurationAndCanReset()
        {
            var profile = JsonSerializer.Deserialize<Settings>("{}");
            Assert.Null(profile.DesktopFont);
            string saved = null;
            using var configuration = new SettingsConfiguration(profile, null, value => saved = JsonSerializer.Serialize(value));
            Assert.True(configuration.Apply(new(MenuAutoHide: new(false))).Applied);

            var choice = new DesktopFontPreference("Courier New", Bold: true, Italic: true);
            profile.DesktopFont = choice;
            Assert.Equal(choice, profile.DesktopFont);
            Assert.Equal(choice, JsonSerializer.Deserialize<Settings>(saved).DesktopFont);

            profile.DesktopFont = null;
            Assert.Null(profile.DesktopFont);
            Assert.Null(JsonSerializer.Deserialize<Settings>(saved).DesktopFont);
        }

        [Fact]
        public void EveryTypedFieldAppliesAndHasLocationWithoutSaving()
        {
            var settings = new Settings();
            int saves = 0;
            using var configuration = new SettingsConfiguration(settings, null, _ => saves++);
            Assert.True(configuration.Apply(new(
                MenuPosition: new(AppBarEdge.Bottom, 2, 4), MenuAutoHide: new(true),
                TaskbarPosition: new(AppBarEdge.Top), TaskbarAutoHide: new(true),
                Labels: new(false), IconSize: new(IconSize.Large), Grouping: new(TaskGroupingMode.CollapsedApplication), Thumbnails: new(false))).Applied);
            var snapshot = configuration.Snapshot;
            Assert.Equal(AppBarEdge.Bottom, snapshot.Bars.MenuEdge);
            Assert.Equal(AppBarEdge.Top, snapshot.Bars.TaskbarEdge);
            Assert.True(snapshot.Bars.MenuAutoHide);
            Assert.Equal(TaskbarDisplayMode.AutoHide, snapshot.Bars.TaskbarMode.Known);
            Assert.False(snapshot.Tasks.Labels);
            Assert.Equal(IconSize.Large, snapshot.Tasks.IconSize);
            Assert.Equal(TaskGroupingMode.CollapsedApplication, snapshot.Tasks.Grouping.Known);
            Assert.False(snapshot.Privacy.TaskPreviews);
            Assert.Equal(new SettingsProvenance(SettingsOrigin.TomlOverride, "menubar.position", 2, 4),
                configuration.GetProvenance(nameof(Settings.MenuBarEdge)));
            Assert.Equal(0, saves);
            Assert.Equal(TaskbarDisplayMode.Reserved, configuration.PreferenceSnapshot.Bars.TaskbarMode.Known);
        }

        [Fact]
        public void UnrelatedUiEditsPersistOnlyPriorPreferencesAndRemovingOverrideRestoresThem()
        {
            var settings = new Settings { TaskbarMode = 2, TaskbarEdge = AppBarEdge.Top };
            var saved = new List<FeatureSettings>();
            using var configuration = new SettingsConfiguration(settings, null, value => saved.Add(FeatureSettings.Capture(value)));
            Assert.True(configuration.Apply(new(MenuAutoHide: new(true), Labels: new(false))).Applied);
            Assert.Equal(AppBarEdge.Bottom, settings.TaskbarEdge);
            Assert.Equal(SettingsOrigin.Derived, configuration.GetProvenance(nameof(Settings.TaskbarEdge)).Origin);
            Assert.True(configuration.IsOwned(nameof(Settings.TaskbarEdge)));
            settings.Theme = "SyntheticTheme";
            settings.TaskbarMiddleClick = 1;
            settings.PlanBMenuHotKey = new[] { "Ctrl", "Alt", "K" };
            Assert.Equal(3, saved.Count);
            Assert.All(saved, value =>
            {
                Assert.False(value.Bars.MenuAutoHide);
                Assert.Equal(AppBarEdge.Top, value.Bars.TaskbarEdge);
                Assert.True(value.Tasks.Labels);
            });
            Assert.Equal("SyntheticTheme", saved[2].Appearance.Theme);
            Assert.Equal(MiddleClickMode.Close, saved[2].Input.MiddleClick.Known);
            Assert.Equal(new[] { "Ctrl", "Alt", "K" }, saved[2].Input.MenuHotKey);
            Assert.False(settings.ShowTaskbarLabels);
            Assert.True(configuration.Apply(null).Applied);
            Assert.Equal(AppBarEdge.Top, settings.TaskbarEdge);
            Assert.False(settings.EnableMenuBarAutoHide);
            Assert.True(settings.ShowTaskbarLabels);
            Assert.Equal(3, saved.Count);
        }

        [Fact]
        public void OwnedAndRelatedEditsAreBlockedAndBindingsReceiveActualValue()
        {
            var settings = new Settings();
            int saves = 0;
            using var configuration = new SettingsConfiguration(settings, null, _ => saves++);
            Assert.True(configuration.Apply(new(MenuPosition: new(AppBarEdge.Bottom), MenuAutoHide: new(true))).Applied);
            var events = new List<string>();
            configuration.PreferenceEditCompleted += (_, e) => events.Add(e.Property);
            int nativeCalls = 0;
            settings.PropertyChanged += (_, _) => nativeCalls++;
            settings.EnableMenuBarAutoHide = false;
            Assert.Equal(SettingsChangeStatus.Owned, configuration.LastEdit.Status);
            Assert.True(settings.EnableMenuBarAutoHide);
            settings.TaskbarMode = 2;
            Assert.Equal(SettingsChangeStatus.Conflict, configuration.LastEdit.Status);
            Assert.Equal(0, settings.TaskbarMode);
            Assert.Equal(new[] { "EnableMenuBarAutoHide", "TaskbarMode" }, events);
            Assert.Equal(0, nativeCalls);
            Assert.Equal(0, saves);
        }

        [Fact]
        public void DerivedMenuDisableNeverReplacesTheStoredAutoHidePreference()
        {
            var settings = new Settings { TaskbarMode = 2, EnableMenuBarAutoHide = true };
            using var configuration = new SettingsConfiguration(settings, null, _ => { });
            Assert.True(configuration.Apply(new(MenuPosition: new(AppBarEdge.Bottom))).Applied);
            Assert.False(settings.EnableMenuBarAutoHide);
            Assert.Equal(SettingsOrigin.Derived, configuration.GetProvenance(nameof(Settings.EnableMenuBarAutoHide)).Origin);
            Assert.True(configuration.PreferenceSnapshot.Bars.MenuAutoHide);
            settings.EnableMenuBarAutoHide = true;
            Assert.Equal(SettingsChangeStatus.Owned, configuration.LastEdit.Status);
            Assert.False(settings.EnableMenuBarAutoHide);
            configuration.Apply(null);
            Assert.True(settings.EnableMenuBarAutoHide);
            Assert.Equal(AppBarEdge.Top, settings.MenuBarEdge);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(99)]
        public void DisablingAutoHideRetainsOtherLegacyModeMeaning(int mode)
        {
            var settings = new Settings { TaskbarMode = mode };
            using var configuration = new SettingsConfiguration(settings, null, _ => { });
            Assert.True(configuration.Apply(new(TaskbarAutoHide: new(false))).Applied);
            Assert.Equal(mode == 2 ? 0 : mode, settings.TaskbarMode);
            configuration.Apply(null);
            Assert.Equal(mode, settings.TaskbarMode);
        }

        [Theory]
        [InlineData("menu-edge")]
        [InlineData("task-edge")]
        [InlineData("size")]
        [InlineData("grouping")]
        [InlineData("location")]
        [InlineData("collision")]
        public void InvalidOrConflictingCandidateLeavesPreviousEffectiveValuesAndOwnership(string invalid)
        {
            var settings = new Settings();
            int saves = 0, publications = 0;
            using var configuration = new SettingsConfiguration(settings, null, _ => saves++);
            configuration.Apply(new(Labels: new(false)));
            var before = configuration.Snapshot;
            configuration.OwnershipChanged += (_, _) => publications++;
            DesktopOverrides input = invalid switch
            {
                "menu-edge" => new(MenuPosition: new(AppBarEdge.Left)),
                "task-edge" => new(TaskbarPosition: new((AppBarEdge)99)),
                "size" => new(IconSize: new(IconSize.ExtraLarge)),
                "grouping" => new(Grouping: new((TaskGroupingMode)99)),
                "location" => new(Labels: new(true, 0, 1)),
                _ => new(MenuPosition: new(AppBarEdge.Top), TaskbarPosition: new(AppBarEdge.Top),
                    MenuAutoHide: new(true), TaskbarAutoHide: new(true))
            };
            var result = configuration.Apply(input);
            Assert.Equal(invalid == "collision" ? SettingsChangeStatus.Conflict : SettingsChangeStatus.Invalid, result.Status);
            Assert.NotNull(result.Key);
            Assert.Equal(before.Bars, configuration.Snapshot.Bars);
            Assert.Equal(before.Tasks, configuration.Snapshot.Tasks);
            Assert.True(configuration.IsOwned(nameof(Settings.ShowTaskbarLabels)));
            Assert.Equal(0, publications);
            Assert.Equal(0, saves);
        }

        [Fact]
        public void SameValueUnownedEditsAndInvalidEnumsDoNotSave()
        {
            var settings = new Settings();
            int saves = 0;
            using var configuration = new SettingsConfiguration(settings, null, _ => saves++);
            configuration.Apply(new(Labels: new(false)));
            settings.Theme = "Default";
            settings.TaskbarIconSize = (IconSize)99;
            Assert.Equal(SettingsChangeStatus.Applied, configuration.LastEdit.Status);
            Assert.Equal(IconSize.Medium, settings.TaskbarIconSize);
            Assert.Equal(0, saves);
        }

        [Fact]
        public void PublicationBlocksReentrantWritesAndDisposeRestoresWithoutSave()
        {
            var settings = new Settings();
            int saves = 0;
            var configuration = new SettingsConfiguration(settings, null, _ => saves++);
            settings.PropertyChanged += (_, _) =>
            {
                settings.Theme = "Reentrant";
                Assert.Equal(SettingsChangeStatus.Busy, configuration.Apply(new()).Status);
                Assert.Throws<InvalidOperationException>(() => configuration.Dispose());
            };
            configuration.Apply(new(Labels: new(false)));
            Assert.Equal("Default", settings.Theme);
            Assert.Equal(SettingsChangeStatus.Busy, configuration.LastEdit.Status);
            configuration.Dispose();
            configuration.Dispose();
            Assert.Null(settings.Configuration);
            Assert.True(settings.ShowTaskbarLabels);
            Assert.Equal(SettingsChangeStatus.Disposed, configuration.Apply(null).Status);
            Assert.Equal(0, saves);
        }

        [Fact]
        public void OwnershipRequiresOneValidLifetimeOwner()
        {
            Assert.Throws<ArgumentNullException>(() => new SettingsConfiguration(null, null, _ => { }));
            Assert.Throws<ArgumentNullException>(() => new SettingsConfiguration(new Settings(), null, null));
            var settings = new Settings();
            using var configuration = new SettingsConfiguration(settings, null, _ => { });
            Assert.Throws<InvalidOperationException>(() => new SettingsConfiguration(settings, null, _ => { }));
        }

        [Fact]
        public void RelatedBaseSideEffectsCannotOverwriteAnOwnedPriorPreference()
        {
            var settings = new Settings { EnableMenuBarAutoHide = true, TaskbarMode = 2 };
            int saves = 0;
            using var configuration = new SettingsConfiguration(settings, null, _ => saves++);
            configuration.Apply(new(MenuAutoHide: new(false)));
            settings.TaskbarEdge = AppBarEdge.Top;
            Assert.Equal(SettingsChangeStatus.Conflict, configuration.LastEdit.Status);
            Assert.Equal(AppBarEdge.Bottom, settings.TaskbarEdge);
            Assert.True(configuration.PreferenceSnapshot.Bars.MenuAutoHide);
            Assert.Equal(0, saves);
            configuration.Apply(null);
            Assert.True(settings.EnableMenuBarAutoHide);
            Assert.Equal(AppBarEdge.Bottom, settings.TaskbarEdge);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CombinedBarCandidateResolvesOnlyFinalCollisions(bool swapBothEdges)
        {
            var settings = new Settings { EnableMenuBarAutoHide = true, TaskbarMode = 2 };
            using var configuration = new SettingsConfiguration(settings, null, _ => { });
            var input = swapBothEdges
                ? new DesktopOverrides(MenuPosition: new(AppBarEdge.Bottom), TaskbarPosition: new(AppBarEdge.Top))
                : new DesktopOverrides(MenuPosition: new(AppBarEdge.Bottom), TaskbarAutoHide: new(false));
            Assert.True(configuration.Apply(input).Applied);
            Assert.True(settings.EnableMenuBarAutoHide);
            Assert.Equal(AppBarEdge.Bottom, settings.MenuBarEdge);
            Assert.Equal(swapBothEdges ? AppBarEdge.Top : AppBarEdge.Bottom, settings.TaskbarEdge);
            Assert.Equal(swapBothEdges ? 2 : 0, settings.TaskbarMode);
            Assert.Equal(SettingsOrigin.BuiltIn, configuration.GetProvenance(nameof(Settings.EnableMenuBarAutoHide)).Origin);
        }

        [Fact]
        public void DerivedProvenanceUsesCausativeOverrideRatherThanEarlierNoOp()
        {
            var settings = new Settings { TaskbarMode = 2, TaskbarEdge = AppBarEdge.Top };
            using (var configuration = new SettingsConfiguration(settings, null, _ => { }))
            {
                Assert.True(configuration.Apply(new(MenuPosition: new(AppBarEdge.Top, 2, 3), MenuAutoHide: new(true, 7, 11))).Applied);
                Assert.Equal(new SettingsProvenance(SettingsOrigin.Derived, "menubar.autohide", 7, 11),
                    configuration.GetProvenance(nameof(Settings.TaskbarEdge)));
            }
            settings = new Settings { TaskbarEdge = AppBarEdge.Top, EnableMenuBarAutoHide = true };
            using (var configuration = new SettingsConfiguration(settings, null, _ => { }))
            {
                Assert.True(configuration.Apply(new(MenuPosition: new(AppBarEdge.Top, 2, 3), TaskbarAutoHide: new(true, 9, 5))).Applied);
                Assert.Equal(new SettingsProvenance(SettingsOrigin.Derived, "taskbar.autohide", 9, 5),
                    configuration.GetProvenance(nameof(Settings.EnableMenuBarAutoHide)));
            }
        }
    }
}
