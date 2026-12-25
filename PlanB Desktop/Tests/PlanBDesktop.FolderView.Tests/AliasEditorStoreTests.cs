// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class AliasEditorStoreTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "PlanB-AliasEditor-" + Guid.NewGuid().ToString("N"));
        private string PathFor(string name = "aliases.toml") => Path.Combine(root, name);
        private AliasEditorStore Store => new(root);

        private static AliasEditPlan Plan(AliasEditorSnapshot snapshot, string label = "Editor") => AliasDocumentEditor.Prepare(snapshot.Bytes, new[] { new AliasEdit(ApplicationAliasKind.Executable, "Code.exe", label) });
        private void Write(string text, string name = "aliases.toml")
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(PathFor(name), text);
        }

        public void Dispose()
        {
            if (!Directory.Exists(root))
                return;
            foreach (string file in Directory.GetFiles(root))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(root, true);
        }

        [Fact]
        public async Task DiscoveryAndNoOpDoNotCreateAFreshDirectoryButExplicitSaveDoes()
        {
            var store = Store;
            Assert.False(Directory.Exists(root));
            var snapshot = await store.ReadAsync();
            Assert.Null(snapshot.Diagnostic);
            Assert.Empty(snapshot.Aliases.Executables);
            var noOp = AliasDocumentEditor.Prepare(snapshot.Bytes, Array.Empty<AliasEdit>());
            Assert.Equal(AliasEditStatus.Unchanged, (await store.SaveAsync(snapshot, noOp)).Status);
            Assert.False(Directory.Exists(root));
            var result = await store.SaveAsync(snapshot, Plan(snapshot));
            Assert.Equal(AliasEditStatus.Saved, result.Status);
            Assert.Equal(result.Revision, (await store.ReadAsync()).Revision);
            Assert.Equal("Editor", (await store.ReadAsync()).Aliases.Executables["Code.exe"]);
            Assert.False(File.Exists(PathFor("aliases.toml.bak")));
            Assert.Equal(new[] { "aliases.toml" }, Directory.GetFiles(root).Select(Path.GetFileName));
        }

        [Fact]
        public async Task ExistingFileUsesAtomicReplacementAndKeepsExactPriorBytesInBackup()
        {
            byte[] original = new byte[]
            {
                239,
                187,
                191
            }.Concat(Encoding.UTF8.GetBytes("# manual\r\nschema=1\r\n[aliases.exe]\r\n'Code.exe'='Manual' # original\r\n")).ToArray();
            Directory.CreateDirectory(root);
            File.WriteAllBytes(PathFor(), original);
            var store = Store;
            var snapshot = await store.ReadAsync();
            Assert.Equal(AliasEditStatus.Saved, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
            Assert.Equal(original, File.ReadAllBytes(PathFor("aliases.toml.bak")));
            Assert.Contains("# original\r\n", File.ReadAllText(PathFor()));
            var after = await store.ReadAsync();
            DateTime stamp = File.GetLastWriteTimeUtc(PathFor());
            Assert.Equal(AliasEditStatus.Unchanged, (await store.SaveAsync(after, Plan(after))).Status);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(PathFor()));
            Assert.Equal(nameof(AliasEditorSnapshot), after.ToString());
        }

        [Theory]
        [InlineData("create")]
        [InlineData("replace")]
        [InlineData("export")]
        public async Task ActualEditorCommitKeepsLeafAndAncestorPinsAndDeletesOnlyItsOwnGuard(string mode)
        {
            string parent = Path.Combine(root, "Parent"), config = Path.Combine(parent, "config"); Directory.CreateDirectory(config);
            string primary = Path.Combine(config, "aliases.toml");
            if (mode != "create") File.WriteAllText(primary, "schema=1\n[aliases.exe]\n'Code.exe'='Manual'");
            string unowned = Path.Combine(config, ".aliases-" + Guid.NewGuid().ToString("N") + ".tmp"); File.WriteAllText(unowned, "unowned");
            var store = new AliasEditorStore(config); var snapshot = await store.ReadAsync(); int commits = 0;
            store.Phase = at =>
            {
                if (at != "before-commit") return;
                commits++;
                Assert.Throws<IOException>(() => Directory.Move(config, config + "-blocked"));
                Assert.Throws<IOException>(() => Directory.Move(parent, parent + "-blocked"));
            };
            Assert.Equal(mode == "export" ? AliasEditStatus.Exported : AliasEditStatus.Saved, (await store.SaveAsync(snapshot, Plan(snapshot), mode == "export")).Status);
            Assert.Equal(1, commits); Assert.Equal("unowned", File.ReadAllText(unowned));
            Assert.Equal(new[] { unowned }, Directory.GetFiles(config, ".aliases-*.tmp"));
            if (mode == "replace") Assert.Equal(snapshot.Bytes, File.ReadAllBytes(primary + ".bak"));
            if (mode == "export") Assert.Equal(snapshot.Bytes, File.ReadAllBytes(primary));
            DesktopConfigurationFilesTests.MoveFixture(config, config + "-released"); DesktopConfigurationFilesTests.MoveFixture(parent, parent + "-released");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ConcurrentStrictReaderRetriesOnlySharingAndRechecksRevisionBeforeCommit(bool externalEdit)
        {
            Directory.CreateDirectory(root);
            var store = Store; var snapshot = await store.ReadAsync(); IDisposable blocker = null; int retries = 0;
            store.Phase = at =>
            {
                if (at == "before-commit") blocker = new DesktopConfigurationFiles(root).PinRoot(false);
                if (at != "commit-retry") return;
                retries++; blocker.Dispose(); blocker = null;
                if (externalEdit) Write("schema=1\n[aliases.exe]\n'Code.exe'='External'");
            };
            try
            {
                Assert.Equal(externalEdit ? AliasEditStatus.Conflict : AliasEditStatus.Saved, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
                Assert.Equal(1, retries);
                Assert.Equal(externalEdit ? "External" : "Editor", (await store.ReadAsync()).Aliases.Executables["Code.exe"]);
                Assert.Empty(Directory.GetFiles(root, ".aliases-*.tmp"));
            }
            finally { blocker?.Dispose(); }
        }

        [Theory]
        [InlineData("before-write", false)]
        [InlineData("before-replace", false)]
        [InlineData("before-replace", true)]
        public async Task ConcurrentManualOrOtherConfigurationSaveConflictsAndCleansOnlyOwnTemporary(string phase, bool other)
        {
            Write("schema=1\n[aliases.exe]\n'Code.exe'='Manual'");
            var store = Store;
            var snapshot = await store.ReadAsync();
            store.Phase = at =>
            {
                if (at == phase)
                    Write(other ? "schema=1\ntaskbar.labels=true" : "schema=1\n[aliases.exe]\n'Code.exe'='External'", other ? "desktop.toml" : "aliases.toml");
            };
            Assert.Equal(AliasEditStatus.Conflict, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
            Assert.Contains(other ? "Manual" : "External", File.ReadAllText(PathFor()));
            Assert.Empty(Directory.GetFiles(root, ".aliases-*.tmp"));
            Assert.False(File.Exists(PathFor("aliases.toml.bak")));
        }

        [Theory]
        [InlineData("aliases.toml")]
        [InlineData("aliases.toml.bak")]
        public async Task InvalidOriginalOrBackupIsProtected(string name)
        {
            Write("schema=1", name == "aliases.toml.bak" ? "aliases.toml" : "desktop.toml");
            Write("schema=1\n[aliases.exe]\n'C:\\Private\\Code.exe'='Budget-private-2026.xlsx'", name);
            var store = Store;
            var snapshot = await store.ReadAsync();
            Assert.NotNull(snapshot.Diagnostic);
            byte[] before = File.ReadAllBytes(PathFor(name));
            Assert.Equal(AliasEditStatus.Refused, (await store.SaveAsync(snapshot, AliasDocumentEditor.Prepare(null, new[] { new AliasEdit(ApplicationAliasKind.Executable, "Code.exe", "Editor") }))).Status);
            Assert.Equal(before, File.ReadAllBytes(PathFor(name)));
            Assert.DoesNotContain("Private", snapshot.Diagnostic.ToString());
        }

        [Fact]
        public async Task UnsupportedRootNeverThrowsAtConstructionOrReadAndCannotWrite()
        {
            foreach (string path in new[]
            {
                @"\\server\share\config",
                "relative-config"
            }

            )
            {
                var store = new AliasEditorStore(path);
                var snapshot = await store.ReadAsync();
                Assert.NotNull(snapshot.Diagnostic);
                Assert.Equal(AliasEditStatus.Refused, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
            }

            Assert.Throws<ArgumentNullException>(() => new AliasEditorStore(null));
        }

        [Fact]
        public async Task ReadOnlyPathAndUnexpectedDirectoryAreRefusedWithoutReplacement()
        {
            Write("schema=1");
            var store = Store;
            var snapshot = await store.ReadAsync();
            File.SetAttributes(PathFor(), FileAttributes.ReadOnly);
            Assert.Equal(AliasEditStatus.Refused, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
            Assert.Equal("schema=1", File.ReadAllText(PathFor()));
            File.SetAttributes(PathFor(), FileAttributes.Normal);
            File.Delete(PathFor());
            Directory.CreateDirectory(PathFor());
            Assert.NotNull((await store.ReadAsync()).Diagnostic);
        }

        [Fact]
        public async Task ExportDoesNotEditOriginalOrClobberExistingExport()
        {
            Write("schema=1\naliases={exe={'Code.exe'='Manual'}}");
            var store = Store;
            var snapshot = await store.ReadAsync();
            var plan = Plan(snapshot);
            Assert.Equal(AliasEditStatus.ExportRequired, (await store.SaveAsync(snapshot, plan)).Status);
            Assert.Equal(AliasEditStatus.Exported, (await store.SaveAsync(snapshot, plan, true)).Status);
            Assert.Equal(snapshot.Bytes, File.ReadAllBytes(PathFor()));
            byte[] exported = File.ReadAllBytes(PathFor("aliases.export.toml"));
            Assert.Equal(AliasEditStatus.Conflict, (await store.SaveAsync(snapshot, plan, true)).Status);
            Assert.Equal(exported, File.ReadAllBytes(PathFor("aliases.export.toml")));
            File.Delete(PathFor("aliases.export.toml"));
            Directory.CreateDirectory(PathFor("aliases.export.toml"));
            Assert.Equal(AliasEditStatus.Conflict, (await store.SaveAsync(snapshot, plan, true)).Status);
        }

        [Fact]
        public async Task PreExistingTemporaryIsNeverDeletedOrOverwritten()
        {
            Write("schema=1");
            var store = Store;
            var snapshot = await store.ReadAsync();
            string leaf = ".aliases-" + Guid.NewGuid().ToString("N") + ".tmp";
            Write("owned by another operation", leaf);
            store.TemporaryLeaf = () => leaf;
            Assert.Equal(AliasEditStatus.Refused, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
            Assert.Equal("owned by another operation", File.ReadAllText(PathFor(leaf)));
            store.TemporaryLeaf = () => "../unapproved.tmp";
            Assert.Equal(AliasEditStatus.Refused, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
        }

        [Fact]
        public async Task TemporaryCorruptionAndCancellationCannotReachThePrimary()
        {
            Write("schema=1");
            var store = Store;
            var snapshot = await store.ReadAsync();
            store.Phase = at =>
            {
                if (at == "before-replace")
                    File.WriteAllText(Directory.GetFiles(root, ".aliases-*.tmp").Single(), "corrupted");
            };
            Assert.Equal(AliasEditStatus.Refused, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
            Assert.Equal("schema=1", File.ReadAllText(PathFor()));
            foreach (string phase in new[] { "before-replace", "before-commit" })
            {
                using var cancel = new CancellationTokenSource();
                store.Phase = at => { if (at == phase) cancel.Cancel(); };
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(snapshot, Plan(snapshot), token: cancel.Token));
                Assert.Empty(Directory.GetFiles(root, ".aliases-*.tmp"));
                Assert.Equal("schema=1", File.ReadAllText(PathFor()));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ReadAsync(cancel.Token));
            }
        }

        [Fact]
        public async Task BackupRevisionNoOpRevisionAndInvalidPlanAreChecked()
        {
            Write("schema=1");
            var store = Store;
            var snapshot = await store.ReadAsync();
            Write("schema=1 # new backup", "aliases.toml.bak");
            Assert.Equal(AliasEditStatus.Conflict, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
            Assert.Equal(AliasEditStatus.Conflict, (await store.SaveAsync(snapshot, AliasDocumentEditor.Prepare(snapshot.Bytes, Array.Empty<AliasEdit>()))).Status);
            Assert.Equal(AliasEditStatus.Refused, (await store.SaveAsync(snapshot, new AliasEditPlan(AliasEditStatus.Ready, AppNameAliases.Empty, Encoding.UTF8.GetBytes("invalid")))).Status);
            Assert.Equal(AliasEditStatus.Refused, (await store.SaveAsync(null, null)).Status);
        }

        [Theory]
        [InlineData("aliases.toml")]
        [InlineData("aliases.toml.bak")]
        public async Task RedirectedPrimaryOrBackupNeverTouchesItsTarget(string name)
        {
            Write("schema=1", "target.toml");
            if (name.EndsWith(".bak", StringComparison.Ordinal))
                Write("schema=1");
            File.CreateSymbolicLink(PathFor(name), PathFor("target.toml"));
            try
            {
                var store = Store;
                var snapshot = await store.ReadAsync();
                Assert.NotNull(snapshot.Diagnostic);
                Assert.Equal(AliasEditStatus.Refused, (await store.SaveAsync(snapshot, Plan(snapshot))).Status);
                Assert.Equal("schema=1", File.ReadAllText(PathFor("target.toml")));
            }
            finally
            {
                File.Delete(PathFor(name));
            }
        }

        [Fact]
        public async Task RedirectedRootAndOversizedOriginalAreProtected()
        {
            Write("schema=1");
            string link = PathFor("redirect");
            Directory.CreateSymbolicLink(link, root);
            try
            {
                Assert.NotNull((await new AliasEditorStore(Path.Combine(link, "nested")).ReadAsync()).Diagnostic);
            }
            finally
            {
                Directory.Delete(link);
            }

            File.WriteAllBytes(PathFor(), new byte[DesktopTomlReader.MaximumBytes + 1]);
            Assert.NotNull((await Store.ReadAsync()).Diagnostic);
        }

        [Fact]
        public void TemporaryReaderAcceptsOnlyOwnedLeafAndExactBytes()
        {
            Directory.CreateDirectory(root);
            var reader = new DesktopConfigurationFiles(root);
            Assert.False(reader.TemporaryMatches("aliases.toml", Array.Empty<byte>()));
            Assert.False(DesktopConfigurationFiles.IsAliasTemporaryLeaf(null));
            Assert.False(DesktopConfigurationFiles.IsAliasTemporaryLeaf(".aliases-" + new string ('x', 32) + ".tmp"));
            string leaf = ".aliases-" + Guid.NewGuid().ToString("N") + ".tmp";
            Write("abc", leaf);
            Assert.True(reader.TemporaryMatches(leaf, Encoding.UTF8.GetBytes("abc")));
            Assert.False(reader.TemporaryMatches(leaf, Encoding.UTF8.GetBytes("abd")));
            Assert.False(reader.TemporaryMatches(leaf, Array.Empty<byte>()));
        }
    }
}
