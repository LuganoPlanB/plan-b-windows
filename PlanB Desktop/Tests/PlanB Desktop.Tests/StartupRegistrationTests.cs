// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using Microsoft.Win32;
using PlanBDesktop.Common;
using Xunit;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;

namespace PlanBDesktop.Tests
{
    public sealed class StartupRegistrationTests : IDisposable
    {
        private readonly string rootName = @"Software\plan-b-windows-startup-tests-" + Guid.NewGuid().ToString("N");
        private readonly RegistryKey root;
        private readonly string directory = Path.Combine(Path.GetTempPath(), "PlanB-startup-test");
        private string Executable => Path.Combine(directory, "PlanBDesktop.exe");
        private string Command => "\"" + Executable + "\"";
        public StartupRegistrationTests() => root = Registry.CurrentUser.CreateSubKey(rootName);
        public void Dispose() { root.Dispose(); Registry.CurrentUser.DeleteSubKeyTree(rootName, false); }

        [Fact]
        public void InstalledOptInAndOptOutOwnOnlyTheExactCommand()
        {
            using var ownership = root.CreateSubKey(StartupRegistration.OwnershipKey);
            using var install = root.CreateSubKey(StartupRegistration.InstallKey);
            install.SetValue("InstallLocation", directory + Path.DirectorySeparatorChar);
            using var run = root.CreateSubKey(StartupRegistration.RunKey);
            run.SetValue("Unrelated", "keep", RegistryValueKind.String);
            StartupRegistration.Update(root, Executable, true, directory);
            Assert.True(StartupRegistration.IsEnabled(root, Executable));
            Assert.Equal(Command, ownership.GetValue(StartupRegistration.Receipt));
            StartupRegistration.Update(root, Executable, true, directory);
            StartupRegistration.Update(root, Executable, false, directory);
            Assert.Null(run.GetValue(ApplicationIdentity.StartupEntry));
            Assert.Null(ownership.GetValue(StartupRegistration.Receipt));
            Assert.Equal("keep", run.GetValue("Unrelated"));

        }

        [Theory]
        [InlineData("\"C:\\unrelated.exe\" --keep", RegistryValueKind.String)]
        [InlineData("%WINDIR%\\explorer.exe", RegistryValueKind.ExpandString)]
        [InlineData("PlanBDesktop.exe", RegistryValueKind.String)]
        public void AForeignCommandIsPreservedForEitherCheckboxAction(string value, RegistryValueKind kind)
        {
            using var run = root.CreateSubKey(StartupRegistration.RunKey);
            run.SetValue(ApplicationIdentity.StartupEntry, value, kind);
            Assert.False(StartupRegistration.IsEnabled(root, Executable));
            foreach (bool enabled in new[] { false, true })
            {
                Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, enabled, directory));
                Assert.Equal(value, run.GetValue(ApplicationIdentity.StartupEntry, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                Assert.Equal(kind, run.GetValueKind(ApplicationIdentity.StartupEntry));
            }
        }

        [Fact]
        public void PortableOrDifferentDirectoryDoesNotAcquireInstallerOwnership()
        {
            using var ownership = root.CreateSubKey(StartupRegistration.OwnershipKey);
            using var install = root.CreateSubKey(StartupRegistration.InstallKey);
            install.SetValue("InstallLocation", directory + Path.DirectorySeparatorChar);
            StartupRegistration.Update(root, Executable, true, directory + "-different");
            Assert.True(StartupRegistration.IsEnabled(root, Executable));
            Assert.Null(ownership.GetValue(StartupRegistration.Receipt));
            StartupRegistration.Update(root, Executable, false, directory + "-different");
            Assert.False(StartupRegistration.IsEnabled(root, Executable));
        }

        [Fact]
        public void ChangedReceiptAndNonStringRunNeverGetOverwritten()
        {
            using var ownership = root.CreateSubKey(StartupRegistration.OwnershipKey);
            using var install = root.CreateSubKey(StartupRegistration.InstallKey);
            install.SetValue("InstallLocation", directory + Path.DirectorySeparatorChar);
            ownership.SetValue(StartupRegistration.Receipt, "retain", RegistryValueKind.String);
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, true, directory));
            Assert.False(StartupRegistration.IsEnabled(root, Executable));
            Assert.Equal("retain", ownership.GetValue(StartupRegistration.Receipt));
            using var run = root.CreateSubKey(StartupRegistration.RunKey);
            run.SetValue(ApplicationIdentity.StartupEntry, 7, RegistryValueKind.DWord);
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, false, directory));
            Assert.Equal(7, run.GetValue(ApplicationIdentity.StartupEntry));
        }

        [Fact]
        public void IdenticalPreexistingCommandDoesNotBecomeOwned()
        {
            using var install = root.CreateSubKey(StartupRegistration.InstallKey);
            install.SetValue("InstallLocation", directory);
            using var run = root.CreateSubKey(StartupRegistration.RunKey);
            run.SetValue(ApplicationIdentity.StartupEntry, Command, RegistryValueKind.String);
            StartupRegistration.Update(root, Executable, true, directory);
            Assert.Equal(Command, run.GetValue(ApplicationIdentity.StartupEntry));
            Assert.Null(root.OpenSubKey(StartupRegistration.OwnershipKey));
        }

    }
}
