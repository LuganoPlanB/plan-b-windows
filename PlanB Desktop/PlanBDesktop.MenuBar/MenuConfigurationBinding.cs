// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.MenuBar
{
    // Late binding consumes the accepted concrete action descriptors, never the
    // broader internal command registry. Validation never calls a target action.
    internal static class MenuConfigurationBinding
    {
        internal static MenuTree Bind(MenuDocument document, IConfigurableActionService actions,
            IConfigurableActionTargets targets, IReadOnlySet<string> categories,
            IReadOnlySet<string> localFolderIds, out ConfigurationDiagnostic diagnostic)
        {
            diagnostic = null;
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (ReferenceEquals(document, MenuDocument.Default)) return new(document);
            var commands = actions.Descriptors.Where(d => d.Scope == ActionScope.Shell &&
                ActionValidation.TryParameters(d, new(d.Id, new(ActionScope.Shell), Array.Empty<ActionArgument>()), out _))
                .Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
            bool needsApplications = document.Menus.Any(menu => menu.Items.Any(item => item.Kind == MenuReferenceKind.Application)) ||
                document.Sources.Collections.Any(collection => collection.Applications.Count > 0);
            var applications = needsApplications ? targets.CatalogReferences.ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
            // Explicit local roots are configuration intent. Native access and
            // identity are checked lazily by the folder source, never on the UI.
            var folders = localFolderIds.Concat(document.Sources.Folders.Select(f => f.Id)).ToHashSet(StringComparer.Ordinal);
            if (document.Sources.Collections.Any(c => c.Applications.Any(a => !applications.Contains(a))))
            { diagnostic = new("menus.toml", 1, 1, "$", "unbound-collection-app"); return null; }
            foreach (var menu in document.Menus)
            {
                bool invalid = menu.Source?.StartsWith("folder:", StringComparison.Ordinal) == true &&
                    !folders.Contains(menu.Source.Substring(7));
                foreach (var item in menu.Items)
                {
                    invalid |= item.Kind switch
                    {
                        MenuReferenceKind.Command => !commands.Contains(item.Target),
                        MenuReferenceKind.Application => !ActionValidation.ValidContext(new(ActionScope.Application, item.Target)) || !applications.Contains(item.Target),
                        MenuReferenceKind.Category => !categories.Contains(item.Target),
                        MenuReferenceKind.Folder => !folders.Contains(item.Target),
                        MenuReferenceKind.LegacyCommand or MenuReferenceKind.Extension => true,
                        _ => false
                    };
                }
                if (!invalid) continue;
                diagnostic = new("menus.toml", menu.Line, menu.Column, "$", "unbound-menu-reference");
                return null;
            }
            return new(document);
        }
    }
}
