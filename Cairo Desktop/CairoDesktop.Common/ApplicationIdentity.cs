using System;
using System.IO;

namespace CairoDesktop.Common
{
    /// <summary>Shared by the desktop, installer and per-user profile.</summary>
    public static class ApplicationIdentity
    {
        public const string Id = "PlanB.Windows";
        public const string DisplayName = "Plan-B Windows";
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
        public string SettingsFile => Path.Combine(LocalDirectory, "settings.json");
        public string StacksFile => Path.Combine(RoamingDirectory, "CairoStacksConfig.xml");
        public string AppGrabberFile => Path.Combine(RoamingDirectory, "CairoAppConfig.xml");
        public string LogsDirectory => Path.Combine(LocalDirectory, "Logs");
        public string ExtensionsDirectory => Path.Combine(LocalDirectory, "Extensions");

        public void EnsureDirectories()
        {
            RejectLinks(LocalDirectory);
            RejectLinks(RoamingDirectory);
            Directory.CreateDirectory(LocalDirectory);
            Directory.CreateDirectory(RoamingDirectory);
        }

        public int ImportUpstream() =>
            Import(Path.Combine(localRoot, "Cairo Desktop"), roamingRoot, ".upstream-backup");

        public int ImportPreview()
        {
            const string preview = "CairoShell.Dev";
            return Import(Path.Combine(localRoot, preview), Path.Combine(roamingRoot, preview), ".preview-backup");
        }

        // Copy known data only. Never mix backups from different profiles or overwrite user edits.
        private int Import(string local, string roaming, string suffix)
        {
            EnsureDirectories();
            int copied = 0;
            Copy(Path.Combine(local, "settings.json"), SettingsFile);
            Copy(Path.Combine(roaming, "CairoStacksConfig.xml"), StacksFile);
            Copy(Path.Combine(roaming, "CairoAppConfig.xml"), AppGrabberFile);
            return copied;

            void Copy(string source, string destination)
            {
                RejectLinks(source);
                RejectLinks(destination);
                string backup = destination + suffix;
                RejectLinks(backup);
                if (!File.Exists(source) || File.Exists(destination)) return;
                // Preserve original bytes before importing; never execute or copy extensions.
                if (!File.Exists(backup)) File.Copy(source, backup, false);
                File.Copy(backup, destination, false);
                copied++;
            }
        }

        private static void RejectLinks(string path)
        {
            for (string current = path; current != null; current = Path.GetDirectoryName(current))
                if ((File.Exists(current) || Directory.Exists(current)) &&
                    (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Profile import does not follow links: " + current);
        }
    }
}
