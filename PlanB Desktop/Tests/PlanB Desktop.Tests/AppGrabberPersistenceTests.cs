// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class AppGrabberPersistenceTests
    {
        private const string App = "<Application AskAlwaysAdmin='True' AlwaysAdmin='False' AllowRunAsAdmin='True'><Name>Missing</Name><Path>Z:\\missing.lnk</Path><Target>Z:\\missing.exe</Target></Application>";
        private const string Legacy = "<?xml version='1.0'?><CategoryList><!--legacy--><Category Name='Quick Launch'>" + App + App +
            "</Category><Category Name='Work'>" + App + "</Category><Category Name='Uncategorized'/></CategoryList>";

        private static void Run(Action<string> test)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                string root = Path.Combine(Path.GetTempPath(), "PlanBAppsTests-" + Guid.NewGuid());
                Directory.CreateDirectory(root);
                try { test(Path.Combine(root, "apps.xml")); }
                catch (Exception ex) { failure = ex; }
                finally { Directory.Delete(root, true); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA test timed out.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [Fact]
        public void LegacyDeclarationOrderPinsDuplicatesAndMissingShortcutsRoundTrip() => Run(path =>
        {
            File.WriteAllText(path, Legacy);
            var list = CategoryList.Deserialize(path);
            Assert.Equal(new[] { "All", "Quick Launch", "Work", "Uncategorized" }, list.Select(c => c.Name));
            Assert.False(list[1].ShowInMenu);
            Assert.True(list[2].ShowInMenu);
            Assert.Equal(2, list[1].Count);
            Assert.True(list[1][0].AskAlwaysAdmin);
            Assert.True(list[1][0].AllowRunAsAdmin);
            list.Serialize(path);
            Assert.Equal(Legacy, File.ReadAllText(path + ".bak"));
            var again = CategoryList.Deserialize(path);
            Assert.Equal(list.Select(c => c.Name), again.Select(c => c.Name));
            Assert.Equal(2, again[1].Count);
            Assert.Equal("Z:\\missing.lnk", again[1][1].Path);
            Assert.Equal("Z:\\missing.exe", again[1][1].Target);
        });

        [Theory]
        [InlineData("<CategoryList><Category")]
        [InlineData("<wrong/>")]
        [InlineData("<CategoryList><Category Name='Work' ShowInMenu='bad'/></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work'><Application><Name>x</Name></Application></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work'><Application><Name>x</Name><Path>x</Path><Path>y</Path></Application></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work'><Application><Name><nested/></Name><Path>x</Path></Application></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work'><Application AlwaysAdmin='bad'><Name>x</Name><Path>x</Path></Application></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work'><Application><Name>x</Name><Path>appx:missing</Path></Application></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='All' Type='1'/></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Quick Launch'/><Category Name='Quick Launch'/></CategoryList>")]
        [InlineData("<CategoryList><Category/></CategoryList>")]
        public void InvalidPrimaryRecoversAndPreservesOriginal(string broken) => Run(path =>
        {
            File.WriteAllText(path, broken);
            File.WriteAllText(path + ".bak", Legacy);
            var list = CategoryList.Deserialize(path);
            Assert.Equal(2, list.GetSpecialCategory(AppCategoryType.QuickLaunch).Count);
            Assert.Equal(broken, File.ReadAllText(path));
            list.Serialize(path);
            Assert.Equal(broken, File.ReadAllText(Directory.GetFiles(Path.GetDirectoryName(path), "*.recovered-*").Single()));
            Assert.Equal(Legacy, File.ReadAllText(path + ".bak"));
            Assert.Equal(2, CategoryList.Deserialize(path)[1].Count);
        });

        [Fact]
        public void CorruptWithoutBackupStartsUsablyAndRejectsSave() => Run(path =>
        {
            File.WriteAllText(path, "<CategoryList>");
            using (var service = new AppGrabberService(path))
            {
                Assert.Empty(service.QuickLaunch);
                Assert.NotNull(service.CategoryList.GetSpecialCategory(AppCategoryType.Uncategorized));
                service.Save();
                Assert.Equal("<CategoryList>", File.ReadAllText(path));
            }
        });

        [Fact]
        public void BackupOnlyConstructionDoesNotImportPinsAndReloadInvalidatesCache() => Run(path =>
        {
            File.WriteAllText(path + ".bak", Legacy);
            using (var service = new AppGrabberService(path))
            {
                var old = service.QuickLaunch;
                Assert.Equal(2, old.Count);
                service.Load();
                Assert.NotSame(old, service.QuickLaunch);
                service.Save();
                Assert.Equal(Legacy, File.ReadAllText(path + ".bak"));
                Assert.Equal(2, CategoryList.Deserialize(path)[1].Count);
            }
        });

        [Theory]
        [InlineData("<CategoryList Version='2'/>")]
        [InlineData("<CategoryList><Category Name='new' Type='20'/></CategoryList>")]
        [InlineData("<CategoryList><Unknown/></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work' Future='yes'/></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work'><Future/></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work'><Application Future='yes'/></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work'><Application><Future/></Application></Category></CategoryList>")]
        [InlineData("<CategoryList><Category Name='Work'><Application><Name Future='yes'/><Path>x</Path></Application></Category></CategoryList>")]
        public void FutureFormatsRemainProtectedEvenWithValidBackup(string future) => Run(path =>
        {
            File.WriteAllText(path, future);
            File.WriteAllText(path + ".bak", Legacy);
            var list = CategoryList.Deserialize(path);
            Assert.Throws<IOException>(() => list.Serialize(path));
            Assert.Equal(future, File.ReadAllText(path));
            Assert.Equal(Legacy, File.ReadAllText(path + ".bak"));
        });

        [Fact]
        public void LockedPrimaryAndFailedReplacementLeaveFilesUntouched() => Run(path =>
        {
            File.WriteAllText(path, Legacy);
            var list = CategoryList.Deserialize(path);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<IOException>(() => list.Serialize(path));
            Assert.Equal(Legacy, File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp-*"));
        });

        [Fact]
        public void ImportedProfileUsesSameReaderAndLeavesUpstreamUntouched() => Run(path =>
        {
            string root = Path.GetDirectoryName(path);
            string local = Path.Combine(root, "local"), roaming = Path.Combine(root, "roaming");
            Directory.CreateDirectory(roaming);
            string upstream = Path.Combine(roaming, "selected-programs.xml");
            File.WriteAllText(upstream, Legacy);
            var profile = new ApplicationProfile(local, roaming);
            profile.EnsureDirectories();
            Assert.Equal(1, PlanBDesktop.Tests.SelectedProfileImport.Import(profile, programs: upstream));
            var list = CategoryList.Deserialize(profile.AppGrabberFile);
            list.Serialize(profile.AppGrabberFile);
            Assert.Equal(2, CategoryList.Deserialize(profile.AppGrabberFile)[1].Count);
            Assert.Equal(Legacy, File.ReadAllText(upstream));
            Assert.Equal(Legacy, File.ReadAllText(profile.AppGrabberFile + ".migration-backup"));
        });

        [Fact]
        public void DeclaredLatin1AndEmptyCategoryNameRoundTripWithoutDataLoss() => Run(path =>
        {
            string xml = "<?xml version='1.0' encoding='iso-8859-1'?><CategoryList><Category Name=''><Application><Name>Café</Name><Path>Z:\\absent.exe</Path></Application></Category></CategoryList>";
            File.WriteAllBytes(path, System.Text.Encoding.Latin1.GetBytes(xml));
            var list = CategoryList.Deserialize(path);
            Assert.Equal("", list[1].Name);
            Assert.Equal("Café", list[1][0].Name);
            Assert.True(list[1][0].AllowRunAsAdmin);
            list.Serialize(path);
            Assert.Equal(System.Text.Encoding.Latin1.GetBytes(xml), File.ReadAllBytes(path + ".bak"));
            Assert.Equal("Café", CategoryList.Deserialize(path)[1][0].Name);
        });

        [Fact]
        public void MalformedAppxBackupCannotBreakConstruction() => Run(path =>
        {
            File.WriteAllText(path, "<CategoryList>");
            File.WriteAllText(path + ".bak", "<CategoryList><Category Name='Quick Launch'><Application><Name>Bad</Name><Path>appx:bad</Path></Application></Category></CategoryList>");
            using (var service = new AppGrabberService(path))
            {
                Assert.Empty(service.QuickLaunch);
                service.Save();
                Assert.Equal("<CategoryList>", File.ReadAllText(path));
            }
        });
    }
}
