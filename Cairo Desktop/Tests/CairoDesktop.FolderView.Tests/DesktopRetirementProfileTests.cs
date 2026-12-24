// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using CairoDesktop.Common;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class DesktopRetirementProfileTests
    {
        private static readonly string[] Retired = {
            "EnableDesktop", "EnableDynamicDesktop", "FoldersOpenDesktopOverlay", "DesktopNavigationToolbarLocation",
            "DesktopDirectory", "DesktopLabelPosition", "DesktopIconSize", "EnableDesktopOverlayHotKey", "DesktopOverlayHotKey",
            "DesktopBackgroundType", "BingWallpaperStyle", "CairoBackgroundImagePath", "CairoBackgroundImageStyle", "CairoBackgroundVideoPath"
        };

        [Fact]
        public void DesktopOptionsAreAbsentFromTheCurrentSettingsContract()
        {
            var properties = typeof(Settings).GetProperties().Select(p => p.Name).ToArray();
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(new Settings()));
            foreach (string key in Retired)
            {
                Assert.DoesNotContain(key, properties);
                Assert.False(json.RootElement.TryGetProperty(key, out _));
            }
        }

        [Fact]
        public void EveryShippedLocaleRetiresDesktopLabelsAndKeepsSharedFileCommands()
        {
            var language = typeof(Settings).Assembly.GetType("CairoDesktop.Common.Localization.Language", throwOnError: true);
            var dictionaries = language.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Where(field => field.FieldType == typeof(System.Collections.Generic.Dictionary<string, string>)).ToArray();
            Assert.Equal(19, dictionaries.Length);
            string[] shared = { "sDesktop_DeleteInfo", "sDesktop_DeleteTitle", "sDesktop_DisplaySettings", "sDesktop_Personalize" };
            foreach (var field in dictionaries)
            {
                var strings = (System.Collections.Generic.Dictionary<string, string>)field.GetValue(null);
                Assert.DoesNotContain(strings.Keys, key => key.StartsWith("sSettings_Desktop", StringComparison.Ordinal) ||
                    key.StartsWith("sWelcome_Desktop", StringComparison.Ordinal) || key.StartsWith("sWelcome_DynamicDesktop", StringComparison.Ordinal) ||
                    (key.StartsWith("sDesktop_", StringComparison.Ordinal) && !shared.Contains(key)) ||
                    key is "sTaskbar_DesktopOverlayToolTip" or "sSettings_General_FoldersOpenDesktopOverlay" or "sCommand_OpenDesktopOverlay" or "sCommand_CloseDesktopOverlay" or "sStacks_OpenOnDesktop");
                Assert.All(shared.Where(key => field.Name == "en_US" || key != "sDesktop_DisplaySettings"), key => Assert.True(strings.TryGetValue(key, out string value) && !string.IsNullOrWhiteSpace(value), field.Name + ":" + key));
            }
        }

        [Theory]
        [InlineData("true")]
        [InlineData("null")]
        [InlineData("{\"obsolete\":true}")]
        public void OldDesktopOptionsAreIgnoredAndDoNotInvalidateRetainedPreferences(string retiredValue)
        {
            string root = Path.Combine(Path.GetTempPath(), "PlanB-DesktopRetirement-" + Guid.NewGuid());
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, "settings.json");
            string original = "{" + string.Join(",", Retired.Select(key => JsonSerializer.Serialize(key) + ":" + retiredValue)) +
                ",\"Theme\":\"SyntheticTheme\",\"TaskbarButtonWidth\":173,\"EnableTaskbarThumbnails\":false,\"CairoMenuHotKey\":[\"Ctrl\",\"Alt\",\"F7\"]}";
            try
            {
                File.WriteAllText(path, original);
                var store = new SettingsFile<Settings>(path, new Settings(), s => SettingsValidation.RequiredFields(s.Theme, s.CairoMenuHotKey));
                Assert.Equal("SyntheticTheme", store.Settings.Theme);
                Assert.Equal(173, store.Settings.TaskbarButtonWidth);
                Assert.False(store.Settings.EnableTaskbarThumbnails);
                Assert.Equal(new[] { "Ctrl", "Alt", "F7" }, store.Settings.CairoMenuHotKey);
                Assert.Equal(original, File.ReadAllText(path));
                store.Settings = store.Settings;
                Assert.True(store.Flush(TimeSpan.FromSeconds(5)));
                Assert.Equal(original, File.ReadAllText(path + ".bak"));
                using var saved = JsonDocument.Parse(File.ReadAllText(path));
                foreach (string key in Retired) Assert.False(saved.RootElement.TryGetProperty(key, out _));
                var reloaded = new SettingsFile<Settings>(path, new Settings(), s => SettingsValidation.RequiredFields(s.Theme, s.CairoMenuHotKey));
                Assert.Equal(JsonSerializer.Serialize(store.Settings), JsonSerializer.Serialize(reloaded.Settings));
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
