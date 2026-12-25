// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using ManagedShell.AppBar;

namespace PlanBDesktop.Common
{
    // Declarative values use device independent pixels. No HWND, dispatcher,
    // monitor discovery, native reservation or live widget is owned here.
    internal sealed record BarLayoutOrigin(string Key, int Line, int Column);
    internal sealed record BarScreenOverride(string Monitor, AppBarEdge? Position, int? Size, bool? AutoHide,
        IReadOnlyList<string> Left, IReadOnlyList<string> Center, IReadOnlyList<string> Right, IReadOnlyDictionary<string, BarLayoutOrigin> Sources);
    internal sealed record BarDefinition(string Id, AppBarEdge Position, int Size, bool AutoHide, string Monitor,
        IReadOnlyList<string> Left, IReadOnlyList<string> Center, IReadOnlyList<string> Right,
        IReadOnlyList<BarScreenOverride> Screens, bool Reserve, IReadOnlyDictionary<string, BarLayoutOrigin> Sources, int TaskThickness = 0);
    internal sealed record BarLayoutDocument(IReadOnlyList<BarDefinition> Bars, bool Explicit,
        IReadOnlyList<BarDefinition> Originals = null, IReadOnlyList<string> Replaced = null, string ContentIdentity = null);
    internal sealed record BarScreen(string Id, bool Primary, double Width, double Height);
    internal sealed record BarPlacementPlan(string Id, string Monitor, AppBarEdge Position, int Size,
        double Offset, bool AutoHide, bool Reserve, IReadOnlyList<string> Start, IReadOnlyList<string> Center,
        IReadOnlyList<string> End, bool Overflow, bool FlexibleStacks);
    internal sealed record BarLayoutPlan(IReadOnlyList<BarPlacementPlan> Bars, ConfigurationDiagnostic Diagnostic = null)
    {
        internal bool Success => Diagnostic == null;
    }

    internal static class BarLayoutPolicy
    {
        internal static readonly string[] WidgetIds = { "plan-b", "programs", "places", "menu", "stacks", "tray", "volume", "action-center", "clock", "search", "compatibility", "quicklaunch", "windows", "task-list" };
        internal static bool ValidId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 80 &&
            id[0] is >= 'a' and <= 'z' && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
        internal static IReadOnlyList<T> Freeze<T>(IEnumerable<T> values) => Array.AsReadOnly(values.ToArray());
        internal static IEnumerable<string> Widgets(BarDefinition bar) => bar.Left.Concat(bar.Center).Concat(bar.Right);
        internal static BarLayoutDocument Project(BarLayoutDocument document, FeatureSettings settings)
        {
            if (document == null) return null;
            int thickness = settings.Tasks.ButtonHeight + (settings.Tasks.IconSize switch
            { ManagedShell.Common.Enums.IconSize.Medium => 8, ManagedShell.Common.Enums.IconSize.Large => 16, _ => 0 });
            var bars = document.Bars.Where(b => b.Id is not ("menubar" or "taskbar"))
                .Select(bar => bar with { Size = bar.Sources.ContainsKey("size") ? bar.Size : Math.Max(32, thickness), TaskThickness = thickness }).ToList();
            foreach (var original in document.Originals ?? document.Bars.Where(b => b.Id is "menubar" or "taskbar").ToArray())
            {
                bool menu = original.Id == "menubar";
                if ((menu ? !settings.Bars.MenuEnabled : !settings.Bars.TaskbarEnabled) || document.Replaced?.Contains(original.Id) == true) continue;
                var projected = original with
                {
                    Position = original.Sources.ContainsKey("position") ? original.Position : menu ? settings.Bars.MenuEdge : settings.Bars.TaskbarEdge,
                    Size = original.Sources.ContainsKey("size") ? original.Size : menu ? 23 : thickness,
                    AutoHide = original.Sources.ContainsKey("autohide") ? original.AutoHide : menu ? settings.Bars.MenuAutoHide : settings.Bars.TaskbarMode.Known == TaskbarDisplayMode.AutoHide,
                    Monitor = original.Sources.ContainsKey("monitor") ? original.Monitor : (menu ? settings.Bars.MenuMultiMonitor : settings.Bars.TaskbarMultiMonitor) ? "all" : "primary",
                    Reserve = menu || settings.Bars.TaskbarMode.Known != TaskbarDisplayMode.Unreserved,
                    TaskThickness = thickness
                };
                if (menu) bars.Insert(0, projected); else bars.Add(projected);
            }
            return document with { Bars = Freeze(bars) };
        }
        internal static ConfigurationDiagnostic Error(BarDefinition bar, BarScreenOverride change, string field, string code)
        {
            var sources = change?.Sources.ContainsKey(field) == true ? change.Sources : bar.Sources;
            var source = sources.TryGetValue(field, out var found) ? found : sources["$"];
            return new("desktop.toml", source.Line, source.Column, source.Key, code);
        }
        internal static ConfigurationDiagnostic Conflict(string code, params (BarDefinition Bar, BarScreenOverride Change, string Field)[] choices)
        {
            foreach (var choice in choices)
                if (choice.Change?.Sources.ContainsKey(choice.Field) == true || choice.Bar.Sources.ContainsKey(choice.Field))
                    return Error(choice.Bar, choice.Change, choice.Field, code);
            var fallback = choices.FirstOrDefault(c => c.Bar.Sources["$"].Line > 1);
            if (fallback.Bar == null) fallback = choices[0];
            return Error(fallback.Bar, fallback.Change, fallback.Field, code);
        }

        internal static BarLayoutPlan Plan(BarLayoutDocument document, IReadOnlyList<BarScreen> screens, bool rtl = false, bool explorerTaskAccess = false)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(screens);
            BarLayoutPlan Fail(string code, BarDefinition bar = null, BarScreenOverride change = null, string field = "$") => new(Array.Empty<BarPlacementPlan>(),
                bar == null ? new("desktop.toml", 1, 1, "bar", code) : Error(bar, change, field, code));
            if (screens.Count == 0 || screens.Count > 32 || screens.Count(s => s.Primary) != 1 ||
                screens.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != screens.Count ||
                screens.Any(s => string.IsNullOrEmpty(s.Id) || !double.IsFinite(s.Width) || !double.IsFinite(s.Height) || s.Width < 48 || s.Height < 48))
                return Fail("invalid-screen-topology");
            var primary = screens.Single(s => s.Primary);
            var result = new List<BarPlacementPlan>();
            var origins = new Dictionary<(string, string), (BarDefinition Bar, BarScreenOverride Change)>();
            foreach (var bar in document.Bars)
            {
                var targets = bar.Monitor == "all" ? screens : new[] { bar.Monitor == "primary" ? primary : screens.FirstOrDefault(s => s.Id == bar.Monitor) ?? primary };
                foreach (var screen in targets)
                {
                    var change = bar.Screens.FirstOrDefault(s => s.Monitor == screen.Id);
                    var left = change?.Left ?? bar.Left;
                    var center = change?.Center ?? bar.Center;
                    var right = change?.Right ?? bar.Right;
                    var widgets = left.Concat(center).Concat(right).ToArray();
                    var edge = change?.Position ?? bar.Position;
                    if (edge is not (AppBarEdge.Top or AppBarEdge.Bottom or AppBarEdge.Left or AppBarEdge.Right)) return Fail("invalid-value-or-type", bar, change, "position");
                    int size = change?.Size ?? bar.Size;
                    if (size is < 23 or > 128) return Fail("impossible-bar-size", bar, change, "size");
                    bool hide = change?.AutoHide ?? bar.AutoHide;
                    bool vertical=BarGeometry.IsVertical(edge);
                    if(vertical)
                    {
                        if(bar.Id is "menubar" or "taskbar") return Fail("unsupported-original-orientation",bar,change,"position");
                        if(hide) return Fail("unsupported-vertical-autohide",bar,change,"autohide");
                        if(size<Math.Max(32,bar.TaskThickness)) return Fail("widget-minimum-size",bar,change,"size");
                        string unsupported=widgets.FirstOrDefault(widget=>!BarGeometry.LauncherWidget(widget));
                        if(unsupported!=null) return Fail("unsupported-vertical-widget",bar,change,left.Contains(unsupported)?"left":center.Contains(unsupported)?"center":"right");
                    }
                    var crossing=result.FirstOrDefault(p=>p.Monitor==screen.Id && BarGeometry.IsVertical(p.Position)!=vertical && (hide || p.AutoHide));
                    if(crossing!=null)
                    {
                        var earlier=origins[(crossing.Id,screen.Id)];
                        return new(Array.Empty<BarPlacementPlan>(),Conflict("autohide-cross-axis-conflict",(bar,change,"autohide"),(earlier.Bar,earlier.Change,"autohide"),(bar,change,"position"),(earlier.Bar,earlier.Change,"position")));
                    }
                    if (widgets.Any(w => w is "windows" or "quicklaunch") && size < bar.TaskThickness)
                        return Fail("widget-minimum-size", bar, change, "size");
                    var sameEdge = result.Where(p => p.Monitor == screen.Id && p.Position == edge).ToArray();
                    // Auto-hide owns the physical edge; it cannot reveal through
                    // another reserved bar. Never silently relocate a request.
                    if (sameEdge.Length > 0 && (hide || sameEdge.Any(p => p.AutoHide)))
                    {
                        var earlier = origins[(sameEdge.First(p => hide || p.AutoHide).Id, screen.Id)];
                        return new(Array.Empty<BarPlacementPlan>(), Conflict("autohide-edge-conflict", (bar, change, "autohide"),
                            (bar, change, "position"), (earlier.Bar, earlier.Change, "autohide"), (earlier.Bar, earlier.Change, "position")));
                    }
                    string duplicate = result.Where(p => p.Monitor == screen.Id).SelectMany(p => p.Start.Concat(p.Center).Concat(p.End)).Intersect(widgets, StringComparer.Ordinal).FirstOrDefault();
                    if (duplicate != null)
                    {
                        var placement = result.First(p => p.Monitor == screen.Id && p.Start.Concat(p.Center).Concat(p.End).Contains(duplicate));
                        var earlier = origins[(placement.Id, screen.Id)];
                        string previousField = (earlier.Change?.Left ?? earlier.Bar.Left).Contains(duplicate) ? "left" : (earlier.Change?.Center ?? earlier.Bar.Center).Contains(duplicate) ? "center" : "right";
                        return new(Array.Empty<BarPlacementPlan>(), Conflict("duplicate-widget-on-screen",
                            (bar, change, left.Contains(duplicate) ? "left" : center.Contains(duplicate) ? "center" : "right"), (earlier.Bar, earlier.Change, previousField)));
                    }
                    double offset = sameEdge.Sum(p => p.Size);
                    double occupied = result.Where(p => p.Monitor == screen.Id && BarGeometry.IsVertical(p.Position)==vertical).Sum(p => p.Size);
                    double cross=vertical?screen.Width:screen.Height,along=vertical?screen.Height:screen.Width;
                    if (occupied + size > cross - (vertical?32:24)) return Fail("no-usable-work-area", bar, change, "size");
                    // At least the task-access/overflow affordance must fit.
                    if (size > cross / 2) return Fail("impossible-bar-size", bar, change, "size");
                    result.Add(new(bar.Id, screen.Id, edge, size, offset, hide, bar.Reserve && !hide,
                        Freeze(rtl && !vertical ? right.Reverse() : left), Freeze(rtl && !vertical ? center.Reverse() : center), Freeze(rtl && !vertical ? left.Reverse() : right),
                        widgets.Length * 32 > along, widgets.Contains("stacks", StringComparer.Ordinal)));
                    origins.Add((bar.Id, screen.Id), (bar, change));
                }
            }
            if (document.Explicit && !explorerTaskAccess && !result.Any(p => p.Monitor == primary.Id && p.Start.Concat(p.Center).Concat(p.End).Any(w => w is "windows" or "task-list")))
            {
                var targetedAway = document.Bars.Where(bar => bar.Monitor is not ("all" or "primary") &&
                    screens.Any(screen => screen.Id == bar.Monitor && !screen.Primary) && Widgets(bar).Any(w => w is "windows" or "task-list"))
                    .Select(bar => (bar, (BarScreenOverride)null, "monitor")).ToArray();
                if (targetedAway.Length > 0) return new(Array.Empty<BarPlacementPlan>(), Conflict("no-task-access", targetedAway));
                var choices = result.Where(p => p.Monitor == primary.Id).Select(p => origins[(p.Id, primary.Id)])
                    .SelectMany(origin => new[] { (origin.Bar, origin.Change, "center"), (origin.Bar, origin.Change, "right"), (origin.Bar, origin.Change, "left") }).ToArray();
                return choices.Length == 0 ? Fail("no-task-access") : new(Array.Empty<BarPlacementPlan>(), Conflict("no-task-access", choices));
            }
            return new(Freeze(result));
        }
    }
}
