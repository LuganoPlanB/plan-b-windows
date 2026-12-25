// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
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
        public void ConfigurationPinsBlockLeafAndAncestorRenameAfterAttributeOnlyControl()
        {
            string parent = Path.Combine(directory, "Parent"), leaf = Path.Combine(parent, "config");
            Directory.CreateDirectory(leaf);
            // Native red control: this was the old production access mask.
            // Attribute-only access permits renaming despite read-only sharing.
            using (var metadataOnly = OpenDirectory(leaf, 0x80, 1, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero))
            {
                Assert.False(metadataOnly.IsInvalid);
                MoveFixture(leaf, leaf + "-control");
                MoveFixture(leaf + "-control", leaf);
            }
            var reader = new DesktopConfigurationFiles(leaf);
            using (reader.PinRoot(false))
            {
                Assert.Throws<IOException>(() => Directory.Move(leaf, leaf + "-blocked"));
                Assert.Throws<IOException>(() => Directory.Move(parent, parent + "-blocked"));
            }
            MoveFixture(leaf, leaf + "-released");
            MoveFixture(parent, parent + "-released");
        }

        // Only fixture setup/release retries transient native sharing conflicts.
        // The two protected production assertions above remain single attempts.
        internal static void MoveFixture(string source, string destination)
        {
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (true)
            {
                try { Directory.Move(source, destination); return; }
                catch (IOException error) when ((error.HResult & 0xffff) == 32 && DateTime.UtcNow < deadline) { Thread.Sleep(25); }
            }
        }

        [Fact]
        public void AliasCommitSharingAllowsChildRenameButPinsLeafAncestorsAndNonemptyReparseGuard()
        {
            string parent = Path.Combine(directory, "Editor"), leaf = Path.Combine(parent, "config"), target = Path.Combine(directory, "Target");
            Directory.CreateDirectory(leaf); Directory.CreateDirectory(target);
            string control = Path.Combine(directory, "UnpinnedControl"); Directory.CreateDirectory(control);
            Assert.True(SetJunction(control, target, out int controlError), "Valid native reparse control, error " + controlError);
            Directory.Delete(control);
            var reader = new DesktopConfigurationFiles(leaf);
            string source = Path.Combine(leaf, "source.tmp"), destination = Path.Combine(leaf, "destination.tmp");
            File.WriteAllText(source, "owned fixture");
            using (reader.PinRoot(false)) Assert.Throws<IOException>(() => File.Move(source, destination));
            File.Delete(source);
            using (var pins = reader.PinRoot(false))
            {
                reader.AllowAliasChildWrites(pins);
                // Only the nondeletable guard exists here. Its own handle keeps
                // the directory nonempty even when every other file is absent.
                string guard = Assert.Single(Directory.GetFiles(leaf));
                Assert.Throws<IOException>(() => File.Delete(guard));
                Assert.False(SetJunction(leaf, target, out int error)); Assert.Equal(145, error);
                Assert.Throws<IOException>(() => Directory.Move(leaf, leaf + "-blocked"));
                Assert.Throws<IOException>(() => Directory.Move(parent, parent + "-blocked"));
                File.WriteAllText(source, "owned fixture"); File.Move(source, destination);
                Assert.Equal("owned fixture", File.ReadAllText(destination));
                Assert.Throws<ArgumentException>(() => reader.AllowAliasChildWrites(pins));
            }
            Assert.Equal(new[] { destination }, Directory.GetFiles(leaf));
            MoveFixture(leaf, leaf + "-released"); MoveFixture(parent, parent + "-released");
        }

        private static bool SetJunction(string path, string target, out int error)
        {
            using var handle = OpenDirectory(path, 0x40000000, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (handle.IsInvalid) { error = Marshal.GetLastWin32Error(); return false; }
            string substitute = @"\??\" + target;
            byte[] names = Encoding.Unicode.GetBytes(substitute + "\0" + target + "\0");
            byte[] buffer = new byte[16 + names.Length];
            BitConverter.GetBytes(0xa0000003u).CopyTo(buffer, 0);
            BitConverter.GetBytes((ushort)(8 + names.Length)).CopyTo(buffer, 4);
            BitConverter.GetBytes((ushort)(substitute.Length * 2)).CopyTo(buffer, 10);
            BitConverter.GetBytes((ushort)((substitute.Length + 1) * 2)).CopyTo(buffer, 12);
            BitConverter.GetBytes((ushort)(target.Length * 2)).CopyTo(buffer, 14); names.CopyTo(buffer, 16);
            bool result = DeviceIoControl(handle, 0x900a4, buffer, buffer.Length, IntPtr.Zero, 0, out _, IntPtr.Zero);
            error = result ? 0 : Marshal.GetLastWin32Error(); return result;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] input, int length, IntPtr output, int outputLength, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle OpenDirectory(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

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

        [Fact]
        public void PaletteIdentityIncludesSelectedBytesAndMissingDirectoryWithoutWriting()
        {
            File.WriteAllText(FileName, "schema=1\nappearance.palette='test'");
            var missing = Open().ReadSet();
            Assert.True(missing.Files["themes/test.toml"].Missing);
            Assert.False(Directory.Exists(Path.Combine(Root, "themes")));
            Assert.Equal(missing.Identity, Open().ReadSet().Identity);
            string themes = Path.Combine(Root, "themes"); Directory.CreateDirectory(themes);
            string palette = Path.Combine(themes, "test.toml");
            File.WriteAllText(palette, "schema=1\nappearance.background='#000000'");
            var first = Open().ReadSet();
            Assert.NotEqual(missing.Identity, first.Identity);
            Assert.Equal(first.Identity, Open().ReadSet().Identity);
            File.WriteAllText(palette, "schema=1\nappearance.background='#ffffff'");
            Assert.NotEqual(first.Identity, Open().ReadSet().Identity);
            File.Delete(palette);
            Assert.Equal(missing.Identity, Open().ReadSet().Identity);
            File.WriteAllText(FileName, "schema=1\nappearance.palette='../escape'");
            Assert.Equal(5, Open().ReadSet().Files.Count);
            Assert.Equal("file-not-approved", Open().Read("themes/../escape.toml").Diagnostic.Code);
        }

        [Fact]
        public void PaletteJunctionAndFileSymlinkEscapesAreRejectedByHandles()
        {
            File.WriteAllText(FileName, "schema=1\nappearance.palette='test'");
            string outside = Path.Combine(directory, "outside"), themes = Path.Combine(Root, "themes");
            Directory.CreateDirectory(outside); Directory.CreateDirectory(themes);
            string external = Path.Combine(outside, "test.toml");
            File.WriteAllText(external, "schema=1\nappearance.background='#123456'");
            Assert.True(SetJunction(themes, outside, out int error), "Junction fixture error " + error);
            Assert.Equal("file-unreadable", Open().ReadSet().Files["themes/test.toml"].Diagnostic.Code);
            Directory.Delete(themes); Directory.CreateDirectory(themes);
            string link = Path.Combine(themes, "test.toml"); File.CreateSymbolicLink(link, external);
            Assert.Equal("file-unreadable", Open().Read("themes/test.toml").Diagnostic.Code);
            File.Delete(link);
            File.WriteAllText(link, "schema=1");
            Assert.True(Open().Read("themes/test.toml").Success);
            using var exclusive = File.Open(link, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Equal("file-unreadable", Open().Read("themes/test.toml").Diagnostic.Code);
        }

        [Fact]
        public void SelectedPaletteWatcherUsesPinnedDirectoryAndReleasesItOnDispose()
        {
            File.WriteAllText(FileName, "schema=1\nappearance.palette='test'");
            string themes = Path.Combine(Root, "themes"), outside = Path.Combine(directory, "outside-watch");
            Directory.CreateDirectory(themes); Directory.CreateDirectory(outside);
            Assert.True(SetJunction(themes, outside, out int error), "Junction fixture error " + error);
            Assert.Throws<IOException>(() => Open().WatchSelectedPalette(() => { }, () => { }));
            Directory.Delete(themes); Directory.CreateDirectory(themes);
            string file = Path.Combine(themes, "test.toml"); File.WriteAllText(file, "schema=1");
            using var notified = new ManualResetEventSlim();
            using (var watcher = Open().WatchSelectedPalette(() => notified.Set(), () => { }))
            {
                Assert.Single(watcher.Filters); Assert.Contains("test.toml", watcher.Filters);
                File.WriteAllText(file, "schema=1\nappearance.spacing=4");
                Assert.True(notified.Wait(TimeSpan.FromSeconds(5)), "Selected palette notification did not arrive");
            }
            MoveFixture(themes, themes + "-released");
            File.WriteAllText(FileName, "schema=1");
            Assert.Null(Open().WatchSelectedPalette(() => { }, () => { }));
        }
    }
}
