// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Taskbar.SupportingClasses;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace PlanBDesktop.Tests
{
    [CollectionDefinition("Bindings runtime", DisableParallelization = true)]
    public class BindingRuntimeCollection { }
    [Collection("Bindings runtime")]
    public class BindingRegistrationTests
    {
        internal sealed class Native
        {
            internal int Acquires, Releases;
            internal readonly HashSet<int> FailAcquires = new(), FailReleases = new();
            internal readonly HashSet<BindingChord> Denied = new();
            internal readonly Dictionary<BindingChord, int> Attempts = new();
            internal readonly Dictionary<BindingChord, Action> Callbacks = new();
            internal IBindingHandle Acquire(BindingChord key, Action callback)
            {
                Attempts[key] = Attempts.GetValueOrDefault(key) + 1;
                if (FailAcquires.Contains(++Acquires) || Denied.Contains(key)) return null;
                Assert.True(Callbacks.TryAdd(key, callback)); callback();
                return new Handle(this, key);
            }
            private sealed class Handle(Native owner, BindingChord key) : IBindingHandle
            {
                public bool Release()
                {
                    if (owner.FailReleases.Contains(++owner.Releases)) return false;
                    return owner.Callbacks.Remove(key);
                }
            }
        }
        private static BindingChord Key(char letter) { Assert.True(BindingChord.TryParse("Ctrl+Alt+" + letter, out var key)); return key; }
        private static Dictionary<BindingChord, Action> Set(Action action, params char[] keys) => keys.ToDictionary(Key, _ => action);
        private static BindingDocument Parse(string text) => BindingConfigurationCompiler.Compile(
            DesktopTomlReader.Parse("keybindings.toml", Encoding.UTF8.GetBytes("schema=1\n" + text)), out _);
        [Fact]
        public void SwapsReuseHandlesAndPublishEachGestureExactlyOnce()
        {
            var native = new Native(); using var owner = new BindingRegistrationOwner(native.Acquire);
            int a = 0, b = 0; owner.Apply(new Dictionary<BindingChord, Action> { [Key('A')] = () => a++, [Key('B')] = () => b++ });
            Assert.Equal(0, a + b); native.Callbacks[Key('A')](); Assert.Equal(1, a);
            owner.Apply(new Dictionary<BindingChord, Action> { [Key('A')] = () => b++, [Key('B')] = () => a++ });
            Assert.Equal(2, native.Acquires); Assert.Equal(0, native.Releases);
            native.Callbacks[Key('A')](); native.Callbacks[Key('B')](); Assert.Equal(2, a); Assert.Equal(1, b);
        }
        [Theory][InlineData(1)][InlineData(2)][InlineData(3)]
        public void AcquisitionFailureAtEveryAdditionKeepsKnownGoodMap(int position)
        {
            var native = new Native(); using var owner = new BindingRegistrationOwner(native.Acquire);
            int old = 0, bad = 0; owner.Apply(Set(() => old++, 'A'));
            native.FailAcquires.Add(native.Acquires + position);
            Assert.Throws<InvalidOperationException>(() => owner.Apply(Set(() => bad++, 'A', 'B', 'C', 'D')));
            native.Callbacks[Key('A')](); Assert.Equal(1, old); Assert.Equal(0, bad); Assert.Single(native.Callbacks);
        }
        [Theory][InlineData(1)][InlineData(2)][InlineData(3)]
        public void ReleaseFailureAfterEveryPartialRemovalRestoresPriorSet(int position)
        {
            var native = new Native(); using var owner = new BindingRegistrationOwner(native.Acquire);
            int old = 0; owner.Apply(Set(() => old++, 'A', 'B', 'C'));
            native.FailReleases.Add(position);
            Assert.Throws<InvalidOperationException>(() => owner.Apply(Set(() => throw new Exception(), 'D')));
            Assert.Equal(3, owner.OwnedCount); foreach (var callback in native.Callbacks.Values) callback(); Assert.Equal(3, old);
        }
        [Fact]
        public void FailedRollbackCleanupRetainsDormantHandleAndRetries()
        {
            var native = new Native(); using var owner = new BindingRegistrationOwner(native.Acquire);
            int old = 0, candidate = 0; owner.Apply(Set(() => old++, 'A'));
            native.FailAcquires.Add(3); native.FailReleases.Add(1);
            Assert.Throws<SettingsRollbackException>(() => owner.Apply(Set(() => candidate++, 'A', 'B', 'C')));
            Assert.Equal(2, owner.OwnedCount); native.Callbacks[Key('A')](); native.Callbacks[Key('B')]();
            Assert.Equal(1, old); Assert.Equal(0, candidate);
            owner.Apply(Set(() => old++, 'A')); Assert.Single(native.Callbacks); Assert.Equal(1, owner.OwnedCount);
        }
        [Fact]
        public void FailedRollbackReacquisitionIsRetriedBeforeNextCandidate()
        {
            var native = new Native(); using var owner = new BindingRegistrationOwner(native.Acquire);
            int old = 0; owner.Apply(Set(() => old++, 'A', 'B'));
            native.FailReleases.Add(2); native.FailAcquires.UnionWith(new[] { 4, 5 });
            Assert.Throws<SettingsRollbackException>(() => owner.Apply(Set(() => throw new Exception(), 'C')));
            Assert.Single(native.Callbacks); native.Callbacks[Key('B')](); Assert.Equal(1, old);
            owner.Apply(Set(() => old++, 'A', 'B')); Assert.Equal(2, native.Callbacks.Count);
        }
        [Fact]
        public void TransientRollbackReacquisitionRecoversWithinTheBound()
        {
            var native = new Native(); using var owner = new BindingRegistrationOwner(native.Acquire);
            owner.Apply(Set(() => { }, 'A', 'B')); native.FailReleases.Add(2); native.FailAcquires.Add(4);
            Assert.Throws<InvalidOperationException>(() => owner.Apply(Set(() => { }, 'C')));
            Assert.Equal(2, native.Callbacks.Count); Assert.Equal(5, native.Acquires);
        }
        [Fact]
        public void PersistentlyDeniedRetiredBindingCanBeRemovedWithoutRepairingIt()
        {
            var native = new Native(); using var owner = new BindingRegistrationOwner(native.Acquire);
            owner.Apply(Set(() => { }, 'A', 'B')); native.FailReleases.Add(2);
            native.FailAcquires.UnionWith(new[] { 4, 5 });
            Assert.Throws<SettingsRollbackException>(() => owner.Apply(Set(() => { }, 'C')));
            native.Denied.Add(Key('A'));
            owner.Apply(Set(() => { }, 'B')); Assert.Single(native.Callbacks); Assert.True(native.Callbacks.ContainsKey(Key('B')));
        }
        [Fact]
        public void CleanupContinuesAfterFailureSuppressesCallbacksAndCanRetry()
        {
            var native = new Native(); var owner = new BindingRegistrationOwner(native.Acquire);
            owner.Apply(Set(() => throw new Exception("Disposed callback"), 'A', 'B', 'C'));
            native.FailReleases.Add(1);
            Assert.Throws<InvalidOperationException>(owner.Dispose); Assert.Single(native.Callbacks);
            native.Callbacks.Values.Single()(); owner.Dispose(); Assert.Empty(native.Callbacks);
            Assert.Throws<ObjectDisposedException>(() => owner.Apply(Set(() => { }, 'A')));
        }
        private sealed class Actions : IConfigurableActionService
        {
            internal int Invoked;
            internal ActionRequest Request;
            public IReadOnlyCollection<ActionDescriptor> Descriptors { get; } = new[] {
                new ActionDescriptor("shell.about", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>()),
                new("shell.toggle-calendar", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>()),
                new("shell.toggle-menu", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>()),
                new("shell.toggle-search", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>()),
                new("shell.toggle-programs-menu", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>()),
                new("window.activate", ActionScope.Window, false, Array.Empty<ActionParameterSchema>()),
                new("catalog.launch", ActionScope.Application, false, Array.Empty<ActionParameterSchema>()) };
            public bool Validate(ActionRequest request) => true;
            public bool Invoke(ActionRequest request) { Request = request; Invoked++; return true; }
        }
        private sealed class Targets : IConfigurableActionTargets, IWindowActionInventory, IApplicationActionInventory
        {
            internal readonly object Identity = new();
            public IReadOnlyList<WindowActionReference> CaptureWindowReferences() => new[] { new WindowActionReference("window." + new string('a', 32), Identity) };
            public string ReferenceFor(object identity) => ReferenceEquals(identity, Identity) ? "catalog." + new string('a', 64) : null;
            public IReadOnlyCollection<string> CatalogReferences => Array.Empty<string>();
            public IReadOnlyCollection<string> WindowReferences => Array.Empty<string>();
            public bool CanLaunch(string value) => false; public bool Launch(string value, Func<bool> admission) => false;
            public bool CanActivate(string value) => false; public bool Activate(string value, Func<bool> admission) => false;
        }
        private sealed class CommandStub : ICommandService
        {
            public event EventHandler<CommandInvokedEventArgs> CommandInvoked { add { } remove { } }
            public IReadOnlyCollection<IPlanBCommandInfo> Commands => Array.Empty<IPlanBCommandInfo>();
            public void Start() { }
            public void Dispose() { }
            public bool InvokeCommand(string identifier, params (string name, object value)[] parameters) => true;
        }
        // Called after the real WPF lifecycle test has torn down its other STA;
        // assert Current first so a teardown regression fails instead of hanging.
        internal static void AssertCallingDispatcherBindingLifetime()
        {
            Assert.Null(System.Windows.Application.Current);
            var prior = BindingConfigurationState.Current;
            try
            {
                BindingConfigurationState.Stage(BindingDocument.Default);
                var native = new Native();
                var settings = new Settings { EnablePlanBMenuHotKey = false, EnableMenuExtraClock = true, EnableMenuExtraSearch = false };
                using (var service = new DesktopBindingService(settings, new CommandStub(), new Actions(), new Targets(), native.Acquire))
                {
                    service.Activate(); Assert.Single(native.Callbacks);
                }
                Assert.Empty(native.Callbacks); Assert.Equal(1, native.Acquires); Assert.Equal(1, native.Releases);
            }
            finally { BindingConfigurationState.Stage(prior); }
        }
        [Fact]
        public void NativeFailureAndLaterParticipantFailureRestoreTheWholeGeneration()
        {
            var native = new Native(); var settings = new Settings { EnablePlanBMenuHotKey = false, EnableMenuExtraClock = false, EnableMenuExtraSearch = false };
            using var config = new SettingsConfiguration(settings, null, _ => throw new Exception());
            var actions = new Actions(); var prior = BindingConfigurationState.Current;
            using var service = new DesktopBindingService(settings, new CommandStub(), actions, new Targets(), native.Acquire);
            service.Activate();
            DesktopConfigurationCandidate Candidate(char key) => new(Bindings: Parse($"[keybindings]\n'Ctrl+Alt+{key}'='shell.about'"));
            try
            {
                Assert.True(Candidate('A').Apply(config).Applied); native.Callbacks[Key('A')](); Assert.Equal(1, actions.Invoked);
                native.FailAcquires.Add(native.Acquires + 1);
                Assert.False(Candidate('B').Apply(config).Applied); Assert.Single(native.Callbacks); native.Callbacks[Key('A')](); Assert.Equal(2, actions.Invoked);
                bool observedMutation = false;
                config.Transition = new SettingsTransition { Checkpoint = (_, after) =>
                {
                    if (after && native.Callbacks.ContainsKey(Key('B'))) { observedMutation = true; throw new Exception("after binding mutation"); }
                } };
                Assert.False(Candidate('B').Apply(config).Applied); Assert.True(observedMutation);
                Assert.True(native.Callbacks.ContainsKey(Key('A'))); Assert.False(native.Callbacks.ContainsKey(Key('B')));
                config.Transition = null; Assert.True(Candidate('B').Apply(config).Applied); Assert.Single(native.Callbacks); native.Callbacks[Key('B')](); Assert.Equal(3, actions.Invoked);
                Assert.True(new DesktopConfigurationCandidate().Apply(config).Applied); Assert.Empty(native.Callbacks);
            }
            finally { BindingConfigurationState.Stage(prior); }
        }
        [Fact]
        public void MouseOverrideConsumesTicketOnceAndNeverFallsThroughAfterFailure()
        {
            var old = BindingConfigurationState.Current; var target = new object(); int calls = 0, legacy = 0;
            using var binding = BindingConfigurationState.Bind(_ => null, () => { }, (_, value, admission) => { Assert.Same(target, value); if (!admission()) return false; calls++; return false; });
            using var session = new TaskInputSession(() => new[] { new TaskInputTarget(target, 1) }, () => true, (_, _) => legacy++, _ => legacy++);
            try
            {
                BindingConfigurationState.Stage(Parse("[taskbar.mouse]\n'task.middle'='shell.about'"));
                var ticket = session.Capture(); var state = new TaskInputState { Gesture = TaskGesture.MiddleRelease, HasWindow = true, GroupCount = 1 };
                Assert.False(session.Dispatch(state, ticket)); Assert.False(session.Dispatch(state, ticket)); Assert.Equal(1, calls); Assert.Equal(0, legacy);
                var stale = session.Capture(); session.Invalidate(); Assert.False(session.Dispatch(state, stale)); Assert.Equal(1, calls);
                BindingConfigurationState.Stage(BindingDocument.Default); Assert.True(session.Dispatch(state)); Assert.Equal(1, legacy);
            }
            finally { BindingConfigurationState.Stage(old); }
        }
        [Fact]
        public void UnavailableLegacyChordIsRetriedOnlyAfterItsRelevantFeatureChanges()
        {
            var native = new Native(); BindingChord.TryParse("Win+S", out var search);
            native.Denied.Add(search);
            var settings = new Settings { EnablePlanBMenuHotKey = false, EnableMenuExtraClock = false, EnableMenuExtraSearch = true };
            using var config = new SettingsConfiguration(settings, null, _ => { });
            var old = BindingConfigurationState.Current;
            using var service = new DesktopBindingService(settings, new CommandStub(), new Actions(), new Targets(), native.Acquire);
            try
            {
                service.Activate(); Assert.Empty(native.Callbacks); Assert.Equal(1, native.Attempts[search]);
                var candidate = new DesktopConfigurationCandidate(Bindings: Parse("[keybindings]\n'Ctrl+Alt+A'='shell.about'"));
                Assert.True(candidate.Apply(config).Applied); Assert.True(candidate.Apply(config).Applied);
                settings.EnableMenuExtraClock = true;
                Assert.Equal(1, native.Attempts[search]);
                settings.EnableMenuExtraSearch = false; native.Denied.Clear(); settings.EnableMenuExtraSearch = true;
                Assert.True(native.Callbacks.ContainsKey(search)); Assert.Equal(2, native.Attempts[search]);
            }
            finally { BindingConfigurationState.Stage(old); }
        }
        [Theory]
        [InlineData(true, "Win+Alt+D")]
        [InlineData(false, "Win+S")]
        public void CalendarAndSearchCanBeReenabledWhenWindowsOwnsTheShortcut(bool calendar, string shortcut)
        {
            BindingChord.TryParse(shortcut, out var chord);
            var native = new Native();
            native.Denied.Add(chord);
            var settings = new Settings { EnablePlanBMenuHotKey = false, EnableMenuExtraClock = calendar, EnableMenuExtraSearch = !calendar };
            using var config = new SettingsConfiguration(settings, null, _ => { });
            var prior = BindingConfigurationState.Current;
            using var service = new DesktopBindingService(settings, new CommandStub(), new Actions(), new Targets(), native.Acquire);
            try
            {
                service.Activate();
                SetEnabled(false);
                SetEnabled(true);
                Assert.True(calendar ? settings.EnableMenuExtraClock : settings.EnableMenuExtraSearch);
                Assert.DoesNotContain(chord, native.Callbacks.Keys);
                Assert.Equal(2, native.Attempts[chord]);
                Assert.Null(service.LastFailure);

                var candidate = new DesktopConfigurationCandidate(Bindings: Parse("[keybindings]\n'Ctrl+Alt+A'='shell.about'"));
                Assert.True(candidate.Apply(config).Applied);
                Assert.Equal(2, native.Attempts[chord]);

                SetEnabled(false);
                native.Denied.Clear();
                SetEnabled(true);
                Assert.Contains(chord, native.Callbacks.Keys);
                Assert.Equal(3, native.Attempts[chord]);
            }
            finally { BindingConfigurationState.Stage(prior); }

            void SetEnabled(bool enabled)
            {
                if (calendar) settings.EnableMenuExtraClock = enabled;
                else settings.EnableMenuExtraSearch = enabled;
            }
        }

        [Fact]
        public void NewSavedLegacyCollisionIsRejectedAndInheritedPrioritySurvivesReload()
        {
            var native = new Native(); var settings = new Settings { EnablePlanBMenuHotKey = true,
                PlanBMenuHotKey = new[] { "Ctrl", "Alt", "A" }, EnableMenuExtraClock = true, EnableMenuExtraSearch = false };
            int saves = 0;
            using var config = new SettingsConfiguration(settings, null, _ => saves++) { Transition = new SettingsTransition() };
            using var service = new DesktopBindingService(settings, new CommandStub(), new Actions(), new Targets(), native.Acquire);
            service.Activate(); settings.PlanBMenuHotKey = new[] { "Win", "Alt", "D" };
            Assert.Equal(new[] { "Ctrl", "Alt", "A" }, settings.PlanBMenuHotKey); Assert.Equal(2, native.Callbacks.Count);
            Assert.Equal(SettingsChangeStatus.Failed, config.LastEdit.Status);
            Assert.Equal(new[] { "Ctrl", "Alt", "A" }, config.PreferenceSnapshot.Input.MenuHotKey); Assert.Equal(0, saves);
            Assert.Equal("legacy-binding-conflict", service.LastFailure.Code);
            service.Dispose();
            var inherited = new Settings { EnablePlanBMenuHotKey = true,
                PlanBMenuHotKey = new[] { "Win", "Alt", "D" }, EnableMenuExtraClock = true, EnableMenuExtraSearch = false };
            using var inheritedConfig = new SettingsConfiguration(inherited, null, _ => { });
            using var inheritedService = new DesktopBindingService(inherited, new CommandStub(), new Actions(), new Targets(), native.Acquire);
            inheritedService.Activate(); Assert.Single(native.Callbacks);
            Assert.True(new DesktopConfigurationCandidate().Apply(inheritedConfig).Applied); Assert.Single(native.Callbacks);
        }
        [Fact]
        public void ProjectedHotkeySettingsValidateBeforeMutation()
        {
            var native = new Native(); var settings = new Settings { EnablePlanBMenuHotKey = true };
            var snapshot = FeatureSettings.Capture(settings);
            using var service = new DesktopBindingService(settings, new CommandStub(), new Actions(), new Targets(), native.Acquire);
            var candidate = new DesktopConfigurationCandidate(Snapshot: snapshot with { Input = snapshot.Input with { MenuHotKey = new[] { "Ctrl", "Alt", "A" } } },
                Bindings: Parse("[keybindings]\n'Ctrl+Alt+A'='shell.about'"));
            Assert.Equal("legacy-binding-conflict", candidate.BindingDiagnostic.Code); Assert.Empty(native.Callbacks);
        }
        [Theory]
        [InlineData("Win+R")][InlineData("Win+D")][InlineData("Win+OemComma")]
        [InlineData("Win+E")][InlineData("Win+I")][InlineData("Win+Pause")]
        [InlineData("Win+LWin")][InlineData("Win+RWin")][InlineData("Ctrl+Escape")]
        public void ExplorerDefaultsAreNeverRegistered(string text)
        {
            var native = new Native(); BindingChord.TryParse(text, out var ownedByExplorer); native.Denied.Add(ownedByExplorer);
            var settings = new Settings { EnablePlanBMenuHotKey = false, EnableMenuExtraClock = false, EnableMenuExtraSearch = false };
            using var config = new SettingsConfiguration(settings, null, _ => { });
            using var service = new DesktopBindingService(settings, new CommandStub(), new Actions(), new Targets(), native.Acquire);
            service.Activate(); Assert.Empty(native.Callbacks);
            Assert.True(new DesktopConfigurationCandidate().Apply(config).Applied);
            Assert.False(native.Attempts.ContainsKey(ownedByExplorer)); Assert.Empty(native.Callbacks);
        }
        [Fact]
        public void PointerOverrideNeverChangesAutomationOrKeyboardActivationAndReloadRevokesPress()
        {
            var old = BindingConfigurationState.Current; int mapped = 0, legacy = 0;
            using var binding = BindingConfigurationState.Bind(_ => null, () => { }, (_, _, _) => { mapped++; return true; });
            using var session = new TaskInputSession(() => new[] { new TaskInputTarget(new object(), 1) }, () => true, (_, _) => legacy++, _ => legacy++);
            var identity = new object();
            using var stable = new TaskInputSession(() => new[] { new TaskInputTarget(identity, 1) }, () => true, (_, _) => legacy++, _ => { });
            try
            {
                BindingConfigurationState.Stage(Parse("[taskbar.mouse]\n'task.left'='shell.about'"));
                var state = new TaskInputState { Gesture = TaskGesture.Activate, HasWindow = true, GroupCount = 1 };
                Assert.True(stable.Dispatch(state)); state.Gesture = TaskGesture.KeyboardActivate; Assert.True(stable.Dispatch(state));
                Assert.Equal(2, legacy); Assert.Equal(0, mapped);
                state.Gesture = TaskGesture.PointerActivate; Assert.True(stable.Dispatch(state)); Assert.Equal(1, mapped);
                var ticket = stable.Capture(); BindingConfigurationState.Stage(Parse("[taskbar.mouse]\n'task.left'='shell.about'"));
                Assert.False(stable.Dispatch(state, ticket)); Assert.Equal(1, mapped);
            }
            finally { BindingConfigurationState.Stage(old); }
        }
        [Fact]
        public void MouseContextsResolveCurrentIdentitiesAndAdmissionBeforeRegistryInvocation()
        {
            var native = new Native(); var settings = new Settings { EnablePlanBMenuHotKey = false, EnableMenuExtraClock = false, EnableMenuExtraSearch = false };
            var actions = new Actions(); var targets = new Targets();
            using var service = new DesktopBindingService(settings, new CommandStub(), actions, targets, native.Acquire);
            service.Activate();
            foreach (var pair in new[] { ("task.left", "window.activate", ActionScope.Window), ("shortcut.left", "catalog.launch", ActionScope.Application) })
            {
                var entry = Parse($"[taskbar.mouse]\n'{pair.Item1}'='{pair.Item2}'").Entries.Single();
                Assert.False(BindingConfigurationState.Invoke(entry, new object(), () => true));
                Assert.False(BindingConfigurationState.Invoke(entry, targets.Identity, () => false));
                Assert.True(BindingConfigurationState.Invoke(entry, targets.Identity, () => true));
                Assert.Equal(pair.Item3, actions.Request.Context.Scope);
            }
            Assert.Equal(2, actions.Invoked); service.Dispose();
            Assert.False(BindingConfigurationState.Invoke(Parse("[taskbar.mouse]\n'task.left'='shell.about'").Entries.Single(), targets.Identity, () => true));
        }
        [Theory][InlineData(false)][InlineData(true)]
        public void StartupReportsOwnedConflictAndRollbackAtBindingLocationWithoutStaleBlame(bool rollbackFailure)
        {
            var native = new Native(); var settings = new Settings { EnablePlanBMenuHotKey = false, EnableMenuExtraClock = false, EnableMenuExtraSearch = false };
            using var config = new SettingsConfiguration(settings, null, _ => { }) { Transition = new SettingsTransition() };
            var prior = BindingConfigurationState.Current; ConfigurationDiagnostic reported = null;
            config.StartupDiagnostic = error => reported = error;
            using var service = new DesktopBindingService(settings, new CommandStub(), new Actions(), new Targets(), native.Acquire);
            DesktopConfigurationCandidate StartupCandidate(string bindings, bool editLabels = false)
            {
                var files = new Dictionary<string, TomlReadResult> { ["keybindings.toml"] = DesktopTomlReader.Parse("keybindings.toml", Encoding.UTF8.GetBytes("schema=1\n" + bindings)) };
                if (editLabels) files["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=1\ntaskbar.labels=false"));
                var candidate = DesktopConfigurationCompiler.Compile(files, config);
                Assert.True(candidate.Success); Assert.Same(MenuDocument.Default, candidate.Menus);
                return candidate;
            }
            try
            {
                service.Activate();
                if (rollbackFailure) { native.FailAcquires.Add(2); native.FailReleases.Add(1); }
                else native.Denied.Add(Key('A'));
                config.PendingStartupCandidate = StartupCandidate("[keybindings]\n'Ctrl+Alt+A'='shell.about'\n'Ctrl+Alt+B'='shell.about'");
                var error = config.CompleteStartupCandidate(); Assert.Same(error, reported);
                Assert.Equal(rollbackFailure ? 2 : 1, native.Acquires);
                Assert.Equal("keybindings.toml", error.File); Assert.Equal(rollbackFailure ? 4 : 3, error.Line);
                Assert.Equal("keybindings.Ctrl+Alt+" + (rollbackFailure ? "B" : "A"), error.Key);
                Assert.Equal(rollbackFailure ? "configuration-rollback-failed" : "hotkey-registration-failed", error.Code);
                config.Transition = new SettingsTransition { Preflight = () => throw new InvalidOperationException("unrelated failure") };
                config.PendingStartupCandidate = StartupCandidate("[keybindings]\n'Ctrl+Alt+B'='shell.about'", editLabels: true);
                var unrelated = config.CompleteStartupCandidate(); Assert.Same(unrelated, reported);
                Assert.Equal("configuration-apply-failed", unrelated.Code); Assert.Null(unrelated.File); Assert.Null(service.LastFailure);
            }
            finally { BindingConfigurationState.Stage(prior); }
        }
        [Theory]
        [InlineData("shell.toggle-calendar")][InlineData("shell.toggle-search")][InlineData("shell.toggle-menu")]
        public void FeatureEnableAndDisableOwnConfiguredKeyLifetimes(string action)
        {
            var native = new Native(); var settings = new Settings { EnablePlanBMenuHotKey = false, EnableMenuExtraClock = false, EnableMenuExtraSearch = false };
            using var config = new SettingsConfiguration(settings, null, _ => { });
            var actions = new Actions(); var prior = BindingConfigurationState.Current;
            using var service = new DesktopBindingService(settings, new CommandStub(), actions, new Targets(), native.Acquire);
            try
            {
                service.Activate(); Assert.True(new DesktopConfigurationCandidate(Bindings: Parse($"[keybindings]\n'Ctrl+Alt+A'='{action}'")).Apply(config).Applied);
                Assert.False(native.Callbacks.ContainsKey(Key('A')));
                void Enabled(bool value)
                {
                    switch (action) { case "shell.toggle-calendar": settings.EnableMenuExtraClock = value; break;
                        case "shell.toggle-search": settings.EnableMenuExtraSearch = value; break;
                        case "shell.toggle-menu": settings.EnablePlanBMenuHotKey = value; break;
                        default: throw new InvalidOperationException("Unknown feature"); }
                }
                Enabled(true); Assert.True(native.Callbacks.ContainsKey(Key('A'))); native.Callbacks[Key('A')](); Assert.Equal(1, actions.Invoked);
                Enabled(false); Assert.False(native.Callbacks.ContainsKey(Key('A')));
            }
            finally { BindingConfigurationState.Stage(prior); }
        }
    }
}
