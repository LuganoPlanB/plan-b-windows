// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Microsoft.Win32;

namespace PlanBDesktop.Common
{
    internal static class StartupRegistration
    {
        internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string OwnershipKey = @"Software\PlanB.Windows\InstallerOwnership";
        internal const string Receipt = "PlanBStartupCommand";
        internal const string PreviewOwnershipKey = @"Software\PlanB.Windows\Ownership";
        internal const string PreviewReceipt = "DesktopStartupOwned";

        internal static bool IsEnabled(RegistryKey user, string executable)
        {
            using var run = user.OpenSubKey(RunKey);
            return IsExactCommand(run, ApplicationIdentity.StartupEntry, Command(executable));
        }

        internal static void Update(RegistryKey user, string executable, bool enabled,
            string installedDirectory = null)
        {
            string command = Command(executable);
            using var existing = user.OpenSubKey(RunKey, true);
            bool present = Array.Exists(existing?.GetValueNames() ?? Array.Empty<string>(),
                name => string.Equals(name, ApplicationIdentity.StartupEntry, StringComparison.OrdinalIgnoreCase));
            if (present && !IsExactCommand(existing, ApplicationIdentity.StartupEntry, command))
                throw new IOException("Another startup command uses the Plan-B entry. It was preserved; review it before changing this setting.");

            using var ownership = user.OpenSubKey(OwnershipKey, true);
            using var preview = user.OpenSubKey(PreviewOwnershipKey, true);
            using var registration = user.OpenSubKey(@"Software\PlanB.Windows");
            using var publicRegistration = user.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PlanB.Windows_is1");
            installedDirectory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", ApplicationIdentity.Id);
            bool installed = string.Equals(Path.GetDirectoryName(Path.GetFullPath(executable)),
                Path.GetFullPath(installedDirectory).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) &&
                ownership?.GetValue("PlanBInstallerOwnershipSchema") is int schema && schema == 1;
            bool previewInstalled = preview?.GetValue("DesktopStartupReceiptSchema") is int previewSchema && previewSchema == 1 &&
                registration?.GetValue("Install_Dir") is string previewDirectory &&
                string.Equals(Path.GetFullPath(previewDirectory).TrimEnd(Path.DirectorySeparatorChar),
                    Path.GetDirectoryName(Path.GetFullPath(executable)), StringComparison.OrdinalIgnoreCase);
            bool publicLocation = string.Equals(Path.GetDirectoryName(Path.GetFullPath(executable)),
                Path.GetFullPath(installedDirectory).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
            bool previewLocation = registration?.GetValue("Install_Dir") is string registeredDirectory &&
                string.Equals(Path.GetFullPath(registeredDirectory).TrimEnd(Path.DirectorySeparatorChar),
                    Path.GetDirectoryName(Path.GetFullPath(executable)), StringComparison.OrdinalIgnoreCase);
            if (publicRegistration != null && publicLocation && !installed || previewLocation && !previewInstalled)
                throw new IOException("The installed startup ownership marker is missing or changed. The startup command was preserved; review installer recovery instructions.");
            if (installed && previewInstalled)
                throw new IOException("Installer ownership is ambiguous. The startup command was preserved.");
            RegistryKey receiptOwner = installed ? ownership : previewInstalled ? preview : null;
            string receiptName = installed ? Receipt : PreviewReceipt;
            bool priorValueOwned = previewInstalled && HasValue(preview, "StartupOwned");
            string previous = null;
            RegistryValueKind previousKind = RegistryValueKind.None;
            if (previewInstalled && !priorValueOwned && (HasValue(preview, "StartupPrevious") || HasValue(preview, "StartupType")))
                throw new IOException("The installer's startup receipt is incomplete. It was preserved.");
            if (priorValueOwned)
            {
                if (!IsExactCommand(preview, "StartupOwned", command) || HasValue(preview, PreviewReceipt))
                    throw new IOException("The installer's saved startup ownership changed or is ambiguous. It was preserved.");
                // NSIS keeps unexpanded prior text as REG_SZ; StartupType is
                // the original kind that its uninstaller restores separately.
                if (preview.GetValue("StartupType") is not int previousType || previousType is < 0 or > 2 ||
                    HasValue(preview, "StartupPrevious") != (previousType != 0))
                    throw new IOException("The installer's saved startup recovery information is incomplete. It was preserved.");
                if (previousType != 0)
                {
                    if (preview.GetValueKind("StartupPrevious") != RegistryValueKind.String ||
                        preview.GetValue("StartupPrevious", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string text)
                        throw new IOException("The installer's saved startup command is invalid. It was preserved.");
                    previous = text;
                    previousKind = (RegistryValueKind)previousType;
                }
            }
            if (HasValue(receiptOwner, receiptName) && !IsExactCommand(receiptOwner, receiptName, command))
                throw new IOException("Startup ownership information changed. It was preserved; review the installer recovery instructions.");
            if (enabled)
            {
                // An identical pre-existing command is still user-owned. Merely
                // observing it must not acquire an uninstall deletion receipt.
                if (present) return;
                // Record ownership before writing Run. A failed receipt write
                // cannot leave an installed command that uninstall cannot own.
                if (receiptOwner != null && !priorValueOwned)
                    receiptOwner.SetValue(receiptName, command, RegistryValueKind.String);
                using var run = user.CreateSubKey(RunKey);
                run.SetValue(ApplicationIdentity.StartupEntry, command, RegistryValueKind.String);
            }
            else
            {
                if (!present) return;
                // Release the installer-owned slot before forgetting its backup.
                // Restoring an identical REG_SZ would leave Plan-B enabled.
                if (previous != null && !(previousKind == RegistryValueKind.String && previous == command))
                    existing.SetValue(ApplicationIdentity.StartupEntry, previous, previousKind);
                else
                    existing.DeleteValue(ApplicationIdentity.StartupEntry);
                if (priorValueOwned)
                {
                    preview.DeleteValue("StartupOwned");
                    preview.DeleteValue("StartupType");
                    preview.DeleteValue("StartupPrevious", false);
                }
                if (IsExactCommand(receiptOwner, receiptName, command)) receiptOwner.DeleteValue(receiptName, false);
            }
        }

        private static string Command(string executable) => "\"" + Path.GetFullPath(executable) + "\"";

        private static bool HasValue(RegistryKey key, string name) =>
            key != null && Array.Exists(key.GetValueNames(), value => string.Equals(value, name, StringComparison.OrdinalIgnoreCase));

        private static bool IsExactCommand(RegistryKey key, string name, string command) =>
            key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string actual &&
            key.GetValueKind(name) == RegistryValueKind.String && string.Equals(actual, command, StringComparison.Ordinal);
    }
}
