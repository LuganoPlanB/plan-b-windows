using System;
using System.IO;

namespace PlanBDesktop.Common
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

        // Detection does not select an import source. Only released content in
        // these owned roots blocks a fresh canonical profile; unrelated files,
        // backups, extensions and retained originals after import are ignored.
        public void RequireMigrationComplete(Func<byte[], bool> isProgramsProfile)
        {
            RejectLinks(LocalDirectory);
            RejectLinks(RoamingDirectory);
            if (!File.Exists(SettingsFile) && File.Exists(Path.Combine(LocalDirectory, "settings.json")))
                throw MigrationRequired();
            string[] candidates;
            try { candidates = Directory.GetFiles(RoamingDirectory, "*.xml"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return; }
            foreach (string file in candidates)
            {
                if (string.Equals(file, StacksFile, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(file, AppGrabberFile, StringComparison.OrdinalIgnoreCase)) continue;
                bool requiresMigration = false;
                try
                {
                    // Attribute/open races and unreadable unrelated files never
                    // become evidence that this is a released profile.
                    RejectLinks(file);
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (stream.Length is <= 0 or > ProfileMigration.MaximumFileBytes) continue;
                    using var buffer = new MemoryStream(); stream.CopyTo(buffer);
                    byte[] bytes = buffer.ToArray();
                    requiresMigration = !File.Exists(StacksFile) && ProfileMigration.IsStacksCandidate(bytes) ||
                        !File.Exists(AppGrabberFile) && isProgramsProfile?.Invoke(bytes) == true;
                }
                catch (Exception ex) when (ex is System.Xml.XmlException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException) { }
                if (requiresMigration) throw MigrationRequired();
            }
        }

        private static IOException MigrationRequired() => new IOException(
            "Retained profile data requires an explicit import before launch. Close Plan-B Windows and use PlanB.Cli.exe profile import with selected source files. See docs/development-profile.md; originals remain intact.");

        internal static void RejectLinks(string path)
        {
            for (string current = path; current != null; current = Path.GetDirectoryName(current))
                if ((File.Exists(current) || Directory.Exists(current)) &&
                    (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Profile import does not follow links: " + current);
        }
    }
}
