// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using CairoDesktop.Common;
using Xunit;

namespace CairoDesktop.Tests
{
    public sealed class DesktopConfigurationFilesTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "PlanB-Toml-" + Guid.NewGuid());
        private string Root => Path.Combine(directory, "config");
        private string FileName => Path.Combine(Root, "desktop.toml");
        public DesktopConfigurationFilesTests() => Directory.CreateDirectory(Root);
        public void Dispose() => Directory.Delete(directory, true);
        private DesktopConfigurationFiles Open() => new(Root);

        [Fact]
        public void MissingRootAndFileMeanDefaultsWithoutCreatingAnything()
        {
            Directory.Delete(Root);
            Assert.True(Open().Read("desktop.toml").Missing);
            Assert.False(Directory.Exists(Root));
            Directory.CreateDirectory(Root);
            Assert.True(Open().Read("desktop.toml").Missing);
            Assert.Empty(Directory.GetFiles(Root));
        }

        [Fact]
        public void GoodAndBadReadsPreserveEveryProfileByteAndReleaseHandles()
        {
            File.WriteAllText(FileName, "schema=1\n# synthetic\n");
            File.WriteAllText(Path.Combine(directory, "settings.json"), "{\"Theme\":\"Synthetic\"}");
            var paths = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
            var hashes = paths.Select(p => SHA256.HashData(File.ReadAllBytes(p))).ToArray();
            Assert.True(Open().Read("desktop.toml").Success);
            for (int i = 0; i < paths.Length; i++) Assert.Equal(hashes[i], SHA256.HashData(File.ReadAllBytes(paths[i])));
            File.WriteAllText(FileName, "schema=1\nsecret=\"Budget-private-2026.xlsx");
            byte[] original = File.ReadAllBytes(FileName);
            Assert.False(Open().Read("desktop.toml").Success);
            Assert.Equal(original, File.ReadAllBytes(FileName));
            using var exclusive = File.Open(FileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }

        [Fact]
        public void OversizeFileIsRejectedBeforeParsing()
        {
            File.WriteAllBytes(FileName, new byte[DesktopTomlReader.MaximumBytes + 1]);
            Assert.Equal("file-too-large", Open().Read("desktop.toml").Diagnostic.Code);
        }

        [Fact]
        public void SharingRefusalIsAnErrorAndReleasesPinnedDirectories()
        {
            File.WriteAllText(FileName, "schema=1");
            using (File.Open(FileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal("file-unreadable", Open().Read("desktop.toml").Diagnostic.Code);
            Assert.True(Open().Read("desktop.toml").Success);
            Directory.Move(Root, Root + "-moved");
        }

        [Fact]
        public void ADirectoryInPlaceOfFileIsRejected()
        {
            Directory.CreateDirectory(FileName);
            Assert.False(Open().Read("desktop.toml").Success);
        }

        [Theory]
        [InlineData("../settings.json")]
        [InlineData("C:\\Private\\Docs\\desktop.toml")]
        [InlineData("desktop.toml:stream")]
        public void UnapprovedRelativeAbsoluteAndStreamPathsAreNeverRead(string path)
        {
            Assert.Equal("file-not-approved", Open().Read(path).Diagnostic.Code);
            Assert.Empty(Directory.GetFiles(Root));
        }

        [Fact]
        public void RejectsSymbolicFileRedirectEvenToApprovedSibling()
        {
            string target = Path.Combine(Root, "aliases.toml");
            File.WriteAllText(target, "schema=1");
            File.CreateSymbolicLink(FileName, target);
            Assert.Equal("file-unreadable", Open().Read("desktop.toml").Diagnostic.Code);
            File.Delete(FileName);
            Assert.Equal("schema=1", File.ReadAllText(target));
        }

        [Fact]
        public void RejectsDirectoryRedirectInAnyAncestor()
        {
            string target = Path.Combine(directory, "target");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "desktop.toml"), "schema=1");
            Directory.Delete(Root);
            Directory.CreateSymbolicLink(Root, target);
            Assert.Equal("file-unreadable", Open().Read("desktop.toml").Diagnostic.Code);
            Assert.Equal("file-unreadable", new DesktopConfigurationFiles(Path.Combine(Root, "nested")).Read("desktop.toml").Diagnostic.Code);
            Directory.Delete(Root);
        }

        [Fact]
        public void RootMustBeLocalAndAbsolute()
        {
            Assert.Throws<ArgumentNullException>(() => new DesktopConfigurationFiles(null));
            Assert.Throws<ArgumentException>(() => new DesktopConfigurationFiles("relative"));
            Assert.Throws<ArgumentException>(() => new DesktopConfigurationFiles(@"\\server\share\config"));
        }
    }
}
