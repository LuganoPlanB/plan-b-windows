// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.ObjectModel;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using Tomlyn.Syntax;

namespace PlanBDesktop.Common
{
    internal static class BarLayoutCompiler
    {
        internal static readonly string[] Fields = { "left", "center", "right", "size", "monitor" };
        private static readonly string[] Common = { "position", "autohide", "left", "center", "right", "size", "monitor" };
        internal static bool IsLayoutTable(string[] path) => path.SequenceEqual(new[] { "bar" }) ||
            path.Length == 2 && path[0] is "bar" or "menubar" or "taskbar" && path[1] == "screen";

        internal static BarLayoutDocument Compile(DocumentSyntax syntax, FeatureSettings settings, out ConfigurationDiagnostic diagnostic)
        {
            ConfigurationDiagnostic error = null;
            int taskThickness = settings.Tasks.ButtonHeight + (settings.Tasks.IconSize switch { IconSize.Large => 16, IconSize.Medium => 8, _ => 0 });
            void Fail(SourceSpan span, string key, string code) => error ??= new("desktop.toml", Math.Max(1, span.Start.Line + 1), Math.Max(1, span.Start.Column + 1), key, code);
            var builtin = new Dictionary<string, Dictionary<string, KeyValueSyntax>>(StringComparer.Ordinal)
            { ["menubar"] = new(), ["taskbar"] = new() };
            var custom = new List<Dictionary<string, KeyValueSyntax>>();
            var names = new Dictionary<Dictionary<string, KeyValueSyntax>, string>
            { [builtin["menubar"]] = "menubar", [builtin["taskbar"]] = "taskbar" };
            var spans = new Dictionary<Dictionary<string, KeyValueSyntax>, SourceSpan>();
            BarLayoutOrigin Origin(Dictionary<string, KeyValueSyntax> table, string key)
            {
                var span = table.TryGetValue(key, out var item) ? item.Key.Span : spans.GetValueOrDefault(table);
                return new(names[table] + (key == "$" ? "" : "." + key), Math.Max(1, span.Start.Line + 1), Math.Max(1, span.Start.Column + 1));
            }
            void Report(Dictionary<string, KeyValueSyntax> table, string key, string code)
            { var source = Origin(table, key); error ??= new("desktop.toml", source.Line, source.Column, source.Key, code); }
            IReadOnlyDictionary<string, BarLayoutOrigin> Sources(Dictionary<string, KeyValueSyntax> table) =>
                new ReadOnlyDictionary<string, BarLayoutOrigin>(table.Keys.Append("$").Distinct().ToDictionary(key => key, key => Origin(table, key)));
            var screens = new Dictionary<Dictionary<string, KeyValueSyntax>, List<Dictionary<string, KeyValueSyntax>>>();
            bool explicitLayout = false;
            Dictionary<string, KeyValueSyntax> current = null;
            void Add(Dictionary<string, KeyValueSyntax> target, KeyValueSyntax item, string key, bool screen = false)
            {
                if (!Common.Contains(key, StringComparer.Ordinal) && !(custom.Contains(target) && key is "id" or "replaces"))
                { Fail(item.Key.Span, "$", "unknown-key"); return; }
                if (!target.TryAdd(key, item)) Fail(item.Key.Span, "bar." + key, "duplicate-key");
                if (Fields.Contains(key, StringComparer.Ordinal) || screen) explicitLayout = true;
            }
            void Root(KeyValueSyntax item)
            {
                var parts = DesktopTomlReader.KeyParts(item.Key);
                if (parts.Length == 1 && builtin.TryGetValue(parts[0], out var table) && item.Value is InlineTableSyntax inline)
                { foreach (var child in inline.Items.Where(i => Common.Contains(string.Join(".", DesktopTomlReader.KeyParts(i.KeyValue.Key)), StringComparer.Ordinal))) Add(table, child.KeyValue, string.Join(".", DesktopTomlReader.KeyParts(child.KeyValue.Key))); }
                else if (parts.Length == 2 && builtin.TryGetValue(parts[0], out table) && Common.Contains(parts[1], StringComparer.Ordinal)) Add(table, item, parts[1]);
            }
            if (syntax != null)
            {
                foreach (var item in syntax.KeyValues) Root(item);
                foreach (var table in syntax.Tables)
                {
                    var path = DesktopTomlReader.KeyParts(table.Name);
                    if (path.Length == 1 && builtin.TryGetValue(path[0], out var target))
                    { foreach (var item in table.Items.Where(i => Common.Contains(string.Join(".", DesktopTomlReader.KeyParts(i.Key)), StringComparer.Ordinal))) Add(target, item, string.Join(".", DesktopTomlReader.KeyParts(item.Key))); }
                    else if (path.SequenceEqual(new[] { "bar" }))
                    {
                        if (table is not TableArraySyntax) { Fail(table.Span, "bar", "wrong-type"); continue; }
                        explicitLayout = true; current = new(); custom.Add(current); names[current] = "bar"; spans[current] = table.Span;
                        foreach (var item in table.Items) Add(current, item, string.Join(".", DesktopTomlReader.KeyParts(item.Key)));
                    }
                    else if (IsLayoutTable(path))
                    {
                        target = path[0] == "bar" ? current : builtin[path[0]];
                        if (table is not TableArraySyntax || target == null) { Fail(table.Span, "bar.screen", "wrong-type"); continue; }
                        if (!screens.TryGetValue(target, out var list)) screens[target] = list = new();
                        var entry = new Dictionary<string, KeyValueSyntax>(); list.Add(entry); names[entry] = path[0] + ".screen"; spans[entry] = table.Span;
                        foreach (var item in table.Items) Add(entry, item, string.Join(".", DesktopTomlReader.KeyParts(item.Key)), true);
                    }
                }
            }
            string Text(Dictionary<string, KeyValueSyntax> table, string key, string fallback)
            {
                if (!table.TryGetValue(key, out var item)) return fallback;
                if (item.Value is StringValueSyntax text && !string.IsNullOrEmpty(text.Value) && text.Value.Length <= 80 && !text.Value.Any(char.IsControl)) return text.Value;
                Report(table, key, "invalid-value-or-type"); return fallback;
            }
            T Value<T>(Dictionary<string, KeyValueSyntax> table, string key, T fallback, Func<ValueSyntax, T?> read) where T : struct
            {
                if (!table.TryGetValue(key, out var item)) return fallback;
                var value = read(item.Value);
                if (value.HasValue) return value.Value;
                Report(table, key, "invalid-value-or-type"); return fallback;
            }
            static AppBarEdge? Edge(ValueSyntax node) => node is StringValueSyntax text ? text.Value switch { "top" => AppBarEdge.Top, "bottom" => AppBarEdge.Bottom, "left" => AppBarEdge.Left, "right" => AppBarEdge.Right, _ => null } : null;
            static int? Size(ValueSyntax node) => node is IntegerValueSyntax number && number.Value is >= 23 and <= 128 ? (int)number.Value : null;
            static bool? Hide(ValueSyntax node) => node is BooleanValueSyntax flag ? flag.Value : null;
            IReadOnlyList<string> Array(Dictionary<string, KeyValueSyntax> table, string key, IEnumerable<string> fallback, bool widgets = true)
            {
                if (!table.TryGetValue(key, out var item)) return fallback == null ? null : BarLayoutPolicy.Freeze(fallback);
                if (item.Value is not ArraySyntax array) { Report(table, key, "invalid-value-or-type"); return System.Array.Empty<string>(); }
                var values = new List<string>();
                foreach (var child in array.Items)
                {
                    if (child.Value is not StringValueSyntax text || !(widgets ? BarLayoutPolicy.WidgetIds.Contains(text.Value, StringComparer.Ordinal) : text.Value is "menubar" or "taskbar"))
                    { Report(table, key, "unknown-widget-or-replacement"); continue; }
                    if (values.Contains(text.Value, StringComparer.Ordinal)) Report(table, key, "duplicate-widget-or-replacement");
                    values.Add(text.Value);
                }
                return BarLayoutPolicy.Freeze(values);
            }
            BarDefinition Build(string id, Dictionary<string, KeyValueSyntax> table, AppBarEdge edge, int size, bool hide, string monitor,
                string[] left, string[] center, string[] right, bool reserve = true)
            {
                var changes = new List<BarScreenOverride>();
                if (screens.TryGetValue(table, out var list))
                    foreach (var entry in list)
                    {
                        string screen = Text(entry, "monitor", null);
                        if (screen == null || screen is "all" or "primary" || changes.Any(c => c.Monitor == screen)) Report(entry, "monitor", "invalid-screen-override");
                        changes.Add(new(screen, entry.ContainsKey("position") ? Value(entry, "position", edge, Edge) : null,
                            entry.ContainsKey("size") ? Value(entry, "size", size, Size) : null,
                            entry.ContainsKey("autohide") ? Value(entry, "autohide", hide, Hide) : null,
                            Array(entry, "left", null), Array(entry, "center", null), Array(entry, "right", null), Sources(entry)));
                    }
                var definition = new BarDefinition(id, Value(table, "position", edge, Edge), Value(table, "size", size, Size), Value(table, "autohide", hide, Hide),
                    Text(table, "monitor", monitor), Array(table, "left", left), Array(table, "center", center), Array(table, "right", right), BarLayoutPolicy.Freeze(changes), reserve, Sources(table), taskThickness);
                void ValidateWidgets(IReadOnlyList<string> start, IReadOnlyList<string> middle, IReadOnlyList<string> end, BarScreenOverride change = null)
                {
                    var actualEdge=change?.Position ?? definition.Position;
                    if(BarGeometry.IsVertical(actualEdge))
                    {
                        if(id is "menubar" or "taskbar") error ??= BarLayoutPolicy.Error(definition,change,"position","unsupported-original-orientation");
                        if(change?.AutoHide ?? definition.AutoHide) error ??= BarLayoutPolicy.Error(definition,change,"autohide","unsupported-vertical-autohide");
                        if((change?.Size ?? definition.Size)<Math.Max(32,taskThickness)) error ??= BarLayoutPolicy.Error(definition,change,"size","widget-minimum-size");
                    }
                    var seen = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var region in new[] { ("left", start), ("center", middle), ("right", end) })
                        foreach (var widget in region.Item2)
                        {
                            if(BarGeometry.IsVertical(actualEdge) && !BarGeometry.LauncherWidget(widget))
                                error ??= BarLayoutPolicy.Error(definition,change,region.Item1,"unsupported-vertical-widget");
                            if (!seen.TryAdd(widget, region.Item1)) error ??= BarLayoutPolicy.Conflict("duplicate-widget", (definition, change, region.Item1), (definition, change, seen[widget]));
                            if (id == "menubar" && widget is "windows" or "task-list" or "quicklaunch" ||
                                id == "taskbar" && widget is "plan-b" or "programs" or "places" or "stacks" or "menu" or "tray" or "clock" or "volume" or "search" or "action-center" or "compatibility")
                                error ??= BarLayoutPolicy.Error(definition, change, region.Item1, "unsupported-widget-host");
                        }
                    if (seen.Count == 0) error ??= BarLayoutPolicy.Error(definition, change, "left", "empty-bar");
                    if (seen.Keys.Any(w => w is "windows" or "quicklaunch") && (change?.Size ?? definition.Size) < taskThickness)
                        error ??= BarLayoutPolicy.Error(definition, change, "size", "widget-minimum-size");
                }
                ValidateWidgets(definition.Left, definition.Center, definition.Right);
                foreach (var change in changes) ValidateWidgets(change.Left ?? definition.Left, change.Center ?? definition.Center, change.Right ?? definition.Right, change);
                return definition;
            }
            var bars = new List<BarDefinition>();
            var replaced = new HashSet<string>(StringComparer.Ordinal);
            foreach (var table in custom)
            {
                string id = Text(table, "id", null);
                if (!BarLayoutPolicy.ValidId(id) || id is "menubar" or "taskbar" || bars.Any(b => b.Id == id)) Report(table, "id", "invalid-or-duplicate-bar-id");
                foreach (var replace in Array(table, "replaces", System.Array.Empty<string>(), false))
                    if (!replaced.Add(replace)) Fail(table["replaces"].Span, "bar.replaces", "duplicate-replacement");
                bars.Add(Build(id, table, AppBarEdge.Top, Math.Max(32, taskThickness), false, "primary", System.Array.Empty<string>(), System.Array.Empty<string>(), System.Array.Empty<string>()));
            }
            var mode = settings.Bars;
            var menu = Build("menubar", builtin["menubar"], mode.MenuEdge, 23, mode.MenuAutoHide, mode.MenuMultiMonitor ? "all" : "primary",
                new[] { "plan-b", "programs", "places" }, new[] { "stacks" }, new[] { "tray", "volume", "action-center", "clock", "search", "compatibility" });
            var tasks = Build("taskbar", builtin["taskbar"], mode.TaskbarEdge, taskThickness,
                mode.TaskbarMode.Known == TaskbarDisplayMode.AutoHide, mode.TaskbarMultiMonitor ? "all" : "primary", new[] { "quicklaunch" }, new[] { "windows" }, new[] { "task-list" }, mode.TaskbarMode.Known != TaskbarDisplayMode.Unreserved);
            if (mode.MenuEnabled && !replaced.Contains("menubar")) bars.Insert(0, menu);
            if (mode.TaskbarEnabled && !replaced.Contains("taskbar")) bars.Add(tasks);
            if (bars.Count > 16)
            {
                int originals = bars.Count(b => b.Id is "menubar" or "taskbar");
                var excess = bars.Where(b => b.Id is not ("menubar" or "taskbar")).Skip(16 - originals).First();
                error ??= BarLayoutPolicy.Error(excess, null, "$", "bar-count-limit");
            }
            var result = new BarLayoutDocument(BarLayoutPolicy.Freeze(bars), explicitLayout, BarLayoutPolicy.Freeze(new[] { menu, tasks }), BarLayoutPolicy.Freeze(replaced));
            if (error == null && explicitLayout)
            {
                // Validate unconditional collisions/access before topology is
                // available. Actual dimensions/overrides are checked by Plan.
                if (settings.Bars.TaskbarEnabled && !bars.Any(b => BarLayoutPolicy.Widgets(b).Any(w => w is "windows" or "task-list") || b.Screens.Any(s => (s.Left ?? b.Left).Concat(s.Center ?? b.Center).Concat(s.Right ?? b.Right).Any(w => w is "windows" or "task-list"))))
                    error = BarLayoutPolicy.Error(bars.LastOrDefault() ?? tasks, null, "center", "no-task-access");
                foreach (var bar in bars)
                    foreach (var earlier in bars.TakeWhile(b => !ReferenceEquals(b, bar)))
                    {
                        if (bar.Screens.Count > 0 || earlier.Screens.Count > 0 || !(bar.Monitor == earlier.Monitor || bar.Monitor == "all" || earlier.Monitor == "all")) continue;
                        string duplicate = BarLayoutPolicy.Widgets(bar).Intersect(BarLayoutPolicy.Widgets(earlier), StringComparer.Ordinal).FirstOrDefault();
                        if (duplicate != null) error ??= BarLayoutPolicy.Conflict("duplicate-widget-on-screen",
                            (bar, null, bar.Left.Contains(duplicate) ? "left" : bar.Center.Contains(duplicate) ? "center" : "right"),
                            (earlier, null, earlier.Left.Contains(duplicate) ? "left" : earlier.Center.Contains(duplicate) ? "center" : "right"));
                        if(BarGeometry.IsVertical(bar.Position)!=BarGeometry.IsVertical(earlier.Position) && (bar.AutoHide || earlier.AutoHide))
                            error ??= BarLayoutPolicy.Conflict("autohide-cross-axis-conflict",(bar,null,"autohide"),(earlier,null,"autohide"),(bar,null,"position"),(earlier,null,"position"));
                        if (bar.Position == earlier.Position && (bar.AutoHide || earlier.AutoHide)) error ??= BarLayoutPolicy.Conflict("autohide-edge-conflict",
                            (bar, null, "autohide"), (bar, null, "position"), (earlier, null, "autohide"), (earlier, null, "position"));
                    }
            }
            diagnostic = error;
            return error == null ? result : null;
        }
    }
}
