// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tomlyn.Syntax;

namespace PlanBDesktop.Common
{
    internal sealed record MenuFolderDefinition(string Id, string Path, string Label = null)
    { public override string ToString() => nameof(MenuFolderDefinition); }
    internal sealed record MenuCollectionDefinition(string Id, string Label, IReadOnlyList<string> Applications);
    internal sealed record MenuBookmarkDefinition(string Id, string Label, string Folder);

    internal sealed class MenuSourceConfiguration
    {
        internal static MenuSourceConfiguration Empty { get; } = new();
        internal IReadOnlyList<MenuFolderDefinition> Folders { get; }
        internal IReadOnlyList<MenuCollectionDefinition> Collections { get; }
        internal IReadOnlyList<MenuBookmarkDefinition> Bookmarks { get; }
        internal MenuSourceConfiguration(IEnumerable<MenuFolderDefinition> folders = null,
            IEnumerable<MenuCollectionDefinition> collections = null, IEnumerable<MenuBookmarkDefinition> bookmarks = null)
        {
            Folders = Array.AsReadOnly((folders ?? []).ToArray());
            Collections = Array.AsReadOnly((collections ?? []).Select(c => c with { Applications = Array.AsReadOnly(c.Applications.ToArray()) }).ToArray());
            Bookmarks = Array.AsReadOnly((bookmarks ?? []).ToArray());
        }
        internal static bool IsSection(string[] parts) => parts.Length == 1 && parts[0] is "folder" or "collection" or "bookmark";
        internal static bool CatalogId(string value) => value != null && value.Length == 72 && value.StartsWith("catalog.", StringComparison.Ordinal) &&
            value.AsSpan(8).IndexOfAnyExcept("0123456789abcdef") < 0;
        internal static bool LocalPath(string path) => path != null && path.Length is >= 3 and <= 1024 &&
            char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' && !path.Any(char.IsControl) &&
            path.AsSpan(2).IndexOfAny("/:*?\"<>|%") < 0 && !path.Split('\\').Skip(1).Any(p => p is "." or ".." || p.EndsWith(' ') || p.EndsWith('.'));

        internal static MenuSourceConfiguration Compile(TomlReadResult file, out ConfigurationDiagnostic diagnostic)
        {
            diagnostic = null;
            var folders = new List<MenuFolderDefinition>(); var collections = new List<MenuCollectionDefinition>(); var bookmarks = new List<MenuBookmarkDefinition>();
            var identities = new HashSet<string>(StringComparer.Ordinal);
            foreach (var table in file.Document.Tables.Where(t => IsSection(DesktopTomlReader.KeyParts(t.Name))))
            {
                ConfigurationDiagnostic Fail(string code) => new("menus.toml", table.Span.Start.Line + 1, table.Span.Start.Column + 1, "$", code);
                var kind = DesktopTomlReader.KeyParts(table.Name)[0];
                if (table is not TableArraySyntax) { diagnostic = Fail("source-table-array-required"); return null; }
                var fields = new Dictionary<string, ValueSyntax>(StringComparer.Ordinal);
                foreach (var field in table.Items)
                {
                    var parts = DesktopTomlReader.KeyParts(field.Key);
                    bool allowed = parts.Length == 1 && (parts[0] == "id" || kind switch
                    { "folder" => parts[0] is "path" or "label", "collection" => parts[0] is "label" or "apps", _ => parts[0] is "label" or "folder" });
                    if (!allowed || !fields.TryAdd(parts[0], field.Value)) { diagnostic = Fail("unknown-source-key"); return null; }
                }
                string Text(string name) => fields.TryGetValue(name, out var value) && value is StringValueSyntax text ? text.Value : null;
                string id = Text("id"), label = Text("label");
                if (!MenuConfigurationCompiler.Identifier(id) || kind == "folder" && id.StartsWith("place.", StringComparison.Ordinal) || !identities.Add(kind + ":" + id) || identities.Count > 64)
                { diagnostic = Fail("invalid-source-id-or-limit"); return null; }
                if (kind != "folder" && (string.IsNullOrWhiteSpace(label) || label.Length > 128 || label.Any(char.IsControl)))
                { diagnostic = Fail("invalid-source-label"); return null; }
                if (kind == "folder")
                {
                    var path = Text("path");
                    if (!LocalPath(path)) { diagnostic = Fail("invalid-local-root"); return null; }
                    if (fields.ContainsKey("label") && label == null || label != null && (string.IsNullOrWhiteSpace(label) || label.Length > 128 || label.Any(char.IsControl)))
                    { diagnostic = Fail("invalid-source-label"); return null; }
                    folders.Add(new(id, path, label));
                }
                else if (kind == "collection")
                {
                    if (!fields.TryGetValue("apps", out var value) || value is not ArraySyntax array)
                    { diagnostic = Fail("invalid-collection-apps"); return null; }
                    var apps = array.Items.Select(i => (i.Value as StringValueSyntax)?.Value).ToArray();
                    if (apps.Length > 128 || apps.Any(a => !CatalogId(a)) || apps.Distinct(StringComparer.Ordinal).Count() != apps.Length)
                    { diagnostic = Fail("invalid-collection-apps"); return null; }
                    collections.Add(new(id, label, apps));
                }
                else
                {
                    var folder = Text("folder");
                    if (!MenuConfigurationCompiler.Identifier(folder)) { diagnostic = Fail("invalid-bookmark-folder"); return null; }
                    bookmarks.Add(new(id, label, folder));
                }
            }
            if (bookmarks.Any(b => !folders.Any(f => f.Id == b.Folder)))
            { diagnostic = new("menus.toml", 1, 1, "$", "unknown-bookmark-folder"); return null; }
            return new(folders, collections, bookmarks);
        }
    }
}
