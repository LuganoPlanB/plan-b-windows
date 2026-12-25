// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System.IO;
using PlanBDesktop.Common;

namespace PlanBDesktop.Tests
{
    // Seed synthetic profiles for configuration tests without invoking the app.
    internal static class SelectedProfileImport
    {
        internal static int Import(ApplicationProfile profile, string settings = null, string stacks = null, string programs = null)
        {
            profile.EnsureDirectories();
            return Seed(settings, profile.SettingsFile) + Seed(stacks, profile.StacksFile) + Seed(programs, profile.AppGrabberFile);
        }

        private static int Seed(string source, string destination)
        {
            if (source == null || File.Exists(destination)) return 0;
            File.Copy(source, destination);
            File.Copy(source, destination + ".migration-backup");
            return 1;
        }
    }
}
