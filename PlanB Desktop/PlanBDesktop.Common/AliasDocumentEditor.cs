// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Tomlyn.Syntax;

namespace PlanBDesktop.Common
{
    public sealed record AliasEdit(ApplicationAliasKind Kind, string Key, string Label)
    {
        public override string ToString() => nameof(AliasEdit);
    }

    public enum AliasEditStatus
    {
        Ready,
        Invalid,
        ExportRequired,
        Unchanged,
        Saved,
        Exported,
        Conflict,
        Refused
    }

    public sealed class AliasEditPlan
    {
        public AliasEditStatus Status { get; }
        public AppNameAliases Aliases { get; }
        public ConfigurationDiagnostic Diagnostic { get; }
        internal byte[] Bytes { get; }
        internal byte[] ExportBytes { get; }

        internal AliasEditPlan(AliasEditStatus status, AppNameAliases aliases = null, byte[] bytes = null, byte[] export = null, ConfigurationDiagnostic diagnostic = null)
        {
            Status = status;
            Aliases = aliases;
            Bytes = bytes;
            ExportBytes = export;
            Diagnostic = diagnostic;
        }

        public override string ToString() => nameof(AliasEditPlan);
    }

    internal static class AliasDocumentEditor
    {
        private static readonly UTF8Encoding Utf8 = new(false, true);
        private sealed record Patch(int Start, int Length, string Text);
        internal static AliasEditPlan Prepare(byte[] original, IEnumerable<AliasEdit> changes)
        {
            ArgumentNullException.ThrowIfNull(changes);
            original ??= Array.Empty<byte>();
            bool missing = original.Length == 0;
            var read = DesktopTomlReader.Parse("aliases.toml", missing ? Utf8.GetBytes("schema=1\n") : original);
            var aliases = AliasConfigurationCompiler.Compile(read, out var error);
            if (error != null)
                return new(AliasEditStatus.Invalid, diagnostic: error);
            var exe = new Dictionary<string, string>(aliases.Executables, StringComparer.OrdinalIgnoreCase);
            var aumid = new Dictionary<string, string>(aliases.Aumids, StringComparer.Ordinal);
            var edits = new Dictionary<string, AliasEdit>(StringComparer.Ordinal);
            foreach (var edit in changes)
            {
                if (edit == null || !Enum.IsDefined(edit.Kind) || !AppNameText.TryKey(edit.Key, edit.Kind == ApplicationAliasKind.Executable, out var key) || edit.Label != null && (!AppNameText.TryNormalize(edit.Label, out var safe) || edit.Kind == ApplicationAliasKind.Aumid && key == safe))
                    return Invalid();
                string label = null;
                if (edit.Label != null)
                    AppNameText.TryNormalize(edit.Label, out label);
                string identity = Identity(edit.Kind, key);
                var normalized = new AliasEdit(edit.Kind, key, label);
                if (edits.TryGetValue(identity, out var prior) && prior.Label != label)
                    return Invalid();
                edits[identity] = normalized;
                if (edits.Count > DesktopTomlReader.MaximumItems)
                    return Invalid();
            }

            foreach (var edit in edits.Values)
            {
                var table = edit.Kind == ApplicationAliasKind.Executable ? exe : aumid;
                if (edit.Label == null)
                    table.Remove(edit.Key);
                else
                    table[edit.Key] = edit.Label;
            }

            var candidate = new AppNameAliases(aumid, exe);
            byte[] export = Utf8.GetBytes(Serialize(candidate));
            if (Same(aliases, candidate))
                return new(AliasEditStatus.Unchanged, aliases, original, export);
            if (AliasConfigurationCompiler.Compile(DesktopTomlReader.Parse("aliases.toml", export), out error) == null)
                return new(AliasEditStatus.Invalid, diagnostic: error);
            if (missing)
                return new(AliasEditStatus.Ready, candidate, export, export);
            bool bom = original.AsSpan().StartsWith(new byte[] { 239, 187, 191 });
            string text = Utf8.GetString(original.AsSpan(bom ? 3 : 0));
            string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var entries = new Dictionary<string, KeyValueSyntax>(StringComparer.Ordinal);
            var sections = new Dictionary<ApplicationAliasKind, TableSyntaxBase>();
            // Only ordinary tables have unambiguous lossless insertion/deletion
            // boundaries. Other legal grammar keeps its bytes and offers export.
            if (read.Document.KeyValues.Any(item => !DesktopTomlReader.KeyParts(item.Key).SequenceEqual(new[] { "schema" })))
                return new(AliasEditStatus.ExportRequired, candidate, export: export);
            foreach (var table in read.Document.Tables)
            {
                var parts = DesktopTomlReader.KeyParts(table.Name);
                if (parts.Length == 1 && parts[0] == "aliases" && !table.Items.Any())
                    continue;
                if (parts.Length != 2 || parts[0] != "aliases" || parts[1] is not ("exe" or "aumid"))
                    return new(AliasEditStatus.ExportRequired, candidate, export: export);
                var kind = parts[1] == "exe" ? ApplicationAliasKind.Executable : ApplicationAliasKind.Aumid;
                sections.Add(kind, table);
                foreach (var item in table.Items)
                {
                    var keys = DesktopTomlReader.KeyParts(item.Key);
                    if (keys.Length != 1 || item.Value is not StringValueSyntax)
                        return new(AliasEditStatus.ExportRequired, candidate, export: export);
                    AppNameText.TryKey(keys[0], kind == ApplicationAliasKind.Executable, out var key);
                    entries.Add(Identity(kind, key), item);
                }
            }

            var patches = new List<Patch>();
            var additions = new Dictionary<ApplicationAliasKind, List<AliasEdit>>();
            foreach (var edit in edits.Values.OrderBy(e => Identity(e.Kind, e.Key), StringComparer.Ordinal))
            {
                var old = edit.Kind == ApplicationAliasKind.Executable ? aliases.Executables : aliases.Aumids;
                if (old.TryGetValue(edit.Key, out var oldLabel) && oldLabel == edit.Label || !old.ContainsKey(edit.Key) && edit.Label == null)
                    continue;
                if (entries.TryGetValue(Identity(edit.Kind, edit.Key), out var item))
                {
                    int start = edit.Label == null ? item.Key.Span.Start.Offset : item.Value.Span.Start.Offset;
                    patches.Add(new(start, item.Value.Span.End.Offset - start + 1, edit.Label == null ? "" : Quote(edit.Label)));
                }
                else if (edit.Label != null)
                {
                    if (!additions.TryGetValue(edit.Kind, out var list))
                        additions.Add(edit.Kind, list = new());
                    list.Add(edit);
                }
            }

            foreach (var(kind, list)in additions)
            {
                string body = string.Join(newline, list.Select(e => Quote(e.Key) + " = " + Quote(e.Label))) + newline;
                if (sections.TryGetValue(kind, out var section))
                {
                    int lineEnd = text.IndexOf('\n', section.CloseBracket.Span.End.Offset + 1);
                    patches.Add(lineEnd < 0 ? new(text.Length, 0, newline + body) : new(lineEnd + 1, 0, body));
                }
                else
                    patches.Add(new(text.Length, 0, newline + "[aliases." + (kind == ApplicationAliasKind.Executable ? "exe" : "aumid") + "]" + newline + body));
            }

            foreach (var patch in patches.OrderByDescending(p => p.Start))
            {
                if (patch.Start < 0 || patch.Start + patch.Length > text.Length)
                    return new(AliasEditStatus.ExportRequired, candidate, export: export);
                text = text.Remove(patch.Start, patch.Length).Insert(patch.Start, patch.Text);
            }

            var bytes = (bom ? new byte[]
            {
                239,
                187,
                191
            }

            : Array.Empty<byte>()).Concat(Utf8.GetBytes(text)).ToArray();
            var compiled = AliasConfigurationCompiler.Compile(DesktopTomlReader.Parse("aliases.toml", bytes), out error);
            // Revalidate the exact resulting bytes with the same grammar. A span
            // shape we cannot safely preserve produces export, never a rewrite.
            if (error != null || !Same(candidate, compiled))
                return new(AliasEditStatus.ExportRequired, candidate, export: export);
            return new(AliasEditStatus.Ready, candidate, bytes, export);
        }

        internal static bool Same(AppNameAliases left, AppNameAliases right) => left != null && right != null && left.Executables.Count == right.Executables.Count && left.Aumids.Count == right.Aumids.Count && left.Executables.All(p => right.Executables.TryGetValue(p.Key, out var value) && value == p.Value) && left.Aumids.All(p => right.Aumids.TryGetValue(p.Key, out var value) && value == p.Value);
        internal static string Identity(ApplicationAliasKind kind, string key) => kind + "\0" + (kind == ApplicationAliasKind.Executable ? key.ToUpperInvariant() : key);
        private static AliasEditPlan Invalid() => new(AliasEditStatus.Invalid, diagnostic: new("aliases.toml", 1, 1, "$", "invalid-alias-edit"));
        private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        private static string Serialize(AppNameAliases aliases) => "schema = 1\n[aliases.exe]\n" + string.Join("", aliases.Executables.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => Quote(p.Key) + " = " + Quote(p.Value) + "\n")) + "[aliases.aumid]\n" + string.Join("", aliases.Aumids.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => Quote(p.Key) + " = " + Quote(p.Value) + "\n"));
    }
}
