// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Common
{
    // One UI-thread generation, staged with settings and aliases. The late
    // consumer supplies registry/catalog binding without a Common -> UI edge.
    internal static class MenuConfigurationState
    {
        private static Binding binding;
        internal static MenuDocument Current { get; private set; } = MenuDocument.Default;
        internal static bool BindingReady => binding != null;
        internal static event EventHandler Changed;
        internal static ConfigurationDiagnostic Validate(MenuDocument document) => ReferenceEquals(document, MenuDocument.Default) ? null :
            binding == null ? new("menus.toml", 1, 1, "$", "menus-not-ready") : binding.Validate(document);
        internal static IDisposable Bind(Func<MenuDocument, ConfigurationDiagnostic> validator)
        {
            return binding = new Binding(validator ?? throw new ArgumentNullException(nameof(validator)), binding);
        }
        private sealed class Binding(Func<MenuDocument, ConfigurationDiagnostic> validate, Binding previous) : IDisposable
        {
            private bool disposed;
            internal ConfigurationDiagnostic Validate(MenuDocument document) => validate(document);
            public void Dispose()
            {
                disposed = true;
                while (binding?.disposed == true) binding = binding.previous;
            }
            private readonly Binding previous = previous;
        }
        internal static void Stage(MenuDocument document) => Current = document ?? MenuDocument.Default;
        internal static IEnumerable<SettingsNotification> Notifications() =>
            (Changed?.GetInvocationList() ?? Array.Empty<Delegate>()).Select(handler =>
                new SettingsNotification("$menus", (_, _) => ((EventHandler)handler)(null, EventArgs.Empty)));
    }
}
