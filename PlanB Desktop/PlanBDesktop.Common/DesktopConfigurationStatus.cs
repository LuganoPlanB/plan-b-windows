// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;

namespace PlanBDesktop.Common
{
    // Independent lifetimes: a watcher reconciliation can recover a file error,
    // but only a successful edit of the same preference recovers its rejection.
    internal sealed class DesktopConfigurationStatus
    {
        private readonly HashSet<string> rejectedPreferences = new(StringComparer.Ordinal);
        internal ConfigurationDiagnostic Diagnostic { get; private set; }
        internal bool Deferred { get; private set; }
        internal bool HasPreferenceError => rejectedPreferences.Count != 0;
        internal event Action Changed;

        internal string Format(string rejectedFile, string applyFailed, string rejectedPreference, string pending,
            string shortcutUnavailable = null, string rollbackFailed = null)
        {
            var messages = new List<string>();
            if (Diagnostic != null)
            {
                string message = Diagnostic.Code switch
                {
                    "hotkey-registration-failed" => shortcutUnavailable ?? applyFailed,
                    "configuration-rollback-failed" => Diagnostic.File == "keybindings.toml" ? rollbackFailed ?? applyFailed : applyFailed,
                    "configuration-apply-failed" => applyFailed,
                    _ => rejectedFile
                };
                messages.Add(Diagnostic.File != null && Diagnostic.Line > 0 && Diagnostic.Column > 0
                    ? $"{message} {Diagnostic.File}:{Diagnostic.Line}:{Diagnostic.Column} [{Diagnostic.Key}]"
                    : applyFailed);
            }
            if (HasPreferenceError) messages.Add(rejectedPreference);
            if (Deferred) messages.Add(pending);
            return string.Join(Environment.NewLine, messages);
        }

        internal void ReportFile(ConfigurationDiagnostic error, bool pending = false)
        {
            if (Equals(Diagnostic, error) && Deferred == pending) return;
            Diagnostic = error;
            Deferred = pending;
            Changed?.Invoke();
        }

        internal void SetPending(bool pending)
        {
            if (Deferred == pending) return;
            Deferred = pending;
            Changed?.Invoke();
        }

        internal void ReportPreference(PreferenceEditEventArgs edit)
        {
            if (edit.Result.Status == SettingsChangeStatus.Busy) return;
            bool changed = edit.Result.Applied ? rejectedPreferences.Remove(edit.Property) : rejectedPreferences.Add(edit.Property);
            if (changed) Changed?.Invoke();
        }
    }
}
