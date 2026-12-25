// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace PlanBDesktop.Common
{
    internal sealed record SettingsNotification(string Property, PropertyChangedEventHandler Handler)
    {
        internal void Run(Settings settings) => Handler(settings, new(Property));
    }

    // Consumed by the UI transaction; one native/display boundary per apply.
    // Tests replace it to verify commit/compensation lifetime independently.
    internal interface ISettingsTransitionBoundary : IDisposable { void Commit(); }
    internal sealed class SettingsRollbackException : Exception { }
    internal sealed record SettingsTransitionFailure(string Property, string Code);

    // One UI-thread transaction for file application and routed preference edits.
    // Existing listeners are participants, in their established notification order.
    // No listener sees staging; compensation sees the restored complete snapshot.
    internal sealed class SettingsTransition
    {
        internal Func<bool> Ready { get; init; } = () => true;
        internal Action Preflight { get; init; } = () => { };
        internal Func<FeatureSettings, FeatureSettings, ISettingsTransitionBoundary> Enter { get; init; } = (_, _) => null;
        internal Action<SettingsTransitionFailure> Report { get; init; } = _ => { };
        internal Action<string, object> DeferEdit { get; init; }
        internal Action<string> CancelDeferredEdit { get; init; }
        // Deterministic fault injection around actual participant callbacks.
        internal Action<int, bool> Checkpoint { get; init; } = (_, _) => { };
        internal bool Deferred { get; private set; }
        internal bool IsApplying { get; private set; }
        internal SettingsTransitionFailure LastFailure { get; private set; }

        internal bool Execute(Settings settings, Settings candidate, Action stage, Action restore, IEnumerable<SettingsNotification> final = null)
        {
            if (IsApplying) return false;
            LastFailure = null;
            Deferred = !Ready();
            if (Deferred) return false;
            var attempted = new List<SettingsNotification>();
            ISettingsTransitionBoundary boundary = null;
            ISettingsTransitionBoundary bars = null;
            IsApplying = true;
            bool staged = false;
            string property = null;
            try
            {
                Preflight();
                boundary = Enter(FeatureSettings.Capture(settings), FeatureSettings.Capture(candidate));
                bars = BarConfigurationState.Enter();
                // Legacy listeners must keep owning their native changes when
                // no configured layout consumer supplies a bar boundary.
                BarConfigurationState.IsTransitioning = bars != null;
                staged = true; // also restore if a setter fails halfway through staging
                var captured = settings.CaptureConfigurationNotifications(stage);
                var last = new Dictionary<(string, PropertyChangedEventHandler), int>();
                for (int i = 0; i < captured.Count; i++) last[(captured[i].Property, captured[i].Handler)] = i;
                // Keep final notifications, including menu auto-hide's canonical
                // last enable after edge changes. Native preflight disabled it.
                var notifications = captured.Where((n, i) => last[(n.Property, n.Handler)] == i)
                    .Concat(final ?? Array.Empty<SettingsNotification>()).ToArray();
                for (int i = 0; i < notifications.Length; i++)
                {
                    property = notifications[i].Property;
                    Checkpoint(i, false);
                    // A listener can throw after a partial native mutation.
                    attempted.Add(notifications[i]);
                    notifications[i].Run(settings);
                    Checkpoint(i, true);
                }
                bars?.Commit();
                boundary?.Commit();
                bars?.Dispose(); bars = null;
                boundary?.Dispose();
                boundary = null;
                return true;
            }
            catch (Exception error)
            {
                BarConfigurationState.IsRestoring = true;
                bool rollbackFailed = error is SettingsRollbackException;
                if (staged)
                {
                    try { settings.CaptureConfigurationNotifications(restore); }
                    catch { rollbackFailed = true; }
                    for (int i = attempted.Count - 1; i >= 0; i--)
                    {
                        try { attempted[i].Run(settings); }
                        catch { rollbackFailed = true; } // keep compensating independent listeners
                    }
                }
                try { bars?.Dispose(); }
                catch { rollbackFailed = true; }
                bars = null;
                try { boundary?.Dispose(); }
                catch { rollbackFailed = true; }
                boundary = null;
                LastFailure = new(property, rollbackFailed ? "configuration-rollback-failed" : "configuration-apply-failed");
                try { Report(LastFailure); }
                catch { /* Reporting cannot interrupt compensation. */ }
                return false;
            }
            finally
            {
                IsApplying = false;
                BarConfigurationState.IsTransitioning = false;
                BarConfigurationState.IsRestoring = false;
            }
        }
    }
}
