// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Tests.Fixtures;
using Xunit;

namespace PlanBDesktop.Tests
{
    [CollectionDefinition("Application aliases", DisableParallelization = true)]
    public sealed class ApplicationAliasCollection { }

    [Collection("Application aliases")]
    public sealed class AliasConfigurationTests : IDisposable
    {
        private readonly AppNameAliases original = ApplicationAliases.Current;
        public void Dispose() => ApplicationAliases.Publish(original);
        private static AppNameAliases Parse(string body, out ConfigurationDiagnostic diagnostic) =>
            AliasConfigurationCompiler.Compile(DesktopTomlReader.Parse("aliases.toml", Encoding.UTF8.GetBytes("schema=1\n" + body)), out diagnostic);
        private static AppNameAliases Alias(string label) => new(aumids: new Dictionary<string, string> { ["Example_abc!Draw"] = label });

        [Theory]
        [InlineData("[aliases.exe]\n'Code.exe'='Editor'")]
        [InlineData("aliases.exe.'Code.exe'='Editor'")]
        [InlineData("aliases={exe={'Code.exe'='Editor'}}")]
        public void QuotedKeysUseOneGrammarAndOverrideShippedNames(string body)
        {
            var aliases = Parse(body, out var error);
            Assert.Null(error);
            var result = new AppNameResolver(aliases).Resolve(new(ExecutableLeaf: "CODE.EXE"));
            Assert.Equal(new AppNameResult("Editor", AppNameSource.UserExecutableAlias), result);
        }

        [Theory]
        [InlineData("'C:\\Private\\Docs\\Code.exe'='Editor'")]
        [InlineData("'*.exe'='Editor'")]
        [InlineData("'Code.exe'=''")]
        [InlineData("'Code.exe'='Budget-private-2026.xlsx'")]
        [InlineData("'Code.exe'='C:\\Private\\Docs\\'")]
        [InlineData("'Code.exe'=false")]
        [InlineData("Code.exe='Editor'")]
        [InlineData("'Code.exe'='Editor'\n'CODE.EXE'='Writer'")]
        [InlineData("'Café.exe'='Editor'\n'Café.exe'='Writer'")]
        public void InvalidKeysAndValuesRejectAllWithOpaqueLocatedDiagnostics(string body)
        {
            Assert.Null(Parse("[aliases.exe]\n" + body, out var error));
            Assert.NotNull(error); Assert.Equal("aliases.toml", error.File);
            Assert.True(error.Line >= 3); Assert.True(error.Column >= 1);
            Assert.DoesNotContain("Code.exe", error.ToString());
            Assert.DoesNotContain("Private", error.ToString());
            Assert.DoesNotContain("Budget", error.ToString());
        }

        [Theory]
        [InlineData("[aliases.mistyped]")]
        [InlineData("[[aliases.exe]]")]
        [InlineData("[title-CANARY]")]
        [InlineData("aliases=false")]
        [InlineData("[aliases]\nother='Editor'")]
        public void UnknownAndWrongTypeSectionsFailClosed(string body)
        {
            Assert.Null(Parse(body, out var error)); Assert.NotNull(error);
            Assert.DoesNotContain("title-CANARY", error.ToString());
        }

        [Fact]
        public void OpaqueAumidsAreExactAndIdenticalLabelsDoNotCollapseIdentities()
        {
            var aliases = Parse("[aliases.aumid]\n'Example_abc!Draw'='Editor'\n'Example_abc!Write'='Editor'\n[aliases.exe]\n'Code.exe'='Editor'", out var error);
            Assert.Null(error); Assert.Equal(2, aliases.Aumids.Count);
            var resolver = new AppNameResolver(aliases);
            Assert.Equal("Editor", resolver.Resolve(new("Example_abc!Draw", "ApplicationFrameHost.exe")).Label);
            Assert.Equal("Editor", resolver.Resolve(new("Example_abc!Write", "ApplicationFrameHost.exe")).Label);
            Assert.Equal(AppNameSource.Generic, resolver.Resolve(new("example_abc!Draw", "ApplicationFrameHost.exe")).Source);
        }

        [Fact]
        public void MissingEmptyAndFailedFilesAndAllFilesCompileAsOneCandidate()
        {
            Assert.Same(AppNameAliases.Empty, AliasConfigurationCompiler.Compile(null, out _));
            Assert.Same(AppNameAliases.Empty, AliasConfigurationCompiler.Compile(new(Missing: true), out _));
            Assert.Empty(Parse("[aliases]\n[aliases.exe]\n[aliases.aumid]", out var emptyError).Executables);
            Assert.Null(emptyError);
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            TomlReadResult Read(string file, string text) => DesktopTomlReader.Parse(file, Encoding.UTF8.GetBytes(text));
            var files = new Dictionary<string, TomlReadResult> {
                ["desktop.toml"] = Read("desktop.toml", "schema=1\ntaskbar.labels=false"),
                ["aliases.toml"] = Read("aliases.toml", "schema=1\n[aliases.exe]\n'Code.exe'='Editor'") };
            var valid = DesktopConfigurationCompiler.Compile(files, owner);
            Assert.True(valid.Success); Assert.Equal("Editor", valid.Aliases.Executables["Code.exe"]);
            Assert.True(owner.Effective.ShowTaskbarLabels);
            files["aliases.toml"] = Read("aliases.toml", "schema=1\n[aliases.exe]\n'Code.exe'=''");
            var invalid = DesktopConfigurationCompiler.Compile(files, owner);
            Assert.False(invalid.Success); Assert.Null(invalid.Overrides); Assert.True(owner.Effective.ShowTaskbarLabels);
            Assert.Equal("aliases.toml", invalid.Diagnostic.File);
            files["aliases.toml"] = Read("aliases.toml", "schema=1\n[aliases.exe]\n'Code.exe'=[");
            Assert.False(DesktopConfigurationCompiler.Compile(files, owner).Success);
        }

        [Fact]
        public void OneSnapshotIsVisibleBeforeEveryNotificationNoopAndFailedViewAreIsolated()
        {
            ApplicationAliases.Publish(null);
            var resolver = new AppNameResolver(); int calls = 0; string observed = null;
            EventHandler throwing = (_, _) => throw new InvalidOperationException("synthetic view");
            EventHandler observer = (_, _) => { calls++; observed = resolver.Resolve(new(ExecutableLeaf: "Code.exe")).Label; };
            ApplicationAliases.Changed += throwing; ApplicationAliases.Changed += observer;
            try
            {
                var aliases = Parse("[aliases.exe]\n'Code.exe'='Editor'", out _);
                ApplicationAliases.Publish(aliases);
                ApplicationAliases.Publish(Parse("[aliases.exe]\n'CODE.EXE'='Editor'", out _));
                Assert.Equal(1, calls); Assert.Equal("Editor", observed);
            }
            finally { ApplicationAliases.Changed -= throwing; ApplicationAliases.Changed -= observer; }
            ApplicationAliases.Publish(null);
            Assert.Equal("Code", resolver.Resolve(new(ExecutableLeaf: "Code.exe")).Label);
        }

        [Fact]
        public void EqualProjectionStillRetainsLatestMetadataAndInvalidationNotifies()
        {
            ApplicationAliases.Publish(Alias("Editor"));
            var resolver = new AppNameResolver(); var state = new ApplicationNameState(resolver);
            void Commit(AppNameInput input) => state.Commit(state.Generation, state.Reserve(state.Generation), resolver.Resolve(input), null, input, resolver)?.Invoke();
            Commit(new("Example_abc!Draw", PackagedName: "First"));
            Commit(new("Example_abc!Draw", PackagedName: "Latest"));
            ApplicationAliases.Publish(null);
            Assert.Equal("Latest", state.Name.Label);
            // Stored projection was generic; a later alias changes the rendered value.
            Commit(new("Example_abc!Draw"));
            ApplicationAliases.Publish(Alias("Editor"));
            int calls = 0; state.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(state.Name)) calls++; };
            state.Invalidate(); Assert.Equal(1, calls); Assert.Equal("Application", state.Name.Label);
        }

        [Fact]
        public async Task CrossReadsDoNotConsumeLaterNotificationsAndQueuedMetadataUsesLatestAliases()
        {
            ApplicationAliases.Publish(null);
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext();
            var first = new ApplicationNameState(); var second = new ApplicationNameState();
            using var one = rig.Service.CreateSession(first, (IntPtr)1, ui);
            using var two = rig.Service.CreateSession(second, (IntPtr)2, ui);
            await Task.WhenAll(one.RefreshAsync(CultureInfo.InvariantCulture), two.RefreshAsync(CultureInfo.InvariantCulture)).WaitAsync(TimeSpan.FromSeconds(10));
            ApplicationAliases.Publish(Alias("Editor")); ui.Drain(true);
            Assert.Equal("Editor", first.Name.Label); Assert.Equal("Editor", second.Name.Label);
            int secondCalls = 0; string crossRead = null;
            first.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(first.Name)) crossRead = second.Name.Label; };
            second.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(second.Name)) secondCalls++; };
            int probes = rig.State.RevisionReads;
            ApplicationAliases.Publish(Alias("Writer")); Assert.Equal("Writer", crossRead); Assert.Equal(1, secondCalls); Assert.Equal(probes, rig.State.RevisionReads);
        }

        [Fact]
        public async Task PendingIdentityRevalidationKeepsFreshAliasWithoutRereadingOrLosingIdentity()
        {
            ApplicationAliases.Publish(null);
            using var rig = new MetadataCacheRig(); var ui = new QueuedNameContext(); var state = new ApplicationNameState();
            using var session = rig.Service.CreateSession(state, (IntPtr)1, ui);
            await session.RefreshAsync(CultureInfo.InvariantCulture); ui.Drain(); long identity = state.IdentityRevision;
            using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            rig.State.BeforeCapture = () => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); };
            var read = session.RefreshAsync(CultureInfo.InvariantCulture, false);
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                ApplicationAliases.Publish(Alias("Editor")); Assert.Equal("Editor", state.Name.Label); Assert.Equal(identity, state.IdentityRevision);
                ApplicationAliases.Publish(Alias("Writer")); Assert.Equal("Writer", state.Name.Label);
            }
            finally { release.Set(); await read.WaitAsync(TimeSpan.FromSeconds(10)); await rig.Service.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10)); }
            ui.Drain(true); Assert.Equal("Writer", state.Name.Label); Assert.Equal(identity, state.IdentityRevision);
            ApplicationAliases.Publish(null); Assert.Equal("Draw", state.Name.Label);
            Assert.Equal(1, rig.State.VersionCalls); Assert.Equal(1, rig.State.PackageCalls);
            session.Dispose(); ApplicationAliases.Publish(Alias("Closed")); Assert.Equal("Closed", state.Name.Label);
        }

        [Fact]
        public void GlobalNotificationsDoNotRootAbandonedSessionLifetimes()
        {
            using var rig = new MetadataCacheRig();
            var weak = Abandon(rig.Service);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Assert.False(weak.TryGetTarget(out _));
            ApplicationAliases.Publish(Alias("Editor")); // also removes the expired weak subscription
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference<WindowLabelSession> Abandon(WindowMetadataService service) =>
            new(service.CreateSession(new ApplicationNameState(), (IntPtr)1, new QueuedNameContext()));
    }
}
