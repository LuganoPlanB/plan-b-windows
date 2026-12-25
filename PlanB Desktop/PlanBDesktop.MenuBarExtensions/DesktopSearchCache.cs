// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Immutable;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace PlanBDesktop.MenuBarExtensions
{
    internal sealed class DesktopSearchCache(string directory, string root)
    {
        private const int Format = 0x32534650;
        private const long MaximumBytes = 512 * 1024 * 1024;
        private static readonly object WriteGate = new();

        private string CacheFile => Path.Combine(directory, "index.bin");

        internal ImmutableDictionary<string, SearchFolder> Read(CancellationToken token)
        {
            if (!File.Exists(CacheFile))
                return null;

            using var identity = WindowsIdentity.GetCurrent();
            EnsurePrivate(identity.User, create: false);
            using var stream = new FileStream(CacheFile, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                128 * 1024, FileOptions.SequentialScan);
            using var reader = new BinaryReader(stream);
            if (stream.Length > MaximumBytes || reader.ReadInt32() != Format ||
                !DesktopSearchInventory.Paths.Equals(ReadText(reader), root))
                throw new InvalidDataException("Unknown search cache or profile drive.");

            var expectedRoot = ReadStamp(reader);
            if (DesktopSearchInventory.ReadStamp(root) is not SearchFolderStamp currentRoot || !currentRoot.SameFolder(expectedRoot))
                throw new InvalidDataException("The search cache belongs to another volume.");

            int count = ReadCount(reader, Math.Min(2_000_000, (int)((stream.Length - stream.Position) / 9)));
            var records = ImmutableDictionary.CreateBuilder<string, SearchFolder>(DesktopSearchInventory.Paths);
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                string folder = ReadText(reader);
                SearchFolderStamp? stamp = reader.ReadBoolean() ? ReadStamp(reader) : null;
                if (!Path.IsPathFullyQualified(folder) || Path.GetFullPath(folder) != folder ||
                    !DesktopSearchInventory.Within(folder, root) || DesktopSearchInventory.Within(folder, directory) ||
                    records.ContainsKey(folder))
                    throw new InvalidDataException("Invalid folder in the search cache.");

                int entryCount = ReadCount(reader, Math.Min(2_000_000, (int)((stream.Length - stream.Position) / 7)));
                var entries = new SearchChild[entryCount];
                for (int j = 0; j < entries.Length; j++)
                {
                    string name = ReadText(reader);
                    if (name.Length == 0 || name is "." or ".." || name.AsSpan().IndexOfAny('\\', '/', ':') >= 0 ||
                        name.Contains('\0'))
                        throw new InvalidDataException("Invalid entry in the search cache.");
                    entries[j] = new SearchChild(name, reader.ReadBoolean());
                }
                records.Add(folder, new SearchFolder(stamp, entries));
            }

            if (stream.Position != stream.Length || !records.ContainsKey(root))
                throw new InvalidDataException("Incomplete search cache.");
            foreach (string folder in records.Keys)
                if (!DesktopSearchInventory.Paths.Equals(folder, root) && !records.ContainsKey(Path.GetDirectoryName(folder)))
                    throw new InvalidDataException("The search cache has a missing parent folder.");
            return records.ToImmutable();
        }

        internal void Write(ImmutableDictionary<string, SearchFolder> snapshot, CancellationToken token)
        {
            if (DesktopSearchInventory.ReadStamp(root) is not SearchFolderStamp rootStamp)
                return;
            lock (WriteGate)
            {
                token.ThrowIfCancellationRequested();
                using var identity = WindowsIdentity.GetCurrent();
                EnsurePrivate(identity.User, create: true);
                string pending = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    var permissions = new FileSecurity();
                    permissions.SetOwner(identity.User);
                    permissions.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                    permissions.AddAccessRule(new FileSystemAccessRule(identity.User, FileSystemRights.FullControl,
                        AccessControlType.Allow));
                    using (var stream = new FileInfo(pending).Create(FileMode.CreateNew, FileSystemRights.Write,
                        FileShare.None, 128 * 1024, FileOptions.SequentialScan, permissions))
                    using (var writer = new BinaryWriter(stream))
                    {
                        writer.Write(Format);
                        WriteText(writer, root);
                        WriteStamp(writer, rootStamp);
                        writer.Write(snapshot.Count);
                        foreach (var (folder, value) in snapshot)
                        {
                            token.ThrowIfCancellationRequested();
                            WriteText(writer, folder);
                            writer.Write(value.Stamp.HasValue);
                            if (value.Stamp.HasValue)
                                WriteStamp(writer, value.Stamp.Value);
                            writer.Write(value.Children.Length);
                            foreach (var child in value.Children)
                            {
                                WriteText(writer, child.Name);
                                writer.Write(child.Descend);
                            }
                            if (stream.Position > MaximumBytes)
                                throw new InvalidDataException("The search cache exceeds the size limit.");
                        }
                        stream.Flush(flushToDisk: true);
                    }
                    token.ThrowIfCancellationRequested();
                    File.Move(pending, CacheFile, overwrite: true);
                }
                finally
                {
                    if (File.Exists(pending))
                        File.Delete(pending);
                }
            }
        }

        private void EnsurePrivate(SecurityIdentifier user, bool create)
        {
            if (user == null || new DriveInfo(Path.GetPathRoot(directory)).DriveType != DriveType.Fixed)
                throw new IOException("The search cache requires a private local directory.");

            for (string path = CacheFile; path != null; path = Path.GetDirectoryName(path))
            {
                if ((Directory.Exists(path) || File.Exists(path)) &&
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("The search cache path contains a reparse point.");
            }

            var folder = new DirectoryInfo(directory);
            if (!folder.Exists && create)
            {
                Directory.CreateDirectory(folder.Parent.FullName);
                var security = new DirectorySecurity();
                security.SetOwner(user);
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
                    AccessControlType.Allow));
                folder.Create(security);
            }

            var control = folder.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            if (!control.AreAccessRulesProtected || !OwnerOnly(control, user))
                throw new UnauthorizedAccessException("The search cache directory is not private.");
            if (File.Exists(CacheFile) && !OwnerOnly(new FileInfo(CacheFile)
                .GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner), user))
                throw new UnauthorizedAccessException("The search cache file is not private.");
        }

        private static bool OwnerOnly(FileSystemSecurity security, SecurityIdentifier user)
        {
            if (!user.Equals(security.GetOwner(typeof(SecurityIdentifier))))
                return false;
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                if (rule.AccessControlType == AccessControlType.Allow && !user.Equals(rule.IdentityReference))
                    return false;
            return true;
        }

        private static void WriteStamp(BinaryWriter writer, SearchFolderStamp stamp)
        {
            writer.Write(stamp.LastWrite);
            writer.Write(stamp.Change);
            writer.Write(stamp.Volume);
            writer.Write(stamp.IdLow);
            writer.Write(stamp.IdHigh);
        }

        private static SearchFolderStamp ReadStamp(BinaryReader reader) =>
            new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadUInt64(), reader.ReadUInt64(), reader.ReadUInt64());

        private static void WriteText(BinaryWriter writer, string value)
        {
            writer.Write(value.Length);
            writer.Write(MemoryMarshal.AsBytes(value.AsSpan()));
        }

        private static string ReadText(BinaryReader reader) =>
            string.Create(ReadCount(reader, 32767), reader.BaseStream,
                (chars, stream) => stream.ReadExactly(MemoryMarshal.AsBytes(chars)));

        private static int ReadCount(BinaryReader reader, int max)
        {
            int value = reader.ReadInt32();
            return value >= 0 && value <= max ? value : throw new InvalidDataException("Invalid count in the search cache.");
        }
    }
}
