// SPDX-License-Identifier: GPL-3.0-or-later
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
        private readonly string rootName = @"Software\PlanB.Windows-startup-tests-" + Guid.NewGuid().ToString("N");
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
            ownership.SetValue("PlanBInstallerOwnershipSchema", 1, RegistryValueKind.DWord);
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
            Assert.Equal(1, ownership.GetValue("PlanBInstallerOwnershipSchema"));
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
            ownership.SetValue("PlanBInstallerOwnershipSchema", 1, RegistryValueKind.DWord);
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
            ownership.SetValue("PlanBInstallerOwnershipSchema", 1, RegistryValueKind.DWord);
            ownership.SetValue(StartupRegistration.Receipt, "retain", RegistryValueKind.String);
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, true, directory));
            Assert.False(StartupRegistration.IsEnabled(root, Executable));
            Assert.Equal("retain", ownership.GetValue(StartupRegistration.Receipt));
            using var run = root.CreateSubKey(StartupRegistration.RunKey);
            run.SetValue(ApplicationIdentity.StartupEntry, 7, RegistryValueKind.DWord);
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, false, directory));
            Assert.Equal(7, run.GetValue(ApplicationIdentity.StartupEntry));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void IdenticalPreexistingCommandDoesNotBecomeOwned(bool preview)
        {
            using var ownership = ConfigureInstaller(preview);
            using var run = root.CreateSubKey(StartupRegistration.RunKey);
            run.SetValue(ApplicationIdentity.StartupEntry, Command, RegistryValueKind.String);
            StartupRegistration.Update(root, Executable, true, directory);
            Assert.Equal(Command, run.GetValue(ApplicationIdentity.StartupEntry));
            Assert.Null(ownership.GetValue(preview ? StartupRegistration.PreviewReceipt : StartupRegistration.Receipt));
        }

        [Fact]
        public void PreviewSettingsAcquiresOnlyAnAbsentValueAndPreservesALaterEdit()
        {
            using var ownership = ConfigureInstaller(true);
            StartupRegistration.Update(root, Executable, true, directory);
            Assert.Equal(Command, ownership.GetValue(StartupRegistration.PreviewReceipt));
            using var run = root.OpenSubKey(StartupRegistration.RunKey, true);
            run.SetValue(ApplicationIdentity.StartupEntry, "unrelated.exe --keep", RegistryValueKind.String);
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, false, directory));
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, true, directory));
            Assert.Equal("unrelated.exe --keep", run.GetValue(ApplicationIdentity.StartupEntry));
            Assert.Equal(Command, ownership.GetValue(StartupRegistration.PreviewReceipt));
        }

        [Theory]
        [InlineData(RegistryValueKind.ExpandString)]
        [InlineData(RegistryValueKind.String)]
        public void DisablingInstallerStartupRestoresOriginalTextAndType(RegistryValueKind kind)
        {
            using var ownership = ConfigureInstaller(true);
            ownership.SetValue("StartupOwned", Command, RegistryValueKind.String);
            ownership.SetValue("StartupType", (int)kind, RegistryValueKind.DWord);
            // NSIS stores the unexpanded text as REG_SZ and retains the original
            // registry kind separately in StartupType for exact restoration.
            ownership.SetValue("StartupPrevious", "%WINDIR%\\explorer.exe --keep", RegistryValueKind.String);
            StartupRegistration.Update(root, Executable, true, directory);
            Assert.True(StartupRegistration.IsEnabled(root, Executable));
            Assert.Null(ownership.GetValue(StartupRegistration.PreviewReceipt));
            Assert.Equal("%WINDIR%\\explorer.exe --keep", ownership.GetValue("StartupPrevious", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            Assert.Equal(RegistryValueKind.String, ownership.GetValueKind("StartupPrevious"));
            StartupRegistration.Update(root, Executable, false, directory);
            using var run = root.OpenSubKey(StartupRegistration.RunKey);
            Assert.Equal(kind, run.GetValueKind(ApplicationIdentity.StartupEntry));
            Assert.Equal("%WINDIR%\\explorer.exe --keep", run.GetValue(ApplicationIdentity.StartupEntry, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            Assert.Equal(new[] { "DesktopStartupReceiptSchema" }, ownership.GetValueNames());
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, true, directory));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DisablingInstallerStartupDoesNotRestorePlanBOrLeaveTwoReceipts(bool identical)
        {
            using var ownership = ConfigureInstaller(true);
            ownership.SetValue("StartupOwned", Command);
            ownership.SetValue("StartupType", identical ? 1 : 0);
            if (identical) ownership.SetValue("StartupPrevious", Command);
            StartupRegistration.Update(root, Executable, true, directory);
            StartupRegistration.Update(root, Executable, false, directory);
            Assert.False(StartupRegistration.IsEnabled(root, Executable));
            Assert.Equal(new[] { "DesktopStartupReceiptSchema" }, ownership.GetValueNames());
            StartupRegistration.Update(root, Executable, true, directory);
            Assert.Equal(Command, ownership.GetValue(StartupRegistration.PreviewReceipt));
            Assert.Null(ownership.GetValue("StartupOwned"));
        }

        [Fact]
        public void DisablingInstallerStartupPreservesIndependentDeletionOrEdit()
        {
            using var ownership = ConfigureInstaller(true);
            ownership.SetValue("StartupOwned", Command);
            ownership.SetValue("StartupType", 1);
            ownership.SetValue("StartupPrevious", "before");
            using var run = root.CreateSubKey(StartupRegistration.RunKey);
            StartupRegistration.Update(root, Executable, false, directory);
            Assert.Null(run.GetValue(ApplicationIdentity.StartupEntry));
            run.SetValue(ApplicationIdentity.StartupEntry, "after");
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, false, directory));
            Assert.Equal("after", run.GetValue(ApplicationIdentity.StartupEntry));
            Assert.Equal("before", ownership.GetValue("StartupPrevious"));
        }

        [Theory]
        [InlineData("StartupType", "1")]
        [InlineData("StartupType", 0)]
        [InlineData("StartupType", 3)]
        [InlineData("StartupPrevious", 1)]
        [InlineData("StartupOwned", "other")]
        [InlineData("DesktopStartupOwned", "duplicate")]
        public void InvalidInstallerReceiptKeepsLiveCommandAndRecoveryData(string name, object value)
        {
            using var ownership = ConfigureInstaller(true);
            ownership.SetValue("StartupOwned", Command);
            ownership.SetValue("StartupType", 1);
            ownership.SetValue("StartupPrevious", "before");
            ownership.SetValue(name, name == StartupRegistration.PreviewReceipt ? Command : value);
            using var run = root.CreateSubKey(StartupRegistration.RunKey);
            run.SetValue(ApplicationIdentity.StartupEntry, Command);
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, false, directory));
            Assert.Equal(Command, run.GetValue(ApplicationIdentity.StartupEntry));
            Assert.NotNull(ownership.GetValue("StartupPrevious"));
        }

        [Fact]
        public void AmbiguousInstallerCohortsAndIncompletePreviewReceiptsRefuseWithoutWritingRun()
        {
            using var preview = ConfigureInstaller(true);
            preview.SetValue("StartupOwned", Command, RegistryValueKind.String);
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, true, directory));
            Assert.False(StartupRegistration.IsEnabled(root, Executable));
            preview.DeleteValue("StartupOwned");
            using var release = ConfigureInstaller(false);
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, true, directory));
            Assert.False(StartupRegistration.IsEnabled(root, Executable));
            Assert.Null(preview.GetValue(StartupRegistration.PreviewReceipt));
            Assert.Null(release.GetValue(StartupRegistration.Receipt));
        }

        private RegistryKey ConfigureInstaller(bool preview)
        {
            if (!preview)
            {
                var key = root.CreateSubKey(StartupRegistration.OwnershipKey);
                key.SetValue("PlanBInstallerOwnershipSchema", 1, RegistryValueKind.DWord);
                return key;
            }
            using var registration = root.CreateSubKey(@"Software\PlanB.Windows");
            registration.SetValue("Install_Dir", directory, RegistryValueKind.String);
            var ownership = root.CreateSubKey(StartupRegistration.PreviewOwnershipKey);
            ownership.SetValue("DesktopStartupReceiptSchema", 1, RegistryValueKind.DWord);
            return ownership;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MissingInstalledCohortMarkerDoesNotCreateAnUnownedStartupCommand(bool preview)
        {
            using var ownership = ConfigureInstaller(preview);
            ownership.DeleteValue(preview ? "DesktopStartupReceiptSchema" : "PlanBInstallerOwnershipSchema");
            if (!preview)
            {
                using var registration = root.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PlanB.Windows_is1");
                registration.SetValue("InstallLocation", directory, RegistryValueKind.String);
            }
            Assert.Throws<IOException>(() => StartupRegistration.Update(root, Executable, true, directory));
            Assert.False(StartupRegistration.IsEnabled(root, Executable));
            Assert.Null(ownership.GetValue(preview ? StartupRegistration.PreviewReceipt : StartupRegistration.Receipt));
        }
    }
}
