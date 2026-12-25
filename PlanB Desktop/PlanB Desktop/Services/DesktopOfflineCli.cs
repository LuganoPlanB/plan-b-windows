// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Tomlyn.Syntax;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;

namespace PlanBDesktop.Services
{
    // Console transport only. No host, plugin loader, Settings.Instance, profile
    // WPF Application or action target is constructed. Explicit profile import
    // alone uses the application mutex and selected profile files.
    public static class DesktopOfflineCli
    {
        private static readonly UTF8Encoding Utf8 = new(false, true);
        internal static IReadOnlyList<ActionDescriptor> Commands() => new ServiceCollection().AddDesktopActions()
            .Select(s => s.ImplementationInstance).OfType<ConfigurableCommandBinding>().Select(s => s.Descriptor)
            .Concat(ConfigurableActionService.TargetDescriptors).OrderBy(s => s.Id, StringComparer.Ordinal).ToArray();

        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            bool json = args?.Contains("--json", StringComparer.Ordinal) == true;
            int Fail(int code, string message, ConfigurationDiagnostic diagnostic = null)
            {
                error.WriteLine(json ? JsonSerializer.Serialize(new { code = message, diagnostic }) : diagnostic?.ToString() ?? message);
                return code;
            }
            try
            {
                if (args?.Length >= 2 && args[0] == "profile" && args[1] == "import")
                    return ProfileImportCli.Run(args, ApplicationIdentity.Profile, output, error);
                if (args != null && args.Length is 2 or 3 && args[0] == "config" && args[1] == "reload" && (args.Length == 2 || args[2] == "--json"))
                {
                    var result = DesktopReloadClient.RequestAsync().GetAwaiter().GetResult();
                    string message = json ? JsonSerializer.Serialize(result) : result.Status + (result.Revision == null ? "" : " " + result.Revision) + (result.Code == null ? "" : " " + result.Code);
                    (result.Status == DesktopReloadStatus.Applied ? output : error).WriteLine(message);
                    return (int)result.Status;
                }
                if (args == null || args.Length < 2 || args.Length > 140) return Fail(2, "usage");
                string operation = args[0] + " " + args[1];
                if (operation is not ("config validate" or "config export" or "commands list" or "widgets list" or "aliases suggest")) return Fail(2, "unknown-command");
                var options = new Dictionary<string, string>(StringComparer.Ordinal);
                var images = new List<string>();
                var selected = new List<string>();
                for (int i = 2; i < args.Length; i++)
                {
                    string key = args[i];
                    if (key == "--json") { if (!options.TryAdd(key, "true")) return Fail(2, "duplicate-option"); continue; }
                    if (key is not ("--config" or "--file" or "--output" or "--image" or "--select" or "--metadata") || ++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal)) return Fail(2, "unknown-option");
                    string value = args[i];
                    if (key == "--image") images.Add(value);
                    else if (key == "--select") selected.Add(value);
                    else if (!options.TryAdd(key, value)) return Fail(2, "duplicate-option");
                }
                bool config = operation.StartsWith("config ", StringComparison.Ordinal), suggest = operation == "aliases suggest";
                if (options.Keys.Any(k => k != "--json" && !(config && k == "--config") && !((operation == "config export" || suggest) && k == "--output") && !(operation == "config export" && k == "--file") && !(operation == "widgets list" && k == "--metadata")) ||
                    !suggest && (images.Count != 0 || selected.Count != 0) || images.Count > 64 || selected.Count > 64)
                    return Fail(2, "option-not-applicable");
                string content;
                if (config)
                {
                    // An explicit root makes offline use independent of hidden
                    // profiles. A missing root means defaults and causes no mkdir.
                    if (!options.TryGetValue("--config", out var root)) return Fail(2, "config-root-required");
                    var files = new DesktopConfigurationFiles(root).ReadSet().Files;
                    using var owner = new SettingsConfiguration(new Settings(), Array.Empty<string>(), _ => throw new InvalidOperationException());
                    var candidate = DesktopConfigurationCompiler.Compile(files, owner);
                    if (!candidate.Success) return Fail(3, "invalid-configuration", candidate.Diagnostic);
                    if (operation == "config validate")
                    {
                        output.WriteLine(json ? "{\"valid\":true,\"scope\":\"portable-syntax-and-schema\"}" : "valid: portable syntax and schema");
                        return 0;
                    }
                    if (!options.TryGetValue("--file", out var file) || !files.TryGetValue(file, out var document)) return Fail(2, "approved-file-required");
                    if (file == "menus.toml" && document.Missing) return Fail(3, "missing-menu-not-exportable");
                    // Local folders and catalog tokens are machine specific and
                    // must not silently become part of a portable export.
                    if (file == "menus.toml" && (candidate.Menus.Sources.Folders.Count != 0 || candidate.Menus.Sources.Collections.Any(c => c.Applications.Count != 0) ||
                        candidate.Menus.Menus.Any(m => m.Items.Any(i => i.Kind is MenuReferenceKind.Application or MenuReferenceKind.Category or MenuReferenceKind.Folder))))
                        return Fail(3, "nonportable-menu-reference");
                    if (file == "desktop.toml" && candidate.Bars?.Bars.Any(b => b.Monitor is not ("primary" or "all") || b.Screens.Count != 0) == true) return Fail(3, "nonportable-monitor-reference");
                    content = document.Missing ? "schema = 1\n" : Portable(document.Document);
                    // Confirm generated bytes against exactly the runtime grammar
                    // and compiler, replacing only the selected source document.
                    var roundtrip = files.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                    roundtrip[file] = DesktopTomlReader.Parse(file, Utf8.GetBytes(content));
                    var check = DesktopConfigurationCompiler.Compile(roundtrip, owner);
                    if (!check.Success) return Fail(3, "export-invalid", check.Diagnostic);
                }
                else if (operation == "commands list")
                {
                    var commands = Commands();
                    content = json ? JsonSerializer.Serialize(commands) : string.Join("\n", commands.Select(d => d.Id));
                }
                else if (operation == "widgets list")
                {
                    if (options.TryGetValue("--metadata", out string metadataPath))
                    {
                        if (!string.Equals(Path.GetFileName(metadataPath), "widget.json", StringComparison.Ordinal)) return Fail(3, "invalid-widget-metadata-name");
                        metadataPath = Path.GetFullPath(metadataPath);
                        var bytes = new DesktopConfigurationFiles(Path.GetDirectoryName(metadataPath)).ReadWidgetMetadata();
                        ExternalWidgetMetadata metadata;
                        try { metadata = ExternalWidgetMetadata.Parse(bytes); }
                        catch { return Fail(3, "invalid-widget-metadata"); }
                        content = json ? JsonSerializer.Serialize(metadata) : metadata.Id + " API " + metadata.ApiVersion;
                    }
                    else
                    {
                        var widgets = BarLayoutPolicy.WidgetIds.OrderBy(id => id, StringComparer.Ordinal).ToArray();
                        content = json ? JsonSerializer.Serialize(widgets) : string.Join("\n", widgets);
                    }
                }
                else
                {
                    if (images.Count == 0) return Fail(2, "explicit-inventory-required");
                    var targets = images.Select(path => new ApplicationDiscoveryTarget(false, path)).ToArray();
                    var service = new ApplicationDiscoveryService(new ApplicationDiscoveryInputs(catalog: _ => System.Threading.Tasks.Task.FromResult<IReadOnlyList<ApplicationDiscoveryTarget>>(targets)));
                    var report = service.DiscoverAsync(knownAliases: AppNameAliases.Empty).GetAwaiter().GetResult();
                    if (selected.Count == 0)
                    {
                        if (options.ContainsKey("--output")) return Fail(2, "selection-required");
                        content = json ? JsonSerializer.Serialize(new { report.Suggestions, report.UnresolvedCount, report.KnownAliasCount, report.CollisionCount, report.FailedSources, report.TruncatedSources }) :
                            string.Join("\n", report.Suggestions.Select(s => s.Identity + " " + s.AliasKey + " " + s.Label));
                    }
                    else
                    {
                        var choices = report.Suggestions.Where(s => selected.Contains(s.Identity, StringComparer.Ordinal)).ToArray();
                        if (choices.Length != selected.Distinct(StringComparer.Ordinal).Count() || choices.GroupBy(s => (s.Kind, Key: s.Kind == ApplicationAliasKind.Executable ? s.AliasKey.ToUpperInvariant() : s.AliasKey)).Any(g => g.Select(s => s.Label).Distinct().Count() > 1))
                            return Fail(3, "invalid-or-conflicting-selection");
                        var plan = AliasDocumentEditor.Prepare(null, choices.Select(s => new AliasEdit(s.Kind, s.AliasKey, s.Label)));
                        if (plan.Status is not (AliasEditStatus.Ready or AliasEditStatus.Unchanged)) return Fail(3, "invalid-selection");
                        content = Utf8.GetString(plan.ExportBytes);
                    }
                }
                if (options.TryGetValue("--output", out var destination))
                {
                    // No overwrite flag. An explicit new destination is the
                    // only write operation; invalid input never reaches it.
                    string leaf = Path.GetFileName(destination);
                    string device = leaf.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
                    if (leaf.Length == 0 || leaf.EndsWith(' ') || leaf.EndsWith('.') || leaf.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                        device is "CON" or "PRN" or "AUX" or "NUL" or "CLOCK$" or "CONIN$" or "CONOUT$" ||
                        device.Length == 4 && (device.StartsWith("COM", StringComparison.Ordinal) || device.StartsWith("LPT", StringComparison.Ordinal)) && (device[3] is >= '1' and <= '9' or '¹' or '²' or '³'))
                        return Fail(4, "destination-refused");
                    destination = Path.GetFullPath(destination);
                    using var pins = new DesktopConfigurationFiles(Path.GetDirectoryName(destination)).PinRoot(false);
                    using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    var bytes = Utf8.GetBytes(content);
                    stream.Write(bytes);
                    stream.Flush(true);
                    output.WriteLine(json ? "{\"exported\":true}" : "exported");
                }
                else if (json && (operation == "config export" || suggest && selected.Count != 0))
                    output.WriteLine(JsonSerializer.Serialize(new { toml = content }));
                else output.WriteLine(content);
                return 0;
            }
            catch (NonportableValueException) { return Fail(3, "nonportable-value"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            { return Fail(4, "io-refused"); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException)
            { return Fail(2, "invalid-input"); }
        }

        private sealed class NonportableValueException : Exception { }
        private static string Quote(string text)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(text, @"[A-Za-z]:[\\/]|\\\\[^\s\\/]+[\\/]|//[^\s/]+/"))
                throw new NonportableValueException();
            // JSON may emit surrogate escapes for astral text; TOML requires
            // Unicode scalar escapes. Preserve valid Unicode as actual UTF-8.
            var quoted = new StringBuilder("\"");
            foreach (char character in text)
                if (character is '\\' or '"') quoted.Append('\\').Append(character);
                else if (character < 32 || character == 127) quoted.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
                else quoted.Append(character);
            return quoted.Append('"').ToString();
        }
        // Recreate validated data; never export source comments or trivia.
        private static string Portable(DocumentSyntax document)
        {
            string Key(KeySyntax key) => string.Join(".", DesktopTomlReader.KeyParts(key).Select(Quote));
            string Value(ValueSyntax value) => value switch
            {
                StringValueSyntax text => Quote(text.Value),
                BooleanValueSyntax flag => flag.Value ? "true" : "false",
                IntegerValueSyntax number => number.Value.ToString(CultureInfo.InvariantCulture),
                FloatValueSyntax number => number.Value.ToString("R", CultureInfo.InvariantCulture),
                ArraySyntax array => "[" + string.Join(", ", array.Items.Select(item => Value(item.Value))) + "]",
                InlineTableSyntax table => "{ " + string.Join(", ", table.Items.Select(item => Key(item.KeyValue.Key) + " = " + Value(item.KeyValue.Value))) + " }",
                _ => throw new InvalidOperationException()
            };
            var result = new StringBuilder();
            void Entries(IEnumerable<KeyValueSyntax> entries)
            { foreach (var item in entries) result.Append(Key(item.Key)).Append(" = ").Append(Value(item.Value)).Append('\n'); }
            Entries(document.KeyValues);
            foreach (var table in document.Tables)
            {
                bool array = table is TableArraySyntax;
                result.Append(array ? "[[" : "[").Append(Key(table.Name)).Append(array ? "]]\n" : "]\n");
                Entries(table.Items);
            }
            return result.ToString();
        }
    }
}
