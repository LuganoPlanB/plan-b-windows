// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Tomlyn.Syntax;

namespace CairoDesktop.Common
{
    internal readonly record struct BindingChord(Key Key, HotKeyModifier Modifiers)
    {
        internal static bool TryParse(string text, out BindingChord chord)
        {
            chord = default;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 96) return false;
            var parts = text.Split('+', StringSplitOptions.TrimEntries);
            if (parts.Length is < 1 or > 5) return false;
            HotKeyModifier modifiers = 0;
            Key key = Key.None;
            foreach (var part in parts)
            {
                var modifier = part.ToLowerInvariant() switch
                {
                    "ctrl" or "control" => HotKeyModifier.Ctrl,
                    "alt" => HotKeyModifier.Alt,
                    "shift" or "leftshift" or "rightshift" => HotKeyModifier.Shift,
                    "win" or "windows" => HotKeyModifier.Win,
                    _ => HotKeyModifier.None
                };
                if (modifier != 0)
                {
                    if ((modifiers & modifier) != 0) return false;
                    modifiers |= modifier;
                }
                else
                {
                    // Symbol glyphs depend on the active layout. Use named OEM
                    // keys; never infer a virtual key from a Unicode character.
                    if (key != Key.None || !Enum.GetNames<Key>().Contains(part, StringComparer.OrdinalIgnoreCase) ||
                        !Enum.TryParse(part, true, out key) || key is Key.None or Key.System or Key.ImeProcessed or Key.DeadCharProcessed or
                        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt) return false;
                }
            }
            if (key == Key.None || key is Key.LWin or Key.RWin && modifiers != HotKeyModifier.Win) return false;
            chord = new(key, modifiers);
            return true;
        }
    }

    internal enum BindingSurface { Global, Task, Group, Thumbnail, Shortcut }
    internal sealed record ConfiguredBinding(string SourceKey, string Action, BindingSurface Surface,
        BindingChord? Chord, string Gesture, int Line, int Column)
    {
        internal ConfigurationDiagnostic Error(string code) => new("keybindings.toml", Line, Column, SourceKey, code);
    }
    internal sealed class BindingDocument
    {
        internal static readonly BindingDocument Default = new(Array.Empty<ConfiguredBinding>());
        internal IReadOnlyList<ConfiguredBinding> Entries { get; }
        internal BindingDocument(IEnumerable<ConfiguredBinding> entries) => Entries = Array.AsReadOnly(entries.ToArray());
    }

    internal static class BindingConfigurationCompiler
    {
        internal static string KnownKey(string[] parts)
        {
            if (parts.Length == 2 && parts[0] == "keybindings" && BindingChord.TryParse(parts[1], out _))
                return "keybindings." + parts[1];
            if (parts.Length == 3 && parts[0] == "taskbar" && parts[1] == "mouse" && Mouse(parts[2], out _, out _))
                return "taskbar.mouse." + parts[2];
            return parts.SequenceEqual(new[] { "schema" }) ? "schema" : "$";
        }

        internal static BindingDocument Compile(TomlReadResult file, out ConfigurationDiagnostic diagnostic)
        {
            diagnostic = null;
            if (file == null || file.Missing) return BindingDocument.Default;
            if (!file.Success) { diagnostic = file.Diagnostic; return null; }
            ConfigurationDiagnostic failure = null;
            var result = new List<ConfiguredBinding>();
            var chords = new HashSet<BindingChord>();
            var gestures = new HashSet<string>(StringComparer.Ordinal);
            void Fail(SourceSpan span, string key, string code) => failure ??= new("keybindings.toml",
                Math.Max(1, span.Start.Line + 1), Math.Max(1, span.Start.Column + 1), key, code);
            foreach (var root in file.Document.KeyValues)
                if (!DesktopTomlReader.KeyParts(root.Key).SequenceEqual(new[] { "schema" })) Fail(root.Span, "$", "unknown-key");
            foreach (var table in file.Document.Tables)
            {
                var path = DesktopTomlReader.KeyParts(table.Name);
                bool global = path.SequenceEqual(new[] { "keybindings" });
                bool mouse = path.SequenceEqual(new[] { "taskbar", "mouse" });
                if (table is TableArraySyntax || !global && !mouse) { Fail(table.Span, "$", "unknown-section"); break; }
                foreach (var item in table.Items)
                {
                    var names = DesktopTomlReader.KeyParts(item.Key);
                    BindingChord chord = default;
                    BindingSurface surface = BindingSurface.Global;
                    string gesture = null;
                    if (names.Length != 1 || (global ? !BindingChord.TryParse(names[0], out chord) : !Mouse(names[0], out surface, out gesture)))
                    { Fail(item.Span, "$", "invalid-binding-key"); break; }
                    string key = (global ? "keybindings." : "taskbar.mouse.") + names[0];
                    if (global ? !chords.Add(chord) : !gestures.Add(surface + "." + gesture))
                    { Fail(item.Span, key, "duplicate-binding"); break; }
                    if (item.Value is not StringValueSyntax text || !MenuConfigurationCompiler.Identifier(text.Value))
                    { Fail(item.Span, key, "invalid-action"); break; }
                    result.Add(new(key, text.Value, surface, global ? chord : null, gesture,
                        item.Key.Span.Start.Line + 1, item.Key.Span.Start.Column + 1));
                }
                if (failure != null) break;
            }
            diagnostic = failure;
            return failure == null ? new(result) : null;
        }

        private static bool Mouse(string name, out BindingSurface surface, out string gesture)
        {
            surface = default; gesture = null;
            var parts = name.Split('.');
            if (parts.Length != 2) return false;
            surface = parts[0] switch { "task" => BindingSurface.Task, "group" => BindingSurface.Group,
                "thumbnail" => BindingSurface.Thumbnail, "shortcut" => BindingSurface.Shortcut, _ => BindingSurface.Global };
            var pieces = parts[1].Split('+', StringSplitOptions.TrimEntries);
            if (pieces.Length > 2) return false;
            bool shift = pieces.Length == 2;
            if (shift && pieces[0] is not ("shift" or "leftshift" or "rightshift")) return false;
            var button = pieces[^1];
            if (surface == BindingSurface.Global || button is not ("left" or "middle") || surface == BindingSurface.Shortcut && button != "left") return false;
            gesture = (shift ? "shift+" : "") + button;
            return true;
        }

        // This is a projection for conflict checks, never native registration.
        // Defaults remain owned by the existing services until L16 registration.
        internal static IReadOnlySet<BindingChord> LegacyChords(Settings settings, bool shell, bool desktopAllowed = true)
        {
            var result = new HashSet<BindingChord>();
            void Add(string chord) { if (BindingChord.TryParse(chord, out var value)) result.Add(value); }
            void Saved(string[] values) { if (values != null) Add(string.Join('+', values)); }
            if (settings.EnableCairoMenuHotKey) Saved(settings.CairoMenuHotKey);
            if (settings.EnableDesktop && desktopAllowed && settings.EnableDesktopOverlayHotKey) Saved(settings.DesktopOverlayHotKey);
            if (settings.EnableMenuExtraClock) Add("Win+Alt+D");
            if (settings.EnableMenuExtraSearch) Add("Win+S");
            if (shell)
            {
                foreach (var key in new[] { "R", "D", "OemComma", "E", "I", "Pause" }) Add("Win+" + key);
                if (settings.EnableWinKey && settings.EnableProgramsMenu)
                    foreach (var chord in new[] { "Win+LWin", "Win+RWin", "Ctrl+Escape" }) Add(chord);
            }
            return result;
        }
    }
}
