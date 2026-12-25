// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PlanBDesktop.Common;
using ManagedShell.AppBar;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Configuration startup")]
    public sealed class SettingsStartupTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "PlanB-Startup-" + Guid.NewGuid());
        private readonly ApplicationProfile profile;
        private string Config => Path.Combine(profile.RoamingDirectory, "config");
        public SettingsStartupTests()
        {
            profile = new(Path.Combine(directory, "local"), Path.Combine(directory, "roaming"));
            profile.EnsureDirectories();
        }
        public void Dispose() => Directory.Delete(directory, true);
        private void Write(string name, string text)
        {
            Directory.CreateDirectory(Config);
            File.WriteAllText(Path.Combine(Config, name), text);
        }
        private static bool Valid(Settings value) => SettingsValidation.RequiredFields(value.Theme, value.PlanBMenuHotKey);
        private SettingsFile<Settings> Open() => new(profile.SettingsFile, new Settings(), Valid);
        private SettingsStartup Startup(SettingsFile<Settings> file) => new(() => new(file.Settings, file.LoadedProperties, value => file.Settings = value), Config);
        private Dictionary<string, string> Tree() => Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(directory, p), p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));
        private void AssertTree(Dictionary<string, string> before) => Assert.Equal(before.OrderBy(p => p.Key), Tree().OrderBy(p => p.Key));

        [Fact]
        public void AbsentConfigStartsWithExactLegacyPreferencesAndDoesNotCreateDirectory()
        {
            File.WriteAllText(profile.SettingsFile, "{\"TaskbarMode\":234,\"TaskbarGroupingStyle\":235,\"Theme\":\"Synthetic\"}");
            var before = Tree();
            var file = Open();
            var startup = Startup(file);
            var settings = startup.Value;
            using var owner = settings.Configuration;
            Assert.Same(settings, startup.Value);
            Assert.Same(settings, startup.Published);
            Assert.Null(startup.Diagnostic);
            Assert.Equal(234, settings.TaskbarMode);
            Assert.Equal(235, settings.TaskbarGroupingStyle);
            Assert.Equal("Synthetic", settings.Theme);
            Assert.False(Directory.Exists(Config));
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            AssertTree(before);
        }

        [Fact]
        public void AliasesPublishBeforeFirstSettingsConsumerWithoutRewritingProfileOrCatalog()
        {
            var previous = ApplicationAliases.Current;
            try
            {
                Write("aliases.toml", "schema=1\n[aliases.exe]\n'Code.exe'='Editor'\n[aliases.aumid]\n'Example_abc!Draw'='制作'");
                File.WriteAllText(profile.AppGrabberFile, "synthetic imported menu");
                var before = Tree();
                var resolver = new AppNameResolver();
                var file = Open(); var startup = Startup(file);
                using var owner = startup.Value.Configuration;
                Assert.Null(startup.Diagnostic);
                Assert.Equal("Editor", resolver.Resolve(new(ExecutableLeaf: "CODE.EXE")).Label);
                Assert.Equal("制作", resolver.Resolve(new("Example_abc!Draw", "ApplicationFrameHost.exe")).Label);
                AssertTree(before);
            }
            finally { ApplicationAliases.Publish(previous); }
        }

        [Theory]
        [InlineData("schema=1\ntaskbar.labels=Budget-private-2026.xlsx")]
        [InlineData("schema=1\ntaskbar.labels='Budget-private-2026.xlsx'")]
        [InlineData("schema=1\ntaskbar.labels=false\nclock={format='Budget-private-2026.xlsx%'}")]
        [InlineData("schema=1\nmenubar.position='top'\nmenubar.autohide=true\ntaskbar.position='top'\ntaskbar.autohide=true")]
        public void BadStartupUsesUnchangedLegacyPreferencesAndSafeLocatedDiagnostic(string text)
        {
            File.WriteAllText(profile.SettingsFile, "{\"Theme\":\"Synthetic\",\"ShowTaskbarLabels\":true}");
            Write("desktop.toml", text);
            var before = Tree();
            var appearance = AppearanceConfigurationState.Current;
            var file = Open();
            var startup = Startup(file);
            using var owner = startup.Value.Configuration;
            Assert.Equal("Synthetic", startup.Value.Theme);
            Assert.True(startup.Value.ShowTaskbarLabels);
            Assert.False(startup.Value.EnableMenuBarAutoHide);
            Assert.Same(appearance, AppearanceConfigurationState.Current);
            Assert.NotNull(startup.Diagnostic);
            Assert.Equal("desktop.toml", startup.Diagnostic.File);
            Assert.True(startup.Diagnostic.Line > 1);
            Assert.True(startup.Diagnostic.Column > 0);
            Assert.DoesNotContain("Budget-private", startup.Diagnostic.ToString());
            Assert.DoesNotContain(directory, startup.Diagnostic.ToString());
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            AssertTree(before);
        }

        [Fact]
        public Task InlineClockStartupWaitsForRuntimeThenPublishesWithoutWritingPreferences() => Sta(() =>
        {
            var aliases = ApplicationAliases.Current; var menus = MenuConfigurationState.Current;
            var bars = BarConfigurationState.Current; var bindings = BindingConfigurationState.Current;
            var rules = RuleConfigurationState.Current; var appearance = AppearanceConfigurationState.Current;
            try
            {
                Assert.False(AppearanceConfigurationState.Ready);
                File.WriteAllText(profile.SettingsFile, "{\"Theme\":\"Synthetic\",\"ShowTaskbarLabels\":true,\"TimeFormat\":\"ss\",\"DateFormat\":\"yyyy\"}");
                Write("desktop.toml", "schema=1\ntaskbar.labels=false\nclock={format='HH:mm',date='ddd dd MMM WW'}");
                var before = Tree(); var file = Open(); var startup = Startup(file);
                var settings = startup.Value; using var owner = settings.Configuration;
                Assert.Null(startup.Diagnostic);
                Assert.NotNull(owner.PendingStartupCandidate);
                Assert.True(owner.PendingStartupCandidate.NeedsAppearanceConsumer);
                Assert.Equal("HH:mm", owner.PendingStartupCandidate.Appearance.ClockFormat);
                Assert.Equal("ddd dd MMM WW", owner.PendingStartupCandidate.Appearance.ClockDate);
                Assert.True(settings.ShowTaskbarLabels);
                Assert.Same(appearance, AppearanceConfigurationState.Current);
                var resources = new ResourceDictionary { ["MediumFontSize"] = 12d, ["SmallFontSize"] = 10d, ["LargeFontSize"] = 14d };
                using var runtime = new AppearanceRuntime(resources, Dispatcher.CurrentDispatcher, () => { }, () => 1, () => false, false);
                Assert.False(owner.PendingStartupCandidate.NeedsAppearanceConsumer);
                Assert.Null(owner.CompleteStartupCandidate());
                Assert.Null(startup.Diagnostic); Assert.Null(owner.PendingStartupCandidate);
                Assert.False(settings.ShowTaskbarLabels);
                Assert.Equal("HH:mm", AppearanceConfigurationState.Current.ClockFormat);
                Assert.Equal("ddd dd MMM WW", AppearanceConfigurationState.Current.ClockDate);
                Assert.NotNull(runtime.Overlay);
                Assert.Equal("ss", settings.TimeFormat); Assert.Equal("yyyy", settings.DateFormat);
                Assert.True(file.Flush(TimeSpan.FromSeconds(5))); AssertTree(before);
            }
            finally
            {
                ApplicationAliases.Stage(aliases); MenuConfigurationState.Stage(menus); BarConfigurationState.Stage(bars);
                BindingConfigurationState.Stage(bindings); RuleConfigurationState.Stage(rules); AppearanceConfigurationState.Stage(appearance);
            }
        });

        private static Task Sta(Action action)
        {
            var result = new TaskCompletionSource();
            var thread = new Thread(() => { try { action(); result.SetResult(); } catch (Exception error) { result.SetException(error); } finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); } });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); return result.Task;
        }

        [Fact]
        public void ValidStartupOverridesJsonWithoutPersistingThenUnrelatedUiEditKeepsBaseValues()
        {
            const string original = "{\"ShowTaskbarLabels\":true,\"EnableTaskbarThumbnails\":true}";
            File.WriteAllText(profile.SettingsFile, original);
            File.WriteAllText(profile.AppGrabberFile, "synthetic-programs");
            File.WriteAllText(profile.StacksFile, "synthetic-stacks");
            Write("desktop.toml", "schema=1\ntaskbar.labels=false\ntaskbar.thumbnails=false");
            var before = Tree();
            var file = Open();
            var startup = Startup(file);
            using var owner = startup.Value.Configuration;
            Assert.False(startup.Value.ShowTaskbarLabels);
            Assert.False(startup.Value.EnableTaskbarThumbnails);
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            AssertTree(before);
            startup.Value.Theme = "EditedSynthetic";
            Assert.True(file.Flush(TimeSpan.FromSeconds(5)));
            var saved = JsonSerializer.Deserialize<Settings>(File.ReadAllText(profile.SettingsFile));
            Assert.True(saved.ShowTaskbarLabels);
            Assert.True(saved.EnableTaskbarThumbnails);
            Assert.Equal("EditedSynthetic", saved.Theme);
            Assert.Equal(original, File.ReadAllText(profile.SettingsFile + ".bak"));
            foreach (var entry in before.Where(e => e.Key != Path.GetRelativePath(directory, profile.SettingsFile)))
                Assert.Equal(entry.Value, Tree()[entry.Key]);
            Assert.True(owner.Apply(null).Applied);
            Assert.True(startup.Value.ShowTaskbarLabels);
            Assert.True(startup.Value.EnableTaskbarThumbnails);
        }

        [Theory]
        [InlineData("aliases.toml", "schema=1\n[aliases.exe]\n'Code.exe'='' ")]
        [InlineData("menus.toml", "schema=1")]
        [InlineData("keybindings.toml", "schema=1\n[keybindings]\n'Ctrl+A'=42")]
        [InlineData("rules.toml", "schema=1\n[[rules]]\ngroup='Editors'")]
        [InlineData("rules.toml", "schema=1\nrules=[")]
        public void EveryPresentFileValidatesBeforeAnyStartupOverride(string name, string text)
        {
            Write("desktop.toml", "schema=1\ntaskbar.labels=false");
            Write(name, text);
            var before = Tree();
            var startup = Startup(Open());
            using var owner = startup.Value.Configuration;
            Assert.True(startup.Value.ShowTaskbarLabels);
            Assert.Equal(name, startup.Diagnostic.File);
            AssertTree(before);
        }

        [Fact]
        public void ProtectedJsonRecoveryAndInvalidTomlNeverEnableAutomaticWrites()
        {
            const string original = "{\"$version\":99}";
            File.WriteAllText(profile.SettingsFile, original);
            Write("desktop.toml", "schema=2");
            var before = Tree();
            var file = Open();
            var startup = Startup(file);
            using var owner = startup.Value.Configuration;
            Assert.NotNull(startup.Diagnostic);
            Assert.Equal("Default", startup.Value.Theme);
            startup.Value.Theme = "TransientSynthetic";
            Assert.False(file.Flush(TimeSpan.FromSeconds(5)));
            AssertTree(before);
        }

        [Theory]
        [InlineData("relative")]
        [InlineData(@"\\server-must-not-connect\share\config")]
        public void RedirectedOrInvalidRootYieldsDiagnosticAndLegacyDefaultsWithoutConnecting(string root)
        {
            var settings = new Settings { Theme = "Synthetic", ShowTaskbarLabels = true };
            var startup = new SettingsStartup(() => new(settings, null, _ => throw new Exception("Unexpected save")), root);
            using var owner = startup.Value.Configuration;
            Assert.Same(settings, startup.Value);
            Assert.Equal("Synthetic", settings.Theme);
            Assert.True(settings.ShowTaskbarLabels);
            Assert.Equal("configuration-root-invalid", startup.Diagnostic.Code);
            Assert.DoesNotContain("server-must-not-connect", startup.Diagnostic.ToString());
        }

        [Fact]
        public async Task FirstReadersWaitForOneCompleteConfiguredPublication()
        {
            Write("desktop.toml", "schema=1\ntaskbar.labels=false\nmenubar.position='bottom'");
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            using var secondEntered = new ManualResetEventSlim();
            int calls = 0;
            SettingsConfiguration owner = null;
            var startup = new SettingsStartup(() =>
            {
                Interlocked.Increment(ref calls);
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Startup gate not released");
                return owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            }, Config);
            Task<Settings> first = null, second = null;
            try
            {
                first = Task.Run(() => startup.Value);
                Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
                Assert.Null(startup.Published);
                second = Task.Run(() => { secondEntered.Set(); return startup.Value; });
                Assert.True(secondEntered.Wait(TimeSpan.FromSeconds(5)));
                Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(100)));
                release.Set();
                await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(1, calls);
                var firstValue = await first;
                var secondValue = await second;
                Assert.Same(firstValue, secondValue);
                Assert.False(secondValue.ShowTaskbarLabels);
                Assert.Equal(AppBarEdge.Bottom, secondValue.MenuBarEdge);
                Assert.NotNull(secondValue.Configuration);
            }
            finally
            {
                release.Set();
                var tasks = new Task[] { first, second }.Where(t => t != null).ToArray();
                await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
                owner?.Dispose();
            }
        }
    }
}
