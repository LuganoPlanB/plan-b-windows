// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;

namespace CairoDesktop.Common
{
    // One first-read barrier for Settings.Instance. The factory seam lets tests
    // use synthetic profiles without touching the application singleton.
    internal sealed class SettingsStartup
    {
        private readonly object gate = new();
        private readonly Func<SettingsConfiguration> load;
        private readonly string root;
        private Settings published;
        internal ConfigurationDiagnostic Diagnostic { get; private set; }
        internal Settings Published => Volatile.Read(ref published);
        internal SettingsStartup(Func<SettingsConfiguration> loadPreferences, string configurationRoot)
        {
            load = loadPreferences;
            root = configurationRoot;
        }
        internal Settings Value
        {
            get
            {
                lock (gate)
                {
                    if (published != null) return published;
                    var owner = load();
                    var candidate = DesktopConfigurationCompiler.Read(root, owner);
                    Diagnostic = candidate.Diagnostic;
                    if (candidate.Success && owner.Apply(candidate.Overrides).Applied) ApplicationAliases.Publish(candidate.Aliases);
                    Volatile.Write(ref published, owner.Effective);
                    return published;
                }
            }
        }
    }
}
