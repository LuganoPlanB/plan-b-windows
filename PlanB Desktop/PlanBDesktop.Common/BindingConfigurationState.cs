// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;

namespace PlanBDesktop.Common
{
    internal static class BindingConfigurationState
    {
        private static Consumer consumer;
        internal static BindingDocument Current { get; private set; } = BindingDocument.Default;
        internal static bool Ready => consumer != null;
        internal static ConfigurationDiagnostic ApplicationFailure => consumer?.Failure();
        internal static void BeginApply() => consumer?.ResetFailure();
        internal static ConfigurationDiagnostic Validate(BindingDocument document, FeatureSettings proposed = null) => document == null || ReferenceEquals(document, BindingDocument.Default)
            ? null : consumer?.Validate(document, proposed) ?? (consumer == null ? new("keybindings.toml", 1, 1, "$", "binding-consumer-unavailable") : null);
        internal static IDisposable Bind(Func<BindingDocument, ConfigurationDiagnostic> validate, Action apply,
            Func<ConfiguredBinding, object, Func<bool>, bool> invoke) => BindProjected((document, _) => validate(document), apply, invoke);
        internal static IDisposable BindProjected(Func<BindingDocument, FeatureSettings, ConfigurationDiagnostic> validate, Action apply,
            Func<ConfiguredBinding, object, Func<bool>, bool> invoke, Func<ConfigurationDiagnostic> failure = null, Action reset = null) => consumer = new(validate, apply, invoke, failure, reset, consumer);
        internal static bool Invoke(ConfiguredBinding binding, object target, Func<bool> admission) => consumer?.Invoke(binding, target, admission) == true;
        internal static void Stage(BindingDocument document) => Current = document ?? BindingDocument.Default;
        internal static IEnumerable<SettingsNotification> Notifications()
        {
            if (consumer != null) yield return new("$bindings", (_, _) => consumer.Apply());
        }
        private sealed class Consumer(Func<BindingDocument, FeatureSettings, ConfigurationDiagnostic> validate, Action apply,
            Func<ConfiguredBinding, object, Func<bool>, bool> invoke, Func<ConfigurationDiagnostic> failure, Action reset, Consumer previous) : IDisposable
        {
            private bool disposed;
            internal ConfigurationDiagnostic Validate(BindingDocument document, FeatureSettings proposed) => validate(document, proposed);
            internal void Apply() => apply();
            internal ConfigurationDiagnostic Failure() => failure?.Invoke();
            internal void ResetFailure() => reset?.Invoke();
            internal bool Invoke(ConfiguredBinding binding, object target, Func<bool> admission) => !disposed && invoke(binding, target, admission);
            public void Dispose() { disposed = true; while (consumer?.disposed == true) consumer = consumer.previous; }
            private readonly Consumer previous = previous;
        }
    }
}
