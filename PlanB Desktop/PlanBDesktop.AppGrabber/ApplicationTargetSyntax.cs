// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Linq;
using PlanBDesktop.Infrastructure.Services;

namespace PlanBDesktop.AppGrabber
{
    // Independent of presentation statics, localization and Settings startup.
    internal static class ApplicationTargetSyntax
    {
        internal static bool IsApplication(ApplicationInfo app) => app.IsStoreApp ||
            new[] { ".exe", ".com", ".appref-ms", ".url", ".msc" }.Any(ext => Ends(app.Target, ext) || Ends(app.Path, ext)) ||
            (Ends(app.Path, ".lnk") && !Ends(app.Target, ".cmd") && !Ends(app.Target, ".bat") && !Ends(app.Target, ".ps1"));
        private static bool Ends(string value, string suffix) => value?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) == true;
        internal static bool TryExecutableTarget(string target, out string leaf)
        {
            leaf = null;
            if (!Ends(target, ".exe")) return false;
            // A second executable after whitespace is an ambiguous launch action,
            // including single-drive and relative arguments. Never parse it.
            for (int end = target.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); end >= 0;
                end = target.IndexOf(".exe", end + 4, StringComparison.OrdinalIgnoreCase))
                if (end + 4 < target.Length && char.IsWhiteSpace(target[end + 4])) return false;
            string path = target.Contains('\\') ? target : @"C:\" + target;
            return FileMetadataLookup.TryImagePath(path, out leaf);
        }
    }
}
