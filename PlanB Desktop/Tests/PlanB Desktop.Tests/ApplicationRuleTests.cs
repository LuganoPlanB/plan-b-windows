// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class ApplicationRuleTests
    {
        private static RuleDocument Parse(string body)
        {
            var value = Parse(body, out var error); Assert.Null(error); Assert.NotNull(value); return value;
        }
        private static RuleDocument Parse(string body, out ConfigurationDiagnostic error) =>
            RuleConfigurationCompiler.Compile(DesktopTomlReader.Parse("rules.toml", Encoding.UTF8.GetBytes("schema=1\n" + body)), out error);
        private const string Example = "[[rules]]\nmatch.executable=['Code.exe','devenv.exe']\ngroup='Editors'\npreviews=false";

        [Theory]
        [InlineData("Code.exe", true)][InlineData("CODE.EXE", true)][InlineData("devenv.exe", true)]
        [InlineData("OtherEditor.exe", false)][InlineData(null, false)]
        public void PlanExampleMatchesIdentityEvenWhenTwoAppsShareAnAlias(string executable, bool matches)
        {
            var document = Parse(Example);
            var aliases = new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor", ["OtherEditor.exe"] = "Editor" });
            var names = new AppNameResolver(aliases);
            Assert.Equal("Editor", names.Resolve(new(ExecutableLeaf: "Code.exe")).Label);
            Assert.Equal("Editor", names.Resolve(new(ExecutableLeaf: "OtherEditor.exe")).Label);
            var result = document.Resolve(new(executable), "Saved", "Safe", true);
            Assert.Equal(matches ? "Editors" : "Saved", result.Group.Value);
            Assert.Equal(!matches && executable != null, result.Previews.Value);
            Assert.Equal(matches ? 1 : (int?)null, result.Group.RuleIndex);
            // Missing identity is conservatively denied by the privacy rule.
            if (executable == null) Assert.False(result.Previews.Value);
        }

        [Fact]
        public void EachPropertyTakesItsFirstMatchingAssignmentThenCatalogThenDefault()
        {
            var document = Parse(Example + "\n[[rules]]\nmatch.executable=['Code.exe']\ncategory='Work'\ngroup='Later'\ntaskbar=false\npreviews=true");
            var value = document.Resolve(new("Code.exe"), "Saved", "Safe", true);
            Assert.Equal(new RuleValue<string>("Work", 2), value.Category);
            Assert.Equal(new RuleValue<string>("Editors", 1), value.Group);
            Assert.Equal(new RuleValue<bool>(false, 2), value.Taskbar);
            Assert.Equal(new RuleValue<bool>(false, 1), value.Previews);
            var unrelated = document.Resolve(new("other.exe"), null, "Safe", true);
            Assert.Null(unrelated.Category.Value); Assert.Equal("Safe", unrelated.Group.Value);
            Assert.True(unrelated.Taskbar.Value); Assert.True(unrelated.Previews.Value);
        }

        [Theory]
        [InlineData("Code.exe", "Vendor!One", true)]
        [InlineData("code.EXE", "Vendor!Two", true)]
        [InlineData("Code.exe", "vendor!One", false)]
        [InlineData("other.exe", "Vendor!One", false)]
        [InlineData(null, "Vendor!One", false)]
        [InlineData("Code.exe", null, false)]
        public void MatchFieldsAreAndListsAreOrWithOpaqueAumids(string executable, string aumid, bool matches)
        {
            var document = Parse("[[rules]]\nmatch={executable=['Code.exe','devenv.exe'],aumid=['Vendor!One','Vendor!Two']}\ntaskbar=false");
            Assert.Equal(!matches, document.Resolve(new(executable, aumid), null, "Safe", true).Taskbar.Value);
        }

        [Theory]
        [InlineData("ApplicationFrameHost.exe")][InlineData("RuntimeBroker.exe")][InlineData("dotnet.exe")]
        public void HostedAppsNeverInheritHostRules(string host)
        {
            var document = Parse($"[[rules]]\nmatch.executable=['{host}']\ngroup='Host'\n[[rules]]\nmatch.aumid=['Vendor!One']\ngroup='Child'");
            Assert.Equal("Child", document.Resolve(new(host, "Vendor!One"), null, "Safe", true).Group.Value);
            Assert.Equal("Safe", document.Resolve(new(host, "Vendor!Two"), null, "Safe", true).Group.Value);
        }

        [Theory]
        [InlineData(false, false)][InlineData(false, true)][InlineData(true, false)][InlineData(true, true)]
        public void GlobalOffAndPendingIdentityDominatePreviewAssignments(bool global, bool pending)
        {
            var document = Parse("[[rules]]\nmatch.executable=['Code.exe']\npreviews=true\n[[rules]]\nmatch.executable=['Secret.exe']\npreviews=false");
            Assert.Equal(global && !pending, document.Resolve(new("Code.exe"), null, "Safe", global, pending).Previews.Value);
            Assert.False(document.Resolve(null, null, "Safe", global).Previews.Value);
            Assert.False(document.Resolve(new("ApplicationFrameHost.exe"), null, "Safe", global).Previews.Value);
            Assert.Equal(global, RuleDocument.Default.Resolve(null, null, "Safe", global).Previews.Value);
        }

        [Theory]
        [InlineData("[[rules]]\ngroup='Editors'", "empty-match")]
        [InlineData("[[rules]]\nmatch.executable=[]\ngroup='Editors'", "invalid-match")]
        [InlineData("[[rules]]\nmatch.executable=['Code.exe']", "empty-assignment")]
        [InlineData("[[rules]]\nmatch.title=['tab-CANARY']\ngroup='Editors'", "unknown-rule-field")]
        [InlineData("[[rules]]\nmatch.tab=['tab-CANARY']\ngroup='Editors'", "unknown-rule-field")]
        [InlineData("[[rules]]\nmatch.executable=['*.exe']\ngroup='Editors'", "invalid-match")]
        [InlineData("[[rules]]\nmatch.executable=['Code.exe','CODE.EXE']\ngroup='Editors'", "duplicate-match")]
        [InlineData("[[rules]]\nmatch.executable='Code.exe'\ngroup='Editors'", "invalid-match")]
        [InlineData("[[rules]]\nmatch.executable=[42]\ngroup='Editors'", "invalid-match")]
        [InlineData("[[rules]]\nmatch.aumid=['Vendor!One']\npreviews='false'", "wrong-type")]
        [InlineData("[[rules]]\nmatch.aumid=['Vendor!One']\ntaskbar=1", "wrong-type")]
        [InlineData("[[rules]]\nmatch.aumid=['Vendor!One']\nname='tab-CANARY'", "unknown-rule-field")]
        [InlineData("[[rules]]\nmatch.aumid=['Vendor!One']\ngroup='\u202Etab-CANARY'", "invalid-rule-label")]
        [InlineData("[[rules]]\nmatch.aumid=['Vendor!One']\ngroup='  Editors  '", "invalid-rule-label")]
        [InlineData("[rules]\nmatch.executable=['Code.exe']\ngroup='Editors'", "unknown-section")]
        [InlineData("rules=[]", "unknown-key")]
        [InlineData("[[rules]]\n'match.executable'=['Code.exe']\ngroup='Editors'", "unknown-rule-field")]
        [InlineData("[[rules]]\nmatch={}\n'match.executable'=['Code.exe']\ngroup='Editors'", "empty-match")]
        [InlineData("[[rules]]\nmatch.aumid=['Vendor!One']\ncommand='tab-CANARY'", "unknown-rule-field")]
        public void UnsupportedOrAmbiguousDataFailsWithoutEchoingPrivateValues(string body, string code)
        {
            Assert.Null(Parse(body, out var error)); Assert.Equal(code, error.Code);
            Assert.Equal("rules.toml", error.File); Assert.True(error.Line > 0 && error.Column > 0);
            Assert.DoesNotContain("tab-CANARY", error.ToString()); Assert.DoesNotContain("Budget-private", error.ToString());
        }

        [Fact]
        public void UnknownImageCanOnlyRevokeAStillUndecidedPreview()
        {
            const string deny = "[[rules]]\nmatch.executable=['Editor.exe']\npreviews=false\ngroup='Hidden'\n";
            const string allow = "[[rules]]\nmatch.aumid=['Vendor!One']\npreviews=true\n";
            var partial = new RuleIdentity(null, "Vendor!One");
            Assert.False(Parse(deny).Resolve(partial, null, null, true).Previews.Value);
            Assert.False(Parse(deny + allow).Resolve(partial, null, null, true).Previews.Value);
            Assert.Null(Parse(deny).Resolve(partial, null, null, true).Group.Value);
            Assert.Equal(new RuleValue<bool>(true, 1), Parse(allow + deny).Resolve(partial, null, null, true).Previews);
            var both = Parse("[[rules]]\nmatch.executable=['Editor.exe']\nmatch.aumid=['Vendor!Two']\npreviews=false");
            Assert.True(both.Resolve(partial, null, null, true).Previews.Value);
            Assert.True(Parse(deny).Resolve(new("ApplicationFrameHost.exe", "Vendor!One"), null, null, true).Previews.Value);
        }

        [Fact]
        public void CategoriesRequireAnExactExplicitCatalogReference()
        {
            var document = Parse("[[rules]]\nmatch.executable=['Code.exe']\ncategory='Work'");
            Assert.Null(document.ValidateCategories(new[] { "Work" }));
            var error = document.ValidateCategories(new[] { "work" });
            Assert.Equal("unknown-category", error.Code); Assert.Equal("rules.category", error.Key); Assert.Equal(2, error.Line);
            Assert.Equal("unknown-category", document.ValidateCategories(null).Code);
            var explicitChoice = Parse("[[rules]]\nmatch.executable=['Code.exe']\ncategory='Office'\ngroup='Windows'");
            Assert.Null(explicitChoice.ValidateCategories(new[] { "Office" }));
            Assert.Equal("Windows", explicitChoice.Resolve(new("Code.exe"), null, "Safe", true).Group.Value);
        }

        [Fact]
        public void DefaultsReadFailuresAndImmutableSnapshotsHaveNoWindowTextContract()
        {
            Assert.Same(RuleDocument.Default, RuleConfigurationCompiler.Compile(null, out _));
            Assert.Same(RuleDocument.Default, RuleConfigurationCompiler.Compile(new(Missing: true), out _));
            var failure = new ConfigurationDiagnostic("rules.toml", 1, 1, "$", "read-failed");
            Assert.Null(RuleConfigurationCompiler.Compile(new(Diagnostic: failure), out var error)); Assert.Same(failure, error);
            var document = Parse(Example);
            Assert.Throws<NotSupportedException>(() => ((IList<ApplicationRule>)document.Rules).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<string>)document.Rules[0].Executables).Clear());
            Assert.Equal(new[] { "ExactAumid", "ExecutableLeaf" }, typeof(RuleIdentity).GetProperties().Select(p => p.Name).OrderBy(n => n).ToArray());
            Assert.Equal("RuleIdentity", new RuleIdentity("Code.exe", "Vendor!One").ToString());
        }

        [Fact]
        public void CandidateValidatesAllFilesAndCannotPublishBeforeConsumer()
        {
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            var files = new Dictionary<string, TomlReadResult> {
                ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=1\ntaskbar.labels=false")),
                ["rules.toml"] = DesktopTomlReader.Parse("rules.toml", Encoding.UTF8.GetBytes("schema=1\n" + Example)) };
            var candidate = DesktopConfigurationCompiler.Compile(files, owner);
            Assert.True(candidate.Success); Assert.Single(candidate.Rules.Rules); Assert.True(candidate.NeedsRuleConsumer);
            Assert.Equal("rules-consumer-unavailable", candidate.BindingDiagnostic.Code);
            Assert.False(candidate.Apply(owner).Applied); Assert.True(owner.Effective.ShowTaskbarLabels);
            using var consumer = RuleConfigurationState.Bind(document => document.ValidateCategories(Array.Empty<string>()));
            Assert.True(candidate.Apply(owner).Applied); Assert.Same(candidate.Rules, RuleConfigurationState.Current);
            files["rules.toml"] = DesktopTomlReader.Parse("rules.toml", Encoding.UTF8.GetBytes("schema=1\n[[rules]]\ngroup='Editors'"));
            Assert.Equal("empty-match", DesktopConfigurationCompiler.Compile(files, owner).Diagnostic.Code);
            var reset = DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult>(), owner);
            Assert.True(reset.Apply(owner).Applied); Assert.Same(RuleDocument.Default, RuleConfigurationState.Current);
        }

        [Fact]
        public void UnknownCategoryCannotPublishAnyPartOfTheCandidate()
        {
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            using var consumer = RuleConfigurationState.Bind(document => document.ValidateCategories(new[] { "Work" }));
            var files = new Dictionary<string, TomlReadResult> {
                ["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=1\ntaskbar.labels=false")),
                ["rules.toml"] = DesktopTomlReader.Parse("rules.toml", Encoding.UTF8.GetBytes("schema=1\n[[rules]]\nmatch.executable=['Code.exe']\ncategory='Unknown'")) };
            var candidate = DesktopConfigurationCompiler.Compile(files, owner);
            Assert.True(candidate.Success); Assert.Equal("unknown-category", candidate.BindingDiagnostic.Code);
            var prior = RuleConfigurationState.Current;
            Assert.False(candidate.Apply(owner).Applied); Assert.True(owner.Effective.ShowTaskbarLabels);
            Assert.Same(prior, RuleConfigurationState.Current);
        }

        [Fact]
        public void RuleConsumerAndNotificationsFollowTheConfigurationLifetime()
        {
            var document = Parse(Example);
            var sentinel = new ConfigurationDiagnostic("rules.toml", 1, 1, "rules", "synthetic-rejection");
            var first = RuleConfigurationState.Bind(_ => sentinel);
            var second = RuleConfigurationState.Bind(_ => null);
            Assert.True(RuleConfigurationState.Ready); Assert.Null(RuleConfigurationState.Validate(document));
            first.Dispose(); // A retired consumer cannot reappear after a newer one exits.
            second.Dispose(); second.Dispose();
            Assert.False(RuleConfigurationState.Ready);
            Assert.Equal("rules-consumer-unavailable", RuleConfigurationState.Validate(document).Code);
            Assert.Null(RuleConfigurationState.Validate(null));
            int calls = 0;
            EventHandler handler = (_, _) => calls++;
            RuleConfigurationState.Changed += handler;
            try { foreach (var notification in RuleConfigurationState.Notifications()) notification.Run(new Settings()); }
            finally { RuleConfigurationState.Changed -= handler; }
            Assert.Equal(1, calls);
            using (RuleConfigurationState.Bind(_ => sentinel)) Assert.Same(sentinel, RuleConfigurationState.Validate(document));
        }
    }
}
