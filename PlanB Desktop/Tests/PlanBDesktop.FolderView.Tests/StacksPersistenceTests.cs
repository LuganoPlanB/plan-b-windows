// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class StacksPersistenceTests
    {
        private static void Run(Action<string> test)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                string root = Path.Combine(Path.GetTempPath(), "PlanBStacksTests-" + Guid.NewGuid());
                Directory.CreateDirectory(root);
                try { test(Path.Combine(root, "stacks.xml")); }
                catch (Exception ex) { failure = ex; }
                finally { Directory.Delete(root, true); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA stacks test timed out.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        private static string Xml(params string[] paths)
        {
            var document = new System.Xml.XmlDocument();
            var root = document.CreateElement("ArrayOfString");
            document.AppendChild(root);
            foreach (string path in paths)
            {
                var element = document.CreateElement("string");
                element.InnerText = path;
                root.AppendChild(element);
            }
            return document.OuterXml;
        }

        [Fact]
        public void LegacyNamespacesEncodingDuplicatesAndShellLocationsRoundTrip() => Run(file =>
        {
            string original = "<?xml version='1.0' encoding='iso-8859-1'?><ArrayOfString xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xmlns:xsd='http://www.w3.org/2001/XMLSchema'><!--legacy--><string>Z:\\Café</string><string>z:\\café</string><string>::{645FF040-5081-101B-9F08-00AA002F954E}</string></ArrayOfString>";
            File.WriteAllBytes(file, System.Text.Encoding.Latin1.GetBytes(original));
            var store = new StacksPersistence(file, new[] { "unused" });
            Assert.Equal(2, store.Paths.Count);
            Assert.Equal("Z:\\Café", store.Paths[0]);
            Assert.False(store.Add("z:\\café"));
            Assert.False(store.Add(""));
            Assert.True(store.Add("new"));
            store.Save();
            Assert.Equal(store.Paths, StacksPersistence.Read(file));
            Assert.Equal(System.Text.Encoding.Latin1.GetBytes(original), File.ReadAllBytes(file + ".bak"));
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        });

        [Theory]
        [InlineData("<ArrayOfString>")]
        [InlineData("<Wrong/>")]
        [InlineData("<ArrayOfString><string/></ArrayOfString>")]
        [InlineData("<ArrayOfString><string><nested/></string></ArrayOfString>")]
        public void InvalidPrimaryRecoversWithoutHydrationRewrite(string broken) => Run(file =>
        {
            File.WriteAllText(file, broken);
            string backup = Xml("Z:\\offline");
            File.WriteAllText(file + ".bak", backup);
            var store = new StacksPersistence(file, Array.Empty<string>());
            Assert.Equal(new[] { "Z:\\offline" }, store.Paths);
            Assert.Equal(broken, File.ReadAllText(file));
            store.Save();
            Assert.Equal(broken, File.ReadAllText(Directory.GetFiles(Path.GetDirectoryName(file), "*.recovered-*").Single()));
            Assert.Equal(backup, File.ReadAllText(file + ".bak"));
        });

        [Theory]
        [InlineData("<ArrayOfString Version='2'/>")]
        [InlineData("<ArrayOfString><future/></ArrayOfString>")]
        [InlineData("<ArrayOfString><string future='yes'>path</string></ArrayOfString>")]
        public void FutureFormatsStayProtected(string future) => Run(file =>
        {
            File.WriteAllText(file, future);
            File.WriteAllText(file + ".bak", Xml("offline"));
            var store = new StacksPersistence(file, Array.Empty<string>());
            Assert.Equal(new[] { "offline" }, store.Paths);
            Assert.Throws<IOException>(() => store.Save());
            Assert.Equal(future, File.ReadAllText(file));
        });

        [Fact]
        public void CorruptBothSourcesRejectSavesAndNewProfileUsesDefaults() => Run(file =>
        {
            var store = new StacksPersistence(file, new[] { "one", "ONE", "", "two" });
            Assert.Equal(new[] { "one", "two" }, store.Paths);
            store.Save();
            File.WriteAllText(file, "<broken>");
            File.WriteAllText(file + ".bak", "<broken>");
            store = new StacksPersistence(file, new[] { "must not replace" });
            Assert.Empty(store.Paths);
            Assert.Throws<IOException>(() => store.Save());
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file), "*.tmp-*"));
        });

        [Fact]
        public void BackupOnlyRepeatedSaveAndLockedPrimaryPreserveOriginals() => Run(file =>
        {
            File.WriteAllText(file + ".bak", Xml("offline"));
            var store = new StacksPersistence(file, new[] { "ignored" });
            store.Save();
            store.Save();
            Assert.Equal(new[] { "offline" }, StacksPersistence.Read(file));
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<IOException>(() => store.Save());
            Assert.Equal(new[] { "offline" }, StacksPersistence.Read(file));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file), "*.tmp-*"));
        });

        [Fact]
        public void ManagerHydrationMoveDisconnectReconnectAndExplicitRemovalPreserveIntent() => Run(file =>
        {
            string root = Path.GetDirectoryName(file);
            string a = Path.Combine(root, "a"), offline = Path.Combine(root, "offline"), b = Path.Combine(root, "b");
            Directory.CreateDirectory(a);
            Directory.CreateDirectory(b);
            string original = Xml(a, offline, b);
            File.WriteAllText(file, original);
            var manager = new StacksManager(file);
            try
            {
                Assert.Equal(new[] { a, b }, manager.StackLocations.Select(f => f.Path));
                Assert.Equal(original, File.ReadAllText(file));
                Assert.False(File.Exists(file + ".bak"));
                Assert.False(manager.CanAdd(offline.ToUpperInvariant()));
                Assert.False(manager.AddLocation(offline));
                manager.StackLocations.Move(1, 0);
                Assert.Equal(new[] { b, offline, a }, StacksPersistence.Read(file));
                manager.StackLocations.Single(f => f.Path == a).StopWatchingChanges();
                Directory.Delete(a);
                manager.RefreshLocations();
                Assert.Equal(new[] { b }, manager.StackLocations.Select(f => f.Path));
                Assert.Equal(new[] { b, offline, a }, StacksPersistence.Read(file));
                Directory.CreateDirectory(a);
                Directory.CreateDirectory(offline);
                manager.RefreshLocations();
                manager.RefreshLocations();
                Assert.Equal(new[] { b, offline, a }, manager.StackLocations.Select(f => f.Path));
                Assert.False(manager.AddLocation(a));
                manager.RemoveLocation(offline);
                Assert.Equal(new[] { b, a }, StacksPersistence.Read(file));
                manager.RemoveLocation(manager.StackLocations.Single(f => f.Path == b));
                Assert.Equal(new[] { a }, StacksPersistence.Read(file));
                Assert.True(manager.AddLocation(b));
                Assert.Equal(new[] { a, b }, StacksPersistence.Read(file));
            }
            finally { manager.Dispose(); }
        });

        [Fact]
        public void ManagerCorruptStartupAndOfflineExplicitRemovalDoNotRewriteEvidence() => Run(file =>
        {
            File.WriteAllText(file, "<ArrayOfString>");
            var manager = new StacksManager(file);
            Assert.Empty(manager.StackLocations);
            manager.RefreshLocations();
            Assert.Equal("<ArrayOfString>", File.ReadAllText(file));
            manager.Dispose();
            File.WriteAllText(file + ".bak", Xml("Z:\\offline"));
            manager = new StacksManager(file);
            Assert.Empty(manager.StackLocations);
            manager.RemoveLocation("Z:\\offline");
            Assert.Empty(StacksPersistence.Read(file));
            Assert.Equal("<ArrayOfString>", File.ReadAllText(Directory.GetFiles(Path.GetDirectoryName(file), "*.recovered-*").Single()));
            manager.Dispose();
        });

        [Fact]
        public void ExistingProfileDoesNotResolveDefaultsAndTrailingAliasesDeduplicate() => Run(file =>
        {
            string path = Path.Combine(Path.GetDirectoryName(file), "folder");
            File.WriteAllText(file, Xml(path, path + "\\"));
            var store = new StacksPersistence(file, () => throw new InvalidOperationException("Must not resolve defaults"));
            Assert.Single(store.Paths);
            Assert.False(store.Add(path.ToUpperInvariant() + "\\"));
            store.Order(new[] { path });
            store.Save();
            Assert.Single(StacksPersistence.Read(file));
        });

        [Fact]
        public void DeviceRegistrationSurvivorsRebuildAfterSuccessAbortAndUnpin()
        {
            string pinned = "R:\\Pinned", survivor = "S:\\", removed = "T:\\";
            var before = StacksPersistence.RegistrationPaths(new[] { pinned, "shell:Downloads", "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" },
                new[] { survivor, removed, survivor.ToLowerInvariant() });
            Assert.Equal(new[] { pinned, survivor, removed }, before);
            // Successful removal rebuilds the unaffected auto drive too.
            Assert.Equal(new[] { pinned, survivor }, StacksPersistence.RegistrationPaths(new[] { pinned }, new[] { survivor }));
            // Aborted removal rebuilds the complete still-present set.
            Assert.Equal(before, StacksPersistence.RegistrationPaths(new[] { pinned }, new[] { survivor, removed }));
            // An unpinned root becomes eligible for automatic listing again.
            Assert.Equal(new[] { survivor }, StacksPersistence.RegistrationPaths(Array.Empty<string>(), new[] { survivor }));
        }

        [Fact]
        public void ManagerShellNamespaceAndCollectionClearRoundTrip() => Run(file =>
        {
            const string shell = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
            File.WriteAllText(file, Xml(shell));
            using (var manager = new StacksManager(file))
            {
                Assert.Single(manager.StackLocations);
                Assert.False(manager.AddLocation(shell));
                manager.RefreshLocations();
                Assert.Single(manager.StackLocations);
                Assert.Equal(new[] { shell }, StacksPersistence.Read(file));
                manager.StackLocations.Clear();
                Assert.Empty(StacksPersistence.Read(file));
                manager.RefreshLocations();
                Assert.Empty(manager.StackLocations);
            }
        });
    }
}
