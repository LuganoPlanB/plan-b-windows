// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using Tomlyn.Syntax;

namespace PlanBDesktop.Common
{
    // Deliberately excludes labels, titles, process IDs and launch authority.
    internal sealed record RuleIdentity(string ExecutableLeaf = null, string ExactAumid = null)
    {
        public override string ToString() => nameof(RuleIdentity);
    }
    internal sealed record RuleValue<T>(T Value, int? RuleIndex);
    internal sealed record RuleResolution(RuleValue<string> Category, RuleValue<string> Group,
        RuleValue<bool> Taskbar, RuleValue<bool> Previews);

    internal sealed class ApplicationRule
    {
        internal int Index { get; }
        internal IReadOnlyList<string> Executables { get; }
        internal IReadOnlyList<string> Aumids { get; }
        internal string Category { get; }
        internal string Group { get; }
        internal bool? Taskbar { get; }
        internal bool? Previews { get; }
        internal int Line { get; }
        internal ApplicationRule(int index, IEnumerable<string> executables, IEnumerable<string> aumids,
            string category, string group, bool? taskbar, bool? previews, int line)
        {
            Index = index; Executables = Array.AsReadOnly(executables.ToArray());
            Aumids = Array.AsReadOnly(aumids.ToArray()); Category = category; Group = group;
            Taskbar = taskbar; Previews = previews; Line = line;
        }
        // A missing image may reflect denied access. An absent AUMID, in
        // contrast, is normal for classic apps unless lookup itself failed.
        internal bool Matches(RuleIdentity identity, bool aumidUnavailable, out bool possible)
        {
            possible = false;
            if (identity == null) return false;
            // A shared host executable never identifies the child application.
            bool imageKnown = AppNameText.TryKey(identity.ExecutableLeaf, true, out var leaf);
            bool matchesImage = Executables.Count == 0 || imageKnown && !AppNameResolver.IsSharedHost(leaf) &&
                Executables.Contains(leaf, StringComparer.OrdinalIgnoreCase);
            bool matchesId = Aumids.Count == 0 || AppNameText.TryKey(identity.ExactAumid, false, out var exact) &&
                Aumids.Contains(exact, StringComparer.Ordinal);
            possible = (matchesImage || !imageKnown) && (matchesId || aumidUnavailable);
            return matchesImage && matchesId;
        }
    }

    internal sealed class RuleDocument
    {
        internal static readonly RuleDocument Default = new(Array.Empty<ApplicationRule>());
        internal IReadOnlyList<ApplicationRule> Rules { get; }
        internal RuleDocument(IEnumerable<ApplicationRule> rules) => Rules = Array.AsReadOnly(rules.ToArray());
        internal ConfigurationDiagnostic ValidateCategories(IEnumerable<string> categories)
        {
            var known = new HashSet<string>(categories ?? Array.Empty<string>(), StringComparer.Ordinal);
            var bad = Rules.FirstOrDefault(rule => rule.Category != null && !known.Contains(rule.Category));
            return bad == null ? null : new("rules.toml", bad.Line, 1, "rules.category", "unknown-category");
        }
        internal RuleResolution Resolve(RuleIdentity identity, string catalogCategory, string safeDefaultGroup,
            bool globalPreviews, bool identityPending = false, bool aumidUnavailable = false)
        {
            RuleValue<string> category = null, group = null;
            RuleValue<bool> taskbar = null, previews = null;
            if (!identityPending)
                foreach (var rule in Rules)
                {
                    bool match = rule.Matches(identity, aumidUnavailable, out bool possible);
                    // A fallback process ID may still drive presentation, but
                    // cannot authorize pixels over an unreadable window ID.
                    if (previews == null && rule.Previews.HasValue)
                    {
                        if (match && (!aumidUnavailable || rule.Aumids.Count == 0))
                            previews = new(rule.Previews.Value, rule.Index);
                        else if (possible && !rule.Previews.Value)
                            previews = new(false, null);
                    }
                    if (!match) continue;
                    if (rule.Category != null) category ??= new(rule.Category, rule.Index);
                    if (rule.Group != null) group ??= new(rule.Group, rule.Index);
                    if (rule.Taskbar.HasValue) taskbar ??= new(rule.Taskbar.Value, rule.Index);
                }
            category ??= new(catalogCategory, null);
            group ??= new(category.Value ?? safeDefaultGroup, null);
            taskbar ??= new(true, null);
            previews ??= new(true, null);
            // With configured privacy rules, unresolved identity cannot authorize pixels.
            bool unresolved = identityPending || identity == null ||
                !AppNameText.TryKey(identity.ExactAumid, false, out _) &&
                (!AppNameText.TryKey(identity.ExecutableLeaf, true, out var leaf) || AppNameResolver.IsSharedHost(leaf));
            if (!globalPreviews || unresolved && Rules.Any(rule => rule.Previews == false))
                previews = new(false, previews.RuleIndex);
            return new(category, group, taskbar, previews);
        }
    }

    internal static class RuleConfigurationCompiler
    {
        internal static RuleDocument Compile(TomlReadResult file, out ConfigurationDiagnostic diagnostic)
        {
            diagnostic = null;
            if (file == null || file.Missing) return RuleDocument.Default;
            if (!file.Success) { diagnostic = file.Diagnostic; return null; }
            ConfigurationDiagnostic failure = null;
            void Fail(SourceSpan span, string key, string code) => failure ??= new("rules.toml",
                Math.Max(1, span.Start.Line + 1), Math.Max(1, span.Start.Column + 1), key, code);
            var result = new List<ApplicationRule>();
            foreach (var item in file.Document.KeyValues)
                if (!DesktopTomlReader.KeyParts(item.Key).SequenceEqual(new[] { "schema" })) Fail(item.Span, "$", "unknown-key");
            foreach (var table in file.Document.Tables)
            {
                if (table is not TableArraySyntax || !DesktopTomlReader.KeyParts(table.Name).SequenceEqual(new[] { "rules" }))
                { Fail(table.Span, "$", "unknown-section"); break; }
                var executables = new List<string>(); var aumids = new List<string>();
                string category = null, group = null; bool? taskbar = null, previews = null;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                void Bind(string[] prefix, KeyValueSyntax item)
                {
                    var parts = prefix.Concat(DesktopTomlReader.KeyParts(item.Key)).ToArray();
                    if (parts.SequenceEqual(new[] { "match" }) && item.Value is InlineTableSyntax inline)
                    {
                        if (!inline.Items.Any()) Fail(item.Span, "rules.match", "empty-match");
                        foreach (var child in inline.Items) Bind(parts, child.KeyValue);
                        return;
                    }
                    string key = string.Join(".", parts);
                    if (!(parts.Length == 2 && parts[0] == "match" && parts[1] is "executable" or "aumid" ||
                        parts.Length == 1 && parts[0] is "category" or "group" or "taskbar" or "previews"))
                    { Fail(item.Span, "$", "unknown-rule-field"); return; }
                    if (!seen.Add(key)) { Fail(item.Span, "rules." + key, "duplicate-rule-field"); return; }
                    if (key.StartsWith("match.", StringComparison.Ordinal))
                    {
                        if (item.Value is not ArraySyntax array || !array.Items.Any())
                        { Fail(item.Span, "rules." + key, "invalid-match"); return; }
                        bool exe = key == "match.executable";
                        var values = exe ? executables : aumids;
                        foreach (var element in array.Items)
                        {
                            if (element.Value is not StringValueSyntax text || !AppNameText.TryKey(text.Value, exe, out var value))
                            { Fail(element.Span, "rules." + key, "invalid-match"); continue; }
                            if (values.Contains(value, exe ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
                                Fail(element.Span, "rules." + key, "duplicate-match");
                            values.Add(value);
                        }
                    }
                    else if (key is "category" or "group")
                    {
                        // These labels are explicit choices, like catalog/menu labels.
                        // App-name metadata heuristics must not reject a category named Office.
                        if (item.Value is not StringValueSyntax text || string.IsNullOrWhiteSpace(text.Value) ||
                            text.Value.Length > 128 || text.Value != text.Value.Trim() || AppNameText.HasUnsafeUnicode(text.Value))
                        { Fail(item.Span, "rules." + key, "invalid-rule-label"); return; }
                        if (key == "category") category = text.Value; else group = text.Value;
                    }
                    else if (item.Value is BooleanValueSyntax flag)
                    { if (key == "taskbar") taskbar = flag.Value; else previews = flag.Value; }
                    else Fail(item.Span, "rules." + key, "wrong-type");
                }
                foreach (var item in table.Items) Bind(Array.Empty<string>(), item);
                if (executables.Count + aumids.Count == 0) Fail(table.Span, "rules.match", "empty-match");
                if (category == null && group == null && taskbar == null && previews == null) Fail(table.Span, "rules", "empty-assignment");
                result.Add(new(result.Count + 1, executables, aumids, category, group, taskbar, previews, table.Span.Start.Line + 1));
            }
            diagnostic = failure;
            return failure == null ? new(result) : null;
        }
    }
}
