// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using Microsoft.Win32;

namespace PlanBDesktop.Common
{
    internal static class StartupRegistration
    {
        internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string OwnershipKey = @"Software\" + ApplicationIdentity.Id;
        internal const string Receipt = "StartupCommand";
        internal const string InstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + ApplicationIdentity.Id + "_is1";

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

            using var registration = user.OpenSubKey(InstallKey);
            installedDirectory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", ApplicationIdentity.Id);
            bool installed = registration?.GetValue("InstallLocation") is string location &&
                Path.TrimEndingDirectorySeparator(location).Equals(installedDirectory, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetDirectoryName(Path.GetFullPath(executable)), installedDirectory, StringComparison.OrdinalIgnoreCase);

            using var ownership = installed ? user.OpenSubKey(OwnershipKey, true) : null;
            if (HasValue(ownership, Receipt) && !IsExactCommand(ownership, Receipt, command))
                throw new IOException("Startup ownership information changed. It was preserved.");

            if (enabled)
            {
                if (present) return;
                if (installed)
                {
                    using var receiptKey = user.CreateSubKey(OwnershipKey);
                    receiptKey.SetValue(Receipt, command, RegistryValueKind.String);
                }
                using var run = user.CreateSubKey(RunKey);
                run.SetValue(ApplicationIdentity.StartupEntry, command, RegistryValueKind.String);
            }
            else if (present)
            {
                existing.DeleteValue(ApplicationIdentity.StartupEntry);
                ownership?.DeleteValue(Receipt, false);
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
