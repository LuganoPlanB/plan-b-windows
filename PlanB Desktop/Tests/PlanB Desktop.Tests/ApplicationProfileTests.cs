// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System.IO;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class ApplicationProfileTests
    {
        [Fact]
        public void CanonicalFilesKeepProfileRootsAndStableApplicationIdentity()
        {
            var profile = new ApplicationProfile(Path.GetTempPath(), Path.GetTempPath());
            Assert.Equal("plan-b-windows", Path.GetFileName(profile.LocalDirectory));
            Assert.Equal("plan-b-windows", Path.GetFileName(profile.RoamingDirectory));
            Assert.Equal("plan-b-windows", ApplicationIdentity.Id);
            Assert.Equal(ApplicationIdentity.Id, ApplicationIdentity.MutexName);
            Assert.Equal(ApplicationIdentity.Id, ApplicationIdentity.StartupEntry);
            Assert.Equal("Plan B Windows", ApplicationIdentity.DisplayName);
            Assert.Equal("PlanBSettings.json", Path.GetFileName(profile.SettingsFile));
            Assert.Equal("PlanBStacksConfig.xml", Path.GetFileName(profile.StacksFile));
            Assert.Equal("PlanBAppConfig.xml", Path.GetFileName(profile.AppGrabberFile));
            Assert.StartsWith(profile.LocalDirectory, profile.LogsDirectory);
            Assert.StartsWith(profile.LocalDirectory, profile.ExtensionsDirectory);
        }

    }
}
