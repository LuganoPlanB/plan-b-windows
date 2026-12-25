// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PlanBDesktop.Common
{
    // Explicit, bounded, one-time import. No source discovery or persistent
    // legacy aliases. The caller supplies every field mapping to current keys.
    public static class ProfileMigration
    {
        internal const int MaximumFileBytes = 4 * 1024 * 1024;

        internal static bool IsStacksCandidate(byte[] bytes)
        {
            try
            {
                var paths = StacksPersistence.Parse(bytes);
                return paths.Count > 0 && paths.All(path => Path.IsPathFullyQualified(path) ||
                    path.StartsWith("::", StringComparison.Ordinal) && Guid.TryParse(path.Substring(2), out _));
            }
            catch (Exception ex) when (ex is System.Xml.XmlException || ex is NotSupportedException || ex is ArgumentException) { return false; }
        }
        public static byte[] Settings(byte[] bytes, IReadOnlyDictionary<string, string> renames = null,
            IReadOnlyCollection<string> omitted = null)
        {
            using var input = new StreamReader(new MemoryStream(bytes, false), System.Text.Encoding.UTF8, true);
            using var document = JsonDocument.Parse(input.ReadToEnd());
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Expected settings object.");
            renames ??= new Dictionary<string, string>();
            omitted ??= Array.Empty<string>();
            if (renames.ContainsKey("$version") || omitted.Contains("$version")) throw new JsonException("Version metadata cannot be remapped or omitted.");
            var known = typeof(Common.Settings).GetProperties().Where(p => p.CanWrite).ToDictionary(p => p.Name, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var used = new HashSet<string>(StringComparer.Ordinal);
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                foreach (var field in document.RootElement.EnumerateObject())
                {
                    if (!used.Add(field.Name)) throw new JsonException("Duplicate source setting.");
                    if (omitted.Contains(field.Name))
                    {
                        if (renames.ContainsKey(field.Name)) throw new JsonException("Setting both omitted and renamed.");
                        continue;
                    }
                    if (field.Name == "$version")
                    {
                        if (!field.Value.TryGetInt32(out int version) || version < 0 || version > 1)
                            throw new JsonException("Unsupported settings version.");
                        continue;
                    }
                    string key = renames.TryGetValue(field.Name, out var mapped) ? mapped : field.Name;
                    if (!known.TryGetValue(key, out var property) || !seen.Add(key)) throw new JsonException("Unknown or conflicting setting: " + key);
                    var value = field.Value.Deserialize(property.PropertyType);
                    if (property.PropertyType.IsEnum && (value == null || !Enum.IsDefined(property.PropertyType, value)))
                        throw new JsonException("Invalid setting value: " + key);
                    writer.WritePropertyName(key);
                    field.Value.WriteTo(writer);
                }
                if (renames.Keys.Concat(omitted).Any(key => !used.Contains(key))) throw new JsonException("Selected setting is absent.");
                writer.WriteEndObject();
            }
            byte[] result = buffer.ToArray();
            var settings = JsonSerializer.Deserialize<Common.Settings>(result);
            if (settings == null || !SettingsValidation.RequiredFields(settings.Theme, settings.PlanBMenuHotKey))
                throw new JsonException("Invalid required settings.");
            var keys = settings.PlanBMenuHotKey;
            if (!Enum.GetNames<HotKeyModifier>().Contains(keys[0], StringComparer.Ordinal) || keys[0] is "None" or "NoRepeat" ||
                !Enum.GetNames<HotKeyModifier>().Contains(keys[1], StringComparer.Ordinal) || keys[1] == "NoRepeat" ||
                !BindingChord.TryParse(string.Join('+', keys.Where(key => key != "None")), out _))
                throw new JsonException("Invalid menu hotkey.");
            return result;
        }

        public static byte[] Stacks(byte[] bytes)
        {
            StacksPersistence.Parse(bytes);
            return bytes;
        }

        public static bool Import(string source, string destination, Func<byte[], byte[]> prepare)
            => Import(source, destination, prepare, null);

        internal static bool Import(string source, string destination, Func<byte[], byte[]> prepare, Action<string> phase)
        {
            if (!Path.IsPathFullyQualified(source)) throw new ArgumentException("Select an absolute source path.");
            source = Path.GetFullPath(source);
            destination = Path.GetFullPath(destination);
            string backup = destination + ".migration-backup";
            foreach (string path in new[] { source, destination, backup }) ApplicationProfile.RejectLinks(path);
            using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length > MaximumFileBytes) throw new IOException("Selected profile exceeds 4 MiB.");
            using var original = new MemoryStream(); input.CopyTo(original);
            byte[] bytes = original.ToArray(), converted = prepare(bytes);
            // Repeat imports preserve edits made after migration. A different
            // selected source is a conflict even when a target already exists.
            if (File.Exists(backup))
            {
                if (!File.ReadAllBytes(backup).SequenceEqual(bytes)) throw new IOException("Import backup conflicts with selected source.");
                if (File.Exists(destination)) return false;
            }
            else if (File.Exists(destination)) throw new IOException("Import target already exists. Retain it and resolve the conflict explicitly.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            if (!File.Exists(backup)) Publish(backup, bytes, "backup");
            if (!File.ReadAllBytes(backup).SequenceEqual(bytes)) throw new IOException("Import backup changed.");
            Publish(destination, converted, "target");
            return true;

            void Publish(string target, byte[] content, string label)
            {
                string temporary = target + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    { output.Write(content); output.Flush(true); }
                    phase?.Invoke("before-" + label);
                    ApplicationProfile.RejectLinks(target);
                    File.Move(temporary, target, false);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
        }
    }
}
