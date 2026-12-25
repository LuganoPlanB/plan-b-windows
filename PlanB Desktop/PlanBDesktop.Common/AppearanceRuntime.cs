// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PlanBDesktop.Common
{
    internal static class AppearanceConfigurationState
    {
        internal static AppearanceDocument Current { get; private set; } = AppearanceDocument.Default;
        internal static event EventHandler Changed;
        internal static int RuntimeOwners { get; set; }
        internal static bool Ready => RuntimeOwners > 0;
        internal static void Stage(AppearanceDocument document) => Current = document ?? AppearanceDocument.Default;
        internal static IEnumerable<SettingsNotification> Notifications() =>
            (Changed?.GetInvocationList() ?? Array.Empty<Delegate>()).Select(handler =>
                new SettingsNotification("$appearance", (_, _) => ((EventHandler)handler)(null, EventArgs.Empty)));
    }

    // One dispatcher owner overlays an already loaded compiled/legacy theme.
    // Resource creation precedes the single replacement; failure restores the
    // same prior dictionary. It never replaces controls, timers or selections.
    internal sealed class AppearanceRuntime : IDisposable
    {
        private readonly ResourceDictionary resources;
        private readonly Dispatcher dispatcher;
        private readonly Action layout;
        private readonly Func<double> textScale;
        private readonly Func<bool> contrast;
        private readonly Func<(BarColorPreference Menu, BarColorPreference Dock)> barColors;
        private (BarColorPreference Menu, BarColorPreference Dock) appliedColors, rollbackColors;
        private ResourceDictionary overlay;
        private AppearanceDocument applied;
        private AppearanceDocument rollbackDocument;
        private ResourceDictionary rollbackOverlay;
        private double rollbackScale;
        private bool rollbackContrast;
        private double scale;
        private bool highContrast, disposed, dirtyMetrics;
        internal ResourceDictionary Overlay => overlay;
        internal Action Checkpoint { get; set; } = () => { };

        internal AppearanceRuntime(ResourceDictionary resources, Dispatcher dispatcher, Action layout,
            Func<double> textScale = null, Func<bool> contrast = null, bool observeSystem = true,
            Func<(BarColorPreference Menu, BarColorPreference Dock)> barColors = null)
        {
            this.resources = resources; this.dispatcher = dispatcher; this.layout = layout;
            this.barColors = barColors;
            this.textScale = textScale ?? ReadTextScale; this.contrast = contrast ?? (() => SystemParameters.HighContrast);
            AppearanceConfigurationState.Changed += Changed;
            AppearanceConfigurationState.RuntimeOwners++;
            ObserveSystem = observeSystem;
            if (ObserveSystem) { SystemParameters.StaticPropertyChanged += ParametersChanged; SystemEvents.UserPreferenceChanged += PreferenceChanged; }
        }
        private bool ObserveSystem { get; }
        private void Changed(object sender, EventArgs args) => Refresh();
        private void ParametersChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args) => QueueRefresh();
        private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs args) => QueueRefresh();
        private bool queued;
        private void QueueRefresh()
        {
            if (disposed || dispatcher.HasShutdownStarted) return;
            dispatcher.BeginInvoke(new Action(() =>
            {
                if (disposed || queued) return;
                queued = true;
                dispatcher.BeginInvoke(new Action(() => { queued = false; if (!disposed) { try { Refresh(); } catch { /* Prior resources remain active; retry on next event. */ } } }), DispatcherPriority.Background);
            }));
        }
        internal void Refresh(bool force = false)
        {
            dispatcher.VerifyAccess();
            if (disposed) return;
            var next = AppearanceConfigurationState.Current;
            double nextScale = textScale();
            if (!double.IsFinite(nextScale) || nextScale < 1 || nextScale > 2.25) nextScale = 1;
            bool nextContrast = contrast();
            var nextColors = nextContrast ? default : barColors?.Invoke() ?? default;
            if (!force && !dirtyMetrics && applied == next && appliedColors == nextColors && scale == nextScale && highContrast == nextContrast && overlay != null && resources.MergedDictionaries.LastOrDefault() == overlay) return;
            bool compensation = BarConfigurationState.IsRestoring && rollbackOverlay != null && next == rollbackDocument && nextColors == rollbackColors && nextScale == rollbackScale && nextContrast == rollbackContrast;
            var candidate = compensation ? rollbackOverlay : next.CreateResources(nextContrast);
            if (!compensation)
            {
                candidate.Add("AppearanceTextScale", nextScale);
                ApplyBarColors(candidate, nextColors.Menu, "MenuHeaderForeground", "MenuBarBackground");
                ApplyBarColors(candidate, nextColors.Dock, "TaskbarItemForeground", "TaskbarTopBackground", "TaskbarBottomBackground");
            }
            foreach (string key in compensation ? Array.Empty<string>() : new[] { "SmallFontSize", "MediumFontSize", "LargeFontSize", "MediumTitleFontSize", "LargeTitleFontSize" })
            {
                object original = candidate.Contains(key) ? candidate[key] : resources.MergedDictionaries.Reverse()
                    .Where(d => !ReferenceEquals(d, overlay) && d.Contains(key)).Select(d => d[key]).FirstOrDefault();
                if (original is double size) candidate[key] = size * nextScale;
            }
            if (!compensation)
            {
                bool active = next.FontSize != null || next.Font != null || nextScale > 1;
                double large = candidate.Contains("LargeFontSize") && candidate["LargeFontSize"] is double value ? value : 14 * nextScale;
                double header = AppearanceConfiguration.MenuHeaderHeight(large, active);
                candidate.Add("AppearanceMenuHeaderHeight", header);
                candidate.Add("AppearanceMenuHeight", header + 1);
            }
            int position = overlay == null ? -1 : resources.MergedDictionaries.IndexOf(overlay);
            var previous = overlay;
            bool replace = position >= 0 && position == resources.MergedDictionaries.Count - 1;
            bool metrics = dirtyMetrics || applied?.Font != next.Font || applied?.FontSize != next.FontSize || applied?.Spacing != next.Spacing || scale != nextScale;
            metrics |= new[] { "SmallFontSize", "MediumFontSize", "LargeFontSize", "MediumTitleFontSize", "LargeTitleFontSize" }
                .Any(key => candidate.Contains(key) && previous?.Contains(key) == true && !Equals(candidate[key], previous[key]));
            bool layoutAttempted = false;
            try
            {
                if (replace) resources.MergedDictionaries[position] = candidate;
                else { if (position >= 0) resources.MergedDictionaries.RemoveAt(position); resources.MergedDictionaries.Add(candidate); }
                Checkpoint();
                if (metrics) { layoutAttempted = true; layout(); }
            }
            catch
            {
                if (replace) resources.MergedDictionaries[position] = previous;
                else { resources.MergedDictionaries.Remove(candidate); if (position >= 0) resources.MergedDictionaries.Insert(position, previous); }
                if (layoutAttempted) { dirtyMetrics = true; try { layout(); } catch { /* The owning transaction retries after restoring staged state. */ } }
                throw;
            }
            rollbackOverlay = overlay; rollbackDocument = applied; rollbackScale = scale; rollbackContrast = highContrast;
            rollbackColors = appliedColors;
            overlay = candidate; applied = next; scale = nextScale; highContrast = nextContrast;
            appliedColors = nextColors;
            dirtyMetrics = false;
        }
        private void ApplyBarColors(ResourceDictionary candidate, BarColorPreference preference, string textKey, params string[] backgroundKeys)
        {
            if (preference == null) return;
            if (preference.Text is uint text) candidate[textKey] = BarColorPreference.TextBrush(text);
            foreach (string key in backgroundKeys)
            {
                var theme = candidate.Contains(key) ? candidate[key] :
                    resources.MergedDictionaries.Reverse().FirstOrDefault(d => !ReferenceEquals(d, overlay) && d.Contains(key))?[key];
                if (preference.BackgroundBrush(theme as Brush) is Brush background) candidate[key] = background;
            }
        }

        private static double ReadTextScale()
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Accessibility", "TextScaleFactor", 100) is int value ? value / 100d : 1; }
            catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { return 1; }
        }
        public void Dispose()
        {
            dispatcher.VerifyAccess();
            if (disposed) return; disposed = true;
            AppearanceConfigurationState.Changed -= Changed;
            AppearanceConfigurationState.RuntimeOwners--;
            if (ObserveSystem) { SystemParameters.StaticPropertyChanged -= ParametersChanged; SystemEvents.UserPreferenceChanged -= PreferenceChanged; }
            if (overlay != null) resources.MergedDictionaries.Remove(overlay);
        }
    }
}
