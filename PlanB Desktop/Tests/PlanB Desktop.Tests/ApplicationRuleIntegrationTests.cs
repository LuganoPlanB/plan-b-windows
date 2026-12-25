// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Taskbar.SupportingClasses;
using PlanBDesktop.Tests.Fixtures;
using ManagedShell.WindowsTasks;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class ApplicationRuleIntegrationTests
    {
        [Theory]
        [InlineData("C:\\Apps\\Code.exe", "c:\\apps\\CODE.EXE", null, true)]
        [InlineData("Code.exe", "C:\\Apps\\Code.exe", null, false)]
        [InlineData("C:\\Other\\Code.exe", "C:\\Apps\\Code.exe", null, false)]
        [InlineData("Vendor!One", "C:\\Apps\\ApplicationFrameHost.exe", "Vendor!One", true)]
        [InlineData("Vendor!Two", "C:\\Apps\\ApplicationFrameHost.exe", "Vendor!One", false)]
        [InlineData("C:\\Apps\\ApplicationFrameHost.exe", "C:\\Apps\\ApplicationFrameHost.exe", "Vendor!One", false)]
        [InlineData(null, null, null, false)]
        [InlineData("Vendor!One", null, "vendor!One", false)]
        public void StableTargetsDoNotInheritAnAliasBasenameOrHost(string target, string image, string aumid, bool matches)
        {
            Assert.Equal(matches, StableTaskIdentity.Matches(target, image, aumid));
            Assert.Equal("Safe", StableTaskIdentity.Group(null, null, "Safe"));
            Assert.Equal("Safe", StableTaskIdentity.Group("ApplicationFrameHost.exe", null, "Safe"));
            string key = StableTaskIdentity.Group(image, aumid, "Safe");
            Assert.DoesNotContain("\\", key); Assert.DoesNotContain("Vendor!", key);
        }

        [Fact]
        public void PinsAndCategoriesPreferExactAumidAndIgnoreTitleChurn() => OnSta(path =>
        {
            const string xml = "<CategoryList><Category Name='Quick Launch' Type='3'><Application><Name>Editor</Name><Path>C:\\Apps\\Code.exe</Path><Target>C:\\Apps\\Code.exe</Target></Application><Application><Name>Editor</Name><Path>appx:Vendor!One</Path><Target>Vendor!One</Target></Application></Category><Category Name='Work'><Application><Name>Editor</Name><Path>appx:Vendor!One</Path><Target>Vendor!One</Target></Application></Category><Category Name='Other'><Application><Name>Editor</Name><Path>C:\\Apps\\Code.exe</Path><Target>C:\\Apps\\Code.exe</Target></Application></Category></CategoryList>";
            File.WriteAllText(path, xml); File.WriteAllText(path + ".bak", xml);
            using var catalog = new AppGrabberService(path);
            using var pins = new QuickLaunchManager(catalog, new Settings());
            var window = Window("C:\\Apps\\Code.exe", "Vendor!One");
            Assert.Equal("Vendor!One", pins.GetQuickLaunchApplicationInfo(window).Target);
            Assert.Equal("Work", AppGrabberTaskCategoryProvider.CatalogCategory(catalog, window.WinFileName, window.AppUserModelID));
            foreach (var canary in AppNamePrivacyFixtures.Canaries)
            {
                Field(window, "_title", canary.UnsafeProjection + " Editor"); window.OnPropertyChanged("Title");
                Assert.Equal("Vendor!One", pins.GetQuickLaunchApplicationInfo(window).Target);
            }
            var unrelated = Window("C:\\Different\\Other.exe", "Vendor!Other"); Field(unrelated, "_title", "Editor");
            Assert.Null(pins.GetQuickLaunchApplicationInfo(unrelated));
            Assert.Null(AppGrabberTaskCategoryProvider.CatalogCategory(catalog, unrelated.WinFileName, unrelated.AppUserModelID));
            Assert.Equal(xml, File.ReadAllText(path)); Assert.Equal(xml, File.ReadAllText(path + ".bak"));
        });

        [Theory]
        [InlineData(false)][InlineData(true)]
        public async Task VerifiedIdentityPublicationScopesChangesAndClosesPendingPreviewPermission(bool processFallback)
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            if (processFallback) { rig.State.ProcessAumid = rig.State.Aumid; rig.State.Aumid = null; }
            var first = new object(); var second = new object();
            var members = new ObservableCollection<object> { first, second };
            var prior = RuleConfigurationState.Current;
            Publish("[[rules]]\nmatch.aumid=['Example_abc!Draw']\ngroup='Editors'\ntaskbar=false\npreviews=false");
            try
            {
                using var names = new TaskDisplayNames(members, rig.Service, _ => (IntPtr)7, ui);
                Assert.False(names.ResolveRules(first).Previews.Value);
                Assert.True(names.ResolveRules(first).Taskbar.Value);
                await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                Assert.False(names.ResolveRules(first).Taskbar.Value);
                Assert.Equal("Editors", names.ResolveRules(first).Group.Value);
                Assert.Equal("Example_abc!Draw", names.GetName(first).IdentityKeys.ExactAumid);
                var changes = new List<object[]>(); names.RulePresentationChanged += (_, args) => changes.Add(args.Windows);
                names.GetName(first).Invalidate();
                Assert.Single(changes); Assert.Equal(new[] { first }, changes[0]);
                Assert.False(names.ResolveRules(first).Previews.Value);
                Assert.True(names.ResolveRules(first).Taskbar.Value);
                names.RefreshIdentities(); await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                int before = changes.Count;
                rig.State.PackageNameOverride = "Changed presentation";
                // Alias/presentation notification is not identity or a grouping key.
                names.GetName(first).AliasesChanged(); Assert.Equal(before, changes.Count);
                Publish(""); Assert.True(names.ResolveRules(first).Previews.Value);
                members.Remove(first); Assert.Null(names.GetName(first));
            }
            finally { RuleConfigurationState.Stage(prior); foreach (var notice in RuleConfigurationState.Notifications()) notice.Run(new Settings()); }
        }

        [Fact]
        public async Task RestrictivePublicationRevokesAnActiveSessionEvenWhenCapacityDoesNotChange()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext(); var member = new object();
            var prior = RuleConfigurationState.Current; RuleConfigurationState.Stage(RuleDocument.Default);
            try
            {
                using var names = new TaskDisplayNames(new ObservableCollection<object> { member }, rig.Service, _ => (IntPtr)7, ui);
                await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                var native = new Native(); using var session = new TaskPreviewSession(native);
                void Configure() => session.Configure(names.ResolveRules(member).Previews.Value, (IntPtr)1, (IntPtr)7, names.GetName(member).IdentityRevision);
                Configure(); session.SetPeek(true, (IntPtr)1); Assert.True(session.IsRegistered);
                names.Previews.PropertyChanged += (_, _) => Configure();
                Assert.True(TaskPreviewPolicy.CanShow(true, true, 1));
                Publish("[[rules]]\nmatch.aumid=['Example_abc!Draw']\npreviews=false");
                Assert.True(TaskPreviewPolicy.CanShow(true, true, 1)); Assert.False(session.IsRegistered);
                Assert.Equal(new[] { "register", "peek-on", "peek-off", "unregister" }, native.Calls);
                session.Refresh(); session.SetPeek(true, (IntPtr)1); Assert.Equal(4, native.Calls.Count);
            }
            finally { RuleConfigurationState.Stage(prior); foreach (var notice in RuleConfigurationState.Notifications()) notice.Run(new Settings()); }
        }
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task DeniedImageWithReadableWindowIdCannotGrantPreviews(bool deniedInitially)
        {
            using var rig = new MetadataCacheRig();
            rig.State.ProcessDenied = deniedInitially;
            var ui = new QueuedNameContext(); var member = new object();
            var prior = RuleConfigurationState.Current;
            Publish("[[rules]]\nmatch.executable=['Editor.exe']\npreviews=false");
            try
            {
                using var names = new TaskDisplayNames(new ObservableCollection<object> { member }, rig.Service, _ => (IntPtr)7, ui);
                await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                if (!deniedInitially)
                {
                    Assert.Equal("Editor.exe", names.GetName(member).IdentityKeys.ExecutableLeaf);
                    Assert.False(names.ResolveRules(member).Previews.Value);
                    rig.State.ProcessDenied = true;
                    names.RefreshIdentities(); await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                }
                Assert.True(names.GetName(member).HasIdentity);
                Assert.Equal("Example_abc!Draw", names.GetName(member).IdentityKeys.ExactAumid);
                Assert.Null(names.GetName(member).IdentityKeys.ExecutableLeaf);
                Assert.False(names.ResolveRules(member).Previews.Value);
                Assert.True(names.Previews.IsSuppressed(member));
            }
            finally { RuleConfigurationState.Stage(prior); foreach (var notice in RuleConfigurationState.Notifications()) notice.Run(new Settings()); }
        }

        [Fact]
        public async Task DeniedAumidIsDistinctFromVerifiedAbsenceAndFromProcessFallback()
        {
            using var rig = new MetadataCacheRig();
            rig.State.Aumid = null;
            var ui = new QueuedNameContext(); var member = new object();
            var prior = RuleConfigurationState.Current;
            Publish("[[rules]]\nmatch.aumid=['Vendor!Other']\npreviews=true\n[[rules]]\nmatch.aumid=['Vendor!One']\npreviews=false");
            try
            {
                using var names = new TaskDisplayNames(new ObservableCollection<object> { member }, rig.Service, _ => (IntPtr)7, ui);
                async Task Check(bool allowed)
                {
                    await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                    Assert.Equal("Editor.exe", names.GetName(member).IdentityKeys.ExecutableLeaf);
                    Assert.Equal(allowed, names.ResolveRules(member).Previews.Value);
                    Assert.Equal(!allowed, names.Previews.IsSuppressed(member));
                }
                await Check(true);
                rig.State.ProcessAumidUnavailable = true; names.RefreshIdentities(); await Check(false);
                rig.State.Aumid = "Vendor!Other"; names.RefreshIdentities(); await Check(true);
                rig.State.ProcessAumidUnavailable = false; rig.State.ProcessAumid = "Vendor!Other";
                rig.State.WindowIdDenied = true; names.RefreshIdentities(); await Check(false);
                rig.State.Aumid = null; rig.State.WindowIdDenied = false; names.RefreshIdentities(); await Check(true);
            }
            finally { RuleConfigurationState.Stage(prior); foreach (var notice in RuleConfigurationState.Notifications()) notice.Run(new Settings()); }
        }

        [Fact]
        public async Task DeferredGlobalAndPreferenceOffRemainIndependentUntilReleased()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext(); var member = new object();
            var prior = RuleConfigurationState.Current; RuleConfigurationState.Stage(RuleDocument.Default);
            try
            {
                using var names = new TaskDisplayNames(new ObservableCollection<object> { member }, rig.Service, _ => (IntPtr)7, ui);
                await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                var native = new Native(); using var session = new TaskPreviewSession(native);
                void Configure() => session.Configure(names.ResolveRules(member).Previews.Value, (IntPtr)1, (IntPtr)7, names.GetName(member).IdentityRevision);
                names.Previews.PropertyChanged += (_, _) => Configure();
                Configure(); session.SetPeek(true, (IntPtr)1);
                RuleConfigurationState.Prepare(RuleDocument.Default, globalOff: true);
                Assert.Equal(new[] { "register", "peek-on", "peek-off", "unregister" }, native.Calls);
                RuleConfigurationState.DeferPreviewOff(true);
                RuleConfigurationState.Prepare(null);
                Configure(); session.SetPeek(true, (IntPtr)1);
                Assert.False(session.IsRegistered); Assert.Equal(4, native.Calls.Count);
                RuleConfigurationState.DeferPreviewOff(false);
                Assert.True(session.IsRegistered);
                RuleConfigurationState.DeferPreviewOff(true);
                Assert.False(session.IsRegistered);
                RuleConfigurationState.Prepare(RuleDocument.Default, globalOff: true);
                RuleConfigurationState.DeferPreviewOff(false);
                Assert.False(session.IsRegistered);
                RuleConfigurationState.Prepare(null);
                Assert.True(session.IsRegistered);
            }
            finally
            {
                RuleConfigurationState.DeferPreviewOff(false);
                RuleConfigurationState.Stage(prior); foreach (var notice in RuleConfigurationState.Notifications()) notice.Run(new Settings());
            }
        }

        private sealed class Native : ITaskPreviewNative
        {
            internal readonly List<string> Calls = new();
            public IntPtr Register(IntPtr destination, IntPtr source) { Calls.Add("register"); return (IntPtr)9; }
            public void Unregister(IntPtr thumbnail) => Calls.Add("unregister");
            public void Refresh(IntPtr thumbnail) => Calls.Add("refresh");
            public void Peek(bool enabled, IntPtr source, IntPtr taskbar) => Calls.Add(enabled ? "peek-on" : "peek-off");
        }
        [Fact]
        public async Task EarlierParticipantFailureRestoresThePendingPreviewFence()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext(); var member = new object();
            var prior = RuleConfigurationState.Current; RuleConfigurationState.Stage(RuleDocument.Default);
            try
            {
                using var names = new TaskDisplayNames(new ObservableCollection<object> { member }, rig.Service, _ => (IntPtr)7, ui);
                await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                using var consumer = RuleConfigurationState.Bind(_ => null);
                using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
                owner.Transition = new SettingsTransition { Checkpoint = (_, after) => { if (!after) throw new InvalidOperationException("synthetic-earlier-participant"); } };
                var candidate = DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult> {
                    ["rules.toml"] = DesktopTomlReader.Parse("rules.toml", Encoding.UTF8.GetBytes("schema=1\n[[rules]]\nmatch.aumid=['Example_abc!Draw']\npreviews=false")) }, owner);
                RuleConfigurationState.Prepare(candidate.Rules); Assert.True(names.Previews.IsSuppressed(member));
                Assert.False(candidate.Apply(owner).Applied);
                Assert.Same(RuleDocument.Default, RuleConfigurationState.Current); Assert.Null(RuleConfigurationState.Pending);
                Assert.False(names.Previews.IsSuppressed(member)); Assert.True(names.ResolveRules(member).Previews.Value);
            }
            finally { RuleConfigurationState.Stage(prior); foreach (var notice in RuleConfigurationState.Notifications()) notice.Run(new Settings()); }
        }
        [Fact]
        public async Task PendingRuleFenceRevokesOnlyPixelsAndNeverGrantsOrPublishesGrouping()
        {
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext(); var member = new object();
            var prior = RuleConfigurationState.Current; RuleConfigurationState.Stage(RuleDocument.Default);
            try
            {
                using var names = new TaskDisplayNames(new ObservableCollection<object> { member }, rig.Service, _ => (IntPtr)7, ui);
                await names.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); ui.Drain();
                var restrictive = RuleConfigurationCompiler.Compile(DesktopTomlReader.Parse("rules.toml", Encoding.UTF8.GetBytes("schema=1\n[[rules]]\nmatch.aumid=['Example_abc!Draw']\ngroup='Editors'\ntaskbar=false\npreviews=false")), out var error);
                Assert.Null(error); Assert.True(names.ResolveRules(member).Previews.Value);
                RuleConfigurationState.Prepare(restrictive);
                Assert.False(names.ResolveRules(member).Previews.Value);
                Assert.True(names.ResolveRules(member).Taskbar.Value); Assert.Null(names.ResolveRules(member).Group.Value);
                Assert.Same(RuleDocument.Default, RuleConfigurationState.Current);
                var equivalent = RuleConfigurationCompiler.Compile(DesktopTomlReader.Parse("rules.toml", Encoding.UTF8.GetBytes("schema=1\n[[rules]]\nmatch.aumid=['Example_abc!Draw']\npreviews=false")), out _);
                RuleConfigurationState.Prepare(equivalent); Assert.Same(restrictive, RuleConfigurationState.Pending);
                RuleConfigurationState.Prepare(null); Assert.True(names.ResolveRules(member).Previews.Value);
                Publish("[[rules]]\nmatch.aumid=['Example_abc!Draw']\npreviews=false");
                RuleConfigurationState.Prepare(RuleDocument.Default); Assert.False(names.ResolveRules(member).Previews.Value);
            }
            finally { RuleConfigurationState.Stage(prior); foreach (var notice in RuleConfigurationState.Notifications()) notice.Run(new Settings()); }
        }
        private static void Publish(string body)
        {
            var document = RuleConfigurationCompiler.Compile(DesktopTomlReader.Parse("rules.toml", Encoding.UTF8.GetBytes("schema=1\n" + body)), out var error);
            Assert.Null(error); RuleConfigurationState.Stage(document);
            foreach (var notice in RuleConfigurationState.Notifications()) notice.Run(new Settings());
        }
        private static void Field(ApplicationWindow window, string name, object value) => typeof(ApplicationWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(window, value);
        private static ApplicationWindow Window(string image, string aumid)
        {
            var window = new ApplicationWindow(null, IntPtr.Zero); Field(window, "_isUWP", false); Field(window, "_winFileName", image);
            // ManagedShell's cached AUMID field is verified against the package version by this test.
            var field = typeof(ApplicationWindow).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(info => info.FieldType == typeof(string) && info.Name.Equals("_appUserModelID", StringComparison.OrdinalIgnoreCase));
            field.SetValue(window, aumid); return window;
        }
        private static void OnSta(Action<string> test)
        {
            Exception failure = null; var thread = new Thread(() =>
            {
                string root = Path.Combine(Path.GetTempPath(), "RuleCatalog-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
                try { test(Path.Combine(root, "menu.xml")); } catch (Exception error) { failure = error; }
                finally { Directory.Delete(root, true); }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
