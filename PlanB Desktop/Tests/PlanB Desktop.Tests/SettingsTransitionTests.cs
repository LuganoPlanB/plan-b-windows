// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using PlanBDesktop.Common;
using ManagedShell.Common.Enums;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class SettingsTransitionTests
    {
        [Fact]
        public void ListenersSeeCompleteCandidateAndOnlyChangedProperties()
        {
            var settings = new Settings();
            using var owner = new SettingsConfiguration(settings, null, _ => throw new Exception("Unexpected save"));
            owner.Transition = new();
            var names = new List<string>();
            System.ComponentModel.PropertyChangedEventHandler listener = (_, e) =>
            {
                names.Add(e.PropertyName);
                Assert.False(settings.ShowTaskbarLabels);
                Assert.Equal(IconSize.Large, settings.TaskbarIconSize);
            };
            settings.PropertyChanged += listener;
            try
            {
                Assert.True(owner.Apply(new(Labels: new(false), IconSize: new(IconSize.Large))).Applied);
                Assert.Equal(new[] { nameof(Settings.TaskbarIconSize), nameof(Settings.ShowTaskbarLabels) }, names);
            }
            finally { settings.PropertyChanged -= listener; owner.Transition = null; }
        }

        [Theory]
        [InlineData(0, false)] [InlineData(0, true)]
        [InlineData(1, false)] [InlineData(1, true)]
        [InlineData(2, false)] [InlineData(2, true)]
        public void FaultBeforeOrAfterEachParticipantRestoresSettingsAndNativeState(int index, bool after)
        {
            var settings = new Settings();
            int saves = 0;
            using var owner = new SettingsConfiguration(settings, null, _ => saves++);
            bool first = true, second = true, injected = false;
            settings.PropertyChanged += (_, _) => first = settings.ShowTaskbarLabels;
            settings.PropertyChanged += (_, _) => second = settings.ShowTaskbarLabels;
            owner.Transition = new()
            {
                Checkpoint = (step, completed) =>
                {
                    if (step == index && completed == after) { injected = true; throw new InvalidOperationException("synthetic"); }
                }
            };
            Assert.Equal(SettingsChangeStatus.Failed, owner.Apply(new(Labels: new(false))).Status);
            Assert.True(injected);
            Assert.True(settings.ShowTaskbarLabels);
            Assert.True(owner.PreferenceSnapshot.Tasks.Labels);
            Assert.False(owner.IsOwned(nameof(Settings.ShowTaskbarLabels)));
            Assert.True(first && second);
            Assert.Equal(new DesktopOverrides(), owner.CurrentOverrides);
            Assert.Equal(0, saves);
            owner.Transition = null;
        }

        [Fact]
        public void FailingListenerIsCompensatedAndFailedUndoDoesNotStopIndependentUndo()
        {
            var settings = new Settings();
            using var owner = new SettingsConfiguration(settings, null, _ => throw new Exception("Unexpected save"));
            var sequence = new List<string>();
            bool independent = true, failing = true;
            settings.PropertyChanged += (_, _) => { independent = settings.ShowTaskbarLabels; sequence.Add("independent:" + independent); };
            settings.PropertyChanged += (_, _) =>
            {
                failing = settings.ShowTaskbarLabels;
                sequence.Add("failing:" + failing);
                throw new InvalidOperationException("synthetic partial mutation, including undo");
            };
            SettingsTransitionFailure diagnostic = null;
            owner.Transition = new() { Report = error => diagnostic = error };
            Assert.False(owner.Apply(new(Labels: new(false))).Applied);
            Assert.True(independent && failing && settings.ShowTaskbarLabels);
            Assert.Equal(new[] { "independent:False", "failing:False", "failing:True", "independent:True" }, sequence);
            Assert.Equal("configuration-rollback-failed", diagnostic.Code);
            owner.Transition = null;
        }

        [Theory]
        [InlineData(false)] [InlineData(true)]
        public void PreflightOrBoundaryFailurePublishesNothing(bool boundary)
        {
            var settings = new Settings();
            using var owner = new SettingsConfiguration(settings, null, _ => throw new Exception("Unexpected save"));
            int notifications = 0;
            settings.PropertyChanged += (_, _) => notifications++;
            owner.Transition = new()
            {
                Preflight = () => { if (!boundary) throw new InvalidOperationException("synthetic"); },
                Enter = (_, _) => throw new InvalidOperationException("synthetic")
            };
            Assert.False(owner.Apply(new(Labels: new(false))).Applied);
            Assert.True(settings.ShowTaskbarLabels);
            Assert.Equal(0, notifications);
            owner.Transition = null;
        }

        [Fact]
        public void FailedPreferenceEditNeverSavesAndLaterRetryUsesSameCoordinator()
        {
            var settings = new Settings();
            int saves = 0;
            using var owner = new SettingsConfiguration(settings, null, _ => saves++);
            bool fail = true;
            owner.Transition = new() { Checkpoint = (_, _) => { if (fail) throw new InvalidOperationException("synthetic"); } };
            settings.ShowTaskbarLabels = false;
            Assert.True(settings.ShowTaskbarLabels);
            Assert.Equal(SettingsChangeStatus.Failed, owner.LastEdit.Status);
            Assert.Equal(0, saves);
            fail = false;
            settings.ShowTaskbarLabels = false;
            Assert.False(settings.ShowTaskbarLabels);
            Assert.False(owner.PreferenceSnapshot.Tasks.Labels);
            Assert.Equal(1, saves);
            owner.Transition = null;
        }

        [Theory]
        [InlineData(false)] [InlineData(true)]
        public void RejectedEditRefreshesPresentationAfterRestoreWithoutRunningLaterParticipants(bool preflight)
        {
            var settings = new Settings();
            int saves = 0, laterCalls = 0;
            var completions = new List<(string, SettingsChangeStatus, bool)>();
            using var owner = new SettingsConfiguration(settings, null, _ => saves++);
            bool fail = true;
            settings.PropertyChanged += (_, _) => { if (fail && !settings.ShowTaskbarLabels) throw new InvalidOperationException("synthetic"); };
            settings.PropertyChanged += (_, _) => laterCalls++;
            owner.Transition = new() { Preflight = () => { if (preflight && fail) throw new InvalidOperationException("synthetic"); } };
            bool displayedValue = false; // initiating control already displays the rejected choice
            owner.PreferenceEditCompleted += (_, _) => throw new InvalidOperationException("synthetic presentation failure");
            owner.PreferenceEditCompleted += (_, edit) =>
            {
                completions.Add((edit.Property, edit.Result.Status, owner.PreferenceSnapshot.Tasks.Labels));
                displayedValue = settings.ShowTaskbarLabels;
            };
            settings.ShowTaskbarLabels = false;
            Assert.True(displayedValue && settings.ShowTaskbarLabels);
            Assert.Equal(0, laterCalls);
            Assert.Equal(0, saves);
            Assert.Equal((nameof(Settings.ShowTaskbarLabels), SettingsChangeStatus.Failed, true), completions[0]);
            fail = false;
            settings.ShowTaskbarLabels = false;
            Assert.False(displayedValue || settings.ShowTaskbarLabels);
            Assert.Equal(1, laterCalls);
            Assert.Equal(1, saves);
            Assert.Equal(2, completions.Count);
            Assert.Equal((nameof(Settings.ShowTaskbarLabels), SettingsChangeStatus.Applied, false), completions[1]);
            owner.Transition = null;
        }

        [Fact]
        public void DeferredEditsKeepOnlyLatestValueAndRespectNewOwnershipAtReplay()
        {
            var settings = new Settings();
            int saves = 0;
            using var owner = new SettingsConfiguration(settings, null, _ => saves++);
            var pending = new Dictionary<string, object>();
            bool ready = false;
            owner.Transition = new() { Ready = () => ready, DeferEdit = (key, value) => pending[key] = value };
            settings.ShowTaskbarLabels = false;
            settings.ShowTaskbarLabels = true;
            settings.ShowTaskbarLabels = false;
            Assert.True(settings.ShowTaskbarLabels);
            Assert.Equal(SettingsChangeStatus.Busy, owner.LastEdit.Status);
            Assert.Single(pending);
            Assert.Equal(0, saves);
            ready = true;
            Assert.True(owner.Apply(new(Labels: new(true))).Applied);
            typeof(Settings).GetProperty(nameof(Settings.ShowTaskbarLabels)).SetValue(settings, pending[nameof(Settings.ShowTaskbarLabels)]);
            Assert.True(settings.ShowTaskbarLabels);
            Assert.Equal(SettingsChangeStatus.Owned, owner.LastEdit.Status);
            Assert.Equal(0, saves);
            owner.Transition = null;
        }

        [Fact]
        public void OwnershipParticipantFailureRestoresProvenanceAndEffectiveSnapshot()
        {
            var settings = new Settings();
            using var owner = new SettingsConfiguration(settings, null, _ => throw new Exception("Unexpected save"));
            bool owned = false;
            owner.OwnershipChanged += (_, _) =>
            {
                owned = owner.IsOwned(nameof(Settings.ShowTaskbarLabels));
                if (owned) throw new InvalidOperationException("synthetic ownership UI failure");
            };
            owner.Transition = new();
            Assert.False(owner.Apply(new(Labels: new(false))).Applied);
            Assert.False(owned);
            Assert.False(owner.IsOwned(nameof(Settings.ShowTaskbarLabels)));
            Assert.True(settings.ShowTaskbarLabels);
            owner.Transition = null;
        }

        [Fact]
        public void ReselectingCurrentEnumReplacesDeferredIntentWithoutSaving()
        {
            var settings = new Settings();
            int saves = 0;
            using var owner = new SettingsConfiguration(settings, null, _ => saves++);
            var pending = new Dictionary<string, object>();
            bool ready = false;
            owner.Transition = new() { Ready = () => ready, DeferEdit = (key, value) => pending[key] = value,
                CancelDeferredEdit = key => pending.Remove(key) };
            var initial = settings.TaskbarIconSize;
            settings.TaskbarIconSize = initial == IconSize.Large ? IconSize.Small : IconSize.Large;
            settings.TaskbarIconSize = initial;
            Assert.Equal(initial, pending[nameof(Settings.TaskbarIconSize)]);
            ready = true;
            settings.TaskbarIconSize = (IconSize)pending[nameof(Settings.TaskbarIconSize)];
            Assert.Empty(pending);
            Assert.Equal(initial, settings.TaskbarIconSize);
            Assert.Equal(0, saves);
            owner.Transition = null;
        }

        private sealed class Boundary : ISettingsTransitionBoundary
        {
            internal bool Committed, Disposed;
            internal Action Rollback;
            public void Commit() => Committed = true;
            public void Dispose() { Disposed = true; if (!Committed) Rollback?.Invoke(); }
        }

        [Fact]
        public void RejectedDependentEditIdentifiesOnlyRequestedAndAffectedPropertiesForRefresh()
        {
            var settings = new Settings { TaskbarMode = 2, EnableMenuBarAutoHide = true };
            using var owner = new SettingsConfiguration(settings, null, _ => throw new Exception("Unexpected save"));
            owner.Transition = new() { Checkpoint = (_, _) => throw new InvalidOperationException("synthetic") };
            PreferenceEditEventArgs completed = null;
            owner.PreferenceEditCompleted += (_, edit) => completed = edit;
            settings.MenuBarEdge = ManagedShell.AppBar.AppBarEdge.Bottom;
            Assert.NotNull(completed);
            Assert.Equal(SettingsChangeStatus.Failed, completed.Result.Status);
            Assert.Equal(new[] { nameof(Settings.EnableMenuBarAutoHide), nameof(Settings.MenuBarEdge) }, completed.Properties.OrderBy(p => p, StringComparer.Ordinal));
            owner.Transition = null;
        }

        [Fact]
        public void StageFailureRestoresInitiallyAutoHiddenMenuWithoutListenerCompensation()
        {
            var settings = new Settings { EnableMenuBarAutoHide = true };
            var previous = settings.CopyPreferences();
            var candidate = settings.CopyPreferences();
            candidate.MenuBarEdge = ManagedShell.AppBar.AppBarEdge.Bottom;
            bool nativeAutoHide = true;
            var boundary = new Boundary { Rollback = () => nativeAutoHide = true };
            int notifications = 0;
            settings.PropertyChanged += (_, _) => notifications++;
            var transition = new SettingsTransition
            {
                Enter = (before, after) =>
                {
                    Assert.True(before.Bars.MenuAutoHide && after.Bars.MenuAutoHide);
                    nativeAutoHide = false; // real native pre-disable is covered by the guest scenario
                    return boundary;
                }
            };
            Assert.False(transition.Execute(settings, candidate,
                () => { settings.EnableMenuBarAutoHide = false; settings.MenuBarEdge = candidate.MenuBarEdge; throw new InvalidOperationException("synthetic staging failure"); },
                () => settings.SetBarPreferences(BarSettings.Capture(previous))));
            Assert.True(nativeAutoHide && settings.EnableMenuBarAutoHide && boundary.Disposed);
            Assert.Equal(previous.MenuBarEdge, settings.MenuBarEdge);
            Assert.False(boundary.Committed);
            Assert.Equal(0, notifications);
        }

        [Theory]
        [InlineData(false)] [InlineData(true)]
        public void NativeBoundaryGetsSnapshotsAndCommitsOnlyOnSuccessfulNotifications(bool fail)
        {
            var settings = new Settings { EnableMenuBarAutoHide = true };
            using var owner = new SettingsConfiguration(settings, null, _ => throw new Exception("Unexpected save"));
            var boundary = new Boundary();
            var events = new List<string>();
            bool sawCompletePlan = false;
            owner.Transition = new()
            {
                Enter = (before, after) =>
                {
                    sawCompletePlan = before.Bars.MenuAutoHide && after.Bars.MenuAutoHide && before.Bars.MenuEdge != after.Bars.MenuEdge;
                    return boundary;
                }
            };
            System.ComponentModel.PropertyChangedEventHandler listener = (_, e) =>
            {
                events.Add(e.PropertyName);
                if (fail) throw new InvalidOperationException("synthetic");
            };
            settings.PropertyChanged += listener;
            try
            {
                var result = owner.Apply(new(MenuPosition: new(ManagedShell.AppBar.AppBarEdge.Bottom),
                    TaskbarPosition: new(ManagedShell.AppBar.AppBarEdge.Top), MenuAutoHide: new(true)));
                Assert.Equal(!fail, result.Applied);
                Assert.True(sawCompletePlan && boundary.Disposed);
                Assert.Equal(!fail, boundary.Committed);
                if (!fail)
                {
                    Assert.Equal(nameof(Settings.EnableMenuBarAutoHide), events[^1]);
                    Assert.Single(events.FindAll(p => p == nameof(Settings.EnableMenuBarAutoHide)));
                }
            }
            finally { settings.PropertyChanged -= listener; owner.Transition = null; }
        }
    }
}
