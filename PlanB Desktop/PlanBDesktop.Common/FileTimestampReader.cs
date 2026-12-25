// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace PlanBDesktop.Common
{
    internal static class FileTimestampReader
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct AttributeData
        {
            public uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh;
            public uint WriteLow, WriteHigh, SizeHigh, SizeLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileAttributesEx(string path, int level, out AttributeData data);

        internal static DateTime Read(string path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('\0') >= 0) return DateTime.MinValue;
            try
            {
                if (!path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\.\", StringComparison.Ordinal))
                {
                    path = Path.GetFullPath(path);
                    path = path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
                }
            }
            catch (ArgumentException) { return DateTime.MinValue; }
            catch (NotSupportedException) { return DateTime.MinValue; }
            if (!GetFileAttributesEx(path, 0, out AttributeData data)) return DateTime.MinValue;
            return Decode(((ulong)data.WriteHigh << 32) | data.WriteLow);
        }

        internal static DateTime Decode(ulong fileTime)
        {
            if (fileTime > (ulong)DateTime.MaxValue.ToFileTimeUtc()) return DateTime.MinValue;
            return DateTime.FromFileTimeUtc((long)fileTime);
        }
    }
}
