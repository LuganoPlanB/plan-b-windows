// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using Tomlyn.Syntax;

namespace PlanBDesktop.Common
{
    internal static class MenuConfigurationCompiler
    {
        internal const int MaximumDepth = 8;
        internal const int MaximumMenus = 64;
        private static readonly HashSet<string> Sources = new(StringComparer.Ordinal)
            { "programs", "places", "categories", "collections", "bookmarks", "running", "recent" };

        // Menu identities have the same bounded token alphabet as references;
        // command authorization remains exclusively with the action binder.
        internal static bool Identifier(string text) => text != null && text.Length is > 0 and <= 128 &&
            text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

        internal static MenuDocument Compile(TomlReadResult file, out ConfigurationDiagnostic diagnostic)
        {
            diagnostic = null;
            if (file == null || file.Missing) return MenuDocument.Default;
            if (!file.Success) { diagnostic = file.Diagnostic; return null; }
            var sources = MenuSourceConfiguration.Compile(file, out diagnostic);
            if (diagnostic != null) return null;
            ConfigurationDiagnostic failure = null;
            void Fail(SourceSpan span, string code) => failure ??= new("menus.toml", Math.Max(1, span.Start.Line + 1),
                Math.Max(1, span.Start.Column + 1), "$", code);
            var menus = new List<MenuDefinition>();
            var locations = new Dictionary<string, SourceSpan>(StringComparer.Ordinal);
            int slots = 0;
            foreach (var key in file.Document.KeyValues)
                if (!DesktopTomlReader.KeyParts(key.Key).SequenceEqual(new[] { "schema" })) Fail(key.Span, "unknown-key");
            foreach (var table in file.Document.Tables)
            {
                if (failure != null) break;
                if (MenuSourceConfiguration.IsSection(DesktopTomlReader.KeyParts(table.Name))) continue;
                if (table is not TableArraySyntax || !DesktopTomlReader.KeyParts(table.Name).SequenceEqual(new[] { "menu" }))
                { Fail(table.Span, "unknown-section"); break; }
                var fields = new Dictionary<string, KeyValueSyntax>(StringComparer.Ordinal);
                foreach (var field in table.Items)
                {
                    var parts = DesktopTomlReader.KeyParts(field.Key);
                    if (parts.Length != 1 || parts[0] is not ("id" or "label" or "label_key" or "source" or "items") ||
                        !fields.TryAdd(parts[0], field)) Fail(field.Span, "unknown-key");
                }
                string Text(string name)
                {
                    if (!fields.TryGetValue(name, out var item)) return null;
                    if (item.Value is StringValueSyntax text) return text.Value;
                    Fail(item.Span, "wrong-type"); return null;
                }
                var id = Text("id");
                if (!Identifier(id) || locations.ContainsKey(id))
                { Fail(table.Span, "invalid-or-duplicate-menu-id"); break; }
                locations.Add(id, table.Span);
                var label = Text("label");
                var labelKey = Text("label_key");
                if (label != null && (string.IsNullOrWhiteSpace(label) || label.Length > 128 || label.Any(char.IsControl)) ||
                    labelKey != null && labelKey is not ("sProgramsMenu" or "sPlacesMenu") || label != null && labelKey != null)
                    Fail(table.Span, "invalid-label");
                var source = Text("source");
                var items = new List<MenuReference>();
                if (fields.ContainsKey("source") == fields.ContainsKey("items")) Fail(table.Span, "source-or-items-required");
                if (source != null && !Sources.Contains(source) &&
                    !(source.StartsWith("folder:", StringComparison.Ordinal) && Identifier(source.Substring(7))))
                    Fail(table.Span, "unknown-source");
                if (fields.TryGetValue("items", out var array))
                {
                    if (array.Value is not ArraySyntax values) Fail(array.Span, "wrong-type");
                    else foreach (var value in values.Items)
                    {
                        if (value.Value is not StringValueSyntax text) { Fail(value.Span, "wrong-type"); break; }
                        var reference = ParseReference(text.Value);
                        if (reference == null) { Fail(value.Span, "unknown-reference"); break; }
                        if (reference.Kind == MenuReferenceKind.Extensions && ++slots > 1) Fail(value.Span, "duplicate-extensions-slot");
                        items.Add(reference);
                    }
                }
                menus.Add(new(id, new(label, labelKey), source, items.AsReadOnly(), table.Span.Start.Line + 1, table.Span.Start.Column + 1));
                if (menus.Count > MaximumMenus) Fail(table.Span, "menu-limit");
            }
            if (failure == null && menus.Count == 0) Fail(default, "menu-required");
            if (failure == null)
            {
                var byId = menus.ToDictionary(m => m.Id, StringComparer.Ordinal);
                int Visit(MenuDefinition menu, HashSet<string> path, int depth)
                {
                    if (depth > MaximumDepth || !path.Add(menu.Id)) { Fail(locations[menu.Id], "menu-cycle-or-depth"); return 0; }
                    int count = 1;
                    foreach (var item in menu.Items)
                    {
                        if (failure != null) break;
                        if (item.Kind != MenuReferenceKind.Submenu) { count++; continue; }
                        if (!byId.TryGetValue(item.Target, out var child)) { Fail(locations[menu.Id], "unknown-submenu"); break; }
                        count += Visit(child, path, depth + 1);
                        if (count > MenuTree.MaximumExpandedItems) { Fail(locations[menu.Id], "menu-expansion-limit"); break; }
                    }
                    path.Remove(menu.Id);
                    return count;
                }
                // Validate every definition, including a disconnected cycle.
                foreach (var menu in menus)
                {
                    Visit(menu, new(StringComparer.Ordinal), 1);
                    if (failure != null) break;
                }
                int total = 0, expandedSlots = 0;
                void Count(MenuDefinition menu)
                {
                    if (failure != null) return;
                    if (++total > MenuTree.MaximumExpandedItems) { Fail(locations[menu.Id], "menu-expansion-limit"); return; }
                    foreach (var item in menu.Items)
                    {
                        if (++total > MenuTree.MaximumExpandedItems) { Fail(locations[menu.Id], "menu-expansion-limit"); return; }
                        if (item.Kind == MenuReferenceKind.Extensions && ++expandedSlots > 1)
                            Fail(locations[menu.Id], "duplicate-extensions-slot");
                        if (item.Kind == MenuReferenceKind.Submenu) Count(byId[item.Target]);
                        if (failure != null) return;
                    }
                }
                if (failure == null) foreach (var root in new MenuDocument(menus).Roots) Count(root);
            }
            diagnostic = failure;
            return failure == null ? new(menus, sources) : null;
        }

        private static MenuReference ParseReference(string text)
        {
            if (text == "separator") return new(MenuReferenceKind.Separator);
            if (text == "extensions") return new(MenuReferenceKind.Extensions);
            int colon = text.IndexOf(':');
            if (colon < 1) return null;
            var target = text.Substring(colon + 1);
            if (!Identifier(target)) return null;
            return text.Substring(0, colon) switch
            {
                "command" => new(MenuReferenceKind.Command, target),
                "app" => new(MenuReferenceKind.Application, target),
                "category" => new(MenuReferenceKind.Category, target),
                "folder" => new(MenuReferenceKind.Folder, target),
                "submenu" => new(MenuReferenceKind.Submenu, target),
                _ => null
            };
        }
    }
}
