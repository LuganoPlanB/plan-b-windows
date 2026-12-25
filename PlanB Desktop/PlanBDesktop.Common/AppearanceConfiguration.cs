// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Tomlyn.Syntax;

namespace PlanBDesktop.Common
{
    // Optional tokens overlay the compiled theme; absence never invents defaults.
    internal sealed record AppearanceDocument(string Palette = null, uint? Background = null, uint? Foreground = null,
        uint? Accent = null, string Font = null, double? FontSize = null, double? Opacity = null,
        double? Spacing = null, string ClockFormat = null, string ClockDate = null)
    {
        internal static readonly AppearanceDocument Default = new();

        // Build completely before publication. No URI conversion, XAML loader or
        // resource lookup is involved. High contrast always uses system colors.
        internal ResourceDictionary CreateResources(bool highContrast)
        {
            var result = new ResourceDictionary();
            void Colors(uint? color, Brush system, params string[] keys)
            {
                if (!highContrast && color == null) return;
                Brush brush = system;
                if (!highContrast)
                {
                    uint value = color.Value;
                    var solid = new SolidColorBrush(Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value));
                    solid.Freeze(); brush = solid;
                }
                foreach (string key in keys) result.Add(key, brush);
            }
            Colors(Background, SystemColors.WindowBrush, "MenuBarBackground", "MenuBackgroundGradient", "TaskbarTopBackground", "TaskbarBottomBackground");
            Colors(Foreground, SystemColors.WindowTextBrush, "MenuHeaderForeground", "MenuItemForeground", "TaskbarItemForeground");
            // Legacy highlighted templates share their normal foreground key.
            // Use the system window pair there rather than mixing WindowText
            // with Highlight, whose foreground is independently configurable.
            Colors(Accent, SystemColors.WindowBrush, "MenuItemHoverGradient", "MenuHeaderPressedGradient", "TaskbarItemActiveBackground");
            if (Font != null)
            {
                var family = new FontFamily(Font);
                result.Add("GlobalFontFamily", family);
                result.Add("DialogFontFamily", family);
                result.Add("DesktopFontFamily", family);
                result.Add("MenuBarFontFamily", family);
            }
            if (FontSize is { } size) { result.Add("MediumFontSize", size); result.Add("SmallFontSize", size * 10 / 12); result.Add("LargeFontSize", size * 14 / 12); }
            if (Opacity != null || highContrast) result.Add("AppearanceOpacity", highContrast ? 1d : Opacity.Value);
            if (Spacing is { } spacing) result.Add("AppearanceSpacing", new Thickness(spacing, 0, spacing, 0));
            return result;
        }
    }

    internal static class AppearanceConfiguration
    {
        internal static double MenuHeaderHeight(double largeFontSize, bool metricsActive) => metricsActive ? Math.Max(22, Math.Ceiling(largeFontSize * 1.5 + 6)) : 22;

        internal static double MinimumBarHeight(double baseline, double fontSize, bool metricsActive = true) => metricsActive ? Math.Max(baseline, MenuHeaderHeight(fontSize * 14 / 12, true) + 1) : baseline;
        internal static readonly string[] Fields = { "appearance.palette", "appearance.background", "appearance.foreground", "appearance.accent", "appearance.font", "appearance.font_size", "appearance.opacity", "appearance.spacing", "clock.format", "clock.date" };
        internal static bool IsPaletteName(string name) => name is { Length: > 0 and <= 48 } &&
            name.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_') &&
            !new[] { "CON", "PRN", "AUX", "NUL" }.Concat(Enumerable.Range(1, 9).SelectMany(n => new[] { "COM" + n, "LPT" + n })).Contains(name, StringComparer.OrdinalIgnoreCase);
        internal static bool IsPaletteFile(string file) => file != null && file.StartsWith("themes/", StringComparison.Ordinal) &&
            file.EndsWith(".toml", StringComparison.Ordinal) && IsPaletteName(file.Substring(7, file.Length - 12));

        internal static string SelectedPalette(DocumentSyntax document)
        {
            if (document == null) return null;
            string found = null;
            void Find(string[] prefix, KeyValueSyntax item)
            {
                var parts = prefix.Concat(DesktopTomlReader.KeyParts(item.Key)).ToArray();
                if (item.Value is InlineTableSyntax inline) { foreach (var child in inline.Items) Find(parts, child.KeyValue); }
                else if (parts.SequenceEqual(new[] { "appearance", "palette" }) && item.Value is StringValueSyntax text && IsPaletteName(text.Value)) found = text.Value;
            }
            foreach (var item in document.KeyValues) Find(Array.Empty<string>(), item);
            foreach (var table in document.Tables) foreach (var item in table.Items) Find(DesktopTomlReader.KeyParts(table.Name), item);
            return found;
        }

        internal static AppearanceDocument Compile(IReadOnlyDictionary<string, KeyValueSyntax> desktop,
            IReadOnlyDictionary<string, TomlReadResult> files, out ConfigurationDiagnostic diagnostic, Func<string, bool> fontAvailable = null)
        {
            diagnostic = null;
            var entries = desktop.Where(p => Fields.Contains(p.Key, StringComparer.Ordinal)).ToDictionary(p => p.Key, p => (File: "desktop.toml", Item: p.Value), StringComparer.Ordinal);
            ConfigurationDiagnostic Error(string file, KeyValueSyntax item, string key, string code) => new(file, item?.Span.Start.Line + 1 ?? 1, item?.Span.Start.Column + 1 ?? 1, key, code);
            string palette = null;
            if (entries.TryGetValue("appearance.palette", out var selection))
            {
                if (selection.Item.Value is not StringValueSyntax text || !IsPaletteName(text.Value))
                { diagnostic = Error(selection.File, selection.Item, "appearance.palette", "invalid-palette-name"); return null; }
                palette = text.Value;
                string path = "themes/" + palette + ".toml";
                if (!files.TryGetValue(path, out var file) || file.Missing)
                { diagnostic = Error(selection.File, selection.Item, "appearance.palette", "palette-missing"); return null; }
                if (!file.Success) { diagnostic = file.Diagnostic; return null; }
                var paletteEntries = new Dictionary<string, KeyValueSyntax>(StringComparer.Ordinal);
                ConfigurationDiagnostic failure = null;
                void Bind(string[] prefix, KeyValueSyntax item)
                {
                    if (failure != null) return;
                    var parts = prefix.Concat(DesktopTomlReader.KeyParts(item.Key)).ToArray();
                    if (item.Value is InlineTableSyntax inline && parts.SequenceEqual(new[] { "appearance" }))
                    { foreach (var child in inline.Items) Bind(parts, child.KeyValue); return; }
                    string key = string.Join(".", parts);
                    if (parts.SequenceEqual(new[] { "schema" })) return;
                    if (parts.Length != 2 || parts[0] != "appearance" || !Fields.Contains(key, StringComparer.Ordinal) || key == "appearance.palette")
                    { failure = Error(path, item, "$", "unknown-palette-key"); return; }
                    if (!paletteEntries.TryAdd(key, item)) failure = Error(path, item, key, "duplicate-key");
                }
                foreach (var item in file.Document.KeyValues) Bind(Array.Empty<string>(), item);
                foreach (var table in file.Document.Tables)
                {
                    if (table is TableArraySyntax || !DesktopTomlReader.KeyParts(table.Name).SequenceEqual(new[] { "appearance" }))
                    { failure = new(path, table.Span.Start.Line + 1, table.Span.Start.Column + 1, "$", "unknown-palette-section"); break; }
                    foreach (var item in table.Items) Bind(new[] { "appearance" }, item);
                }
                if (failure != null) { diagnostic = failure; return null; }
                // Validate palette values even when a desktop override shadows them.
                if (Read(paletteEntries.ToDictionary(p => p.Key, p => (path, p.Value)), null, fontAvailable, out failure) == null)
                { diagnostic = failure; return null; }
                foreach (var item in paletteEntries) entries.TryAdd(item.Key, (path, item.Value));
            }
            return Read(entries, palette, fontAvailable, out diagnostic);
        }

        private static AppearanceDocument Read(Dictionary<string, (string File, KeyValueSyntax Item)> entries,
            string palette, Func<string, bool> fontAvailable, out ConfigurationDiagnostic diagnostic)
        {
            var value = new AppearanceDocument(Palette: palette);
            foreach (var entry in entries)
            {
                string key = entry.Key;
                var node = entry.Value.Item.Value;
                string text = (node as StringValueSyntax)?.Value;
                double? number = node is IntegerValueSyntax integer ? integer.Value : node is FloatValueSyntax real ? real.Value : null;
                bool valid = true;
                switch (key)
                {
                    case "appearance.palette": break;
                    case "appearance.background": case "appearance.foreground": case "appearance.accent":
                        if (text == null || text.Length != 7 || text[0] != '#' || !uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb)) valid = false;
                        else value = key switch { "appearance.background" => value with { Background = rgb | 0xff000000 }, "appearance.foreground" => value with { Foreground = rgb | 0xff000000 }, _ => value with { Accent = rgb | 0xff000000 } };
                        break;
                    case "appearance.font":
                        valid = text is { Length: > 0 and <= 80 } && text.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-') &&
                            (fontAvailable ?? InstalledFont)(text);
                        if (valid) value = value with { Font = text };
                        break;
                    case "appearance.font_size": valid = number is >= 8 and <= 32; if (valid) value = value with { FontSize = number }; break;
                    case "appearance.opacity": valid = number is >= 0.4 and <= 1; if (valid) value = value with { Opacity = number }; break;
                    case "appearance.spacing": valid = number is >= 0 and <= 24; if (valid) value = value with { Spacing = number }; break;
                    case "clock.format": case "clock.date":
                        valid = ValidFormat(text);
                        if (valid) value = key == "clock.format" ? value with { ClockFormat = text } : value with { ClockDate = text };
                        break;
                }
                if (!valid)
                {
                    diagnostic = new(entry.Value.File, node.Span.Start.Line + 1, node.Span.Start.Column + 1, key, "invalid-appearance-value");
                    return null;
                }
            }
            diagnostic = null;
            return value;
        }

        private static bool InstalledFont(string name)
        {
            try { return Fonts.SystemFontFamilies.Any(f => string.Equals(f.Source, name, StringComparison.OrdinalIgnoreCase)); }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException) { return false; }
        }
        internal static string Format(DateTime date, string format, CultureInfo culture)
        {
            int week = ISOWeek.GetWeekOfYear(date);
            if (format is "W" or "WW") return week.ToString(format == "WW" ? "D2" : "D", CultureInfo.InvariantCulture);
            return date.ToString(format.Replace("WW", week.ToString("D2", CultureInfo.InvariantCulture))
                .Replace("W", week.ToString(CultureInfo.InvariantCulture)), culture);
        }
        internal static bool ValidFormat(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 128 || text.Any(char.IsControl)) return false;
            try
            {
                foreach (string name in new[] { "", "de-DE", "ar-SA", "ja-JP" })
                    foreach (var date in new[] { new DateTime(2026, 1, 1, 23, 59, 59), new DateTime(2026, 9, 30) })
                        if (Format(date, text, CultureInfo.GetCultureInfo(name)).Length > 256) return false;
                return true;
            }
            catch (FormatException) { return false; }
        }

        internal static string RenderClock(DateTime date, string configured, string legacy, CultureInfo culture)
        {
            // Validate actual culture/calendar output on every tick too. A system
            // culture can have user-defined unusually long month/day patterns.
            foreach (string format in new[] { configured, legacy, "HH:mm" })
            {
                if (format == null || format.Length > 128 || format.Any(char.IsControl)) continue;
                try
                {
                    string result = format.Length == 0 ? date.ToString(culture) : Format(date, format, culture);
                    if (result.Length <= 256 && !result.Any(char.IsControl)) return result;
                }
                catch (Exception error) when (error is FormatException or ArgumentOutOfRangeException) { }
            }
            return date.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
    }
}
