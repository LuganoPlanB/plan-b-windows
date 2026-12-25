// SPDX-License-Identifier: GPL-3.0-or-later
using PlanBDesktop.Common;
using PlanBDesktop.AppGrabber;

namespace PlanBDesktop.Tests
{
    internal static class SelectedProfileImport
    {
        internal static int Import(ApplicationProfile profile, string settings = null, string stacks = null, string programs = null)
        {
            int count = 0;
            if (settings != null && ProfileMigration.Import(settings, profile.SettingsFile, bytes => ProfileMigration.Settings(bytes))) count++;
            if (stacks != null && ProfileMigration.Import(stacks, profile.StacksFile, ProfileMigration.Stacks)) count++;
            if (programs != null && ProfileMigration.Import(programs, profile.AppGrabberFile, bytes => { CategoryList.ValidateProfile(bytes); return bytes; })) count++;
            return count;
        }
    }
}
