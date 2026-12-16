using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using CairoDesktop.Common;
using Xunit;

namespace CairoDesktop.Tests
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
            Assert.Equal(primary != "{\"$version\":2}", file.Flush(TimeSpan.FromSeconds(5)));
            Assert.Equal(backup, File.ReadAllText(PathName + ".bak"));
            if (primary == "{\"$version\":2}") Assert.Equal(primary, File.ReadAllText(PathName));
            else
            {
                Assert.Equal(99, JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PathName)).Size);
                if (primary != null)
                    Assert.Equal(primary, File.ReadAllText(Assert.Single(Directory.GetFiles(directory, "*.recovered-*"))));
            }
        }

        [Fact]
        public void SettingsLoadAbsentUsesDefaultsAndAllowsFirstSave()
        {
            var file = new SettingsFile<Preferences>(PathName, new Preferences());
            Assert.Equal(42, file.Settings.Size);
            Assert.False(File.Exists(PathName));
            file.Settings = new Preferences { Size = 18 };
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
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

        [Theory]
        [InlineData("before-write")]
        [InlineData("before-replace")]
        [InlineData("cancel")]
        public void SettingsAtomicFailuresPreservePriorAndRetry(string failure)
        {
            const string original = "{\"Size\":12}";
            File.WriteAllText(PathName, original);
            using var cancel = new CancellationTokenSource();
            Assert.ThrowsAny<Exception>(() => SettingsAtomicWrite.Commit(PathName, "{\"Size\":19}", new Preferences(), null,
                cancel.Token, phase =>
                {
                    if (failure == phase) throw new UnauthorizedAccessException("injected denied write");
                    if (failure == "cancel" && phase == "before-replace") cancel.Cancel();
                }));
            Assert.Equal(original, File.ReadAllText(PathName));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp-*"));
            SettingsAtomicWrite.Commit(PathName, "{\"Size\":19}", new Preferences(), null);
            Assert.Equal(original, File.ReadAllText(PathName + ".bak"));
            Assert.Equal(19, JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PathName)).Size);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SettingsAtomicProtectsFutureFormatsAtCommit(bool backup)
        {
            File.WriteAllText(PathName, "{\"Size\":12}");
            string protectedPath = backup ? PathName + ".bak" : PathName;
            const string future = "{\"$version\":99}";
            Assert.Throws<IOException>(() => SettingsAtomicWrite.Commit(PathName, "{\"Size\":19}", new Preferences(), null,
                phase: phase => { if (phase == "before-replace") File.WriteAllText(protectedPath, future); }));
            Assert.Equal(future, File.ReadAllText(protectedPath));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp-*"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SettingsQueuedWritesCoalesceAndFlushWithoutHoldingIoLock(bool failFirst)
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            int calls = 0;
            var writer = new SettingsWriter(json =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    entered.Set();
                    if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("test gate");
                    if (failFirst) throw new IOException("injected first failure");
                }
                SettingsAtomicWrite.Commit(PathName, json, new Preferences(), null);
            });
            try
            {
                writer.Enqueue("{\"Size\":1}");
                Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
                var producer = Task.Run(() => { for (int i = 2; i <= 100; i++) writer.Enqueue("{\"Size\":" + i + "}"); });
                Assert.True(producer.Wait(TimeSpan.FromSeconds(2)));
                Assert.False(writer.Flush(TimeSpan.FromMilliseconds(20)));
                using var canceled = new CancellationTokenSource();
                canceled.Cancel();
                Assert.False(writer.Flush(TimeSpan.FromSeconds(1), canceled.Token));
            }
            finally
            {
                release.Set();
                Assert.True(writer.Flush(TimeSpan.FromSeconds(5)));
            }
            Assert.Equal(100, JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PathName)).Size);
            Assert.Equal(2, calls);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp-*"));
        }

        [Fact]
        public void SettingsQueueRetriesFailureOnFlushAndSupportsSequentialBursts()
        {
            int calls = 0;
            using var failed = new ManualResetEventSlim();
            var writer = new SettingsWriter(json =>
            {
                if (Interlocked.Increment(ref calls) == 1) { failed.Set(); throw new IOException("injected"); }
                SettingsAtomicWrite.Commit(PathName, json, new Preferences(), null);
            });
            writer.Enqueue("{\"Size\":1}");
            Assert.True(failed.Wait(TimeSpan.FromSeconds(5)));
            // First flush may observe the failing attempt before its handoff.
            writer.Flush(TimeSpan.FromSeconds(5));
            Assert.True(writer.Flush(TimeSpan.FromSeconds(5)));
            for (int i = 2; i < 10; i++)
            {
                writer.Enqueue("{\"Size\":" + i + "}");
                Assert.True(writer.Flush(TimeSpan.FromSeconds(5)));
            }
            Assert.Equal(9, JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PathName)).Size);
        }

        [Fact]
        public void SettingsInvalidEditsFailFlushUntilSuperseded()
        {
            var file = new SettingsFile<Preferences>(PathName, new Preferences(), p => p.Size > 0);
            file.Settings = new Preferences { Size = -1 };
            Assert.False(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.NotEmpty(file.LastSaveError);
            Assert.False(File.Exists(PathName));
            file.Settings = new Preferences { Size = 24 };
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.Null(file.LastSaveError);
        }

        public sealed class Unserializable
        {
            public bool Fail;
            public int Value { get => Fail ? throw new InvalidOperationException("injected getter") : 1; set { } }
        }

        [Fact]
        public void SettingsSerializationFailureCannotReportSuccessfulFlush()
        {
            var file = new SettingsFile<Unserializable>(PathName, new Unserializable());
            file.Settings = new Unserializable { Fail = true };
            Assert.False(file.Flush(TimeSpan.FromSeconds(5)));
            Assert.NotEmpty(file.LastSaveError);
            file.Settings = new Unserializable();
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void SettingsUnreadableOriginalRemainsProtected()
        {
            File.WriteAllText(PathName, "{\"Size\":12}");
            File.WriteAllText(PathName + ".bak", "{\"Size\":13}");
            using (var locked = new FileStream(PathName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var store = new SettingsStore<Preferences>(PathName, new Preferences());
                Assert.False(store.CanSave);
                Assert.False(store.CanRecover);
                Assert.Throws<IOException>(() => SettingsAtomicWrite.Commit(PathName, "{}", new Preferences(), null));
                Assert.Empty(Directory.GetFiles(directory, "*.tmp-*"));
            }
            Assert.Equal(12, JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PathName)).Size);
        }
    }
}
