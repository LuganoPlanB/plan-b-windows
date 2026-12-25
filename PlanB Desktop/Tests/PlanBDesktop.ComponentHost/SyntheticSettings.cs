// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Reflection;
using PlanBDesktop.Common;

namespace PlanBDesktop.Testing
{
    internal static class SyntheticSettings
    {
        // Guarded hosts run one scenario per process. Publish in-memory settings
        // before any localized resource can request the singleton. No profile IO.
        // Reflection deliberately retains support for reviewed historical binaries.
        internal static void Publish(Settings settings)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var startupField = typeof(Settings).GetField("_startup", flags);
            if (startupField != null)
            {
                var startup = startupField.GetValue(null);
                var published = startup.GetType().GetField("published", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("Synthetic startup publication unavailable.");
                if (published.GetValue(startup) != null) throw new InvalidOperationException("Settings were loaded before isolation.");
                var owner = typeof(Settings).Assembly.GetType("PlanBDesktop.Common.SettingsConfiguration")
                    ?? throw new InvalidOperationException("Synthetic configuration owner unavailable.");
                Activator.CreateInstance(owner, settings, Array.Empty<string>(), new Action<Settings>(_ => { }));
                published.SetValue(startup, settings);
                return;
            }
            var instance = typeof(Settings).GetField("instance", flags);
            var initializing = typeof(Settings).GetField("_isInitializing", flags);
            if (instance == null || initializing == null) throw new InvalidOperationException("Unsupported historical settings bootstrap.");
            initializing.SetValue(null, true);
            instance.SetValue(null, settings);
        }
    }
}
