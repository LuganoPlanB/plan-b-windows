// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Common
{
    internal static class RuleConfigurationState
    {
        private static Binding binding;
        internal static RuleDocument Current { get; private set; } = RuleDocument.Default;
        internal static RuleDocument Pending { get; private set; }
        // A file generation and a queued UI edit can overlap. Neither may
        // release the other's restriction while a popup delays publication.
        private static bool fileOff, preferenceOff;
        internal static bool PreviewOffPending => fileOff || preferenceOff;
        internal static void DeferPreviewOff(bool disabled)
        {
            if (preferenceOff == disabled) return;
            preferenceOff = disabled;
            foreach (var notice in Notifications()) notice.Run(null);
        }
        // A prospective document may only revoke pixels while popup-dependent
        // publication is deferred. It cannot change grouping or grant access.
        internal static void Prepare(RuleDocument document, bool globalOff = false)
        {
            if (document?.Rules.Any(rule => rule.Previews == false) != true) document = null;
            if (fileOff == globalOff && ReferenceEquals(Pending, document)) return;
            if (fileOff == globalOff && Pending != null && document != null && Pending.Rules.Count == document.Rules.Count &&
                Pending.Rules.Zip(document.Rules).All(pair => pair.First.Previews == pair.Second.Previews &&
                    pair.First.Executables.SequenceEqual(pair.Second.Executables, StringComparer.OrdinalIgnoreCase) &&
                    pair.First.Aumids.SequenceEqual(pair.Second.Aumids, StringComparer.Ordinal))) return;
            fileOff = globalOff; Pending = document;
            foreach (var notice in Notifications()) notice.Run(null);
        }
        internal static bool Ready => binding != null;
        internal static event EventHandler Changed;
        internal static ConfigurationDiagnostic Validate(RuleDocument document) => document == null || document.Rules.Count == 0 ? null :
            binding == null ? new("rules.toml", 1, 1, "rules", "rules-consumer-unavailable") : binding.Validate(document);
        internal static IDisposable Bind(Func<RuleDocument, ConfigurationDiagnostic> validate) => binding = new(validate, binding);
        internal static void Stage(RuleDocument document) { Current = document ?? RuleDocument.Default; Pending = null; fileOff = false; }
        internal static IEnumerable<SettingsNotification> Notifications() =>
            (Changed?.GetInvocationList() ?? Array.Empty<Delegate>()).Select(handler =>
                new SettingsNotification("$rules", (_, _) => ((EventHandler)handler)(null, EventArgs.Empty)));
        private sealed class Binding(Func<RuleDocument, ConfigurationDiagnostic> validate, Binding previous) : IDisposable
        {
            private bool disposed;
            internal ConfigurationDiagnostic Validate(RuleDocument document) => validate(document);
            public void Dispose() { disposed = true; while (binding?.disposed == true) binding = binding.previous; }
            private readonly Binding previous = previous;
        }
    }
}
