using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using PlanBDesktop.Common;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Services;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class ApplicationProfileTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "PlanBProfileTests-" + Guid.NewGuid());
        private readonly ApplicationProfile profile;
        public ApplicationProfileTests()
        { Directory.CreateDirectory(root); profile = new(Path.Combine(root, "local"), Path.Combine(root, "roaming")); }
        public void Dispose() => Directory.Delete(root, true);
        private string Source(string name, string content)
        { string path = Path.Combine(root, name); File.WriteAllText(path, content); return path; }
        private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "released-profile", name);
        private int Import(params string[] args)
        { using var output = new StringWriter(); using var error = new StringWriter(); return ProfileImportCli.Run(new[] { "profile", "import" }.Concat(args).ToArray(), profile, output, error); }
        private void RequireComplete() => profile.RequireMigrationComplete(CategoryList.IsMigrationCandidate);

        [Fact]
        public void CanonicalFilesKeepProfileRootsAndStableApplicationIdentity()
        {
            Assert.Equal("PlanB.Windows", ApplicationIdentity.Id);
            Assert.Equal(ApplicationIdentity.Id, ApplicationIdentity.MutexName);
            Assert.Equal(ApplicationIdentity.Id, ApplicationIdentity.StartupEntry);
            Assert.Equal("Plan-B Windows", ApplicationIdentity.DisplayName);
            Assert.Equal("PlanBSettings.json", Path.GetFileName(profile.SettingsFile));
            Assert.Equal("PlanBStacksConfig.xml", Path.GetFileName(profile.StacksFile));
            Assert.Equal("PlanBAppConfig.xml", Path.GetFileName(profile.AppGrabberFile));
            Assert.StartsWith(profile.LocalDirectory, profile.LogsDirectory);
            Assert.StartsWith(profile.LocalDirectory, profile.ExtensionsDirectory);
        }

        [Fact]
        public void ImportRefusesWhileDesktopMutexExists()
        {
            Assert.True(ApplicationIdentity.TryAcquireInstance(ApplicationIdentity.MutexName, out var mutex));
            using (mutex)
            {
                try { Assert.Equal(4, Import("--settings", Source("selected.json", "{}"))); Assert.False(File.Exists(profile.SettingsFile)); }
                finally { mutex.ReleaseMutex(); }
            }
        }

        [Fact]
        public void ReleasedSerializerFilesMigrateAndRemainUsableAcrossRepeatedLoads()
        {
            var args = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Fixture("options.json"))).ToList();
            args.AddRange(new[] { "--settings", Fixture("settings.json"), "--stacks", Fixture("stacks.xml"), "--programs", Fixture("programs.xml") });
            Assert.Equal(0, Import(args.ToArray()));
            var settings = new SettingsFile<Settings>(profile.SettingsFile, new Settings());
            Assert.Equal(new[] { "Ctrl", "Alt", "F9" }, settings.Settings.PlanBMenuHotKey);
            Assert.True(settings.Settings.EnablePlanBMenuHotKey);
            Assert.Equal("ja_JP", settings.Settings.Language);
            Assert.False(settings.Settings.ShowTaskbarLabels);
            Assert.Equal(173, settings.Settings.TaskbarButtonWidth);
            Assert.True(settings.Settings.ShowStacksRemovableDrives);
            Assert.Equal(2, StacksPersistence.Read(profile.StacksFile).Count);
            var menu = CategoryList.ReadXml(profile.AppGrabberFile);
            Assert.Equal(@"Z:\Offline\Editor.exe", Assert.Single(menu.GetCategory("制作 Editors")).Target);
            Assert.Equal(@"Z:\Pinned\Tool.exe", Assert.Single(menu.GetSpecialCategory(AppCategoryType.QuickLaunch)).Target);
            Assert.Equal(File.ReadAllBytes(Fixture("settings.json")), File.ReadAllBytes(profile.SettingsFile + ".migration-backup"));
            Assert.Equal(File.ReadAllBytes(Fixture("stacks.xml")), File.ReadAllBytes(profile.StacksFile));
            Assert.Equal(File.ReadAllBytes(Fixture("programs.xml")), File.ReadAllBytes(profile.AppGrabberFile));
            settings.Settings.TaskbarButtonWidth = 201; settings.Settings = settings.Settings;
            Assert.True(settings.Flush(TimeSpan.FromSeconds(5)));
            Assert.Equal(0, Import(args.ToArray()));
            for (int i = 0; i < 2; i++)
            { RequireComplete(); Assert.Equal(201, new SettingsFile<Settings>(profile.SettingsFile, new Settings()).Settings.TaskbarButtonWidth); }
            Assert.DoesNotContain("Background", File.ReadAllText(profile.SettingsFile));
        }

        [Theory]
        [InlineData("before-backup")][InlineData("before-target")]
        public void InterruptedCopyIsRetryableAndPreservesOriginal(string phase)
        {
            string source = Source("selected.json", "{\"Theme\":\"Default\"}");
            Assert.Throws<IOException>(() => ProfileMigration.Import(source, profile.SettingsFile, b => ProfileMigration.Settings(b),
                point => { if (point == phase) throw new IOException("injected interruption"); }));
            Assert.False(File.Exists(profile.SettingsFile));
            Assert.Equal("{\"Theme\":\"Default\"}", File.ReadAllText(source));
            Assert.Empty(Directory.GetFiles(profile.LocalDirectory, "*.tmp-*"));
            Assert.True(ProfileMigration.Import(source, profile.SettingsFile, b => ProfileMigration.Settings(b)));
            Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(profile.SettingsFile + ".migration-backup"));
        }

        [Fact]
        public void ConflictsProtectTargetsBackupsAndSelectedFiles()
        {
            string source = Source("selected.json", "{}"); profile.EnsureDirectories();
            File.WriteAllText(profile.SettingsFile, "{\"Theme\":\"Edited\"}");
            Assert.Equal(3, Import("--settings", source));
            Assert.False(File.Exists(profile.SettingsFile + ".migration-backup"));
            Assert.Contains("Edited", File.ReadAllText(profile.SettingsFile));
            File.Delete(profile.SettingsFile);
            File.WriteAllText(profile.SettingsFile + ".migration-backup", "different");
            Assert.Equal(3, Import("--settings", source)); Assert.False(File.Exists(profile.SettingsFile));
            Assert.Equal("different", File.ReadAllText(profile.SettingsFile + ".migration-backup"));
        }

        [Theory]
        [InlineData("{")][InlineData("null")][InlineData("[]")][InlineData("{\"$version\":99}")]
        [InlineData("{\"Theme\":null}")][InlineData("{\"PlanBMenuHotKey\":[]}")]
        [InlineData("{\"PlanBMenuHotKey\":[\"Ctrl\",null,\"F7\"]}")]
        [InlineData("{\"PlanBMenuHotKey\":[\"Ctrl\",\"Alt\",\"InvalidKey\"]}")]
        [InlineData("{\"Theme\":\"A\",\"Theme\":\"B\"}")][InlineData("{\"UnreviewedSetting\":true}")][InlineData("{\"TaskbarEdge\":99}")]
        public void InvalidSettingsCannotCreateCanonicalDataOrBackups(string content)
        {
            string source = Source("selected.json", content);
            Assert.Equal(3, Import("--settings", source)); Assert.False(File.Exists(profile.SettingsFile));
            Assert.False(File.Exists(profile.SettingsFile + ".migration-backup")); Assert.Equal(content, File.ReadAllText(source));
        }

        [Theory]
        [InlineData("--stacks", "<ArrayOfString><string> </string></ArrayOfString>")]
        [InlineData("--stacks", "<!DOCTYPE ArrayOfString [<!ENTITY x 'test'>]><ArrayOfString><string>&x;</string></ArrayOfString>")]
        [InlineData("--programs", "<CategoryList>")][InlineData("--programs", "<Other />")]
        public void MalformedXmlNeverReplacesAnyProfile(string option, string content)
        { Assert.Equal(3, Import(option, Source("selected.xml", content))); Assert.False(Directory.Exists(profile.RoamingDirectory)); }

        [Fact]
        public void EmptyAndPartialAccountsDoNotRequireGuessingOrCreateUnselectedData()
        {
            RequireComplete(); Assert.Equal(3, Import());
            Assert.Equal(3, Import("--programs", Path.Combine(root, "missing.xml")));
            Assert.Equal(0, Import("--programs", Source("selected.xml", "<CategoryList />")));
            Assert.False(File.Exists(profile.SettingsFile)); Assert.False(File.Exists(profile.StacksFile)); RequireComplete();
        }

        [Fact]
        public void DetectionIgnoresUnrelatedFilesAndRetainedOriginalsAfterImport()
        {
            profile.EnsureDirectories();
            File.WriteAllText(Path.Combine(profile.LocalDirectory, "unrelated.json"), "{}");
            File.WriteAllText(Path.Combine(profile.RoamingDirectory, "unrelated.xml"), "<UserDocument />");
            File.WriteAllText(Path.Combine(profile.RoamingDirectory, "retained.xml.bak"), "<ArrayOfString />");
            RequireComplete();
            using (File.Open(Path.Combine(profile.RoamingDirectory, "unrelated.xml"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                RequireComplete();
            string source = Path.Combine(profile.RoamingDirectory, "chosen.xml"); File.Copy(Fixture("stacks.xml"), source);
            Assert.Contains("explicit import", Assert.Throws<IOException>(RequireComplete).Message);
            Assert.Equal(0, Import("--stacks", source)); RequireComplete();
            string settings = Path.Combine(profile.LocalDirectory, "settings.json"); File.WriteAllText(settings, "{}");
            Assert.Throws<IOException>(RequireComplete);
            Assert.Equal(0, Import("--settings", settings)); RequireComplete(); Assert.Equal("{}", File.ReadAllText(settings));
        }

        [Theory]
        [InlineData("<ArrayOfString><string>blue</string></ArrayOfString>")]
        [InlineData("<ArrayOfString />")]
        [InlineData("<ArrayOfString><string>Z:\\Valid</string><string>blue</string></ArrayOfString>")]
        [InlineData("<CategoryList><Category Name='Unrelated'><Application><Name>Color</Name><Path>blue</Path></Application></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Quick Launch' Type='3'/><Category Name='Uncategorized' Type='2'/><Category Name='Colors'><Application><Name>Blue</Name><Path>blue.lnk</Path></Application></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Broken'>")]
        public void SameRootUnrelatedOrInvalidXmlDoesNotBlockStartup(string xml)
        {
            profile.EnsureDirectories();
            string path = Path.Combine(profile.RoamingDirectory, "unrelated.xml"); File.WriteAllText(path, xml);
            RequireComplete(); Assert.Equal(xml, File.ReadAllText(path));
            Assert.False(File.Exists(profile.AppGrabberFile)); Assert.False(File.Exists(profile.StacksFile));
        }

        [Theory]
        [InlineData("programs.xml", "--programs")][InlineData("stacks.xml", "--stacks")]
        public void RealReleasedXmlOnlyDataRequiresAndSurvivesExplicitMigration(string fixture, string option)
        {
            profile.EnsureDirectories(); string source = Path.Combine(profile.RoamingDirectory, "selected.xml"); File.Copy(Fixture(fixture), source);
            Assert.Throws<IOException>(RequireComplete);
            Assert.Equal(0, Import(option, source)); RequireComplete(); RequireComplete();
            Assert.Equal(File.ReadAllBytes(Fixture(fixture)), File.ReadAllBytes(source));
        }

        [Fact]
        public void OversizedXmlAndCandidateDeletionRaceRemainNonmutating()
        {
            profile.EnsureDirectories();
            string huge = Path.Combine(profile.RoamingDirectory, "huge.xml");
            File.WriteAllText(huge, "<ArrayOfString><string>Z:\\" + new string('a', ProfileMigration.MaximumFileBytes) + "</string></ArrayOfString>");
            RequireComplete();
            string a = Path.Combine(profile.RoamingDirectory, "a.xml"), b = Path.Combine(profile.RoamingDirectory, "b.xml");
            File.WriteAllText(a, "<UserDocument id='a' />"); File.WriteAllText(b, "<UserDocument id='b' />");
            profile.RequireMigrationComplete(bytes => {
                string text = System.Text.Encoding.UTF8.GetString(bytes);
                File.Delete(text.Contains("id='a'") ? b : a);
                return false;
            });
            Assert.True(File.Exists(huge)); Assert.False(File.Exists(profile.AppGrabberFile)); Assert.False(File.Exists(profile.StacksFile));
        }

        [Fact]
        public void FieldSelectionsRejectAmbiguityAndUnknownOrAbsentKeys()
        {
            string source = Source("selected.json", "{\"OldKey\":[\"Ctrl\",\"Alt\",\"F7\"],\"Retired\":true}");
            Assert.Equal(3, Import("--settings", source));
            Assert.Equal(3, Import("--settings", source, "--rename-setting", "OldKey=PlanBMenuHotKey", "--omit-setting", "Absent"));
            Assert.Equal(3, Import("--settings", source, "--rename-setting", "OldKey=Theme", "--omit-setting", "OldKey"));
            Assert.Equal(0, Import("--settings", source, "--rename-setting", "OldKey=PlanBMenuHotKey", "--omit-setting", "Retired"));
            Assert.Equal("F7", new SettingsFile<Settings>(profile.SettingsFile, new()).Settings.PlanBMenuHotKey[2]);
            Assert.Equal("Default", new SettingsFile<Settings>(profile.SettingsFile, new()).Settings.Theme);
        }

        [Fact]
        public void SingleModifierAndVersionMetadataFollowTheExplicitContract()
        {
            string source = Source("selected.json", "{\"$version\":1,\"PlanBMenuHotKey\":[\"Ctrl\",\"None\",\"F7\"]}");
            Assert.Equal(3, Import("--settings", source, "--omit-setting", "$version"));
            Assert.Equal(3, Import("--settings", source, "--rename-setting", "$version=Theme"));
            Assert.Equal(0, Import("--settings", source));
            Assert.Equal(new[] { "Ctrl", "None", "F7" }, new SettingsFile<Settings>(profile.SettingsFile, new()).Settings.PlanBMenuHotKey);
        }

        [Fact]
        public void ImportKeepsOwnedStartupAndShortcutBytesUnchanged()
        {
            string RunValue()
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                return JsonSerializer.Serialize(new { value = key?.GetValue("PlanB.Windows", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames),
                    kind = key?.GetValueNames().Contains("PlanB.Windows") == true ? key.GetValueKind("PlanB.Windows").ToString() : null });
            }
            string shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Plan-B Windows.lnk");
            byte[] before = File.Exists(shortcut) ? File.ReadAllBytes(shortcut) : null;
            string startup = RunValue();
            Assert.Equal(0, Import("--settings", Source("selected.json", "{}")));
            Assert.Equal(startup, RunValue());
            Assert.Equal(before, File.Exists(shortcut) ? File.ReadAllBytes(shortcut) : null);
        }

        [Fact]
        public void ConcurrentDestinationCreationIsPreserved()
        {
            string source = Source("selected.json", "{}");
            Assert.Throws<IOException>(() => ProfileMigration.Import(source, profile.SettingsFile, b => ProfileMigration.Settings(b),
                phase => { if (phase == "before-target") File.WriteAllText(profile.SettingsFile, "newer"); }));
            Assert.Equal("newer", File.ReadAllText(profile.SettingsFile)); Assert.Equal("{}", File.ReadAllText(profile.SettingsFile + ".migration-backup"));
        }

        [Fact]
        public void LockedSourceAndLinksCannotBeImported()
        {
            string source = Source("selected.json", "{}");
            using (File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Equal(3, Import("--settings", source));
            string link = Path.Combine(root, "link");
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + root + "\"") { UseShellExecute = false, CreateNoWindow = true });
            process.WaitForExit(); Assert.Equal(0, process.ExitCode);
            try { Assert.Equal(3, Import("--settings", Path.Combine(link, "selected.json"))); }
            finally { Directory.Delete(link); }
        }
    }
}
