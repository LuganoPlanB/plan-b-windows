// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common;
using ManagedShell.Common.Helpers;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;

namespace CairoDesktop.Infrastructure.Services
{
    public sealed class DesktopBindingService : IHostedService, IDisposable
    {
        private readonly Settings settings;
        private readonly ICommandService commands;
        private readonly IConfigurableActionService actions;
        private readonly IConfigurableActionTargets targets;
        private readonly Dispatcher dispatcher;
        private readonly BindingRegistrationOwner owner;
        private readonly IDisposable binding;
        private bool active, disposed;
        private readonly Func<bool> desktopAllowed;
        private readonly Dictionary<BindingChord, string> unavailableLegacy = new();
        private readonly HashSet<(BindingChord Chord, string First, string Second)> inheritedLegacyCollisions = new();
        internal ConfigurationDiagnostic LastFailure { get; private set; }
        internal int LastNativeErrorCode { get; private set; }
        internal int LastNativeAttemptId { get; private set; }
        internal HotKey NativeKey(BindingChord chord) => (owner.Find(chord) as NativeHandle)?.Key;
        public DesktopBindingService(Settings settings, ICommandService commands, IConfigurableActionService actions, IConfigurableActionTargets targets)
            : this(settings, commands, actions, targets, null, () => !GroupPolicyHelper.NoDesktop) { }
        internal DesktopBindingService(Settings settings, ICommandService commands, IConfigurableActionService actions, IConfigurableActionTargets targets,
            Func<BindingChord, Action, IBindingHandle> acquire, Func<bool> desktopAllowed)
        {
            this.settings = settings; this.commands = commands; this.actions = actions; this.targets = targets;
            this.desktopAllowed = desktopAllowed;
            dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            owner = new(acquire ?? NativeAcquire);
            binding = BindingConfigurationState.BindProjected(Validate, () => Apply(), Invoke, () => LastFailure, ResetFailure);
            settings.PropertyChanged += Changed;
        }
        private ConfigurationDiagnostic Validate(BindingDocument document, FeatureSettings proposed)
        {
            var value = settings.CopyPreferences();
            if (proposed != null)
            {
                value.EnableCairoMenuHotKey = proposed.Input.MenuHotKeyEnabled;
                value.CairoMenuHotKey = proposed.Input.MenuHotKey?.ToArray();
                value.EnableDesktopOverlayHotKey = proposed.Input.OverlayHotKeyEnabled;
                value.DesktopOverlayHotKey = proposed.Input.OverlayHotKey?.ToArray();
            }
            return BindingActionValidation.Validate(document, actions,
                BindingConfigurationCompiler.LegacyChords(value, desktopAllowed()));
        }
        internal void Activate()
        {
            dispatcher.VerifyAccess();
            if (disposed || active) return;
            active = true;
            try { Apply(tolerateLegacyConflicts: true); }
            catch { active = false; throw; }
        }
        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (dispatcher.CheckAccess()) Activate(); else dispatcher.Invoke(Activate);
            return Task.CompletedTask;
        }
        private void Changed(object sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(Settings.CairoMenuHotKey) or nameof(Settings.EnableCairoMenuHotKey) or
                nameof(Settings.EnableProgramsMenu) or nameof(Settings.EnableMenuExtraClock) or
                nameof(Settings.EnableMenuExtraSearch) or nameof(Settings.EnableDesktop) or nameof(Settings.EnableDesktopOverlayHotKey) or nameof(Settings.DesktopOverlayHotKey))
            {
                var command = args.PropertyName switch
                {
                    nameof(Settings.CairoMenuHotKey) or nameof(Settings.EnableCairoMenuHotKey) => "ToggleCairoMenu",
                    nameof(Settings.EnableProgramsMenu) => "ToggleProgramsMenu",
                    nameof(Settings.EnableMenuExtraClock) => "ToggleCalendar",
                    nameof(Settings.EnableMenuExtraSearch) => "ToggleSearch",
                    _ => "ToggleDesktopOverlay"
                };
                Apply(reconsider: command);
            }
        }
        private bool Enabled(string action) => action switch
        {
            "shell.toggle-calendar" => settings.EnableMenuExtraClock,
            "shell.toggle-search" => settings.EnableMenuExtraSearch,
            "shell.toggle-menu" => settings.EnableCairoMenuHotKey,
            "shell.toggle-programs-menu" => settings.EnableProgramsMenu,
            "shell.toggle-desktop-overlay" => settings.EnableDesktop && desktopAllowed() && settings.EnableDesktopOverlayHotKey,
            _ => true
        };
        internal void ResetFailure() { LastFailure = null; LastNativeErrorCode = 0; LastNativeAttemptId = 0; }
        private void Apply(bool tolerateLegacyConflicts = false, string reconsider = null)
        {
            dispatcher.VerifyAccess();
            if (disposed || !active) return;
            var document = BindingConfigurationState.Current;
            if (BindingActionValidation.Validate(document, actions, BindingConfigurationCompiler.LegacyChords(settings, desktopAllowed())) is { } error)
            { LastFailure = error; throw new InvalidOperationException(error.Code); }
            var desired = new Dictionary<BindingChord, Action>();
            var legacyCommands = new Dictionary<BindingChord, string>();
            void Add(string chord, string command, params (string name, object value)[] parameters)
            {
                if (!BindingChord.TryParse(chord, out var key)) return;
                legacyCommands.TryAdd(key, command);
                if (unavailableLegacy.TryGetValue(key, out var denied) && denied == command && (reconsider != command || BarConfigurationState.IsRestoring)) return;
                Action callback = () => commands.InvokeCommand(command, parameters);
                if (!desired.TryAdd(key, callback))
                {
                    var collision = (key, legacyCommands[key], command);
                    if (tolerateLegacyConflicts) inheritedLegacyCollisions.Add(collision);
                    else if (!inheritedLegacyCollisions.Contains(collision))
                    { LastFailure = new("keybindings.toml", 1, 1, "$", "legacy-binding-conflict"); throw new InvalidOperationException("legacy-binding-conflict"); }
                }
            }
            void Saved(string[] chord, string command) { if (chord != null) Add(string.Join('+', chord), command); }
            if (settings.EnableCairoMenuHotKey) Saved(settings.CairoMenuHotKey, "ToggleCairoMenu");
            if (settings.EnableDesktop && desktopAllowed() && settings.EnableDesktopOverlayHotKey) Saved(settings.DesktopOverlayHotKey, "ToggleDesktopOverlay");
            if (settings.EnableMenuExtraClock) Add("Win+Alt+D", "ToggleCalendar");
            if (settings.EnableMenuExtraSearch) Add("Win+S", "ToggleSearch");
            foreach (var entry in document.Entries.Where(entry => entry.Chord.HasValue))
            {
                if (!Enabled(entry.Action)) continue;
                var chord = entry.Chord.Value;
                desired.Add(chord, () => Invoke(entry, null, () => !disposed && active));
            }
            try
            {
                for (;;)
                {
                    try
                    {
                        owner.Apply(desired);
                        if (!BarConfigurationState.IsRestoring)
                        {
                            LastFailure = null;
                            if (reconsider != null) foreach (var key in unavailableLegacy.Where(pair => pair.Value == reconsider).Select(pair => pair.Key).ToArray()) unavailableLegacy.Remove(key);
                        }
                        break;
                    }
                    catch (InvalidOperationException) when (tolerateLegacyConflicts && owner.FailedChord is { } failed &&
                        !document.Entries.Any(entry => entry.Chord == failed) && desired.Remove(failed))
                    {
                        unavailableLegacy[owner.FailedChord.Value] = legacyCommands[owner.FailedChord.Value];
                        System.Diagnostics.Trace.TraceWarning("Legacy hotkey unavailable at startup.");
                    }
                }
            }
            catch (Exception failureError)
            {
                var failed = document.Entries.FirstOrDefault(entry => entry.Chord == owner.FailedChord);
                string code = failureError is SettingsRollbackException ? "configuration-rollback-failed" : "hotkey-registration-failed";
                LastFailure = failed?.Error(code) ?? new("keybindings.toml", 1, 1, "$", code);
                throw;
            }
        }
        private bool Invoke(ConfiguredBinding entry, object target, Func<bool> admission)
        {
            dispatcher.VerifyAccess();
            if (!active || disposed || !Enabled(entry.Action) || !admission()) return false;
            var descriptor = actions.Descriptors.SingleOrDefault(value => value.Id == entry.Action);
            if (descriptor == null) return false;
            ActionContext context = null;
            if (descriptor.Scope == ActionScope.Shell) context = new(ActionScope.Shell);
            else if (descriptor.Scope == ActionScope.Window && targets is IWindowActionInventory windows)
            {
                var references = windows.CaptureWindowReferences().Where(value => ReferenceEquals(value.Identity, target)).ToArray();
                if (references.Length == 1) context = new(ActionScope.Window, references[0].Reference);
            }
            else if (descriptor.Scope == ActionScope.Application && targets is IApplicationActionInventory applications && applications.ReferenceFor(target) is { } reference)
                context = new(ActionScope.Application, reference);
            return context != null && admission() && actions.Invoke(new(entry.Action, context, Array.Empty<ActionArgument>()));
        }
        private sealed class NativeHandle(HotKey key) : IBindingHandle
        {
            internal HotKey Key => key;
            public bool Release() { try { key.Unregister(); key.Dispose(); return true; } catch { return false; } }
        }
        private IBindingHandle NativeAcquire(BindingChord chord, Action callback)
        {
            var key = new HotKey(chord.Key, chord.Modifiers | HotKeyModifier.NoRepeat, _ => callback(), false);
            if (key.Register()) return new NativeHandle(key);
            LastNativeErrorCode = key.LastNativeError; LastNativeAttemptId = key.LastAttemptId;
            key.Dispose(); return null;
        }
        public Task StopAsync(CancellationToken cancellationToken) { Dispose(); return Task.CompletedTask; }
        public void Dispose()
        {
            if (!dispatcher.CheckAccess()) { dispatcher.Invoke(Dispose); return; }
            disposed = true; active = false;
            settings.PropertyChanged -= Changed;
            binding.Dispose();
            owner.Dispose(); // A second Dispose retries any failed native cleanup.
        }
    }
}
