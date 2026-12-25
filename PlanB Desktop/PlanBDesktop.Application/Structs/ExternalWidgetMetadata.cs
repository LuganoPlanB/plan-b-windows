// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;

namespace PlanBDesktop.Application.Structs
{
    public sealed record ExternalSettingMetadata(string Type, object Default);
    /// <summary>Data-only sidecar. Parsing/listing never opens an assembly or activates a widget.</summary>
    public sealed record ExternalWidgetMetadata(string Id, int ApiVersion, IReadOnlyList<string> Placements,
        string Multiplicity, IReadOnlyDictionary<string, ExternalSettingMetadata> Settings)
    {
        public static ExternalWidgetMetadata Parse(ReadOnlyMemory<byte> bytes)
        {
            if (bytes.Length > 65536) throw new ArgumentException("Metadata limit.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            Keys(root, "id", "apiVersion", "placements", "multiplicity", "settings");
            string id = root.GetProperty("id").GetString();
            int version = root.GetProperty("apiVersion").GetInt32();
            string multiplicity = root.GetProperty("multiplicity").GetString();
            var placements = root.GetProperty("placements").EnumerateArray().Select(p => p.GetString()).ToArray();
            if (!WidgetDescriptor.ValidId(id) || !id.StartsWith("external-", StringComparison.Ordinal) || version < 1 ||
                multiplicity != "PerMonitor" || placements.Length != 1 || placements[0] != "MenuBar") throw new ArgumentException("Invalid metadata.");
            var settings = new Dictionary<string, ExternalSettingMetadata>(StringComparer.Ordinal);
            foreach (var pair in root.GetProperty("settings").EnumerateObject())
            {
                Keys(pair.Value, "type", "default");
                string kind = pair.Value.GetProperty("type").GetString(); var value = pair.Value.GetProperty("default");
                object fallback = kind switch { "string" => value.GetString(), "int" => value.GetInt32(), "bool" => value.GetBoolean(), _ => throw new ArgumentException("Invalid metadata setting.") };
                if (!WidgetDescriptor.ValidId(pair.Name) || fallback == null || fallback is string text && !SafeText(text) || settings.Count >= 64) throw new ArgumentException("Invalid metadata setting.");
                settings.Add(pair.Name, new(kind, fallback));
            }
            return new(id, version, Array.AsReadOnly(placements), multiplicity, new ReadOnlyDictionary<string, ExternalSettingMetadata>(settings));
        }
        private static bool SafeText(string text) => text.Length <= 128 && !text.Any(c => char.IsControl(c) || c is '\\' or '/' or '\u202a' or '\u202b' or '\u202d' or '\u202e' or '\u202c' or '\u2066' or '\u2067' or '\u2068' or '\u2069') &&
            (!text.Contains(':') || text is "HH:mm" or "HH:mm:ss");
        private static void Keys(JsonElement value, params string[] expected)
        {
            var actual = value.EnumerateObject().Select(p => p.Name).ToArray();
            if (actual.Length != expected.Length || actual.Distinct(StringComparer.Ordinal).Count() != actual.Length || actual.Any(p => !expected.Contains(p, StringComparer.Ordinal)))
                throw new ArgumentException("Unknown or duplicate metadata field.");
        }
    }
}
