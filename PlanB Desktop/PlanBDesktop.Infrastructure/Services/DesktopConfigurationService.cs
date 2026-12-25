// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;
using PlanBDesktop.Infrastructure.ObjectModel;
using Microsoft.Extensions.Hosting;

namespace PlanBDesktop.Infrastructure.Services
{
    // One application-lifetime UI coordinator. File reads stay on L10.1's worker;
    // compilation always uses the current preference layer on this dispatcher.
    public sealed class DesktopConfigurationService : IHostedService, IDisposable, INotifyPropertyChanged
    {
        private readonly Settings settings;
        private readonly SettingsConfiguration owner;
        private readonly WindowManager windows;
        private readonly Dispatcher dispatcher;
        private readonly string root;
        private readonly CancellationTokenSource stop = new();
        private readonly Dictionary<string, object> pendingEdits = new(StringComparer.Ordinal);
        private readonly DispatcherTimer editTimer;
        private DesktopConfigurationWatch watch;
        private bool disposed;
        private readonly DesktopConfigurationStatus status = new();
        private SettingsTransitionFailure applicationFailure;
        private readonly DesktopBindingService bindings;
        public event PropertyChangedEventHandler PropertyChanged;
        public ConfigurationDiagnostic Diagnostic => status.Diagnostic;
        public bool HasPreferenceError => status.HasPreferenceError;
        public string StatusText => status.Format(DisplayString.sSettings_ConfigurationRejected, DisplayString.sSettings_ConfigurationApplyFailed,
            DisplayString.sSettings_PreferenceRejected, DisplayString.sSettings_ConfigurationPending,
            DisplayString.sSettings_ShortcutUnavailable, DisplayString.sSettings_ShortcutRollbackFailed);

        public DesktopConfigurationService(Settings settings, IWindowManager windowManager, string configurationRoot = null, DesktopBindingService bindings = null)
        {
            this.bindings = bindings;
            this.settings = settings;
            owner = settings.Configuration ?? throw new InvalidOperationException("Configuration owner required.");
            windows = windowManager as WindowManager ?? throw new ArgumentException("Production window manager required.", nameof(windowManager));
            dispatcher = System.Windows.Application.Current.Dispatcher;
            root = configurationRoot ?? Path.Combine(ApplicationIdentity.Profile.RoamingDirectory, "config");
            editTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
            editTimer.Tick += RetryEdits;
            status.Changed += StatusChanged;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            dispatcher.VerifyAccess();
            if (watch != null || disposed) return Task.CompletedTask;
            owner.Transition = new SettingsTransition
            {
                Ready = Ready,
                Preflight = Preflight,
                Enter = windows.BeginConfigurationChange,
                Report = error => applicationFailure = error,
                DeferEdit = (key, value) =>
                {
                    pendingEdits[key] = value;
                    if (key == nameof(Settings.EnableTaskbarThumbnails)) RuleConfigurationState.DeferPreviewOff(value is false);
                    status.SetPending(true); editTimer.Start();
                },
                // Cancellation precedes publication. Keep the pixel restriction
                // until RetryEdits has completed or rolled back the preference.
                CancelDeferredEdit = key => pendingEdits.Remove(key)
            };
            owner.PreferenceEditCompleted += PreferenceEditCompleted;
            try { watch = new DesktopConfigurationWatch(root, PublishAsync, QueueReport); }
            catch (Exception error) when (error is ArgumentException or NotSupportedException)
            { status.ReportFile(new(null, 0, 0, "$", "configuration-root-invalid")); }
            return Task.CompletedTask;
        }

        public Task ReloadAsync() => disposed || watch == null ? Task.CompletedTask : watch.ReloadAsync();
        public async Task<DesktopReloadResult> ReloadRequestedAsync(CancellationToken token)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (disposed || watch == null) return new(DesktopReloadStatus.Stopped);
                var result = await watch.RequestAsync(token).ConfigureAwait(false);
                if (result.Status != DesktopReloadStatus.Superseded || token.IsCancellationRequested) return result;
            }
            return new(DesktopReloadStatus.Superseded);
        }

        public void CompleteStartupMenuConfiguration()
        {
            dispatcher.VerifyAccess();
            // Startup may complete before Generic Host starts hosted services.
            // Install the same native/display boundary before late application.
            if (watch == null && !disposed) StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            bindings?.Activate();
            var error = owner.CompleteStartupCandidate();
            if (error != null) LifecycleRecovery.Current?.Record("configuration rejected", error.ToString());
            status.ReportFile(error);
            // Invalidate a watcher lease that extensions may have queued while
            // pumping the dispatcher during the pending startup generation.
            _ = watch?.ReloadAsync();
        }

        private bool Ready()
        {
            dispatcher.VerifyAccess();
            return !disposed && !windows.IsSettingDisplays && !windows.ConfigurationWindows.Any(w => w.IsConfigurationPopupOpen);
        }

        private void Preflight()
        {
            dispatcher.VerifyAccess();
            foreach (var window in windows.ConfigurationWindows)
                if (window.Dispatcher != dispatcher || window.AllowClose || window.Handle == IntPtr.Zero)
                    throw new InvalidOperationException("Configuration participant is closing.");
        }

        private async Task<ConfigurationDiagnostic> PublishAsync(DesktopConfigurationSet set, ConfigurationReloadLease lease)
        {
            bool wasDeferred = false;
            while (!stop.IsCancellationRequested)
            {
                bool waiting = false, current = false;
                ConfigurationDiagnostic failure = null;
                await dispatcher.InvokeAsync(() =>
                {
                    if (disposed) return;
                    current = lease.TryPublish(() =>
                    {
                        if (owner.PendingStartupCandidate != null || owner.CompletingStartup)
                        {
                            waiting = true;
                            status.SetPending(true);
                            return new("menus.toml", 1, 1, "$", "configuration-deferred");
                        }
                        var candidate = DesktopConfigurationCompiler.Compile(set.Files, owner);
                        if (!candidate.Success) { RuleConfigurationState.Prepare(null); return candidate.Diagnostic; }
                        if (candidate.BindingDiagnostic != null) { RuleConfigurationState.Prepare(null); return candidate.BindingDiagnostic; }
                        RuleConfigurationState.Prepare(candidate.Rules, !candidate.Snapshot.Privacy.TaskPreviews);
                        if (!Ready())
                        {
                            waiting = true;
                            wasDeferred = true;
                            status.SetPending(true);
                            return new("desktop.toml", 1, 1, "$", "configuration-deferred");
                        }
                        if (wasDeferred)
                        {
                            // A popup can outlive the stable read. Re-read on
                            // closure even if the latest filesystem event was lost.
                            _ = watch?.ReloadAsync();
                            return new("desktop.toml", 1, 1, "$", "configuration-deferred");
                        }
                        if (candidate.NeedsMenuBinding || candidate.NeedsAppearanceConsumer)
                        {
                            waiting = true;
                            return new("menus.toml", 1, 1, "$", "configuration-deferred");
                        }
                        applicationFailure = null;
                        bindings?.ResetFailure();
                        var result = candidate.Apply(owner);
                        if (!result.Applied && applicationFailure?.Code == "configuration-rollback-failed")
                            return bindings?.LastFailure is { } rollbackLocation ? rollbackLocation with { Code = applicationFailure.Code } : SettingsConfiguration.LocateApplyFailure(candidate.Overrides, applicationFailure);
                        if (!result.Applied && bindings?.LastFailure is { } bindingFailure) return bindingFailure;
                        if (!result.Applied && applicationFailure?.Property == "$bars") return candidate.BarDiagnostic(applicationFailure.Code);
                        return result.Applied ? null : SettingsConfiguration.LocateApplyFailure(candidate.Overrides, applicationFailure);
                    }, out failure);
                }, DispatcherPriority.Background);
                if (!current || !waiting) return failure;
                try { await Task.Delay(TimeSpan.FromMilliseconds(100), stop.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { return null; }
            }
            return null;
        }

        // The watcher invokes reports under its gate. Always queue; never wait
        // for the dispatcher while holding that gate. Recheck the lease on arrival.
        private void QueueReport(ConfigurationDiagnostic error, ConfigurationReloadLease lease)
        {
            if (dispatcher.HasShutdownStarted) return;
            dispatcher.BeginInvoke(new Action(() =>
            {
                if (!disposed) lease.TryPublish(() => { if (error != null && error.Code != "configuration-deferred") RuleConfigurationState.Prepare(null); status.ReportFile(error); return null; }, out _);
            }), DispatcherPriority.Background);
        }

        private void PreferenceEditCompleted(object sender, PreferenceEditEventArgs edit)
        {
            dispatcher.VerifyAccess();
            if (!disposed) status.ReportPreference(edit);
        }

        private void StatusChanged()
        {
            PropertyChanged?.Invoke(this, new(nameof(StatusText)));
            PropertyChanged?.Invoke(this, new(nameof(Diagnostic)));
            PropertyChanged?.Invoke(this, new(nameof(HasPreferenceError)));
        }

        private void RetryEdits(object sender, EventArgs args)
        {
            if (!Ready()) return;
            editTimer.Stop();
            var edits = pendingEdits.ToArray();
            pendingEdits.Clear();
            try
            {
                foreach (var edit in edits) typeof(Settings).GetProperty(edit.Key).SetValue(settings, edit.Value);
            }
            finally
            {
                // A new override may reject the queued preference before its
                // cancellation callback. Retain only a newly deferred edit.
                RuleConfigurationState.DeferPreviewOff(pendingEdits.GetValueOrDefault(nameof(Settings.EnableTaskbarThumbnails)) is false);
            }
            status.SetPending(false);
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            if (dispatcher.CheckAccess()) Dispose();
            else await dispatcher.InvokeAsync(Dispose);
            if (watch != null) await watch.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            stop.Cancel();
            watch?.Dispose();
            editTimer.Stop();
            editTimer.Tick -= RetryEdits;
            pendingEdits.Clear();
            owner.PreferenceEditCompleted -= PreferenceEditCompleted;
            status.Changed -= StatusChanged;
            owner.Transition = null;
            RuleConfigurationState.DeferPreviewOff(false);
            RuleConfigurationState.Prepare(null);
            PropertyChanged = null;
        }
    }
}
