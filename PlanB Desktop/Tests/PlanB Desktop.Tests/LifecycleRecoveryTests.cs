// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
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
        public void FailedHealthyResetRetainsDurableBudgetAndBlocksUnreservedLaunch()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var now = DateTime.UtcNow;
                var state = new LifecycleRecovery(path, () => now);
                int launches = 0;
                Assert.True(state.TryRestart(_ => { launches++; return true; }));
                string stateFile = Path.Combine(path, "recovery-state.json");
                string reserved = File.ReadAllText(stateFile);
                Assert.Contains("\"Attempts\":1", reserved);
                Directory.CreateDirectory(stateFile + ".tmp");

                state.Healthy(TimeSpan.FromSeconds(60));

                Assert.True(state.IsRecovery);
                Assert.Equal(reserved, File.ReadAllText(stateFile));
                string journal = File.ReadAllText(Path.Combine(path, "lifecycle.jsonl"));
                Assert.Contains("state write failed", journal);
                Assert.DoesNotContain("restart budget reset", journal);
                Assert.False(state.TryRestart(_ => { launches++; return true; }));
                var restarted = new LifecycleRecovery(path, () => now);
                Assert.False(restarted.TryRestart(_ => { launches++; return true; }));
                Assert.True(restarted.IsRecovery);
                Assert.Equal(1, launches);
                Assert.Equal(reserved, File.ReadAllText(stateFile));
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
