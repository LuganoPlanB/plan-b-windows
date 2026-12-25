// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Common
{
    internal sealed record RegionMeasure(string Token, int Region, double Width, bool Flexible = false);
    internal sealed record RegionAllocation(string Token, double Left, double Width, bool Overflow);
    internal static class HorizontalRegionLayout
    {
        // All arithmetic uses logical pixels. Overflow retains the original
        // control/action identity; it never creates proxy commands or labels.
        internal static IReadOnlyList<RegionAllocation> Allocate(IReadOnlyList<RegionMeasure> items, double width)
        {
            ArgumentNullException.ThrowIfNull(items);
            if (!double.IsFinite(width) || width < 0 || items.Any(i => i.Region is < 0 or > 2 || !double.IsFinite(i.Width) || i.Width < 0) ||
                items.Select(i => i.Token).Distinct(StringComparer.Ordinal).Count() != items.Count) throw new ArgumentException("Invalid region geometry.");
            var hidden = new HashSet<string>(StringComparer.Ordinal);
            double Minimum(RegionMeasure item) => item.Flexible ? Math.Min(32, item.Width) : item.Width;
            double required = items.Sum(Minimum);
            double available = width;
            if (required > width)
            {
                available = Math.Max(0, width - 28);
                // Keep start affordances first. Every removed widget remains
                // keyboard reachable from the single overflow toggle.
                foreach (var item in items.Reverse())
                {
                    if (required <= available) break;
                    hidden.Add(item.Token); required -= Minimum(item);
                }
            }
            var visible = items.Where(i => !hidden.Contains(i.Token)).ToArray();
            int flexible = visible.Count(i => i.Flexible);
            double extra = flexible == 0 ? 0 : Math.Max(0, available - required) / flexible;
            double Size(RegionMeasure item) => Minimum(item) + (item.Flexible ? extra : 0);
            double start = visible.Where(i => i.Region == 0).Sum(Size);
            double end = visible.Where(i => i.Region == 2).Sum(Size);
            double center = visible.Where(i => i.Region == 1).Sum(Size);
            var cursors = new[] { 0d, start + Math.Max(0, (available - start - end - center) / 2), Math.Max(start + center, available - end) };
            var result = new List<RegionAllocation>();
            foreach (var item in items)
            {
                if (hidden.Contains(item.Token)) { result.Add(new(item.Token, 0, 0, true)); continue; }
                double size = Size(item), left = cursors[item.Region]; cursors[item.Region] += size;
                result.Add(new(item.Token, left, size, false));
            }
            return Array.AsReadOnly(result.ToArray());
        }
    }
}
