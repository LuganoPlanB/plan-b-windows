// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Threading;

namespace PlanBDesktop.Common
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
                    if (candidate.Success && Diagnostic == null)
                    {
                        if (candidate.NeedsMenuBinding || candidate.NeedsBarBinding || candidate.NeedsBindingConsumer || candidate.NeedsRuleConsumer || candidate.NeedsAppearanceConsumer)
                        {
                            // Keep the entire candidate inert until accepted
                            // commands and live catalog identities are available.
                            owner.PendingStartupCandidate = candidate;
                            RuleConfigurationState.Prepare(candidate.Rules, !candidate.Snapshot.Privacy.TaskPreviews);
                            owner.StartupDiagnostic = error => Diagnostic = error;
                        }
                        else if (!candidate.Apply(owner).Applied)
                            Diagnostic = new("desktop.toml", 1, 1, "$", "configuration-apply-failed");
                    }
                    Volatile.Write(ref published, owner.Effective);
                    return published;
                }
            }
        }
    }
}
