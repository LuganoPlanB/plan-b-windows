// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Common
{
    internal enum MenuReferenceKind { Command, Application, Category, Folder, Submenu, Separator, Extensions, LegacyCommand, Extension }

    // Targets are identities, never captions or executable strings. LegacyCommand
    // is constructed only by the shipped compatibility tree, never by TOML.
    internal sealed record MenuReference(MenuReferenceKind Kind, string Target = null);
    internal sealed record MenuCaption(string Text = null, string ResourceKey = null)
    {
        internal string Resolve(Func<string, string> localize) => ResourceKey == null ? Text : localize(ResourceKey);
    }
    internal sealed record MenuDefinition(string Id, MenuCaption Caption, string Source, IReadOnlyList<MenuReference> Items,
        int Line = 1, int Column = 1);
    internal sealed class MenuDocument
    {
        internal IReadOnlyList<MenuDefinition> Menus { get; }
        internal MenuSourceConfiguration Sources { get; }
        internal IReadOnlyList<MenuDefinition> Roots => Menus.Where(menu => !Menus.Any(parent => parent.Items.Any(item =>
            item.Kind == MenuReferenceKind.Submenu && item.Target == menu.Id))).ToArray();
        internal MenuDocument(IEnumerable<MenuDefinition> menus, MenuSourceConfiguration sources = null)
        {
            Menus = Array.AsReadOnly(menus.Select(menu => menu with { Items = Array.AsReadOnly(menu.Items.ToArray()) }).ToArray());
            Sources = sources ?? MenuSourceConfiguration.Empty;
        }

        internal static MenuDocument Default { get; } = CreateDefault();
        private static MenuDocument CreateDefault()
        {
            var order = new[] { "AboutPlanB", "CheckForUpdates", "", "OpenAppGrabber", "OpenPlanBSettings", "OpenControlPanel",
                "OpenWindowsSettings", "extensions", "", "ShowRunDialog", "StartTaskManager", "", "ExitPlanB", "",
                "Sleep", "Hibernate", "Restart", "ShutDown", "", "Lock", "LogOff" };
            var items = order.Select(id => new MenuReference(id switch
            {
                "" => MenuReferenceKind.Separator,
                "extensions" => MenuReferenceKind.Extensions,
                _ => MenuReferenceKind.LegacyCommand
            }, id is "" or "extensions" ? null : id));
            return new(new[]
            {
                new MenuDefinition("plan-b", new("Plan B Windows"), null, items.ToArray()),
                new MenuDefinition("programs", new(ResourceKey: "sProgramsMenu"), "programs", Array.Empty<MenuReference>()),
                new MenuDefinition("places", new(ResourceKey: "sPlacesMenu"), "places", Array.Empty<MenuReference>())
            });
        }

    }

    // Only the binding phase creates a tree suitable for rendering. Startup can
    // compile a MenuDocument before the late command registry is started.
    internal sealed class MenuTree
    {
        internal MenuDocument Document { get; }
        internal IReadOnlyList<MenuDefinition> Menus => Document.Menus;
        internal MenuTree(MenuDocument document) => Document = document;

        // A projection pass is bounded independently of the serialized graph:
        // repeated submenu references must not produce exponential controls.
        internal const int MaximumExpandedItems = 512;
        internal static IReadOnlyList<MenuReference> VisibleItems(IEnumerable<MenuReference> items,
            Func<MenuReference, bool> available, IReadOnlyList<MenuReference> extensions)
        {
            var result = new List<MenuReference>();
            void Add(MenuReference item, bool alreadyAvailable = false)
            {
                if (item.Kind == MenuReferenceKind.Separator)
                {
                    if (result.Count == 0 || result[^1].Kind == MenuReferenceKind.Separator) return;
                }
                else if (!alreadyAvailable && !available(item)) return;
                if (result.Count >= MaximumExpandedItems) throw new InvalidOperationException("Menu projection limit.");
                result.Add(item);
            }
            foreach (var item in items)
            {
                if (item.Kind != MenuReferenceKind.Extensions) { Add(item); continue; }
                // Snapshot availability once so a changing extension cannot be
                // probed differently between separator planning and insertion.
                var visible = extensions.Where(available).Take(MaximumExpandedItems + 1).ToArray();
                if (visible.Length == 0) continue;
                Add(new(MenuReferenceKind.Separator));
                foreach (var extension in visible) Add(extension, alreadyAvailable: true);
            }
            if (result.Count > 0 && result[^1].Kind == MenuReferenceKind.Separator) result.RemoveAt(result.Count - 1);
            return result.AsReadOnly();
        }
    }
}
