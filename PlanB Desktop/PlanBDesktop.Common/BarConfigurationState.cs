// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;

namespace PlanBDesktop.Common
{
    // One session consumer, installed by the composition root. Values stage
    // with settings/menus; the native owner supplies the transaction boundary.
    internal static class BarConfigurationState
    {
        private static Binding binding;
        internal static BarLayoutDocument Current { get; private set; }
        internal static bool BindingReady => binding != null;
        internal static bool IsExplicit => Current?.Explicit == true;
        internal static bool IsTransitioning { get; set; }
        internal static bool IsRestoring { get; set; }
        internal static ConfigurationDiagnostic Validate(BarLayoutDocument document, FeatureSettings proposed = null) => document?.Explicit != true ? null :
            binding?.Validate(document, proposed) ?? (binding == null ? new("desktop.toml", 1, 1, "bar", "bar-layout-consumer-unavailable") : null);
        internal static IDisposable Bind(Func<BarLayoutDocument, ConfigurationDiagnostic> validate,
            Action<BarLayoutDocument> apply, Func<ISettingsTransitionBoundary> enter)
        {
            ArgumentNullException.ThrowIfNull(validate); ArgumentNullException.ThrowIfNull(apply); ArgumentNullException.ThrowIfNull(enter);
            return BindProjected((document, _) => validate(document), apply, enter);
        }
        internal static IDisposable BindProjected(Func<BarLayoutDocument, FeatureSettings, ConfigurationDiagnostic> validate,
            Action<BarLayoutDocument> apply, Func<ISettingsTransitionBoundary> enter)
        {
            ArgumentNullException.ThrowIfNull(validate); ArgumentNullException.ThrowIfNull(apply); ArgumentNullException.ThrowIfNull(enter);
            return binding = new Binding(validate, apply, enter, binding);
        }
        internal static void Stage(BarLayoutDocument document) => Current = document;
        internal static ISettingsTransitionBoundary Enter() => binding?.Enter();
        internal static IEnumerable<SettingsNotification> Notifications()
        {
            if (binding != null) yield return new("$bars", (_, _) => binding.Apply(Current));
        }
        private sealed class Binding(Func<BarLayoutDocument, FeatureSettings, ConfigurationDiagnostic> validate,
            Action<BarLayoutDocument> apply, Func<ISettingsTransitionBoundary> enter, Binding previous) : IDisposable
        {
            private bool disposed;
            internal ConfigurationDiagnostic Validate(BarLayoutDocument document, FeatureSettings proposed) => validate(document, proposed);
            internal void Apply(BarLayoutDocument document) => apply(document);
            internal ISettingsTransitionBoundary Enter() => enter();
            public void Dispose() { disposed = true; while (binding?.disposed == true) binding = binding.previous; }
            private readonly Binding previous = previous;
        }
    }
}
