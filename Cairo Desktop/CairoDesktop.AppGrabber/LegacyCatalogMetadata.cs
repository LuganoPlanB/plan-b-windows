// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace CairoDesktop.AppGrabber
{
    // Optional discovery enriches only selected data after storage validation.
    // Missing or unavailable metadata never changes XML validity or selection.
    internal static class LegacyCatalogMetadata
    {
        internal static void Apply(CategoryList selected, Func<string, string> readEntryPoint)
        {
            foreach (var app in selected.LegacyAdminCandidates)
            {
                try { app.AllowRunAsAdmin = readEntryPoint(app.Target) == "Windows.FullTrustApplication"; }
                catch (Exception) { app.AllowRunAsAdmin = false; }
            }
            selected.LegacyAdminCandidates.Clear();
        }
    }
}
