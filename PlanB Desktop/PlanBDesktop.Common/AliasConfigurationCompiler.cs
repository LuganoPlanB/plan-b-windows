// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using Tomlyn.Syntax;

namespace PlanBDesktop.Common
{
    internal static class AliasConfigurationCompiler
    {
        internal static AppNameAliases Compile(TomlReadResult file, out ConfigurationDiagnostic diagnostic)
        {
            diagnostic = null;
            if (file == null || file.Missing) return AppNameAliases.Empty;
            if (!file.Success) { diagnostic = file.Diagnostic; return null; }
            var executables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var aumids = new Dictionary<string, string>(StringComparer.Ordinal);
            ConfigurationDiagnostic failure = null;
            void Fail(SourceSpan span, string code) => failure ??= new("aliases.toml", Math.Max(1, span.Start.Line + 1), Math.Max(1, span.Start.Column + 1), "$", code);
            bool Section(string[] parts, SourceSpan span)
            {
                if (parts.Length is 1 or 2 && parts[0] == "aliases" && (parts.Length == 1 || parts[1] is "exe" or "aumid")) return true;
                Fail(span, "unknown-section"); return false;
            }
            void Bind(string[] prefix, KeyValueSyntax item)
            {
                if (failure != null) return;
                var parts = prefix.Concat(DesktopTomlReader.KeyParts(item.Key)).ToArray();
                if (parts.Length == 1 && parts[0] == "schema") return; // common reader validated schema
                if (item.Value is InlineTableSyntax inline)
                {
                    if (!Section(parts, item.Span)) return;
                    foreach (var child in inline.Items) Bind(parts, child.KeyValue);
                    return;
                }
                if (parts.Length != 3 || parts[0] != "aliases" || parts[1] is not ("exe" or "aumid"))
                { Fail(item.Key.Span, "unknown-key"); return; }
                var last = item.Key.DotKeys.LastOrDefault()?.Key ?? item.Key.Key;
                bool executable = parts[1] == "exe";
                if (last is not StringValueSyntax || !AppNameText.TryKey(parts[2], executable, out var key) ||
                    item.Value is not StringValueSyntax text || !AppNameText.TryNormalize(text.Value, out var label) ||
                    (!executable && string.Equals(key, label, StringComparison.Ordinal)))
                { Fail(item.Span, "invalid-alias"); return; }
                if (!(executable ? executables : aumids).TryAdd(key, label)) Fail(item.Key.Span, "duplicate-alias");
            }
            foreach (var item in file.Document.KeyValues) Bind(Array.Empty<string>(), item);
            foreach (var table in file.Document.Tables)
            {
                if (failure != null) break;
                var parts = DesktopTomlReader.KeyParts(table.Name);
                if (!Section(parts, table.Span)) break;
                if (table is TableArraySyntax) { Fail(table.Span, "wrong-type"); break; }
                foreach (var item in table.Items) Bind(parts, item);
            }
            diagnostic = failure;
            return failure == null ? new AppNameAliases(aumids, executables) : null;
        }
    }
}
