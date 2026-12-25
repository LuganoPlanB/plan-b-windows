// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Diagnostics;
using System.IO;

namespace PlanBDesktop.Common
{
    public static class DesktopSearchLog
    {
        private static readonly object Gate = new();
        public static string FilePath => Path.Combine(ApplicationIdentity.Profile.LogsDirectory, "desktop-search.log");

        public static void Write(string level, string folder, string message)
        {
            lock (Gate)
            {
                try
                {
                    ApplicationProfile.RejectLinks(FilePath);
                    Directory.CreateDirectory(ApplicationIdentity.Profile.LogsDirectory);
                    var file = new FileInfo(FilePath);
                    if (file.Exists && file.Length >= 1024 * 1024)
                    {
                        string previous = FilePath + ".previous";
                        ApplicationProfile.RejectLinks(previous);
                        File.Move(FilePath, previous, true);
                    }
                    File.AppendAllText(FilePath, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}  {level}  {folder}  {message}{Environment.NewLine}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    Trace.TraceWarning("Could not write the Desktop Search log.");
                }
            }
        }
    }
}
