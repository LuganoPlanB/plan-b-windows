using System;
using System.IO;
using System.Threading;
using CairoDesktop.Common;
using ApplicationIdentity = CairoDesktop.Common.ApplicationIdentity;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class ApplicationProfileTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "CairoProfileTests-" + Guid.NewGuid());
        public void Dispose() => Directory.Delete(root, true);

        [Fact]
        public void CleanStartAndRepeatImportPreserveBothProfiles()
        {
            string local = Path.Combine(root, "local"), roaming = Path.Combine(root, "roaming");
            Directory.CreateDirectory(Path.Combine(local, "Cairo Desktop"));
            Directory.CreateDirectory(roaming);
            string[] sources = { Path.Combine(local, "Cairo Desktop", "settings.json"),
                Path.Combine(roaming, "CairoStacksConfig.xml"), Path.Combine(roaming, "CairoAppConfig.xml") };
            foreach (string source in sources) File.WriteAllText(source, "original:" + source);
            var profile = new ApplicationProfile(local, roaming);
            Assert.StartsWith(profile.LocalDirectory, profile.LogsDirectory);
            Assert.StartsWith(profile.LocalDirectory, profile.ExtensionsDirectory);
            Assert.Equal(ApplicationIdentity.Id, ApplicationIdentity.StartupEntry);
            Assert.NotEqual("CairoShell", ApplicationIdentity.MutexName);
            profile.EnsureDirectories();
            Assert.False(File.Exists(profile.SettingsFile));
            Assert.False(File.Exists(profile.StacksFile));
            Assert.False(File.Exists(profile.AppGrabberFile));
            Assert.Equal(3, profile.ImportUpstream());
            string[] targets = { profile.SettingsFile, profile.StacksFile, profile.AppGrabberFile };
            for (int i = 0; i < targets.Length; i++)
            {
                Assert.Equal(File.ReadAllBytes(sources[i]), File.ReadAllBytes(targets[i]));
                Assert.Equal(File.ReadAllBytes(sources[i]), File.ReadAllBytes(targets[i] + ".upstream-backup"));
            }
            File.WriteAllText(profile.SettingsFile, "fork edit");
            Assert.Equal(0, profile.ImportUpstream());
            Assert.Equal("fork edit", File.ReadAllText(profile.SettingsFile));
            foreach (string source in sources) Assert.Equal("original:" + source, File.ReadAllText(source));
        }

        [Fact]
        public void ExistingForkFileWinsDuringFirstImport()
        {
            var profile = new ApplicationProfile(Path.Combine(root, "local"), Path.Combine(root, "roaming"));
            profile.EnsureDirectories();
            Directory.CreateDirectory(Path.Combine(root, "local", "Cairo Desktop"));
            File.WriteAllText(Path.Combine(root, "local", "Cairo Desktop", "settings.json"), "upstream");
            File.WriteAllText(profile.SettingsFile, "fork");
            Assert.Equal(0, profile.ImportUpstream());
            Assert.Equal("fork", File.ReadAllText(profile.SettingsFile));
            Assert.False(File.Exists(profile.SettingsFile + ".upstream-backup"));
        }

        [Fact]
        public void DuplicateInstanceUsesForkMutex()
        {
            Directory.CreateDirectory(root);
            string name = ApplicationIdentity.MutexName + ".Tests." + Guid.NewGuid();
            Assert.True(ApplicationIdentity.TryAcquireInstance(name, out var first));
            using (first)
            {
                try
                {
                    bool secondCreated = ApplicationIdentity.TryAcquireInstance(name, out var duplicate);
                    using (duplicate) Assert.False(secondCreated);
                }
                finally { first.ReleaseMutex(); }
            }
        }
    }
}
