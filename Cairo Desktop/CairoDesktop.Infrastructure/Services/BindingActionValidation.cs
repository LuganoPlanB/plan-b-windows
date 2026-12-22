// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CairoDesktop.Infrastructure.Services
{
    internal static class BindingActionValidation
    {
        // Shell target scope does not mean shell replacement mode. Bare Win
        // and Ctrl+Escape remain gated by the legacy shell-only feature owner.
        internal static ConfigurationDiagnostic Validate(BindingDocument document, IConfigurableActionService actions,
            IReadOnlySet<BindingChord> reserved, bool shell, bool programsEnabled)
        {
            foreach (var entry in document.Entries)
            {
                if (entry.Chord is { } chord)
                {
                    if (reserved.Contains(chord)) return entry.Error("legacy-binding-conflict");
                    if ((chord.Key is System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin ||
                        chord == new BindingChord(System.Windows.Input.Key.Escape, HotKeyModifier.Ctrl)) && (!shell || !programsEnabled))
                        return entry.Error("shell-only-binding");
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
