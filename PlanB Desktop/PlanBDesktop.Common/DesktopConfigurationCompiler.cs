// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.Linq;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using Tomlyn.Syntax;

namespace PlanBDesktop.Common
{
    internal sealed record DesktopConfigurationCandidate(DesktopOverrides Overrides = null,
        FeatureSettings Snapshot = null, ConfigurationDiagnostic Diagnostic = null, AppNameAliases Aliases = null, MenuDocument Menus = null, BarLayoutDocument Bars = null,
        BindingDocument Bindings = null, RuleDocument Rules = null, AppearanceDocument Appearance = null)
    {
        internal bool Success => Diagnostic == null;
        internal bool NeedsAppearanceConsumer => Appearance != null && Appearance != AppearanceDocument.Default && !AppearanceConfigurationState.Ready;
        internal bool NeedsRuleConsumer => Rules?.Rules.Count > 0 && !RuleConfigurationState.Ready;
        internal bool NeedsBindingConsumer => Bindings != null && !ReferenceEquals(Bindings, BindingDocument.Default) && !BindingConfigurationState.Ready;
        internal bool NeedsBarBinding => Bars?.Explicit == true && !BarConfigurationState.BindingReady;
        internal ConfigurationDiagnostic BindingDiagnostic
        {
            get
            {
                if (RuleConfigurationState.Validate(Rules) is { } ruleError) return ruleError;
                if (BindingConfigurationState.Validate(Bindings, Snapshot) is { } bindingError) return bindingError;
                if (Bars?.Explicit != true) return null;
                if (BarConfigurationState.BindingReady) return BarConfigurationState.Validate(Bars, Snapshot);
                return BarDiagnostic("bar-layout-consumer-unavailable");
            }
        }
        internal ConfigurationDiagnostic BarDiagnostic(string code)
        {
            var source = Bars?.Bars.Concat(Bars.Originals ?? Array.Empty<BarDefinition>()).SelectMany(bar => bar.Sources.Values.Concat(bar.Screens.SelectMany(screen => screen.Sources.Values)))
                .Where(value => value.Line > 1).OrderBy(value => value.Line).ThenBy(value => value.Column).FirstOrDefault();
            return new("desktop.toml", source?.Line ?? 1, source?.Column ?? 1, source?.Key ?? "bar", code);
        }
        internal bool NeedsMenuBinding => Menus != null && !ReferenceEquals(Menus, MenuDocument.Default) && !MenuConfigurationState.BindingReady;
        internal SettingsChangeResult Apply(SettingsConfiguration owner) => owner.ApplyCandidate(this);
    }

    internal static class DesktopConfigurationCompiler
    {
        // Registration is explicit. Future consumers must activate their section
        // AND bind all its allowed fields here; reserved names accept no data.
        private static readonly FrozenSet<string> ActiveSections = new[] { "menubar", "taskbar", "appearance", "clock" }.ToFrozenSet(StringComparer.Ordinal);
        private static readonly FrozenSet<string> ReservedSections = new[] { "aliases", "menus", "keybindings", "rules", "themes" }.ToFrozenSet(StringComparer.Ordinal);
        private static readonly FrozenSet<string> Fields = new[] { "schema", "menubar.position", "menubar.autohide", "taskbar.position", "taskbar.autohide", "taskbar.labels", "taskbar.icon_size", "taskbar.grouping", "taskbar.thumbnails" }
            .Concat(new[] { "menubar", "taskbar" }.SelectMany(section => BarLayoutCompiler.Fields.Select(field => section + "." + field)))
            .Concat(AppearanceConfiguration.Fields).ToFrozenSet(StringComparer.Ordinal);

        internal static string KnownKey(string[] parts)
        {
            if (parts.Length == 1) return parts[0] == "schema" || ActiveSections.Contains(parts[0]) ? parts[0] : "$";
            if (BarLayoutCompiler.IsLayoutTable(parts) || parts.Length == 2 && parts[0] == "bar" && new[] { "id", "replaces", "position", "autohide" }.Concat(BarLayoutCompiler.Fields).Contains(parts[1], StringComparer.Ordinal)) return "bar";
            string key = string.Join(".", parts);
            return parts.Length == 2 && ActiveSections.Contains(parts[0]) && Fields.Contains(key) ? key : "$";
        }

        internal static DesktopConfigurationCandidate Read(string root, SettingsConfiguration owner)
        {
            DesktopConfigurationFiles reader;
            try { reader = new DesktopConfigurationFiles(root); }
            catch (Exception error) when (error is ArgumentException or NotSupportedException)
            { return Failed("desktop.toml", default, "$", "configuration-root-invalid"); }
            // Materialize every approved read before deciding or publishing.
            return Compile(reader.ReadSet().Files, owner);
        }

        internal static DesktopConfigurationCandidate Compile(IReadOnlyDictionary<string, TomlReadResult> files, SettingsConfiguration owner)
        {
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(owner);
            foreach (var file in files.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (!DesktopTomlReader.FileNames.Contains(file.Key) && !AppearanceConfiguration.IsPaletteFile(file.Key)) return Failed("desktop.toml", default, "$", "file-not-approved");
                if (!file.Value.Success) return new(Diagnostic: file.Value.Diagnostic);
            }
            foreach (var file in files.OrderBy(p => p.Key, StringComparer.Ordinal))
                if (!file.Value.Missing && !AppearanceConfiguration.IsPaletteFile(file.Key) && file.Key is not ("desktop.toml" or "aliases.toml" or "menus.toml" or "keybindings.toml" or "rules.toml")) return Failed(file.Key, default, "$", "inactive-file");

            files.TryGetValue("rules.toml", out var ruleFile);
            var rules = RuleConfigurationCompiler.Compile(ruleFile, out var ruleError);
            if (ruleError != null) return new(Diagnostic: ruleError);

            files.TryGetValue("keybindings.toml", out var bindingFile);
            var bindings = BindingConfigurationCompiler.Compile(bindingFile, out var bindingParseError);
            if (bindingParseError != null) return new(Diagnostic: bindingParseError);

            files.TryGetValue("aliases.toml", out var aliasFile);
            var aliases = AliasConfigurationCompiler.Compile(aliasFile, out var aliasError);
            if (aliasError != null) return new(Diagnostic: aliasError);
            files.TryGetValue("menus.toml", out var menuFile);
            var menus = MenuConfigurationCompiler.Compile(menuFile, out var menuError);
            if (menuError != null) return new(Diagnostic: menuError);
            if (MenuConfigurationState.BindingReady && MenuConfigurationState.Validate(menus) is { } bindingError)
                return new(Diagnostic: bindingError);

            var entries = new Dictionary<string, KeyValueSyntax>(StringComparer.Ordinal);
            ConfigurationDiagnostic diagnostic = null;
            bool Section(string[] parts, SourceSpan span)
            {
                if (parts.Length == 1 && ActiveSections.Contains(parts[0])) return true;
                diagnostic = Failed("desktop.toml", span, "$", parts.Length == 1 && ReservedSections.Contains(parts[0]) ? "inactive-section" : "unknown-section").Diagnostic;
                return false;
            }
            void Bind(string[] prefix, KeyValueSyntax item)
            {
                if (diagnostic != null) return;
                var parts = prefix.Concat(DesktopTomlReader.KeyParts(item.Key)).ToArray();
                if (item.Value is InlineTableSyntax inline)
                {
                    if (!Section(parts, item.Span)) return;
                    foreach (var child in inline.Items) Bind(parts, child.KeyValue);
                    return;
                }
                string key = string.Join(".", parts);
                if (parts.Length == 1 && ActiveSections.Contains(key))
                { diagnostic = Failed("desktop.toml", item.Span, key, "wrong-type").Diagnostic; return; }
                if (!(parts.Length == 1 && parts[0] == "schema" || parts.Length == 2 && ActiveSections.Contains(parts[0])) || !Fields.Contains(key))
                { diagnostic = Failed("desktop.toml", item.Span, "$", "unknown-key").Diagnostic; return; }
                if (!entries.TryAdd(key, item))
                    diagnostic = Failed("desktop.toml", item.Key.Span, key, "duplicate-key").Diagnostic;
            }
            if (files.TryGetValue("desktop.toml", out var desktop) && !desktop.Missing)
            {
                foreach (var item in desktop.Document.KeyValues) Bind(Array.Empty<string>(), item);
                foreach (var table in desktop.Document.Tables)
                {
                    if (diagnostic != null) break;
                    var parts = DesktopTomlReader.KeyParts(table.Name);
                    if (BarLayoutCompiler.IsLayoutTable(parts)) continue;
                    if (!Section(parts, table.Span)) break;
                    if (table is TableArraySyntax)
                    { diagnostic = Failed("desktop.toml", table.Span, parts[0], "wrong-type").Diagnostic; break; }
                    foreach (var item in table.Items) Bind(parts, item);
                }
            }
            if (diagnostic != null) return new(Diagnostic: diagnostic);
            OverrideValue<T>? Value<T>(string key, Func<ValueSyntax, T?> convert) where T : struct
            {
                if (!entries.TryGetValue(key, out var item)) return null;
                var value = convert(item.Value);
                if (value.HasValue) return new(value.Value, item.Key.Span.Start.Line + 1, item.Key.Span.Start.Column + 1);
                diagnostic ??= Failed("desktop.toml", item.Value.Span, key, "invalid-value-or-type").Diagnostic;
                return null;
            }
            static bool? Boolean(ValueSyntax node) => node is BooleanValueSyntax value ? value.Value : null;
            static AppBarEdge? Edge(ValueSyntax node) => node is StringValueSyntax text ? text.Value switch { "top" => AppBarEdge.Top, "bottom" => AppBarEdge.Bottom, _ => null } : null;
            var overrides = new DesktopOverrides(
                MenuPosition: Value<AppBarEdge>("menubar.position", Edge), MenuAutoHide: Value<bool>("menubar.autohide", Boolean),
                TaskbarPosition: Value<AppBarEdge>("taskbar.position", Edge), TaskbarAutoHide: Value<bool>("taskbar.autohide", Boolean),
                Labels: Value<bool>("taskbar.labels", Boolean),
                IconSize: Value<IconSize>("taskbar.icon_size", node => node is IntegerValueSyntax number ? number.Value switch { 16 => IconSize.Small, 24 => IconSize.Medium, 32 => IconSize.Large, _ => null } : null),
                Grouping: Value<TaskGroupingMode>("taskbar.grouping", node => node is StringValueSyntax text ? text.Value switch { "category" => TaskGroupingMode.Programs, "application" => TaskGroupingMode.Application, "collapsed-application" => TaskGroupingMode.CollapsedApplication, _ => null } : null),
                Thumbnails: Value<bool>("taskbar.thumbnails", Boolean));
            if (diagnostic != null) return new(Diagnostic: diagnostic);
            var validation = owner.Validate(overrides, out var snapshot);
            if (!validation.Applied)
            {
                var span = validation.Key != null && entries.TryGetValue(validation.Key, out var item) ? item.Key.Span : default;
                return Failed("desktop.toml", span, Fields.Contains(validation.Key ?? "") ? validation.Key : "$", "settings-" + validation.Status.ToString().ToLowerInvariant());
            }
            var bars = BarLayoutCompiler.Compile(desktop?.Document, snapshot, out var barError);
            if (barError != null) return new(Diagnostic: barError);
            bars = bars with { ContentIdentity = desktop?.ContentIdentity };
            var appearance = AppearanceConfiguration.Compile(entries, files, out var appearanceError);
            if (appearanceError != null) return new(Diagnostic: appearanceError);
            return new(overrides, snapshot, Aliases: aliases, Menus: menus, Bars: bars, Bindings: bindings, Rules: rules, Appearance: appearance);
        }

        private static DesktopConfigurationCandidate Failed(string file, SourceSpan span, string key, string code) =>
            new(Diagnostic: new(file, Math.Max(1, span.Start.Line + 1), Math.Max(1, span.Start.Column + 1), key, code));
    }
}
