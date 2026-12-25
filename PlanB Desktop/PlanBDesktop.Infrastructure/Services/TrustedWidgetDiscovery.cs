// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition.Hosting;
using System.IO;
using System.Linq;

namespace PlanBDesktop.Infrastructure.Services
{
    public static class TrustedWidgetDiscovery
    {
        public static bool IsOptedIn(string[] arguments) => arguments != null &&
            arguments.Any(a => string.Equals(a, "/trustedwidgets=true", StringComparison.OrdinalIgnoreCase));

        // The gate precedes even directory enumeration. No profile value grants execution.
        public static ExternalWidgetRegistry Discover(bool optedIn, bool recovery, IEnumerable<string> directories, Action<string> diagnosticSink = null)
        {
            var result = new ExternalWidgetRegistry(diagnosticSink);
            if (!optedIn || recovery) return result;
            foreach (string directory in directories)
            {
                try
                {
                if (!Directory.Exists(directory)) continue;
                foreach (string file in Directory.EnumerateFiles(directory, "*.dll").OrderBy(p => p, StringComparer.Ordinal))
                {
                    try
                    {
                        var catalog = new AssemblyCatalog(file);
                        result.Own(catalog);
                        var container = new CompositionContainer(catalog);
                        result.Own(container);
                        foreach (var export in container.GetExports<IExternalWidget, IDictionary<string, object>>())
                        {
                            export.Metadata.TryGetValue("ApiVersion", out object version);
                            result.Add(version, () => export.Value);
                        }
                    }
                    catch
                    {
                        result.Report("Trusted widget assembly could not be read; rebuild for .NET 10 Windows x64 or remove it and restart.");
                    }
                }
                }
                catch { result.Report("Trusted widget directory unavailable; check local access or restart without /trustedwidgets=true."); }
            }
            return result;
        }
    }
}
