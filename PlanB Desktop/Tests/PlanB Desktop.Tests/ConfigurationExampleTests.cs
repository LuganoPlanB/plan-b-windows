// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.MenuBar;
using PlanBDesktop.Services;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class ConfigurationExampleTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "PlanB examples 空白 " + Guid.NewGuid().ToString("N"));
        private static readonly string[] Names = { "combined", "minimal", "multi-monitor", "shipped-default", "vertical-launcher" };
        private static readonly string[] CombinedFiles = { "aliases.toml", "desktop.toml", "keybindings.toml", "menus.toml", "rules.toml", "themes/evening.toml" };
        private static readonly BarScreen[] Screens = { new("synthetic-primary", true, 1366, 768), new("synthetic-secondary", false, 1920, 1080) };
        public ConfigurationExampleTests() => Directory.CreateDirectory(root);
        public void Dispose() => Directory.Delete(root, true);
        private static string Samples => Path.Combine(AppContext.BaseDirectory, "configuration-examples");
        private static string[] Files(string directory) => Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(directory, p).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        private static string[] Expected(string name) => name == "combined" ? CombinedFiles : new[] { "desktop.toml" };
        private string Copy(string name, string target = "config")
        {
            string source = Path.Combine(Samples, name), destination = Path.Combine(root, target);
            Assert.True(Directory.Exists(source), "Example directory is required: " + name);
            Assert.Equal(Expected(name), Files(source));
            foreach (string file in Expected(name))
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(source, file));
                Assert.NotEmpty(bytes);
                Assert.False(string.IsNullOrWhiteSpace(System.Text.Encoding.UTF8.GetString(bytes)));
                string path = Path.Combine(destination, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, bytes);
            }
            return destination;
        }
        private static (int Code, string Out, string Error) Run(params string[] args)
        {
            using var output = new StringWriter(); using var error = new StringWriter();
            int code = DesktopOfflineCli.Run(args, output, error);
            return (code, output.ToString(), error.ToString());
        }
        private static DesktopConfigurationCandidate Compile(string directory)
        {
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new InvalidOperationException("No preference writes"));
            var candidate = DesktopConfigurationCompiler.Compile(new DesktopConfigurationFiles(directory).ReadSet().Files, owner);
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString());
            return candidate;
        }
        private static string[] BarGraph(DesktopConfigurationCandidate candidate, BarScreen[] screens)
        {
            var plan = BarLayoutPolicy.Plan(candidate.Bars, screens);
            Assert.True(plan.Success, plan.Diagnostic?.ToString());
            return plan.Bars.Select(b => $"{b.Id}@{b.Monitor}:{b.Position}:{b.Size}:{string.Join(',', b.Start)}|{string.Join(',', b.Center)}|{string.Join(',', b.End)}").ToArray();
        }
        private const string Menu = "menubar@synthetic-primary:Top:23:plan-b,programs,places|stacks|tray,volume,action-center,clock,search,compatibility";
        private const string Tasks = "taskbar@synthetic-primary:Bottom:37:quicklaunch|windows|task-list";

        [Fact]
        public void InventoryIsExactlyFiveCompleteProfiles()
        {
            Assert.True(Directory.Exists(Samples));
            Assert.Equal(Names, Directory.GetDirectories(Samples).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
            foreach (string name in Names) Copy(name, name);
        }

        [Theory]
        [InlineData("minimal")][InlineData("shipped-default")][InlineData("combined")][InlineData("multi-monitor")][InlineData("vertical-launcher")]
        public void ExamplesValidateThroughL19AndMatchExpectedDescriptorGraphs(string name)
        {
            string config = Copy(name);
            var valid = Run("config", "validate", "--config", config, "--json");
            Assert.Equal(0, valid.Code); Assert.Empty(valid.Error);
            using var report = JsonDocument.Parse(valid.Out);
            Assert.True(report.RootElement.GetProperty("valid").GetBoolean());
            Assert.Equal("portable-syntax-and-schema", report.RootElement.GetProperty("scope").GetString());
            var candidate = Compile(config);
            string[] expected = name switch
            {
                "combined" => new[] { "unified@synthetic-primary:Top:40:menu,programs,quicklaunch|windows,stacks|tray,clock,task-list" },
                "multi-monitor" => new[] { Menu, Menu.Replace("synthetic-primary", "synthetic-secondary"), Tasks, Tasks.Replace("synthetic-primary", "synthetic-secondary") },
                "vertical-launcher" => new[] { Menu, "launcher@synthetic-primary:Left:64:quicklaunch||task-list", "taskbar@synthetic-primary:Bottom:37:|windows|" },
                _ => new[] { Menu, Tasks }
            };
            Assert.Equal(expected, BarGraph(candidate, Screens));
            // Removing the secondary screen cannot lose task access or duplicate widgets.
            Assert.Equal(expected.Where(p => !p.Contains("synthetic-secondary")), BarGraph(candidate, new[] { Screens[0] }));
            if (name != "combined")
            {
                Assert.Same(MenuDocument.Default, candidate.Menus);
                Assert.Empty(candidate.Aliases.Executables); Assert.Empty(candidate.Bindings.Entries);
                return;
            }
            Assert.Equal(new[] { "tools", "programs" }, candidate.Menus.Roots.Select(m => m.Id));
            Assert.Equal(new[] { "shell.about", "settings", "categories" }, candidate.Menus.Menus[0].Items.Select(i => i.Target));
            Assert.Equal("shell.open-settings", Assert.Single(candidate.Menus.Menus[1].Items).Target);
            Assert.Equal("categories", candidate.Menus.Menus[2].Source);
            Assert.Equal("programs", candidate.Menus.Menus[3].Source);
            var actions = new CatalogActions();
            Assert.NotNull(MenuConfigurationBinding.Bind(candidate.Menus, actions, new EmptyTargets(), new HashSet<string>(), new HashSet<string>(), out var error));
            Assert.Null(error);
            Assert.Null(BindingActionValidation.Validate(candidate.Bindings, actions, new HashSet<BindingChord>()));
            var binding = Assert.Single(candidate.Bindings.Entries);
            Assert.Equal("shell.about", binding.Action);
            Assert.True(BindingChord.TryParse("Ctrl+Alt+F10", out var chord)); Assert.Equal(chord, binding.Chord);
            var resolver = new AppNameResolver(candidate.Aliases);
            Assert.Equal("Editor", resolver.Resolve(new(ExecutableLeaf: "exampleeditor.EXE")).Label);
            Assert.Equal("Draw", resolver.Resolve(new(ExactAumid: "Example.Suite_abc123!Draw")).Label);
            Assert.Equal("evening", candidate.Appearance.Palette); Assert.Equal(0xff202630u, candidate.Appearance.Background);
            Assert.Equal("HH:mm", candidate.Appearance.ClockFormat); Assert.Equal("ddd dd MMM", candidate.Appearance.ClockDate);
            Assert.False(candidate.Snapshot.Privacy.TaskPreviews);
            Assert.Single(candidate.Rules.Rules);
            var rule = candidate.Rules.Resolve(new("ExampleEditor.exe"), "Existing category", "Application", true);
            Assert.Equal("Editors", rule.Group.Value); Assert.False(rule.Previews.Value);
            Assert.Equal("Existing category", rule.Category.Value);
            Assert.True(candidate.Rules.Resolve(new("Other.exe"), null, "Application", true).Previews.Value);
        }

        [Theory]
        [InlineData("minimal")][InlineData("shipped-default")][InlineData("combined")][InlineData("multi-monitor")][InlineData("vertical-launcher")]
        public void ExportReimportPreservesSyntheticLegacyCategoriesPinsAndPreferences(string name)
        {
            string local = Path.Combine(root, "local"), roaming = Path.Combine(root, "roaming");
            Directory.CreateDirectory(Path.Combine(local, "selected")); Directory.CreateDirectory(roaming);
            File.WriteAllText(Path.Combine(local, "selected", "settings.json"), "{\"Theme\":\"Default\",\"ShowTaskbarLabels\":false}");
            File.WriteAllText(Path.Combine(roaming, "selected-programs.xml"), "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'><Application AllowRunAsAdmin='False'><Name>Pinned canary</Name><Path>synthetic-pin.lnk</Path><Target>C:\\Synthetic\\Pin.exe</Target></Application></Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='Synthetic editors'><Application AllowRunAsAdmin='False'><Name>Editor canary</Name><Path>synthetic-editor.lnk</Path><Target>C:\\Synthetic\\Editor.exe</Target></Application></Category></CategoryList>");
            File.WriteAllText(Path.Combine(roaming, "selected-stacks.xml"), "<ArrayOfString />");
            var profile = new ApplicationProfile(local, roaming); profile.EnsureDirectories(); Assert.Equal(3, SelectedProfileImport.Import(profile, Path.Combine(local, "selected", "settings.json"), Path.Combine(roaming, "selected-stacks.xml"), Path.Combine(roaming, "selected-programs.xml")));
            string config = Copy(name, Path.GetRelativePath(root, Path.Combine(profile.RoamingDirectory, "config")));
            var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(p => p, File.ReadAllBytes);
            string imported = Path.Combine(root, "reimport"); Directory.CreateDirectory(imported);
            foreach (string file in Expected(name))
            {
                var export = Run("config", "export", "--config", config, "--file", file);
                Assert.Equal(0, export.Code); Assert.Empty(export.Error); Assert.DoesNotContain("SPDX", export.Out);
                string destination = Path.Combine(imported, file);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)); File.WriteAllText(destination, export.Out);
            }
            Assert.Equal(0, Run("config", "validate", "--config", imported).Code);
            Assert.Equal(BarGraph(Compile(config), Screens), BarGraph(Compile(imported), Screens));
            var original = Compile(config); var roundtrip = Compile(imported);
            Assert.Equal(JsonSerializer.Serialize(original.Appearance), JsonSerializer.Serialize(roundtrip.Appearance));
            Assert.Equal(original.Menus.Menus.Select(m => m.Id + ":" + m.Source + ":" + string.Join(',', m.Items.Select(i => i.Kind + ":" + i.Target))),
                roundtrip.Menus.Menus.Select(m => m.Id + ":" + m.Source + ":" + string.Join(',', m.Items.Select(i => i.Kind + ":" + i.Target))));
            Assert.Equal(original.Aliases.Executables, roundtrip.Aliases.Executables); Assert.Equal(original.Aliases.Aumids, roundtrip.Aliases.Aumids);
            Assert.Equal(original.Bindings.Entries.Select(b => (b.Chord, b.Action)), roundtrip.Bindings.Entries.Select(b => (b.Chord, b.Action)));
            Assert.Equal(original.Rules.Resolve(new("ExampleEditor.exe"), "Existing", "Application", true), roundtrip.Rules.Resolve(new("ExampleEditor.exe"), "Existing", "Application", true));
            Assert.Equal(0, SelectedProfileImport.Import(profile, Path.Combine(local, "selected", "settings.json"), Path.Combine(roaming, "selected-stacks.xml"), Path.Combine(roaming, "selected-programs.xml")));
            foreach (var file in before) Assert.Equal(file.Value, File.ReadAllBytes(file.Key));
            Assert.Equal(before.Keys.OrderBy(p => p), Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(p => !p.StartsWith(imported + Path.DirectorySeparatorChar, StringComparison.Ordinal)).OrderBy(p => p));
        }

        [Theory]
        [InlineData("desktop.toml", "schema=1\n[taskbar]\nlabelz=true")]
        [InlineData("desktop.toml", "schema=0")]
        [InlineData("desktop.toml", "schema=999")]
        [InlineData("aliases.toml", "schema=1\n[aliases.exe]\n'Example.exe'='C:\\Private\\CANARY.exe'")]
        [InlineData("aliases.toml", "schema=1\n[aliases.exe]\n'Example.exe'='Editor'\n'EXAMPLE.EXE'='Other'")]
        [InlineData("aliases.toml", "schema=1\n[aliases.exe]\nExample.exe='Editor'")]
        public void InvalidExamplesFailWithoutExportOrProfileMutation(string file, string content)
        {
            string config = Copy("minimal"); string source = Path.Combine(config, file); File.WriteAllText(source, content);
            byte[] before = File.ReadAllBytes(source); string destination = Path.Combine(root, "never.toml");
            var validate = Run("config", "validate", "--config", config, "--json");
            Assert.Equal(3, validate.Code); Assert.Empty(validate.Out); Assert.DoesNotContain("CANARY", validate.Error);
            using var diagnostic = JsonDocument.Parse(validate.Error); Assert.Equal("invalid-configuration", diagnostic.RootElement.GetProperty("code").GetString());
            Assert.Equal(3, Run("config", "export", "--config", config, "--file", file, "--output", destination).Code);
            Assert.False(File.Exists(destination)); Assert.Equal(before, File.ReadAllBytes(source));
        }

        [Theory]
        [InlineData("explorer.exe", "Explorer")][InlineData("Code.exe", "Code")][InlineData("firefox.exe", "Firefox")]
        [InlineData("chrome.exe", "Chrome")][InlineData("msedge.exe", "Edge")][InlineData("WindowsTerminal.exe", "Terminal")]
        [InlineData("WINWORD.EXE", "Word")][InlineData("EXCEL.EXE", "Excel")][InlineData("POWERPNT.EXE", "PowerPoint")]
        public void ReferenceDefaultsMatchProductionNamingPolicy(string executable, string label)
        {
            Assert.Equal(9, AppNameResolver.ShippedAliases.Executables.Count);
            var result = new AppNameResolver(AppNameAliases.Empty).Resolve(new(ExecutableLeaf: executable.ToUpperInvariant()));
            Assert.Equal(label, result.Label); Assert.Equal(AppNameSource.ShippedExecutableAlias, result.Source);
        }

        private sealed class CatalogActions : IConfigurableActionService
        {
            public IReadOnlyCollection<ActionDescriptor> Descriptors { get; } = JsonSerializer.Deserialize<ActionDescriptor[]>(Run("commands", "list", "--json").Out);
            public bool Validate(ActionRequest request) => throw new InvalidOperationException("No live availability probes");
            public bool Invoke(ActionRequest request) => throw new InvalidOperationException("No actions");
        }
        private sealed class EmptyTargets : IConfigurableActionTargets
        {
            public IReadOnlyCollection<string> CatalogReferences => Array.Empty<string>();
            public IReadOnlyCollection<string> WindowReferences => Array.Empty<string>();
            public bool CanLaunch(string reference) => throw new InvalidOperationException();
            public bool Launch(string reference, Func<bool> admission) => throw new InvalidOperationException();
            public bool CanActivate(string reference) => throw new InvalidOperationException();
            public bool Activate(string reference, Func<bool> admission) => throw new InvalidOperationException();
        }
    }
}
