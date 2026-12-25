// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PlanBDesktop.Common
{
    public sealed class AliasEditorSnapshot
    {
        public string Revision { get; }
        public AppNameAliases Aliases { get; }
        public ConfigurationDiagnostic Diagnostic { get; }
        internal byte[] Bytes { get; }
        internal string BackupRevision { get; }
        internal DesktopConfigurationSet Files { get; }

        internal AliasEditorSnapshot(byte[] bytes, string backupRevision, AppNameAliases aliases, DesktopConfigurationSet files, ConfigurationDiagnostic diagnostic = null)
        {
            Bytes = bytes;
            Revision = Identity(bytes);
            BackupRevision = backupRevision;
            Aliases = aliases;
            Files = files;
            Diagnostic = diagnostic;
        }

        internal static string Identity(byte[] bytes) => bytes == null ? "missing" : Convert.ToHexString(SHA256.HashData(bytes));
        public override string ToString() => nameof(AliasEditorSnapshot);
    }

    public sealed record AliasStoreResult(AliasEditStatus Status, ConfigurationDiagnostic Diagnostic = null, string Revision = null)
    {
        public bool Success => Status is AliasEditStatus.Saved or AliasEditStatus.Unchanged or AliasEditStatus.Exported;
    }

    // One explicit operation, off the UI thread. No writer runs on discovery,
    // reload, construction, error or cancellation. The loader owns application.
    public sealed class AliasEditorStore
    {
        private readonly string root;
        internal Action<string> Phase { get; set; }
        internal Func<string> TemporaryLeaf { get; set; } = () => ".aliases-" + Guid.NewGuid().ToString("N") + ".tmp";

        public AliasEditorStore(string configurationRoot)
        {
            root = configurationRoot ?? throw new ArgumentNullException(nameof(configurationRoot));
        }

        public Task<AliasEditorSnapshot> ReadAsync(CancellationToken token = default) => Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            return Read();
        }, token);
        internal AliasEditorSnapshot Read()
        {
            try
            {
                var reader = new DesktopConfigurationFiles(root);
                var bytes = reader.ReadAliasBytes();
                var files = reader.ReadSet();
                var read = bytes == null ? new TomlReadResult(Missing: true) : DesktopTomlReader.Parse("aliases.toml", bytes);
                var aliases = AliasConfigurationCompiler.Compile(read, out var diagnostic);
                var backup = reader.ReadAliasBytes(true);
                if (backup != null && AliasConfigurationCompiler.Compile(DesktopTomlReader.Parse("aliases.toml", backup), out var backupError) == null)
                    diagnostic ??= new("aliases.toml.bak", backupError?.Line ?? 1, backupError?.Column ?? 1, "$", "alias-backup-protected");
                if (files.Files.TryGetValue("aliases.toml", out var file) && file.ContentIdentity != (bytes == null ? null : AliasEditorSnapshot.Identity(bytes)))
                    diagnostic ??= new("aliases.toml", 1, 1, "$", "alias-file-changed");
                return new(bytes, AliasEditorSnapshot.Identity(backup), aliases, files, diagnostic);
            }
            catch (Exception error)when (IsFileError(error))
            {
                return new(null, "unknown", null, null, new("aliases.toml", 1, 1, "$", "alias-file-unreadable"));
            }
        }

        public Task<AliasStoreResult> SaveAsync(AliasEditorSnapshot expected, AliasEditPlan plan, bool export = false, CancellationToken token = default) => Task.Run(() => Save(expected, plan, export, token), token);
        internal AliasStoreResult Save(AliasEditorSnapshot expected, AliasEditPlan plan, bool export = false, CancellationToken token = default)
        {
            if (expected?.Aliases == null || plan?.Aliases == null || expected.Diagnostic != null || plan.Status == AliasEditStatus.Invalid)
                return Failed(AliasEditStatus.Refused, "alias-document-protected");
            if (!export && plan.Status == AliasEditStatus.ExportRequired)
                return new(AliasEditStatus.ExportRequired);
            if (!export && plan.Status == AliasEditStatus.Unchanged)
                return SameRevision(expected, Read()) ? new(AliasEditStatus.Unchanged, Revision: expected.Revision) : Failed(AliasEditStatus.Conflict, "alias-file-changed");
            byte[] bytes = export ? plan.ExportBytes : plan.Bytes;
            if (bytes == null || AliasConfigurationCompiler.Compile(DesktopTomlReader.Parse("aliases.toml", bytes), out _) == null)
                return Failed(AliasEditStatus.Refused, "invalid-alias-edit");
            string temporary = null;
            bool created = false;
            IDisposable pins = null;
            try
            {
                token.ThrowIfCancellationRequested();
                var reader = new DesktopConfigurationFiles(root);
                pins = reader.PinRoot(true);
                var current = Read();
                if (!SameRevision(expected, current))
                    return Failed(AliasEditStatus.Conflict, "alias-file-changed");
                string path = Path.Combine(root, export ? "aliases.export.toml" : "aliases.toml");
                if (export && (File.Exists(path) || Directory.Exists(path)))
                    return Failed(AliasEditStatus.Conflict, "alias-export-exists");
                if (!export && File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                    return Failed(AliasEditStatus.Refused, "alias-file-read-only");
                string leaf = TemporaryLeaf();
                if (!DesktopConfigurationFiles.IsAliasTemporaryLeaf(leaf))
                    return Failed(AliasEditStatus.Refused, "alias-save-refused");
                temporary = Path.Combine(root, leaf);
                Phase?.Invoke("before-write");
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    stream.Write(bytes);
                    stream.Flush(true);
                }

                Phase?.Invoke("before-replace");
                token.ThrowIfCancellationRequested();
                // Refresh the complete known set and backup at the last boundary.
                // A manual save must not overwrite an editor's newer revision.
                if (!SameRevision(expected, Read()))
                    return Failed(AliasEditStatus.Conflict, "alias-file-changed");
                if (!reader.TemporaryMatches(leaf, bytes))
                    return Failed(AliasEditStatus.Refused, "alias-save-refused");
                reader.AllowAliasChildWrites(pins);
                Phase?.Invoke("before-commit");
                for (int attempt = 0; ; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    if (!SameRevision(expected, Read()))
                        return Failed(AliasEditStatus.Conflict, "alias-file-changed");
                    if (!reader.TemporaryMatches(leaf, bytes))
                        return Failed(AliasEditStatus.Refused, "alias-save-refused");
                    try
                    {
                        if (export || expected.Bytes == null) File.Move(temporary, path);
                        else File.Replace(temporary, path, path + ".bak");
                        break;
                    }
                    catch (IOException error) when ((error.HResult & 0xffff) == 32 && attempt < 3)
                    {
                        // A simultaneous approved reader briefly holds strict
                        // sharing. Revalidate the whole revision before retry.
                        Phase?.Invoke("commit-retry");
                        Thread.Sleep(25 * (attempt + 1));
                    }
                }
                temporary = null;
                return new(export ? AliasEditStatus.Exported : AliasEditStatus.Saved, Revision: AliasEditorSnapshot.Identity(bytes));
            }
            catch (Exception error)when (IsFileError(error))
            {
                return Failed(AliasEditStatus.Refused, "alias-save-refused");
            }
            finally
            {
                try
                {
                    // Retain every directory/guard lease through failure
                    // cleanup too; never delete through a replaced path.
                    if (created && temporary != null)
                        try { File.Delete(temporary); } catch { }
                }
                finally { pins?.Dispose(); }
            }
        }

        private static bool SameRevision(AliasEditorSnapshot expected, AliasEditorSnapshot current) => current.Diagnostic == null && expected.Revision == current.Revision && expected.BackupRevision == current.BackupRevision && expected.Files?.Identity == current.Files?.Identity;
        private static AliasStoreResult Failed(AliasEditStatus status, string code) => new(status, new("aliases.toml", 1, 1, "$", code));
        private static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException or NotSupportedException;
    }
}
