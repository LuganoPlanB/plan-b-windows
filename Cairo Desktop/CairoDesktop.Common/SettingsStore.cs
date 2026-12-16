using System;
using System.IO;
using System.Text.Json;

namespace CairoDesktop.Common
{
    internal static class SettingsValidation
    {
        internal static bool RequiredFields(string theme, string[] overlayKeys, string[] menuKeys)
            => theme != null && overlayKeys?.Length == 3 && menuKeys?.Length == 3;
    }

    // Load never modifies either source. Recovery is deliberately read-only until
    // an explicit repair, so property-change saves cannot destroy the evidence.
    internal sealed class SettingsStore<T>
    {
        internal T Value { get; private set; }
        internal bool CanSave { get; private set; }
        internal string Diagnostic { get; private set; }

        internal SettingsStore(string path, T defaults, Func<T, bool> validate = null)
        {
            validate = validate ?? (value => value != null);
            if (defaults == null || !validate(defaults))
                throw new ArgumentException("Valid defaults are required.", nameof(defaults));

            Value = defaults;
            if (TryRead(path, validate, out T primary, out string problem))
            {
                Value = primary;
                CanSave = true;
                Diagnostic = "Loaded primary settings.";
                return;
            }

            bool missing = problem == "missing";
            if (TryRead(path + ".bak", validate, out T backup, out string backupProblem))
            {
                Value = backup;
                Diagnostic = $"Recovered backup; primary: {problem}. Automatic saves disabled.";
                return;
            }

            // Only a genuinely new profile may write automatically.
            CanSave = missing && backupProblem == "missing";
            Diagnostic = $"Using defaults; primary: {problem}; backup: {backupProblem}.";
        }

        private static bool TryRead(string path, Func<T, bool> validate, out T value, out string problem)
        {
            value = default;
            try
            {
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
                        if (foundVersion || !property.Value.TryGetInt32(out int version) || version < 0)
                            throw new JsonException("Invalid settings version.");
                        foundVersion = true;
                        if (version > 1)
                            throw new JsonException("Newer settings version; preserve original.");
                    }
                    value = JsonSerializer.Deserialize<T>(json);
                    if (value == null || !validate(value))
                        throw new JsonException("Settings validation failed.");
                }
                problem = null;
                return true;
            }
            catch (FileNotFoundException) { problem = "missing"; }
            catch (DirectoryNotFoundException) { problem = "missing"; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is NotSupportedException || ex is InvalidOperationException)
            {
                problem = ex.Message;
            }
            return false;
        }
    }
}
