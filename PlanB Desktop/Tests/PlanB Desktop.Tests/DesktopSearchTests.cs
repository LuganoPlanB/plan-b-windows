// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.MenuBarExtensions;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class DesktopSearchTests
    {
        [Theory]
        [InlineData(@"C:\Users\Devel", @"C:\")]
        [InlineData(@"D:\Profiles\Devel", @"D:\")]
        [InlineData(@"\\server\profiles\Devel", @"C:\")]
        [InlineData("", @"C:\")]
        public void SearchScopeIsTheProfileVolume(string profile, string drive) =>
            Assert.Equal(drive, DesktopSearchIndex.VolumeRoot(profile));

        [Fact]
        public async Task NativeSearchReturnsFileAndFolderPathsAndSupportsMoreResults()
        {
            string root = Path.Combine(Path.GetTempPath(), "planb-search-" + Guid.NewGuid());
            try
            {
                string folder = Path.Combine(root, "Mål folder");
                Directory.CreateDirectory(folder);
                string longDirectory = Path.Combine(root, new string('x', 225), new string('y', 225), new string('z', 100));
                Directory.CreateDirectory(longDirectory);
                string file = Path.Combine(longDirectory, "Mål.txt");
                File.WriteAllText(file, "content-only-marker");

                using var index = new DesktopSearchIndex(root);
                await Assert.ThrowsAsync<InvalidOperationException>(() => index.SearchAsync("mål", 8, CancellationToken.None));
                await index.BuildAsync();
                var preview = await index.SearchAsync("MÅL", 1, CancellationToken.None);
                Assert.Single(preview.Matches);
                Assert.True(preview.HasMore);

                var results = await index.SearchAsync("mÅl", 8, CancellationToken.None);
                Assert.False(results.HasMore);
                Assert.Equal(new[] { folder, file }.OrderBy(path => path),
                    results.Matches.Select(match => match.Path).OrderBy(path => path));
                Assert.Empty((await index.SearchAsync("content-only-marker", 8, CancellationToken.None)).Matches);
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public async Task WatcherUpdatesNewFilesAndReplacesRenamedSubtrees()
        {
            string root = Path.Combine(Path.GetTempPath(), "planb-search-" + Guid.NewGuid());
            try
            {
                string downloads = Path.Combine(root, "Downloads");
                string oldFolder = Path.Combine(downloads, "old folder");
                string newFolder = Path.Combine(downloads, "new folder");
                string original = Path.Combine(oldFolder, "report-original.txt");
                Directory.CreateDirectory(oldFolder);
                File.WriteAllText(original, "");
                using var index = new DesktopSearchIndex(root, new[] { downloads });
                await index.BuildAsync();
                Assert.Equal(original, Assert.Single((await index.SearchAsync("report", 8, CancellationToken.None)).Matches).Path);

                Directory.Move(oldFolder, newFolder);
                string added = Path.Combine(downloads, "report-new.txt");
                File.WriteAllText(added, "");
                string moved = Path.Combine(newFolder, "report-original.txt");
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                for (;;)
                {
                    var results = await index.SearchAsync("report", 8, deadline.Token);
                    if (results.Matches.Select(match => match.Path).ToHashSet().SetEquals(new[] { added, moved }))
                        break;
                    await Task.Delay(50, deadline.Token);
                }
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public async Task SavedIndexOpensWithoutAnotherBuildAndReconcilesOfflineChanges()
        {
            string fixture = Path.Combine(Path.GetTempPath(), "planb-search-cache-" + Guid.NewGuid());
            string root = Path.Combine(fixture, "drive");
            string cache = Path.Combine(fixture, "cache");
            string downloads = Path.Combine(root, "Downloads");
            string oldPath = Path.Combine(downloads, "report-old.txt");
            string newPath = Path.Combine(downloads, "report-new.txt");
            string unchanged = Path.Combine(root, "unchanged-report.txt");
            Directory.CreateDirectory(downloads);
            File.WriteAllText(oldPath, "");
            File.WriteAllText(unchanged, "");
            try
            {
                using (var first = new DesktopSearchIndex(root, cacheDirectory: cache))
                {
                    await first.RestoreAsync();
                    Assert.False(first.IsBuilt);
                    await first.BuildAsync();
                    Assert.True(File.Exists(Path.Combine(cache, "index.bin")));
                }

                File.Move(oldPath, newPath);
                Assert.NotNull(new DesktopSearchCache(cache, root).Read(CancellationToken.None));
                using var second = new DesktopSearchIndex(root, new[] { downloads }, cacheDirectory: cache);
                await second.RestoreAsync();
                Assert.True(second.IsBuilt);

                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var immediate = (await second.SearchAsync("report", 8, deadline.Token)).Matches;
                Assert.Contains(immediate, match => match.Path == unchanged);
                Assert.DoesNotContain(immediate, match => match.Path == oldPath);
                for (;;)
                {
                    var refreshed = (await second.SearchAsync("report", 8, deadline.Token)).Matches;
                    if (refreshed.Select(match => match.Path).ToHashSet().SetEquals(new[] { unchanged, newPath }))
                        break;
                    await Task.Delay(50, deadline.Token);
                }
            }
            finally { Directory.Delete(fixture, true); }
        }
    }
}
