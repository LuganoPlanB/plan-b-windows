// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace PlanBDesktop.Common
{
    // Short lived Windows handles pin every directory against replacement or
    // reparse mutation until the approved file has been read. Reader paths never
    // write; the explicit editor commit alone obtains guarded child-write sharing.
    internal sealed class DesktopConfigurationFiles
    {
        private const uint FileListDirectory = 0x0001;
        private const uint FileReadAttributes = 0x0080;
        private const uint ShareRead = 0x0001;
        private const uint ShareWrite = 0x0002;
        private readonly string root;
        internal DesktopConfigurationFiles(string configurationRoot)
        {
            ArgumentNullException.ThrowIfNull(configurationRoot);
            root = Path.GetFullPath(configurationRoot);
            if (!Path.IsPathFullyQualified(configurationRoot) || root.StartsWith(@"\\", StringComparison.Ordinal))
                throw new ArgumentException("Configuration requires a local absolute directory.", nameof(configurationRoot));
        }

        internal TomlReadResult Read(string file)
        {
            if (!DesktopTomlReader.FileNames.Contains(file, StringComparer.Ordinal) && !AppearanceConfiguration.IsPaletteFile(file))
                return DesktopTomlReader.Error("<config>", "file-not-approved");
            var handles = new List<SafeFileHandle>();
            try
            {
                string path = Path.GetPathRoot(root);
                if (!IsLocalDrive(new DriveInfo(path).DriveType)) return DesktopTomlReader.Error(file, "non-local-root");
                handles.Add(Open(path, directory: true));
                foreach (string part in root.Substring(path.Length).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    path = Path.Combine(path, part);
                    handles.Add(Open(path, directory: true));
                }
                if (AppearanceConfiguration.IsPaletteFile(file)) handles.Add(Open(Path.Combine(root, "themes"), directory: true));
                using var handle = Open(Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar)), directory: false);
                using var stream = new FileStream(handle, FileAccess.Read);
                if (stream.Length > DesktopTomlReader.MaximumBytes) return DesktopTomlReader.Error(file, "file-too-large");
                // A fixed buffer also bounds a changing/nonstandard file's read.
                var buffer = new byte[DesktopTomlReader.MaximumBytes + 1];
                int count = 0, read;
                while (count < buffer.Length && (read = stream.Read(buffer, count, buffer.Length - count)) != 0) count += read;
                var bytes = buffer.AsSpan(0, count);
                return DesktopTomlReader.Parse(file, bytes) with { ContentIdentity = Convert.ToHexString(SHA256.HashData(bytes)) };
            }
            catch (Win32Exception error) when (error.NativeErrorCode is 2 or 3) { return new(Missing: true); }
            catch (Win32Exception) { return DesktopTomlReader.Error(file, "file-unreadable"); }
            catch (IOException) { return DesktopTomlReader.Error(file, "file-unreadable"); }
            catch (UnauthorizedAccessException) { return DesktopTomlReader.Error(file, "file-unreadable"); }
            finally { foreach (var handle in handles.AsEnumerable().Reverse()) handle.Dispose(); }
        }

        internal static bool IsLocalDrive(DriveType type) => type is DriveType.Fixed or DriveType.Removable or DriveType.Ram;

        // Explicit widget sidecars are data only. Pin ancestors and open the fixed
        // leaf without following reparse points, just like TOML reads.
        internal byte[] ReadWidgetMetadata()
        {
            using var pins = PinRoot(false);
            using var handle = Open(Path.Combine(root, "widget.json"), directory: false);
            using var stream = new FileStream(handle, FileAccess.Read);
            if (stream.Length > DesktopTomlReader.MaximumBytes) throw new IOException("Metadata limit.");
            var bytes = new byte[stream.Length]; stream.ReadExactly(bytes); return bytes;
        }

        // Explicit editor writes reuse the reader's redirect/local-drive boundary.
        // Parent handles remain pinned through temporary creation and replacement.
        internal IDisposable PinRoot(bool create)
        {
            var pins = new DirectoryPins(root);
            try
            {
                string path = Path.GetPathRoot(root);
                if (!IsLocalDrive(new DriveInfo(path).DriveType)) throw new IOException("Non-local configuration root.");
                pins.Handles.Add(Open(path, true));
                foreach (string part in root.Substring(path.Length).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    path = Path.Combine(path, part);
                    try { pins.Handles.Add(Open(path, true)); }
                    catch (Win32Exception error) when (create && error.NativeErrorCode is 2 or 3)
                    { Directory.CreateDirectory(path); pins.Handles.Add(Open(path, true)); }
                }
                return pins;
            }
            catch { pins.Dispose(); throw; }
        }
        // Only the explicit alias editor needs the destination-directory write
        // open performed by Move/Replace. Readers keep read-only sharing.
        internal void AllowAliasChildWrites(IDisposable lease)
        {
            if (lease is not DirectoryPins pins || pins.Root != root || pins.Handles.Count == 0 || pins.Guard != null)
                throw new ArgumentException("Active alias directory lease required.", nameof(lease));
            // An exclusively created, nondeletable child keeps the leaf nonempty:
            // Windows refuses SET_REPARSE_POINT on a nonempty directory. Delete
            // on close removes only this owned object, including process exit.
            var guard = new FileStream(Path.Combine(root, ".aliases-" + Guid.NewGuid().ToString("N") + ".tmp"),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            SafeFileHandle writable;
            // Acquire and check the new no-delete handle before releasing
            // the old one; every ancestor keeps its original strict lease.
            try { writable = Open(root, true, allowChildWrites: true); }
            catch { guard.Dispose(); throw; }
            var previous = pins.Handles[^1];
            pins.Handles[^1] = writable; pins.Guard = guard;
            previous.Dispose();
        }
        internal byte[] ReadAliasBytes(bool backup = false)
        {
            try
            {
                using var pins = PinRoot(false);
                using var handle = Open(Path.Combine(root, backup ? "aliases.toml.bak" : "aliases.toml"), false);
                using var stream = new FileStream(handle, FileAccess.Read);
                if (stream.Length > DesktopTomlReader.MaximumBytes) throw new IOException("Alias file limit.");
                var bytes = new byte[DesktopTomlReader.MaximumBytes + 1];
                int count = 0, read;
                while (count < bytes.Length && (read = stream.Read(bytes, count, bytes.Length - count)) != 0) count += read;
                if (count > DesktopTomlReader.MaximumBytes) throw new IOException("Alias file limit.");
                return bytes.AsSpan(0, count).ToArray();
            }
            catch (Win32Exception error) when (error.NativeErrorCode is 2 or 3) { return null; }
        }
        internal static bool IsAliasTemporaryLeaf(string leaf) => leaf != null && leaf.Length == 45 &&
            leaf.StartsWith(".aliases-",StringComparison.Ordinal) && leaf.EndsWith(".tmp",StringComparison.Ordinal) && Guid.TryParseExact(leaf.Substring(9,32),"N",out _);
        internal bool TemporaryMatches(string leaf, byte[] expected)
        {
            if (!IsAliasTemporaryLeaf(leaf)) return false;
            using var pins = PinRoot(false);
            using var handle = Open(Path.Combine(root,leaf),false);
            using var stream = new FileStream(handle,FileAccess.Read);
            if (stream.Length != expected.Length) return false;
            var actual = new byte[expected.Length];
            stream.ReadExactly(actual);
            return actual.AsSpan().SequenceEqual(expected);
        }
        private sealed class DirectoryPins(string root) : IDisposable
        {
            internal string Root { get; } = root;
            internal readonly List<SafeFileHandle> Handles = new();
            internal FileStream Guard;
            public void Dispose()
            {
                // No path operation follows release. The guard is deleted by
                // its existing handle, even if the directory is later renamed.
                try { foreach (var handle in Handles.AsEnumerable().Reverse()) handle.Dispose(); }
                finally { Handles.Clear(); Guard?.Dispose(); Guard = null; }
            }
        }

        internal DesktopConfigurationSet ReadSet()
        {
            var files = DesktopTomlReader.FileNames.OrderBy(n => n, StringComparer.Ordinal).ToDictionary(n => n, Read, StringComparer.Ordinal);
            if (files["desktop.toml"].Success && AppearanceConfiguration.SelectedPalette(files["desktop.toml"].Document) is { } palette)
            {
                string path = "themes/" + palette + ".toml";
                files.Add(path, Read(path));
            }
            return new(files);
        }

        // Pin the path while the OS opens the notification handle too. A later
        // rename cannot redirect that already-open handle to another directory.
        internal FileSystemWatcher WatchSelectedPalette(Action changed, Action overflow)
        {
            var desktop = Read("desktop.toml");
            string palette = desktop.Success ? AppearanceConfiguration.SelectedPalette(desktop.Document) : null;
            return palette == null ? null : Watch((_, _) => changed(), overflow, palette);
        }

        internal FileSystemWatcher Watch(Action<string, string> changed, Action overflow, string palette = null)
        {
            if (palette != null && !AppearanceConfiguration.IsPaletteName(palette)) throw new ArgumentException("Invalid palette name.", nameof(palette));
            var handles = new List<SafeFileHandle>();
            FileSystemWatcher watcher = null;
            try
            {
                string path = Path.GetPathRoot(root);
                if (!IsLocalDrive(new DriveInfo(path).DriveType)) throw new IOException("Non-local configuration root.");
                handles.Add(Open(path, directory: true));
                foreach (string part in root.Substring(path.Length).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    path = Path.Combine(path, part);
                    handles.Add(Open(path, directory: true));
                }
                if (palette != null) { path = Path.Combine(root, "themes"); handles.Add(Open(path, true)); }
                watcher = new FileSystemWatcher(palette == null ? root : path) { IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
                watcher.Filters.Clear();
                foreach (string file in palette == null ? DesktopTomlReader.FileNames.AsEnumerable() : new[] { palette + ".toml" }) watcher.Filters.Add(file);
                // Watch rename away as well as rename into an approved name.
                // The callback discards every unapproved leaf before reloading.
                watcher.Changed += (_, e) => changed(e.Name, null);
                watcher.Created += (_, e) => changed(e.Name, null);
                watcher.Deleted += (_, e) => changed(e.Name, null);
                watcher.Renamed += (_, e) => changed(e.Name, e.OldName);
                watcher.Error += (_, _) => overflow();
                watcher.EnableRaisingEvents = true;
                return watcher;
            }
            catch { watcher?.Dispose(); throw; }
            finally { foreach (var handle in handles.AsEnumerable().Reverse()) handle.Dispose(); }
        }

        private static SafeFileHandle Open(string path, bool directory, bool allowChildWrites = false)
        {
            // OPEN_REPARSE_POINT opens the link itself. Only the guarded editor
            // handoff admits child writes; no directory lease admits deletion.
            // Metadata-only access does not establish read sharing. Pin every
            // directory with an actual listing lease; denied rights fail closed.
            var handle = CreateFile(path, directory ? FileListDirectory | FileReadAttributes : 0x80000000u,
                allowChildWrites && directory ? ShareRead | ShareWrite : ShareRead, IntPtr.Zero, 3,
                0x00200000u | (directory ? 0x02000000u : 0u), IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error);
            }
            if (!GetFileInformationByHandleEx(handle, 9, out var information, (uint)Marshal.SizeOf<AttributeTagInfo>()))
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error);
            }
            if ((information.Attributes & FileAttributes.ReparsePoint) != 0 ||
                ((information.Attributes & FileAttributes.Directory) != 0) != directory)
            {
                handle.Dispose();
                throw new IOException("Configuration redirect or unexpected file kind.");
            }
            return handle;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AttributeTagInfo { public FileAttributes Attributes; public uint ReparseTag; }
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, out AttributeTagInfo information, uint size);
    }
}
