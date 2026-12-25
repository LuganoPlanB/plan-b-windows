// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using ManagedShell.Common.Enums;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class DesktopConfigurationStatusTests
    {
        [Theory]
        [InlineData("hotkey-registration-failed", "Shortcut unavailable.")]
        [InlineData("configuration-rollback-failed", "Previous shortcuts could not be restored.")]
        [InlineData("invalid-action", "Correct file.")]
        public void NativeAndRollbackFeedbackRemainDistinctFromInvalidInput(string code, string expected)
        {
            var status = new DesktopConfigurationStatus();
            status.ReportFile(new("keybindings.toml", 3, 1, "keybindings.Ctrl+Alt+F8", code));
            string text = status.Format("Correct file.", "Apply failed.", "Preference rejected.", "Pending.",
                "Shortcut unavailable.", "Previous shortcuts could not be restored.");
            Assert.StartsWith(expected, text); Assert.Contains("keybindings.toml:3:1 [keybindings.Ctrl+Alt+F8]", text);
            if (code != "invalid-action") Assert.DoesNotContain("Correct file.", text);
        }
        private const string RejectedPreference = "Preference rejected. Try another selection.";
        private const string ApplyFailed = "Configuration failed. Resolve conflict and reload.";
        private const string Pending = "Pending menu closure.";
        private static string Text(DesktopConfigurationStatus status) => status.Format("Correct file and reload.", ApplyFailed, RejectedPreference, Pending);
        private static PreferenceEditEventArgs Edit(string property, SettingsChangeStatus status) => new(property, new(status));

        [Fact]
        public void UnrelatedWatcherReportsAndEditsCannotClearPreferenceFailure()
        {
            var status = new DesktopConfigurationStatus();
            int changes = 0;
            status.Changed += () => changes++;
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), SettingsChangeStatus.Failed));
            Assert.Equal(RejectedPreference, Text(status));
            Assert.Null(status.Diagnostic);
            status.ReportFile(null); status.ReportFile(null);
            status.ReportPreference(Edit(nameof(Settings.ShowTaskbarLabels), SettingsChangeStatus.Applied));
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), SettingsChangeStatus.Busy));
            Assert.True(status.HasPreferenceError);
            Assert.Equal(1, changes);
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), SettingsChangeStatus.Applied));
            Assert.False(status.HasPreferenceError);
            Assert.Equal("", Text(status));
            Assert.Equal(2, changes);
        }

        [Fact]
        public void FileAndPreferenceErrorsRecoverIndependently()
        {
            var status = new DesktopConfigurationStatus();
            var file = new ConfigurationDiagnostic("desktop.toml", 4, 3, "taskbar.labels", "invalid-value-or-type");
            status.ReportFile(file);
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), SettingsChangeStatus.Failed));
            Assert.Contains("desktop.toml:4:3 [taskbar.labels]", Text(status));
            Assert.Contains(RejectedPreference, Text(status));
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), SettingsChangeStatus.Applied));
            Assert.Equal(file, status.Diagnostic);
            Assert.False(status.HasPreferenceError);
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), SettingsChangeStatus.Failed));
            status.ReportFile(null);
            Assert.Equal(RejectedPreference, Text(status));
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), SettingsChangeStatus.Applied));
            Assert.Equal("", Text(status));
        }

        [Theory]
        [InlineData(SettingsChangeStatus.Failed)] [InlineData(SettingsChangeStatus.Owned)] [InlineData(SettingsChangeStatus.Conflict)]
        public void RejectionsAreCoalescedPerPreferenceAndPendingDoesNotEraseThem(SettingsChangeStatus failure)
        {
            var status = new DesktopConfigurationStatus();
            int changes = 0;
            status.Changed += () => changes++;
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), failure));
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), failure));
            Assert.Equal(1, changes);
            status.ReportPreference(Edit(nameof(Settings.ShowTaskbarLabels), failure));
            status.SetPending(true); status.SetPending(true);
            Assert.Contains(Pending, Text(status));
            Assert.Contains(RejectedPreference, Text(status));
            status.ReportPreference(Edit(nameof(Settings.PlanBMenuHotKey), SettingsChangeStatus.Applied));
            Assert.True(status.HasPreferenceError);
            status.ReportPreference(Edit(nameof(Settings.ShowTaskbarLabels), SettingsChangeStatus.Applied));
            Assert.Equal(Pending, Text(status));
            status.SetPending(false);
            Assert.Equal("", Text(status));
        }

        [Fact]
        public void ApplyFailureUsesSafeActualOverrideLocation()
        {
            var error = SettingsConfiguration.LocateApplyFailure(new(IconSize: new(IconSize.Large, 7, 5)),
                new(nameof(Settings.TaskbarIconSize), "configuration-rollback-failed"));
            Assert.Equal(new ConfigurationDiagnostic("desktop.toml", 7, 5, "taskbar.icon_size", "configuration-rollback-failed"), error);
            var status = new DesktopConfigurationStatus();
            status.ReportFile(error);
            Assert.Contains("desktop.toml:7:5 [taskbar.icon_size]", Text(status));
        }

        [Theory]
        [InlineData(null)] [InlineData("$ownership")] [InlineData(nameof(Settings.PlanBMenuHotKey))]
        public void ApplyFailureWithoutLocatedOverrideDoesNotInventAFile(string property)
        {
            var status = new DesktopConfigurationStatus();
            var error = SettingsConfiguration.LocateApplyFailure(new(), new(property, "configuration-apply-failed"));
            Assert.Null(error.File);
            Assert.Equal(0, error.Line);
            status.ReportFile(error);
            Assert.Equal(ApplyFailed, Text(status));
            Assert.DoesNotContain("desktop.toml", Text(status));
            status.ReportFile(null);
            Assert.Equal("", Text(status));
        }
    }
}
