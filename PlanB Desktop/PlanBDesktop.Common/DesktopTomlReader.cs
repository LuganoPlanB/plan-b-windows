// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.Linq;
using System.Text;
using Tomlyn;
using Tomlyn.Parsing;
using Tomlyn.Syntax;

namespace PlanBDesktop.Common
{
    public sealed record ConfigurationDiagnostic(string File, int Line, int Column, string Key, string Code)
    {
        // Codes and known keys only: parser messages may contain private values.
        public override string ToString() => $"{File}:{Line}:{Column} [{Key}] {Code}";
    }

    internal sealed record TomlReadResult(DocumentSyntax Document = null,
        ConfigurationDiagnostic Diagnostic = null, bool Missing = false, string ContentIdentity = null)
    {
        public bool Success => Diagnostic == null;
    }

    // One grammar for future consumers. This layer never binds settings, executes
    // configuration, follows includes, or writes any profile file.
    internal static class DesktopTomlReader
    {
        internal const int MaximumBytes = 65536;
        internal const int MaximumDepth = 16;
        internal const int MaximumItems = 512;
        internal static readonly FrozenSet<string> FileNames = new[] { "desktop.toml", "aliases.toml", "menus.toml", "keybindings.toml", "rules.toml" }.ToFrozenSet(StringComparer.Ordinal);
        private static readonly UTF8Encoding Utf8 = new(false, true);

        internal static TomlReadResult Parse(string file, ReadOnlySpan<byte> bytes)
        {
            if (!FileNames.Contains(file, StringComparer.Ordinal) && !AppearanceConfiguration.IsPaletteFile(file)) return Error("<config>", "file-not-approved");
            if (bytes.Length > MaximumBytes) return Error(file, "file-too-large");
            string text;
            try { text = Utf8.GetString(bytes); }
            catch (DecoderFallbackException) { return Error(file, "invalid-utf8"); }
            if (text.StartsWith('\uFEFF')) text = text.Substring(1);
            // The dependency counts its root at depth one.
            var options = new TomlSerializerOptions { MaxDepth = MaximumDepth + 1 };
            try
            {
                var lexicalBound = CheckContainers(file, text);
                if (lexicalBound != null) return new(Diagnostic: lexicalBound);
                // Bound dotted keys and table paths before the dependency's
                // semantic validator can recursively expand them.
                var document = SyntaxParser.Parse(text, options, file, validate: false);
                if (document.HasErrors) return SyntaxError(file, document);
                var bound = CheckBounds(file, document);
                if (bound != null) return new(Diagnostic: bound);
                document = SyntaxParser.Parse(text, options, file, validate: true);
                if (document.HasErrors) return SyntaxError(file, document);
                var schema = document.KeyValues.FirstOrDefault(k => KeyParts(k.Key).SequenceEqual(new[] { "schema" }));
                if (schema?.Value is not IntegerValueSyntax version || version.Value != 1)
                    return Error(file, "unsupported-schema", schema?.Span.Start.Line + 1 ?? 1,
                        schema?.Span.Start.Column + 1 ?? 1, "schema");
                return new(document);
            }
            catch (TomlException exception)
            {
                return Error(file, "invalid-toml-or-depth", Math.Max(1, (exception.Line ?? 0) + 1),
                    Math.Max(1, (exception.Column ?? 0) + 1));
            }
        }

        private static ConfigurationDiagnostic CheckBounds(string file, DocumentSyntax document)
        {
            var pending = new Stack<(SyntaxNode Node, int Depth, int PathDepth)>();
            pending.Push((document, 0, 0));
            int nodes = 0, items = 0;
            while (pending.TryPop(out var entry))
            {
                var node = entry.Node;
                int pathDepth = entry.PathDepth;
                bool tooDeep = entry.Depth > MaximumDepth * 8;
                if (node is KeySyntax key) tooDeep |= key.DotKeys.Count() + 1 > MaximumDepth;
                if (node is TableSyntaxBase table)
                    pathDepth = table.Name.DotKeys.Count() + 1;
                if (node is KeyValueSyntax item) pathDepth += item.Key.DotKeys.Count() + 1;
                tooDeep |= pathDepth > MaximumDepth;
                // KeySyntax and its bare/quoted labels are ValueSyntax too.
                // Count values by their grammar position, preserving strings
                // used as values while excluding every key representation.
                if (node is TableSyntaxBase || node is ValueSyntax &&
                    (node.Parent is ArrayItemSyntax || node.Parent is KeyValueSyntax pair && ReferenceEquals(pair.Value, node))) items++;
                if (tooDeep || ++nodes > 8192 || items > MaximumItems)
                    return new(file, node.Span.Start.Line + 1, node.Span.Start.Column + 1, "$", "configuration-limit");
                for (int i = node.ChildrenCount - 1; i >= 0; i--)
                    if (node.GetChild(i) is { } child) pending.Push((child, entry.Depth + 1, pathDepth));
            }
            return null;
        }

        private static ConfigurationDiagnostic CheckContainers(string file, string text)
        {
            // Use the dependency's lexer so brackets inside comments and every
            // TOML string form never count. This is a resource budget, not a
            // second grammar. The syntax parser still validates every token.
            var lexer = TomlLexer.Create(text, file);
            int depth = 0;
            while (lexer.MoveNext())
            {
                var token = lexer.Current;
                depth += token.Kind switch
                {
                    TokenKind.OpenBracketDouble => 2,
                    TokenKind.OpenBracket or TokenKind.OpenBrace => 1,
                    TokenKind.CloseBracketDouble => -2,
                    TokenKind.CloseBracket or TokenKind.CloseBrace => -1,
                    _ => 0
                };
                if (depth > MaximumDepth)
                    return new(file, token.Start.Line + 1, token.Start.Column + 1, "$", "configuration-limit");
                depth = Math.Max(0, depth);
            }
            return null;
        }

        internal static string[] KeyParts(KeySyntax key) => new[] { KeyText(key.Key) }
            .Concat(key.DotKeys.Select(k => KeyText(k.Key))).ToArray();

        private static string KeyText(BareKeyOrStringValueSyntax key) => key switch
        {
            BareKeySyntax bare => bare.Key.Text,
            StringValueSyntax quoted => quoted.Value,
            _ => ""
        };

        private static string KnownKeyAt(string file, DocumentSyntax document, int offset)
        {
            string Known(string[] parts) => file == "keybindings.toml" ? BindingConfigurationCompiler.KnownKey(parts) : DesktopConfigurationCompiler.KnownKey(parts);
            static bool Contains(SyntaxNode node, int at) => node != null && node.Span.Start.Offset <= at && node.Span.End.Offset >= at;
            string ItemKey(string[] prefix, KeyValueSyntax item, int depth = 0)
            {
                if (depth > MaximumDepth || item?.Key == null || !Contains(item, offset)) return "$";
                var parts = prefix.Concat(KeyParts(item.Key)).ToArray();
                if (item.Value is InlineTableSyntax inline)
                    foreach (var child in inline.Items)
                        if (Contains(child.KeyValue, offset)) return ItemKey(parts, child.KeyValue, depth + 1);
                return Known(parts);
            }
            foreach (var item in document.KeyValues)
                if (item.Key != null && Contains(item, offset))
                    return ItemKey(Array.Empty<string>(), item);
            foreach (var table in document.Tables)
            {
                if (table.Name == null) continue;
                var prefix = KeyParts(table.Name);
                if (Contains(table.OpenBracket, offset) || Contains(table.Name, offset))
                    return Known(prefix);
                foreach (var item in table.Items)
                    if (item.Key != null && Contains(item, offset))
                        return ItemKey(prefix, item);
            }
            return "$";
        }

        private static TomlReadResult SyntaxError(string file, DocumentSyntax document)
        {
            var first = document.Diagnostics.First(d => d.Kind == DiagnosticMessageKind.Error);
            return Error(file, "invalid-toml", first.Span.Start.Line + 1, first.Span.Start.Column + 1,
                KnownKeyAt(file, document, first.Span.Start.Offset));
        }

        internal static TomlReadResult Error(string file, string code, int line = 1, int column = 1, string key = "$") =>
            new(Diagnostic: new(file, line, column, key, code));
    }
}
