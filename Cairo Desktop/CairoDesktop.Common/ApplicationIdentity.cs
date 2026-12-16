using System;
using System.IO;

namespace CairoDesktop.Common
{
    /// <summary>Reversible internal identity. Public branding is a separate release decision.</summary>
    public static class ApplicationIdentity
    {
        public const string Id = "CairoShell.Dev";
        public const string DisplayName = "CairoShell Development";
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

        /// <summary>Copies known data only. Existing destination files always win, including on retries.</summary>
        public int ImportUpstream()
        {
            EnsureDirectories();
            int copied = 0;
            Copy(Path.Combine(localRoot, "Cairo Desktop", "settings.json"), SettingsFile);
            Copy(Path.Combine(roamingRoot, "CairoStacksConfig.xml"), StacksFile);
            Copy(Path.Combine(roamingRoot, "CairoAppConfig.xml"), AppGrabberFile);
            return copied;

            void Copy(string source, string destination)
            {
                RejectLinks(source);
                RejectLinks(destination);
                RejectLinks(destination + ".upstream-backup");
                if (!File.Exists(source) || File.Exists(destination)) return;
                // Preserve original bytes before importing; never execute or copy extensions.
                string backup = destination + ".upstream-backup";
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
