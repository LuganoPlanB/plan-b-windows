// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CairoDesktop.Common
{
    // Short lived Windows handles pin every directory against replacement or
    // reparse mutation until the approved file has been read. No profile writes.
    internal sealed class DesktopConfigurationFiles
    {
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
            if (!DesktopTomlReader.FileNames.Contains(file, StringComparer.Ordinal))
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
                using var handle = Open(Path.Combine(root, file), directory: false);
                using var stream = new FileStream(handle, FileAccess.Read);
                if (stream.Length > DesktopTomlReader.MaximumBytes) return DesktopTomlReader.Error(file, "file-too-large");
                // A fixed buffer also bounds a changing/nonstandard file's read.
                var buffer = new byte[DesktopTomlReader.MaximumBytes + 1];
                int count = 0, read;
                while (count < buffer.Length && (read = stream.Read(buffer, count, buffer.Length - count)) != 0) count += read;
                return DesktopTomlReader.Parse(file, buffer.AsSpan(0, count));
            }
            catch (Win32Exception error) when (error.NativeErrorCode is 2 or 3) { return new(Missing: true); }
            catch (Win32Exception) { return DesktopTomlReader.Error(file, "file-unreadable"); }
            catch (IOException) { return DesktopTomlReader.Error(file, "file-unreadable"); }
            catch (UnauthorizedAccessException) { return DesktopTomlReader.Error(file, "file-unreadable"); }
            finally { foreach (var handle in handles.AsEnumerable().Reverse()) handle.Dispose(); }
        }

        internal static bool IsLocalDrive(DriveType type) => type is DriveType.Fixed or DriveType.Removable or DriveType.Ram;

        private static SafeFileHandle Open(string path, bool directory)
        {
            // FILE_SHARE_READ only; OPEN_REPARSE_POINT opens the link itself.
            var handle = CreateFile(path, directory ? 0x80u : 0x80000000u, 1, IntPtr.Zero, 3,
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
