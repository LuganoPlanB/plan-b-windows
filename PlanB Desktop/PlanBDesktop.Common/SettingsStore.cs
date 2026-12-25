// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;

namespace PlanBDesktop.Common
{
    internal static class SettingsValidation
    {
        internal static bool RequiredFields(string theme, string[] menuKeys)
            => theme != null && menuKeys?.Length == 3;
    }

    // Load never modifies either source. Recovery is deliberately read-only until
    // an explicit repair, so property-change saves cannot destroy the evidence.
    internal sealed class SettingsStore<T>
    {
        internal T Value { get; private set; }
        internal bool CanSave { get; private set; }
        internal bool CanRecover { get; private set; }
        internal bool PrimaryValid { get; private set; }
        internal string Diagnostic { get; private set; }
        internal IReadOnlyCollection<string> LoadedProperties { get; private set; } = Array.Empty<string>();

        internal SettingsStore(string path, T defaults, Func<T, bool> validate = null, Func<string, T> read = null)
        {
            validate = validate ?? (value => value != null);
            if (defaults == null || !validate(defaults))
                throw new ArgumentException("Valid defaults are required.", nameof(defaults));

            Value = defaults;
            bool primaryValid = TryRead(path, validate, read, out T primary, out string problem, out bool primaryProtected, out var primaryProperties);
            bool backupValid = TryRead(path + ".bak", validate, read, out T backup, out string backupProblem, out bool backupProtected, out var backupProperties);
            PrimaryValid = primaryValid;
            if (primaryValid)
            {
                Value = primary;
                LoadedProperties = primaryProperties;
                CanSave = !backupProtected;
                Diagnostic = "Loaded primary settings.";
                return;
            }

            bool missing = problem == "missing";
            if (backupValid)
            {
                Value = backup;
                LoadedProperties = backupProperties;
                CanRecover = !primaryProtected;
                Diagnostic = $"Recovered backup; primary: {problem}. Save requires preserved original.";
                return;
            }

            // Only a genuinely new profile may write automatically.
            CanSave = missing && backupProblem == "missing";
            Diagnostic = $"Using defaults; primary: {problem}; backup: {backupProblem}.";
        }

        private static bool TryRead(string path, Func<T, bool> validate, Func<string, T> read, out T value, out string problem, out bool protect, out IReadOnlyCollection<string> properties)
        {
            properties = Array.Empty<string>();
            value = default;
            protect = false;
            try
            {
                if (read != null)
                {
                    value = read(path);
                    if (value == null || !validate(value)) throw new System.Xml.XmlException("Configuration validation failed.");
                    problem = null;
                    return true;
                }
                string json = File.ReadAllText(path);
                using (JsonDocument document = JsonDocument.Parse(json))
                {
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        throw new JsonException("Settings must be an object.");

                    // Legacy files have no metadata. Keep their flat JSON shape.
                    // $version is reserved for explicit future format revisions.
                    bool foundVersion = false;
                    foreach (JsonProperty property in document.RootElement.EnumerateObject())
                    {
                        if (property.Name != "$version") continue;
                        protect = true;
                        if (foundVersion || !property.Value.TryGetInt32(out int version) || version < 0)
                            throw new JsonException("Invalid settings version.");
                        foundVersion = true;
                        if (version > 1)
                            throw new JsonException("Newer settings version; preserve original.");
                    }
                    protect = false;
                    value = JsonSerializer.Deserialize<T>(json);
                    if (value == null || !validate(value))
                        throw new JsonException("Settings validation failed.");
                    properties = Array.AsReadOnly(document.RootElement.EnumerateObject()
                        .Select(p => p.Name).Where(name => name != "$version").ToArray());
                }
                problem = null;
                return true;
            }
            catch (FileNotFoundException) { problem = "missing"; }
            catch (DirectoryNotFoundException) { problem = "missing"; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is System.Xml.XmlException || ex is NotSupportedException || ex is InvalidOperationException)
            {
                protect = protect || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException;
                problem = ex.Message;
            }
            return false;
        }
    }
}
