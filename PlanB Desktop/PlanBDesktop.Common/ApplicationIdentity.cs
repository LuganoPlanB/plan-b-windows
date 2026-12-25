// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;

namespace PlanBDesktop.Common
{
    /// <summary>Shared by the desktop, installer and per-user profile.</summary>
    public static class ApplicationIdentity
    {
        public const string Id = "plan-b-windows";
        public const string DisplayName = "Plan B Windows";
        public const string MutexName = Id;
        public const string StartupEntry = Id;
        public static ApplicationProfile Profile => new ApplicationProfile(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

        public static bool TryAcquireInstance(string name, out System.Threading.Mutex mutex)
        {
            mutex = new System.Threading.Mutex(true, name, out bool created);
            return created;
        }
    }

    public sealed class ApplicationProfile
    {
        private readonly string localRoot;
        private readonly string roamingRoot;
        public ApplicationProfile(string localRoot, string roamingRoot)
        {
            this.localRoot = Path.GetFullPath(localRoot);
            this.roamingRoot = Path.GetFullPath(roamingRoot);
        }
        public string LocalDirectory => Path.Combine(localRoot, ApplicationIdentity.Id);
        public string RoamingDirectory => Path.Combine(roamingRoot, ApplicationIdentity.Id);
        public string SettingsFile => Path.Combine(LocalDirectory, "PlanBSettings.json");
        public string StacksFile => Path.Combine(RoamingDirectory, "PlanBStacksConfig.xml");
        public string AppGrabberFile => Path.Combine(RoamingDirectory, "PlanBAppConfig.xml");
        public string LogsDirectory => Path.Combine(LocalDirectory, "Logs");
        public string ExtensionsDirectory => Path.Combine(LocalDirectory, "Extensions");

        public void EnsureDirectories()
        {
            RejectLinks(LocalDirectory);
            RejectLinks(RoamingDirectory);
            Directory.CreateDirectory(LocalDirectory);
            Directory.CreateDirectory(RoamingDirectory);
        }

        internal static void RejectLinks(string path)
        {
            for (string current = path; current != null; current = Path.GetDirectoryName(current))
                if ((File.Exists(current) || Directory.Exists(current)) &&
                    (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Profile paths must not use links: " + current);
        }
    }
}
