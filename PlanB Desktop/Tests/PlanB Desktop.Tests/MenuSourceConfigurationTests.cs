// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using System;
using System.Linq;
using System.Text;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class MenuSourceConfigurationTests
    {
        private static MenuDocument Parse(string source, out ConfigurationDiagnostic error) => MenuConfigurationCompiler.Compile(
            DesktopTomlReader.Parse("menus.toml", Encoding.UTF8.GetBytes("schema=1\n[[menu]]\nid='main'\nsource='collections'\n" + source)), out error);
        [Fact]
        public void ExplicitOrderedCollectionsBookmarksAndRootsUseOneGrammar()
        {
            string app = "catalog." + new string('a', 64);
            var result = Parse($"[[folder]]\nid='work'\npath='C:\\Work'\nlabel='Work_Files'\n[[collection]]\nid='editors'\nlabel='制作'\napps=['{app}']\n[[bookmark]]\nid='work'\nlabel='Work'\nfolder='work'", out var error);
            Assert.Null(error);
            Assert.Equal(@"C:\Work", Assert.Single(result.Sources.Folders).Path);
            Assert.Equal("Work_Files", result.Sources.Folders[0].Label);
            Assert.Equal(app, Assert.Single(Assert.Single(result.Sources.Collections).Applications));
            Assert.Equal("制作", result.Sources.Collections[0].Label);
            Assert.Equal("work", Assert.Single(result.Sources.Bookmarks).Folder);
            Assert.DoesNotContain("Work", result.Sources.Folders[0].ToString());
            Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IList<string>)result.Sources.Collections[0].Applications).Clear());
        }
        [Theory]
        [InlineData("[folder]\nid='x'\npath='C:\\Work'", "source-table-array-required")]
        [InlineData("[[folder]]\nid='x'\npath='C:\\Work'\nextra=true", "unknown-source-key")]
        [InlineData("[[folder]]\nid='x'\npath='C:\\Work'\nextra.key=true", "unknown-source-key")]
        [InlineData("[[folder]]\nid='x'\npath=1", "invalid-local-root")]
        [InlineData("[[folder]]\nid='x'\npath='C:\\Work'\nlabel=true", "invalid-source-label")]
        [InlineData("[[folder]]\nid='x'\npath='C:\\Work'\nlabel=''", "invalid-source-label")]
        [InlineData("[[folder]]\nid='x'\npath='C:\\Work'\nlabel=\"bad\\nlabel\"", "invalid-source-label")]
        [InlineData("[[folder]]\nid='x'\npath='\\\\server\\Budget-private-2026.xlsx'", "invalid-local-root")]
        [InlineData("[[folder]]\nid='x'\npath='C:\\Private\\..\\Docs'", "invalid-local-root")]
        [InlineData("[[folder]]\nid='x'\npath='C:\\%TEMP%\\Docs'", "invalid-local-root")]
        [InlineData("[[folder]]\nid='place.home'\npath='C:\\Work'", "invalid-source-id-or-limit")]
        [InlineData("[[folder]]\nid=''\npath='C:\\Work'", "invalid-source-id-or-limit")]
        [InlineData("[[folder]]\nid='x'\npath='C:\\Work'\n[[folder]]\nid='x'\npath='C:\\Else'", "invalid-source-id-or-limit")]
        [InlineData("[[collection]]\nid='x'\nlabel=''\napps=[]", "invalid-source-label")]
        [InlineData("[[collection]]\nid='x'\nlabel='Tools'\napps='catalog.bad'", "invalid-collection-apps")]
        [InlineData("[[collection]]\nid='x'\nlabel='Tools'\napps=['catalog.bad']", "invalid-collection-apps")]
        [InlineData("[[collection]]\nid='x'\nlabel='Tools'\napps=[1]", "invalid-collection-apps")]
        [InlineData("[[bookmark]]\nid='x'\nlabel='Work'\nfolder=1", "invalid-bookmark-folder")]
        [InlineData("[[bookmark]]\nid='x'\nlabel='Work'\nfolder='unknown'", "unknown-bookmark-folder")]
        public void InvalidChoicesRejectAtomicallyWithoutPrivateDiagnosticValues(string input, string code)
        {
            Assert.Null(Parse(input, out var error));
            Assert.Equal(code, error.Code);
            Assert.True(error.Line > 0);
            Assert.DoesNotContain("Budget-private", error.ToString());
            Assert.DoesNotContain("Private", error.ToString());
        }
        [Fact]
        public void DuplicateCollectionAppsAndCombinedSourceBoundsAreRejected()
        {
            string id = "catalog." + new string('a', 64);
            Assert.Null(Parse($"[[collection]]\nid='x'\nlabel='Tools'\napps=['{id}','{id}']", out var error));
            Assert.Equal("invalid-collection-apps", error.Code);
            var many = string.Join("\n", Enumerable.Range(0, 65).Select(i => $"[[folder]]\nid='f{i}'\npath='C:\\Work'"));
            Assert.Null(Parse(many, out error)); Assert.Equal("invalid-source-id-or-limit", error.Code);
            Assert.False(MenuSourceConfiguration.LocalPath(@"C:\Work:stream"));
            Assert.False(MenuSourceConfiguration.LocalPath(@"C:\Work."));
            Assert.True(MenuSourceConfiguration.LocalPath(@"C:\"));
        }
        [Fact]
        public void RecentHistoryRequiresConsentAndRejectsLatePublicationsAfterClearOrDisable()
        {
            DateTimeOffset now = DateTimeOffset.UnixEpoch;
            var history = new MenuRecentApplications(() => now);
            string id = "catalog." + new string('a', 64);
            history.Record(id, history.Capture()); Assert.Empty(history.Read());
            history.Enable(); long admitted = history.Capture();
            history.Record(id, admitted); Assert.Equal(new[] { id }, history.Read());
            history.Clear(); history.Record(id, admitted); Assert.Empty(history.Read());
            admitted = history.Capture(); history.Record(id, admitted);
            history.Disable(); history.Enable(); history.Record(id, admitted); Assert.Empty(history.Read());
            history.Record("window." + new string('b', 32), history.Capture());
            history.Record(@"C:\Private\Docs\Budget-private-2026.xlsx", history.Capture());
            Assert.Empty(history.Read());
            history.Record(id, history.Capture()); now += TimeSpan.FromDays(8); Assert.Empty(history.Read());
        }
        [Fact]
        public void RecentOrderIsBoundedDeduplicatedAndConsentIsSharedByItsOwners()
        {
            var history = new MenuRecentApplications(() => DateTimeOffset.UnixEpoch);
            int changes = 0; history.Changed += (_, _) => changes++;
            history.Enable(); history.Enable();
            for (int i = 0; i < 30; i++) history.Record("catalog." + i.ToString("x64"), history.Capture());
            Assert.Equal(20, history.Read().Count);
            string first = history.Read()[10]; history.Record(first, history.Capture());
            Assert.Equal(first, history.Read()[0]); Assert.Equal(20, history.Read().Count);
            Assert.Equal(32, changes);
            history.Disable(); Assert.False(history.Enabled); Assert.Empty(history.Read());
            Assert.Same(MenuRecentApplications.Session, MenuRecentApplications.Session);
        }
    }
}
