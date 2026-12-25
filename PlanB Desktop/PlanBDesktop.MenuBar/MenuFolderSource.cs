// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace PlanBDesktop.MenuBar
{
    internal sealed record MenuFolderToken(string Path, string Identity)
    { public override string ToString() => nameof(MenuFolderToken); }
    internal sealed record MenuFolderChild(string Label, MenuFolderToken Token);
    internal sealed record MenuFolderSnapshot(MenuFolderToken Root, IReadOnlyList<MenuFolderChild> Children, bool Limited = false);
    internal interface IMenuFolderSource
    {
        Task<MenuFolderSnapshot> ReadAsync(string path, MenuFolderToken expected, CancellationToken token);
        Task<bool> OpenAsync(MenuFolderToken folder, Func<string, bool> open, CancellationToken token);
    }
    // Only directories are enumerated, one lazy level at a time. Every ancestor
    // is pinned against rename/delete, opened without following reparse points,
    // and identified by volume + file index. No shell extensions or file open.
    internal sealed class MenuFolderSource : IMenuFolderSource
    {
        private const uint FileListDirectory = 0x0001;
        private const uint FileReadAttributes = 0x0080;
        private const uint FileFlagBackupSemantics = 0x02000000;
        private const uint FileFlagOpenReparsePoint = 0x00200000;
        private static readonly SemaphoreSlim Workers = new(2);
        private readonly Dispatcher dispatcher;
        internal MenuFolderSource(Dispatcher dispatcher) => this.dispatcher = dispatcher;
        public async Task<MenuFolderSnapshot> ReadAsync(string path, MenuFolderToken expected, CancellationToken token)
        {
            await Workers.WaitAsync(token).ConfigureAwait(false);
            try { return await Task.Run(() => Read(path, expected, token), token).ConfigureAwait(false); }
            finally { Workers.Release(); }
        }
        private static MenuFolderSnapshot Read(string path, MenuFolderToken expected, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using var pins = Pin(path);
            if (expected != null && expected.Identity != pins.Identity) throw new IOException("Folder identity changed.");
            var children = new List<MenuFolderChild>();
            bool limited = false;
            int seen = 0;
            foreach (var child in Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0 }))
            {
                token.ThrowIfCancellationRequested();
                if (++seen > 128) { limited = true; break; }
                try
                {
                    var attributes = File.GetAttributes(child);
                    if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0) continue;
                    using var childPins = Pin(child);
                    children.Add(new(System.IO.Path.GetFileName(child), new(child, childPins.Identity)));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            token.ThrowIfCancellationRequested();
            return new(new(path, pins.Identity), children.OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase).ToArray(), limited);
        }
        public async Task<bool> OpenAsync(MenuFolderToken folder, Func<string, bool> open, CancellationToken token)
        {
            await Workers.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(async () =>
                {
                    token.ThrowIfCancellationRequested();
                    using var pins = Pin(folder.Path);
                    if (pins.Identity != folder.Identity) return false;
                    // Keep the entire chain pinned through the existing browser
                    // command; a queued callback is revoked by popup cancellation.
                    return await dispatcher.InvokeAsync(() => !token.IsCancellationRequested && open(folder.Path), DispatcherPriority.Background, token).Task.ConfigureAwait(false);
                }, token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
            finally { Workers.Release(); }
        }
        private static Pins Pin(string path)
        {
            if (!MenuSourceConfiguration.LocalPath(path)) throw new IOException("Invalid local folder.");
            string root = System.IO.Path.GetPathRoot(path);
            if (!DesktopConfigurationFiles.IsLocalDrive(new DriveInfo(root).DriveType)) throw new IOException("Nonlocal drive.");
            var pins = new Pins();
            uint? volume = null;
            try
            {
                void Add(string current)
                {
                    // Attribute-only access does not establish read sharing.
                    // Require a real directory read lease on every ancestor;
                    // insufficient listing rights fail closed without fallback.
                    var handle = CreateFile(current, FileListDirectory | FileReadAttributes, FileShare.Read,
                        IntPtr.Zero, FileMode.Open, FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
                    if (handle.IsInvalid) { handle.Dispose(); throw new IOException("Folder unavailable."); }
                    pins.Handles.Add(handle);
                    if (!GetFileInformationByHandle(handle, out var info) || (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0 || (info.Attributes & (uint)FileAttributes.Directory) == 0)
                        throw new IOException("Folder redirected.");
                    if (volume.HasValue && volume.Value != info.Volume) throw new IOException("Drive identity changed.");
                    volume ??= info.Volume;
                    pins.Identity += $"{info.Volume:x8}:{info.IndexHigh:x8}:{info.IndexLow:x8}/";
                }
                Add(root);
                string current = root;
                foreach (string part in path.Substring(root.Length).Split('\\', StringSplitOptions.RemoveEmptyEntries))
                { current = System.IO.Path.Combine(current, part); Add(current); }
                return pins;
            }
            catch { pins.Dispose(); throw; }
        }
        private sealed class Pins : IDisposable
        {
            internal readonly List<SafeFileHandle> Handles = new();
            internal string Identity = "";
            public void Dispose() { foreach (var handle in Handles.AsEnumerable().Reverse()) handle.Dispose(); }
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Information
        {
            internal uint Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out Information information);
    }
}
