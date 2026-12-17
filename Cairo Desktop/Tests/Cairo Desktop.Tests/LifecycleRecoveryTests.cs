using System;
using System.IO;
using CairoDesktop.Common;
using Xunit;

namespace CairoDesktop.Tests
{
    [Collection("Lifecycle")]
    public class LifecycleRecoveryTests
    {
        [Fact]
        public void RepeatedRenderFailureAcrossProcessesConvergesOnRecovery()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                DateTime now = DateTime.UtcNow;
                int launches = 0;
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    var state = new LifecycleRecovery(path, () => now);
                    bool? recoveryLaunch = null;
                    Assert.True(state.TryRestart(recovery => { launches++; recoveryLaunch = recovery; return true; }));
                    Assert.Equal(attempt == 3, recoveryLaunch);
                }
                var final = new LifecycleRecovery(path, () => now);
                Assert.True(final.IsRecovery);
                Assert.False(final.TryRestart(_ => { launches++; return true; }));
                final.Healthy(TimeSpan.FromMinutes(10));
                Assert.True(new LifecycleRecovery(path, () => now).IsRecovery);
                Assert.Equal(3, launches);
            }
            finally { Directory.Delete(path, true); }
        }

        [Theory]
        [InlineData("theme load failed")]
        [InlineData("extension initialization failed")]
        public void BadThemeAndExtensionInitializationPersistBypassWithoutChangingUserData(string reason)
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var state = new LifecycleRecovery(path, () => DateTime.UtcNow);
                File.WriteAllText(Path.Combine(path, "settings.json"), "user settings");
                state.RequireRecovery(reason);
                Assert.True(new LifecycleRecovery(path, () => DateTime.UtcNow).IsRecovery);
                Assert.Equal("user settings", File.ReadAllText(Path.Combine(path, "settings.json")));
                Assert.Contains(reason, File.ReadAllText(Path.Combine(path, "lifecycle.jsonl")));
            }
            finally { Directory.Delete(path, true); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FailedLaunchIsObservableAndRetainsCurrentProcess(bool throws)
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var state = new LifecycleRecovery(path, () => DateTime.UtcNow);
                Assert.False(state.TryRestart(_ => throws ? throw new FileNotFoundException() : false));
                Assert.True(state.IsRecovery);
                Assert.True(new LifecycleRecovery(path, () => DateTime.UtcNow).IsRecovery);
                Assert.Contains("launch failed", File.ReadAllText(Path.Combine(path, "lifecycle.jsonl")));
            }
            finally { Directory.Delete(path, true); }
        }

        [Fact]
        public void WindowExpiryAndHealthyResetAllowNewBudgetButShortStartupDoesNot()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var now = DateTime.UtcNow;
                var state = new LifecycleRecovery(path, () => now);
                Assert.True(state.TryRestart(_ => true));
                state.Healthy(TimeSpan.FromSeconds(59));
                Assert.Contains("\"Attempts\":1", File.ReadAllText(Path.Combine(path,"recovery-state.json")));
                state.Healthy(TimeSpan.FromSeconds(60));
                Assert.Contains("\"Attempts\":0", File.ReadAllText(Path.Combine(path,"recovery-state.json")));
                Assert.True(state.TryRestart(_ => true));
                now += TimeSpan.FromMinutes(3);
                Assert.True(new LifecycleRecovery(path, () => now).TryRestart(recovery => !recovery));
                File.WriteAllText(Path.Combine(path,"recovery-state.json"), "invalid json");
                Assert.True(new LifecycleRecovery(path, () => now).IsRecovery);
            }
            finally { Directory.Delete(path, true); }
        }
    }
}
