// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using PlanBDesktop.Common;
using PlanBDesktop.Services;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class DesktopOfflineCliTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "PlanB CLI 空白 " + Guid.NewGuid().ToString("N"));
        public DesktopOfflineCliTests() => Directory.CreateDirectory(root);
        public void Dispose() => Directory.Delete(root, true);
        private (int Code, string Out, string Error) Run(params string[] args)
        {
            using var output = new StringWriter(); using var error = new StringWriter();
            int code = DesktopOfflineCli.Run(args, output, error);
            return (code, output.ToString(), error.ToString());
        }
        private void Write(string file, string text) => File.WriteAllText(Path.Combine(root, file), text, new UTF8Encoding(false));

        [Theory]
        [InlineData("commands", "list", 11)]
        [InlineData("widgets", "list", 14)]
        public void ListsProductionDefinitionsWithoutApplicationOrProfile(string noun, string verb, int count)
        {
            var result = Run(noun, verb, "--json");
            Assert.Equal(0, result.Code); Assert.Empty(result.Error);
            using var json = JsonDocument.Parse(result.Out);
            Assert.Equal(count, json.RootElement.GetArrayLength());
            var ids = json.RootElement.EnumerateArray().Select(item =>
                noun == "commands" ? item.GetProperty("Id").GetString() : item.GetString()).ToArray();
            if (noun == "commands")
            {
                Assert.Contains("shell.open-settings", ids);
                Assert.Contains("catalog.launch", ids);
                Assert.Contains("window.activate", ids);
                Assert.DoesNotContain("shell.toggle-desktop-overlay", ids);
            }
            else
            {
                Assert.Contains("stacks", ids);
                Assert.Contains("quicklaunch", ids);
                Assert.Contains("windows", ids);
                Assert.DoesNotContain("show-desktop", ids);
            }
            Assert.Null(System.Windows.Application.Current);
            Assert.Empty(Directory.GetFiles(root));
        }
        [Theory]
        [InlineData()]
        [InlineData("config", "reload", "--profile", "private")]
        [InlineData("config", "validate")]
        [InlineData("commands", "list", "--import-upstream-profile")]
        [InlineData("widgets", "list", "--output", "private")]
        [InlineData("widgets", "list", "--json", "--json")]
        [InlineData("commands", "list", "--image", "C:\\Private\\tab-CANARY.exe")]
        [InlineData("aliases", "suggest")]
        public void RejectsUnsupportedArgumentsWithoutEchoOrWrites(params string[] args)
        {
            var result = Run(args);
            Assert.Equal(2, result.Code); Assert.Empty(result.Out);
            Assert.DoesNotContain("Private", result.Error); Assert.DoesNotContain("tab-CANARY", result.Error);
            Assert.Empty(Directory.GetFiles(root));
        }
        [Fact]
        public void MissingRootMeansDefaultsWithoutCreatingAnything()
        {
            string missing = Path.Combine(root, "missing");
            Assert.Equal(0, Run("config", "validate", "--config", missing, "--json").Code);
            Assert.False(Directory.Exists(missing));
        }
        [Theory]
        [InlineData("schema=1\n[taskbar]\nlabels=false\n")]
        [InlineData("schema=1\n[clock]\nformat='HH:mm'\n")]
        [InlineData("schema=1\n[menubar]\nleft=['plan-b', 'programs']\n")]
        public void ExportRemovesPrivateTriviaAndRoundTrips(string source)
        {
            Write("desktop.toml", "# Budget-private-2026.xlsx C:\\Private\\Docs\\ tab-CANARY\n" + source);
            var result = Run("config", "export", "--config", root, "--file", "desktop.toml");
            Assert.Equal(0, result.Code); Assert.DoesNotContain("private", result.Out); Assert.DoesNotContain("CANARY", result.Out);
            using var owner = new SettingsConfiguration(new Settings(), Array.Empty<string>(), _ => throw new InvalidOperationException());
            Assert.True(DesktopConfigurationCompiler.Compile(new System.Collections.Generic.Dictionary<string, TomlReadResult>
            { ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes(result.Out)) }, owner).Success);
        }
        [Theory]
        [InlineData("schema=1\nprivate='Budget-private-2026.xlsx'")]
        [InlineData("schema=1\n[taskbar]\nlabels='C:\\Private\\Docs\\'")]
        [InlineData("schema=999")]
        [InlineData("schema=1\n[taskbar")]
        public void InvalidConfigurationNeverCreatesOutputAndUsesSafeDiagnostics(string source)
        {
            Write("desktop.toml", source);
            string destination = Path.Combine(root, "output.toml");
            var result = Run("config", "export", "--config", root, "--file", "desktop.toml", "--output", destination, "--json");
            Assert.Equal(3, result.Code); Assert.Empty(result.Out); Assert.False(File.Exists(destination));
            Assert.DoesNotContain("Budget", result.Error); Assert.DoesNotContain("Private", result.Error);
            using var error = JsonDocument.Parse(result.Error);
            Assert.Equal("invalid-configuration", error.RootElement.GetProperty("code").GetString());
        }
        [Fact]
        public void ExplicitExportRefusesOverwriteAndLeavesSourceBytes()
        {
            Write("aliases.toml", "schema=1\n[aliases.exe]\n'idea64.exe'='開発 😀'\n");
            byte[] original = File.ReadAllBytes(Path.Combine(root, "aliases.toml"));
            string destination = Path.Combine(root, "selected 空白.toml");
            Assert.Equal(0, Run("config", "export", "--config", root, "--file", "aliases.toml", "--output", destination).Code);
            byte[] exported = File.ReadAllBytes(destination);
            Assert.Contains("開発 😀", Encoding.UTF8.GetString(exported));
            Assert.Equal(4, Run("config", "export", "--config", root, "--file", "aliases.toml", "--output", destination).Code);
            Assert.Equal(exported, File.ReadAllBytes(destination)); Assert.Equal(original, File.ReadAllBytes(Path.Combine(root, "aliases.toml")));
        }
        [Fact]
        public void JsonExportWrapsMergeableTomlAndMissingSelectionIsUsageError()
        {
            var result = Run("config", "export", "--config", root, "--file", "aliases.toml", "--json");
            Assert.Equal(0, result.Code);
            using var json = JsonDocument.Parse(result.Out);
            Assert.Equal("schema = 1\n", json.RootElement.GetProperty("toml").GetString());
            Assert.Equal(2, Run("config", "export", "--config", root, "--file", "../private.toml").Code);
            Assert.Equal(2, Run("config", "export", "--config", root).Code);
        }
        [Fact]
        public void ExplicitDiscoverySharesNamingAndRequiresSelectionForMergeableExport()
        {
            string image = Path.Combine(root, "DistinctTool.exe");
            File.Copy(typeof(DesktopOfflineCliTests).Assembly.Location, image);
            var list = Run("aliases", "suggest", "--image", image, "--json");
            Assert.Equal(0, list.Code); Assert.DoesNotContain(root, list.Out); Assert.DoesNotContain("Private", list.Out);
            using var report = JsonDocument.Parse(list.Out);
            var suggestions = report.RootElement.GetProperty("Suggestions"); Assert.NotEmpty(suggestions.EnumerateArray());
            string id = suggestions[0].GetProperty("Identity").GetString();
            var export = Run("aliases", "suggest", "--image", image, "--select", id);
            Assert.Equal(0, export.Code);
            Assert.NotNull(AliasConfigurationCompiler.Compile(DesktopTomlReader.Parse("aliases.toml", Encoding.UTF8.GetBytes(export.Out)), out var error)); Assert.Null(error);
            Assert.Equal(2, Run("aliases", "suggest", "--image", image, "--output", Path.Combine(root, "unselected.toml")).Code);
            Assert.Equal(3, Run("aliases", "suggest", "--image", image, "--select", "unknown").Code);
        }
        [Theory]
        [InlineData("schema=1\ntaskbar={labels=false}\n")]
        [InlineData("schema=1\n[appearance]\nopacity=0.9\n")]
        public void CanonicalExportPreservesInlineAndFloatingPointValues(string source)
        {
            Write("desktop.toml", source);
            var result = Run("config", "export", "--config", root, "--file", "desktop.toml", "--json");
            Assert.Equal(0, result.Code);
            using var json = JsonDocument.Parse(result.Out);
            Assert.Contains("schema", json.RootElement.GetProperty("toml").GetString());
        }
        [Theory]
        [InlineData("commands", "list", "--config", "x")]
        [InlineData("widgets", "list", "--file", "desktop.toml")]
        [InlineData("config", "validate", "--output", "x")]
        [InlineData("config", "validate", "--config", "--json")]
        public void OptionScopesFailClosed(string a, string b, string c, string d) => Assert.Equal(2, Run(a, b, c, d).Code);
        [Fact]
        public void TextListingsAndValidationHaveNoJsonEnvelope()
        {
            Assert.StartsWith("catalog.launch", Run("commands", "list").Out);
            Assert.StartsWith("action-center", Run("widgets", "list").Out);
            Assert.StartsWith("valid:", Run("config", "validate", "--config", root).Out);
            Assert.Equal(2, Run("config", "validate", "--config", root, "--config", root).Code);
            Assert.Equal(2, Run("config", "validate", "--config", "relative").Code);
        }
        [Fact]
        public void NonportableMenuFolderNeverWritesOrDisclosesPath()
        {
            Write("menus.toml", "schema=1\n[[menu]]\nid='main'\nsource='folder:synthetic'\n[[folder]]\nid='synthetic'\npath='C:\\Private\\Docs'\n");
            var result = Run("config", "export", "--config", root, "--file", "menus.toml");
            Assert.Equal(3, result.Code); Assert.Contains("nonportable", result.Error); Assert.DoesNotContain("Private", result.Error);
        }
        [Fact]
        public void NonportableScreenNeverExportsHardwareIdentity()
        {
            Write("desktop.toml", "schema=1\n[menubar]\nmonitor='screen-CANARY'\n");
            var result = Run("config", "export", "--config", root, "--file", "desktop.toml");
            Assert.Equal(3, result.Code); Assert.DoesNotContain("CANARY", result.Error);
        }
        [Fact]
        public void DiscoverySelectedJsonAndExplicitFileAreMergeableAndSafe()
        {
            string image = Path.Combine(root, "DistinctTool.exe"); File.Copy(typeof(DesktopOfflineCliTests).Assembly.Location, image);
            using var report = JsonDocument.Parse(Run("aliases", "suggest", "--image", image, "--json").Out);
            string id = report.RootElement.GetProperty("Suggestions")[0].GetProperty("Identity").GetString();
            var json = Run("aliases", "suggest", "--image", image, "--select", id, "--json");
            using var export = JsonDocument.Parse(json.Out); Assert.Contains("aliases.exe", export.RootElement.GetProperty("toml").GetString());
            string destination = Path.Combine(root, "proposal.toml");
            Assert.Equal(0, Run("aliases", "suggest", "--image", image, "--select", id, "--output", destination, "--json").Code);
            Assert.DoesNotContain(root, File.ReadAllText(destination));
            Assert.NotEmpty(Run("aliases", "suggest", "--image", image).Out);
        }
        [Theory]
        [InlineData("existing.toml:stream")]
        [InlineData("NUL")]
        [InlineData("con.toml")]
        [InlineData("COM1")]
        [InlineData("LPT9.txt")]
        [InlineData("output.")]
        [InlineData("output ")]
        [InlineData("CON .txt")]
        [InlineData("COM¹")]
        [InlineData("LPT²")]
        [InlineData("COM³.txt")]
        public void ExportRejectsStreamsDevicesAndNormalizedLeaves(string leaf)
        {
            Write("existing.toml", "retained");
            var result = Run("config", "export", "--config", root, "--file", "aliases.toml", "--output", Path.Combine(root, leaf));
            Assert.Equal(4, result.Code); Assert.Equal("retained", File.ReadAllText(Path.Combine(root, "existing.toml")));
            Assert.Single(Directory.GetFiles(root));
        }
        [Fact]
        public void AliasExportIgnoresUnrelatedMonitorPortability()
        {
            Write("desktop.toml", "schema=1\n[menubar]\nmonitor='screen-CANARY'\n");
            Assert.Equal(0, Run("config", "export", "--config", root, "--file", "aliases.toml").Code);
        }
        [Theory]
        [InlineData("C:\\Private\\Tool.exe")]
        [InlineData("Open C:/Private/Tool.exe")]
        [InlineData("\\\\server\\private\\Tool")]
        [InlineData("Open //server/private/Tool")]
        public void ExportRefusesEmbeddedAbsolutePathsWithoutEcho(string label)
        {
            Write("menus.toml", "schema=1\n[[menu]]\nid='main'\nlabel='" + label + "'\nitems=[]\n");
            string destination = Path.Combine(root, "never.toml");
            var result = Run("config", "export", "--config", root, "--file", "menus.toml", "--output", destination);
            Assert.Equal(3, result.Code); Assert.Contains("nonportable-value", result.Error);
            Assert.DoesNotContain("Private", result.Error); Assert.DoesNotContain("server", result.Error); Assert.False(File.Exists(destination));
        }
        [Theory]
        [InlineData("'C:\\Private\\Docs'")]
        [InlineData("'//server/private/'")]
        public void ClockLiteralPathsCannotEscapeThroughPortableExport(string format)
        {
            Write("desktop.toml", "schema=1\n[clock]\nformat=\"" + format.Replace("\\", "\\\\") + "\"\n");
            var result = Run("config", "export", "--config", root, "--file", "desktop.toml");
            Assert.Equal(3, result.Code); Assert.DoesNotContain("Private", result.Error); Assert.Empty(result.Out);
        }
        [Fact]
        public void OrdinaryDateSlashesAndMenuLabelsRemainPortable()
        {
            Write("desktop.toml", "schema=1\n[clock]\ndate='yyyy/MM/dd'\n");
            Assert.Equal(0, Run("config", "export", "--config", root, "--file", "desktop.toml").Code);
            Write("menus.toml", "schema=1\n[[menu]]\nid='main'\nlabel='Tools / Files'\nitems=[]\n");
            Assert.Equal(0, Run("config", "export", "--config", root, "--file", "menus.toml").Code);
        }
        [Fact]
        public void MissingMenusRemainDefaultsAndCannotBecomeInvalidEmptyExport()
        {
            string destination = Path.Combine(root, "never.toml");
            var result = Run("config", "export", "--config", root, "--file", "menus.toml", "--output", destination);
            Assert.Equal(3, result.Code); Assert.Contains("missing-menu-not-exportable", result.Error); Assert.False(File.Exists(destination));
        }
    }
}
