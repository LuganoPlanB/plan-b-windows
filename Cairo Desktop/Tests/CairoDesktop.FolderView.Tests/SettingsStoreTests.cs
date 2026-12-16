using System;
using System.IO;
using CairoDesktop.Common;
using Xunit;

namespace CairoDesktop.FolderView.Tests
{
    public sealed class SettingsStoreTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "CairoSettingsTests-" + Guid.NewGuid());
        private string PathName => Path.Combine(directory, "settings.json");

        public SettingsStoreTests() => Directory.CreateDirectory(directory);
        public void Dispose() => Directory.Delete(directory, true);

        public sealed class Preferences
        {
            public int Size { get; set; } = 42;
            public string Theme { get; set; } = "Default";
            public string[] DesktopOverlayHotKey { get; set; } = new[] { "Win", "Shift", "D" };
            public string[] CairoMenuHotKey { get; set; } = new[] { "Win", "Shift", "Z" };
        }

        [Theory]
        [InlineData("{}", 42)]
        [InlineData("{\"Size\":12}", 12)]
        [InlineData("{\"$version\":0,\"Size\":13}", 13)]
        [InlineData("{\"$version\":1,\"Size\":14}", 14)]
        public void SettingsLoadReadsLegacyAndCurrent(string json, int size)
        {
            File.WriteAllText(PathName, json);
            var store = new SettingsStore<Preferences>(PathName, new Preferences());
            Assert.Equal(size, store.Value.Size);
            Assert.True(store.CanSave);
            Assert.Equal(json, File.ReadAllText(PathName));
        }

        [Theory]
        [InlineData("null")]
        [InlineData("{")]
        [InlineData("[]")]
        [InlineData("{\"$version\":2}")]
        [InlineData("{\"$version\":-1}")]
        [InlineData("{\"$version\":\"1\"}")]
        [InlineData("{\"$version\":1,\"$version\":2}")]
        [InlineData("{\"Size\":\"bad\"}")]
        public void SettingsLoadDefaultsPreserveInvalidPrimary(string json)
        {
            File.WriteAllText(PathName, json);
            var store = new SettingsStore<Preferences>(PathName, new Preferences());
            Assert.Equal(42, store.Value.Size);
            Assert.False(store.CanSave);
            Assert.NotEmpty(store.Diagnostic);
            Assert.Equal(json, File.ReadAllText(PathName));
            var file = new SettingsFile<Preferences>(PathName, new Preferences());
            file.Settings = new Preferences { Size = 99 };
            Assert.Equal(json, File.ReadAllText(PathName));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("null")]
        [InlineData("{")]
        [InlineData("{\"$version\":2}")]
        public void SettingsLoadRecoversBackupWithoutOverwritingSources(string primary)
        {
            if (primary != null) File.WriteAllText(PathName, primary);
            const string backup = "{\"Size\":17}";
            File.WriteAllText(PathName + ".bak", backup);
            var file = new SettingsFile<Preferences>(PathName, new Preferences());
            Assert.Equal(17, file.Settings.Size);
            file.Settings = new Preferences { Size = 99 };
            Assert.Equal(backup, File.ReadAllText(PathName + ".bak"));
            if (primary == null) Assert.False(File.Exists(PathName));
            else Assert.Equal(primary, File.ReadAllText(PathName));
        }

        [Fact]
        public void SettingsLoadAbsentUsesDefaultsAndAllowsFirstSave()
        {
            var file = new SettingsFile<Preferences>(PathName, new Preferences());
            Assert.Equal(42, file.Settings.Size);
            Assert.False(File.Exists(PathName));
            file.Settings = new Preferences { Size = 18 };
            Assert.Contains("18", File.ReadAllText(PathName));
            Assert.Throws<ArgumentNullException>(() => file.Settings = null);
            Assert.Equal(18, file.Settings.Size);
        }

        [Fact]
        public void SettingsLoadRejectsNewerBackupAndInvalidDefaults()
        {
            const string backup = "{\"$version\":2,\"Size\":17}";
            File.WriteAllText(PathName + ".bak", backup);
            var store = new SettingsStore<Preferences>(PathName, new Preferences());
            Assert.False(store.CanSave);
            Assert.Equal(42, store.Value.Size);
            Assert.Equal(backup, File.ReadAllText(PathName + ".bak"));
            Assert.Throws<ArgumentException>(() => new SettingsStore<Preferences>(PathName, null));
            Assert.Throws<ArgumentException>(() => new SettingsStore<Preferences>(PathName, new Preferences(), p => false));
        }

        [Fact]
        public void SettingsLoadUsesValidationBeforePublishing()
        {
            File.WriteAllText(PathName, "{\"Size\":-1}");
            var store = new SettingsStore<Preferences>(PathName, new Preferences(), p => p.Size > 0);
            Assert.Equal(42, store.Value.Size);
            Assert.False(store.CanSave);
        }

        [Theory]
        [InlineData("{\"Theme\":null}")]
        [InlineData("{\"DesktopOverlayHotKey\":null}")]
        [InlineData("{\"DesktopOverlayHotKey\":[\"Win\"]}")]
        [InlineData("{\"CairoMenuHotKey\":[]}")]
        public void SettingsLoadRejectsMissingRequiredFields(string json)
        {
            File.WriteAllText(PathName, json);
            var store = new SettingsStore<Preferences>(PathName, new Preferences(), p =>
                SettingsValidation.RequiredFields(p.Theme, p.DesktopOverlayHotKey, p.CairoMenuHotKey));
            Assert.False(store.CanSave);
            Assert.Equal("Default", store.Value.Theme);
            Assert.Equal(json, File.ReadAllText(PathName));
        }
    }
}
