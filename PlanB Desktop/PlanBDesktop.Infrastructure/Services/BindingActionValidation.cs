// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Infrastructure.Services
{
    internal static class BindingActionValidation
    {
        // Application action scope never grants ownership of Explorer's keys.
        internal static ConfigurationDiagnostic Validate(BindingDocument document, IConfigurableActionService actions,
            IReadOnlySet<BindingChord> reserved)
        {
            foreach (var entry in document.Entries)
            {
                if (entry.Chord is { } chord)
                {
                    if (reserved.Contains(chord)) return entry.Error("legacy-binding-conflict");
                    if ((chord.Key is System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin ||
                        chord == new BindingChord(System.Windows.Input.Key.Escape, HotKeyModifier.Ctrl)))
                        return entry.Error("explorer-owned-binding");
                }
                var descriptors = actions.Descriptors.Where(item => item.Id == entry.Action).ToArray();
                if (descriptors.Length != 1) return entry.Error("unknown-action");
                var descriptor = descriptors[0];
                // Targets are resolved at dispatch. These synthetic tokens only
                // check the descriptor schema, never call CanActivate/CanLaunch.
                var context = descriptor.Scope switch
                {
                    ActionScope.Shell => new ActionContext(ActionScope.Shell),
                    ActionScope.Window when entry.Surface is BindingSurface.Task or BindingSurface.Thumbnail =>
                        new(ActionScope.Window, "window." + new string('0', 32)),
                    ActionScope.Application when entry.Surface == BindingSurface.Shortcut =>
                        new(ActionScope.Application, "catalog." + new string('0', 64)),
                    _ => null
                };
                if (context == null || !ActionValidation.TryParameters(descriptor,
                    new(entry.Action, context, Array.Empty<ActionArgument>()), out _)) return entry.Error("invalid-action-context");
            }
            return null;
        }
    }
}
