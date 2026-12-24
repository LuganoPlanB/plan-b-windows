// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using CairoDesktop.Common;
using ManagedShell.AppBar;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class FeatureSettingsProfileTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "PlanB-FeatureSettings-" + Guid.NewGuid());
        private string Profile => Path.Combine(directory, "settings.json");
        public FeatureSettingsProfileTests() => Directory.CreateDirectory(directory);
        public void Dispose() => Directory.Delete(directory, true);

        private static bool Valid(Settings value) => SettingsValidation.RequiredFields(value.Theme,
            value.DesktopOverlayHotKey, value.CairoMenuHotKey);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RetiredWinKeyPreferenceIsIgnoredWithoutChangingOtherPreferences(bool value)
        {
            File.WriteAllText(Profile, $"{{\"EnableWinKey\":{value.ToString().ToLowerInvariant()},\"TaskbarButtonWidth\":173}}");
            byte[] original = File.ReadAllBytes(Profile);
            var file = new SettingsFile<Settings>(Profile, new Settings(), Valid);
            Assert.Equal(173, file.Settings.TaskbarButtonWidth);
            Assert.DoesNotContain("EnableWinKey", JsonSerializer.Serialize(file.Settings));
            Assert.Equal(original, File.ReadAllBytes(Profile));
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"$version\":0,\"Theme\":\"SyntheticTheme\",\"TaskbarMode\":1}")]
        [InlineData("{\"$version\":1,\"TaskbarMode\":2,\"TaskbarGroupingStyle\":2,\"TaskbarMiddleClick\":1}")]
        [InlineData("{\"TaskbarMode\":99,\"ProgramsMenuLayout\":99,\"DesktopLabelPosition\":99,\"BingWallpaperStyle\":99,\"CairoBackgroundImageStyle\":99,\"TaskbarGroupingStyle\":99,\"TaskbarMiddleClick\":99,\"TaskbarMultiMonMode\":99}")]
        [InlineData("{\"TaskbarButtonWidth\":173,\"TaskbarButtonHeight\":37,\"DefaultProgramsCategory\":\"Synthetic category\",\"EnableTaskbarThumbnails\":false,\"DesktopDirectory\":null}")]
        [InlineData("{\"TaskbarMiddleClick\":1,\"EnableWinKey\":false,\"EnableDesktopOverlayHotKey\":false,\"DesktopOverlayHotKey\":[\"Ctrl\",\"Alt\",\"F7\"],\"EnableCairoMenuHotKey\":false,\"CairoMenuHotKey\":[\"Alt\",\"Shift\",\"F8\"],\"DesktopBackgroundType\":\"cairoVideoWallpaper\"}")]
        public void SupportedProfilesRoundTripAllPersistedValuesAndProjectionDoesNotWrite(string json)
        {
            File.WriteAllText(Profile, json);
            byte[] original = File.ReadAllBytes(Profile);
            var file = new SettingsFile<Settings>(Profile, new Settings(), Valid);
            string before = JsonSerializer.Serialize(file.Settings);
            var snapshot = FeatureSettings.Capture(file.Settings);
            Assert.Equal(file.Settings.TaskbarMode, snapshot.Bars.TaskbarMode.Raw);
            Assert.Equal(file.Settings.TaskbarButtonWidth, snapshot.Tasks.ButtonWidth);
            Assert.Equal(file.Settings.DefaultProgramsCategory, snapshot.Tasks.DefaultCategory);
            Assert.Equal(file.Settings.EnableTaskbarThumbnails, snapshot.Privacy.TaskPreviews);
            Assert.Equal(file.Settings.TaskbarMiddleClick, snapshot.Input.MiddleClick.Raw);
            Assert.Equal(file.Settings.EnableDesktopOverlayHotKey, snapshot.Input.OverlayHotKeyEnabled);
            Assert.Equal<string>(file.Settings.DesktopOverlayHotKey, snapshot.Input.OverlayHotKey);
            Assert.Equal(file.Settings.EnableCairoMenuHotKey, snapshot.Input.MenuHotKeyEnabled);
            Assert.Equal<string>(file.Settings.CairoMenuHotKey, snapshot.Input.MenuHotKey);
            Assert.Equal(before, JsonSerializer.Serialize(file.Settings));
            Assert.Equal(original, File.ReadAllBytes(Profile));
            Assert.Single(Directory.GetFiles(directory));
            // Explicit existing safe save is still the compatibility serializer.
            file.Settings = file.Settings;
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            var second = new SettingsFile<Settings>(Profile, new Settings(), Valid);
            Assert.Equal(before, JsonSerializer.Serialize(second.Settings));
            var reloaded = FeatureSettings.Capture(second.Settings);
            Assert.Equal(snapshot.Bars, reloaded.Bars);
            Assert.Equal(snapshot.Tasks, reloaded.Tasks);
            Assert.Equal(snapshot.Appearance, reloaded.Appearance);
            Assert.Equal(snapshot.Privacy, reloaded.Privacy);
            Assert.Equal(snapshot.Input.MiddleClick, reloaded.Input.MiddleClick);
            Assert.Equal(snapshot.Input.OverlayHotKeyEnabled, reloaded.Input.OverlayHotKeyEnabled);
            Assert.Equal<string>(snapshot.Input.OverlayHotKey, reloaded.Input.OverlayHotKey);
            Assert.Equal(snapshot.Input.MenuHotKeyEnabled, reloaded.Input.MenuHotKeyEnabled);
            Assert.Equal<string>(snapshot.Input.MenuHotKey, reloaded.Input.MenuHotKey);
            Assert.Equal(original, File.ReadAllBytes(Profile + ".bak"));
        }

        [Theory]
        [InlineData("{")]
        [InlineData("null")]
        [InlineData("{\"Theme\":null}")]
        [InlineData("{\"$version\":99}")]
        public void ProtectedRecoverySourcesStayByteIdenticalWhileReadingSnapshots(string json)
        {
            File.WriteAllText(Profile, json);
            const string backup = "{\"Theme\":\"RecoveredTheme\",\"TaskbarMode\":1}";
            File.WriteAllText(Profile + ".bak", backup);
            var file = new SettingsFile<Settings>(Profile, new Settings(), Valid);
            Assert.Equal("RecoveredTheme", FeatureSettings.Capture(file.Settings).Appearance.Theme);
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.Equal(json, File.ReadAllText(Profile));
            Assert.Equal(backup, File.ReadAllText(Profile + ".bak"));
            Assert.Equal(2, Directory.GetFiles(directory).Length);
        }

        [Theory]
        [InlineData("{\"EnableMenuBarAutoHide\":true,\"TaskbarEdge\":1,\"TaskbarMode\":2}", false, AppBarEdge.Top)]
        [InlineData("{\"TaskbarEdge\":1,\"TaskbarMode\":2,\"EnableMenuBarAutoHide\":true}", true, AppBarEdge.Bottom)]
        public void ImportPropertyOrderRetainsExistingConflictResolution(string json, bool menuAutoHide, AppBarEdge taskEdge)
        {
            File.WriteAllText(Profile, json);
            var file = new SettingsFile<Settings>(Profile, new Settings(), Valid);
            var bars = FeatureSettings.Capture(file.Settings).Bars;
            Assert.Equal(menuAutoHide, bars.MenuAutoHide);
            Assert.Equal(taskEdge, bars.TaskbarEdge);
            Assert.Equal(2, bars.TaskbarMode.Raw);
            Assert.Equal(json, File.ReadAllText(Profile));
        }

        [Fact]
        public void FreshProfileAndRejectedSourcesUseDefaultsWithoutCreatingFiles()
        {
            var fresh = new SettingsFile<Settings>(Profile, new Settings(), Valid);
            Assert.Equal("Default", FeatureSettings.Capture(fresh.Settings).Appearance.Theme);
            Assert.Empty(Directory.GetFiles(directory));
            File.WriteAllText(Profile, "{");
            var rejected = new SettingsFile<Settings>(Profile, new Settings(), Valid);
            Assert.Equal("Default", FeatureSettings.Capture(rejected.Settings).Appearance.Theme);
            rejected.Settings = rejected.Settings;
            Assert.False(rejected.Flush(TimeSpan.FromSeconds(5)));
            Assert.Equal("{", File.ReadAllText(Profile));
            Assert.Single(Directory.GetFiles(directory));
        }
    }
}
