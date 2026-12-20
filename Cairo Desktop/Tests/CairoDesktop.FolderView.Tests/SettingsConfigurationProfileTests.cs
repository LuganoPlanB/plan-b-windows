// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using CairoDesktop.Common;
using ManagedShell.AppBar;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class SettingsConfigurationProfileTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "PlanB-SettingsLayers-" + Guid.NewGuid());
        private readonly ApplicationProfile profile;
        public SettingsConfigurationProfileTests()
        {
            profile = new(Path.Combine(directory, "local"), Path.Combine(directory, "roaming"));
            profile.EnsureDirectories();
        }
        public void Dispose() => Directory.Delete(directory, true);
        private static bool Valid(Settings value) => SettingsValidation.RequiredFields(value.Theme,
            value.DesktopOverlayHotKey, value.CairoMenuHotKey);
        private SettingsFile<Settings> Open() => new(profile.SettingsFile, new Settings(), Valid);
        private Settings Read() => JsonSerializer.Deserialize<Settings>(File.ReadAllText(profile.SettingsFile));
        private Dictionary<string, string> Tree() => Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(directory, p), p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));
        private void AssertTree(Dictionary<string, string> expected) => Assert.Equal(expected.OrderBy(p => p.Key), Tree().OrderBy(p => p.Key));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ImportedProfileTreesRemainByteIdenticalAcrossOverrideApplicationAndRemoval(bool preview)
        {
            string local = Path.Combine(directory, "local", preview ? "CairoShell.Dev" : "Cairo Desktop");
            string roaming = Path.Combine(directory, "roaming", preview ? "CairoShell.Dev" : "");
            Directory.CreateDirectory(local);
            Directory.CreateDirectory(roaming);
            const string original = "{\"TaskbarMode\":2,\"TaskbarEdge\":1,\"TaskbarMiddleClick\":1,\"Theme\":\"SyntheticTheme\"}";
            File.WriteAllText(Path.Combine(local, "settings.json"), original);
            File.WriteAllText(Path.Combine(roaming, "CairoAppConfig.xml"), "<synthetic-programs pins='kept' />");
            File.WriteAllText(Path.Combine(roaming, "CairoStacksConfig.xml"), "<synthetic-stacks />");
            Assert.Equal(3, preview ? profile.ImportPreview() : profile.ImportUpstream());
            var before = Tree();
            var file = Open();
            using var configuration = new SettingsConfiguration(file.Settings, file.LoadedProperties, value => file.Settings = value);
            Assert.Equal(SettingsOrigin.SettingsJson, configuration.GetProvenance(nameof(Settings.Theme)).Origin);
            Assert.Equal(SettingsOrigin.BuiltIn, configuration.GetProvenance(nameof(Settings.ShowTaskbarLabels)).Origin);
            configuration.Apply(new(MenuAutoHide: new(true), Labels: new(false), Thumbnails: new(false)));
            Assert.Equal(AppBarEdge.Bottom, configuration.Effective.TaskbarEdge);
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            AssertTree(before);
            configuration.Apply(null);
            Assert.Equal(AppBarEdge.Top, configuration.Effective.TaskbarEdge);
            Assert.False(configuration.Effective.EnableMenuBarAutoHide);
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            AssertTree(before);
        }

        [Fact]
        public void ActualUiSettingsSaveOnlyUnownedPreferencesAndRetainCatalogAndImportBackups()
        {
            const string original = "{\"TaskbarMode\":2,\"TaskbarEdge\":1,\"EnableMenuBarAutoHide\":false}";
            File.WriteAllText(profile.SettingsFile, original);
            File.WriteAllText(profile.SettingsFile + ".upstream-backup", original);
            File.WriteAllText(profile.AppGrabberFile, "<synthetic-programs pins='unchanged' />");
            File.WriteAllText(profile.StacksFile, "<synthetic-stacks />");
            var before = Tree();
            var file = Open();
            using var configuration = new SettingsConfiguration(file.Settings, file.LoadedProperties, value => file.Settings = value);
            var ui = configuration.Effective;
            configuration.Apply(new(MenuAutoHide: new(true), Labels: new(false)));
            ui.Theme = "EditedTheme";
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            var stored = Read();
            Assert.Equal("EditedTheme", stored.Theme);
            Assert.False(stored.EnableMenuBarAutoHide);
            Assert.True(stored.ShowTaskbarLabels);
            Assert.Equal(AppBarEdge.Top, stored.TaskbarEdge);
            Assert.True(ui.EnableMenuBarAutoHide);
            Assert.False(ui.ShowTaskbarLabels);
            Assert.Equal(original, File.ReadAllText(profile.SettingsFile + ".bak"));
            foreach (var item in before.Where(p => p.Key != Path.GetRelativePath(directory, profile.SettingsFile)))
                Assert.Equal(item.Value, Tree()[item.Key]);
            var afterEdit = Tree();
            ui.ShowTaskbarLabels = true;
            Assert.Equal(SettingsChangeStatus.Owned, configuration.LastEdit.Status);
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            AssertTree(afterEdit);
            configuration.Apply(null);
            Assert.Equal("EditedTheme", ui.Theme);
            Assert.False(ui.EnableMenuBarAutoHide);
            Assert.Equal(AppBarEdge.Top, ui.TaskbarEdge);
            AssertTree(afterEdit);
            Assert.DoesNotContain("Configuration", File.ReadAllText(profile.SettingsFile));
        }

        [Theory]
        [InlineData("{")]
        [InlineData("{\"$version\":99}")]
        public void ProtectedProfileEditsRemainTemporaryAndNeverOverwriteOriginalTrees(string damaged)
        {
            File.WriteAllText(profile.SettingsFile, damaged);
            var before = Tree();
            var file = Open();
            using var configuration = new SettingsConfiguration(file.Settings, file.LoadedProperties, value => file.Settings = value);
            configuration.Apply(new(Labels: new(false)));
            configuration.Effective.Theme = "TemporaryTheme";
            Assert.False(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.NotEmpty(file.LastSaveError);
            configuration.Apply(null);
            Assert.Equal("TemporaryTheme", configuration.Effective.Theme);
            AssertTree(before);
        }

        [Fact]
        public void BackupRecoverySavesOnlyBaseAndPreservesBothRecoverableOriginals()
        {
            const string original = "{";
            const string backup = "{\"Theme\":\"RecoveredTheme\",\"ShowTaskbarLabels\":true}";
            File.WriteAllText(profile.SettingsFile, original);
            File.WriteAllText(profile.SettingsFile + ".bak", backup);
            var file = Open();
            Assert.Contains(nameof(Settings.Theme), file.LoadedProperties);
            using var configuration = new SettingsConfiguration(file.Settings, file.LoadedProperties, value => file.Settings = value);
            configuration.Apply(new(Labels: new(false)));
            configuration.Effective.Theme = "RecoveredEdit";
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.Equal("RecoveredEdit", Read().Theme);
            Assert.True(Read().ShowTaskbarLabels);
            Assert.Equal(backup, File.ReadAllText(profile.SettingsFile + ".bak"));
            Assert.Equal(original, File.ReadAllText(Assert.Single(Directory.GetFiles(profile.LocalDirectory, "*.recovered-*"))));
            configuration.Apply(null);
            Assert.True(configuration.Effective.ShowTaskbarLabels);
        }

        [Fact]
        public void InterruptedSafeSaveRetainsTreeAndRetryCannotPersistOverrides()
        {
            const string original = "{\"Theme\":\"OriginalTheme\",\"ShowTaskbarLabels\":true}";
            File.WriteAllText(profile.SettingsFile, original);
            var before = Tree();
            var file = Open();
            using var configuration = new SettingsConfiguration(file.Settings, file.LoadedProperties, value => file.Settings = value);
            configuration.Apply(new(Labels: new(false), Thumbnails: new(false)));
            using (var locked = new FileStream(profile.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                configuration.Effective.Theme = "RetryTheme";
                Assert.False(file.Flush(TimeSpan.FromSeconds(5)));
                Assert.NotEmpty(file.LastSaveError);
                AssertTree(before);
            }
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.Equal("RetryTheme", Read().Theme);
            Assert.True(Read().ShowTaskbarLabels);
            Assert.True(Read().EnableTaskbarThumbnails);
            Assert.Equal(original, File.ReadAllText(profile.SettingsFile + ".bak"));
            Assert.Empty(Directory.GetFiles(profile.LocalDirectory, "*.tmp-*"));
        }

        [Fact]
        public void FreshProfileUsesDefaultsUntilAnExplicitUnownedEdit()
        {
            var file = Open();
            using var configuration = new SettingsConfiguration(file.Settings, file.LoadedProperties, value => file.Settings = value);
            configuration.Apply(new(Labels: new(false)));
            Assert.False(File.Exists(profile.SettingsFile));
            configuration.Effective.Theme = "FirstSave";
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.Equal("FirstSave", Read().Theme);
            Assert.True(Read().ShowTaskbarLabels);
            configuration.Apply(null);
            Assert.True(configuration.Effective.ShowTaskbarLabels);
        }

        [Fact]
        public void RelatedBaseConflictRefusesWritesAndClearRestoresEntirePriorTree()
        {
            File.WriteAllText(profile.SettingsFile, "{\"TaskbarMode\":2,\"EnableMenuBarAutoHide\":true}");
            var before = Tree();
            var file = Open();
            using var configuration = new SettingsConfiguration(file.Settings, file.LoadedProperties, value => file.Settings = value);
            configuration.Apply(new(MenuAutoHide: new(false)));
            configuration.Effective.TaskbarEdge = AppBarEdge.Top;
            Assert.Equal(SettingsChangeStatus.Conflict, configuration.LastEdit.Status);
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            AssertTree(before);
            configuration.Apply(null);
            Assert.True(configuration.Effective.EnableMenuBarAutoHide);
            Assert.Equal(AppBarEdge.Bottom, configuration.Effective.TaskbarEdge);
            AssertTree(before);
        }

        [Fact]
        public void ValidBottomAutoHideMenuSurvivesNonBarOverrideSaveAndRealReload()
        {
            File.WriteAllText(profile.SettingsFile, "{\"MenuBarEdge\":3,\"TaskbarMode\":2,\"TaskbarEdge\":1,\"EnableMenuBarAutoHide\":true}");
            var file = Open();
            using var configuration = new SettingsConfiguration(file.Settings, file.LoadedProperties, value => file.Settings = value);
            Assert.True(configuration.PreferenceSnapshot.Bars.MenuAutoHide);
            configuration.Apply(new(Labels: new(false)));
            configuration.Effective.Theme = "BottomMenuTheme";
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            var json = File.ReadAllText(profile.SettingsFile);
            Assert.True(json.IndexOf("\"MenuBarEdge\"", StringComparison.Ordinal) < json.IndexOf("\"EnableMenuBarAutoHide\"", StringComparison.Ordinal));
            var reloaded = Open().Settings;
            Assert.True(reloaded.EnableMenuBarAutoHide);
            Assert.Equal(AppBarEdge.Bottom, reloaded.MenuBarEdge);
            Assert.Equal(AppBarEdge.Top, reloaded.TaskbarEdge);
            Assert.Equal(2, reloaded.TaskbarMode);
            Assert.True(reloaded.ShowTaskbarLabels);
            Assert.Equal("BottomMenuTheme", reloaded.Theme);
            configuration.Apply(null);
            Assert.Equal(FeatureSettings.Capture(reloaded).Bars, configuration.Snapshot.Bars);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UnsavableRuntimePointIsRejectedOnlyBySafeWriterAndCanBeRepaired(bool overridden)
        {
            File.WriteAllText(profile.SettingsFile, "{}");
            var before = Tree();
            var file = Open();
            using var configuration = new SettingsConfiguration(file.Settings, file.LoadedProperties, value => file.Settings = value);
            if (overridden) configuration.Apply(new(Labels: new(false)));
            var ui = configuration.Effective;
            ui.DesktopNavigationToolbarLocation = new System.Windows.Point(double.NaN, 0);
            Assert.False(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.NotEmpty(file.LastSaveError);
            AssertTree(before);
            Assert.True(configuration.Apply(new(Labels: new(false))).Applied);
            ui.Theme = "RepairableTheme";
            Assert.False(file.Flush(TimeSpan.FromSeconds(5)));
            AssertTree(before);
            ui.DesktopNavigationToolbarLocation = new System.Windows.Point(0.5, 0.8);
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.True(Read().ShowTaskbarLabels);
            Assert.Equal("RepairableTheme", Read().Theme);
        }
    }
}
