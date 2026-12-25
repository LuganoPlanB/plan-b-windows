// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Taskbar.SupportingClasses;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class TaskInputSessionTests
    {
        private sealed class Fixture : IDisposable
        {
            internal TaskInputTarget[] Targets = { new TaskInputTarget(new object(), 1), new TaskInputTarget(new object(), 2) };
            internal bool Available = true;
            internal readonly List<(TaskInputAction Action, object Value)> Calls = new();
            internal readonly List<TaskPopupAction> Popups = new();
            internal Action<TaskInputAction, object> During;
            internal TaskInputSession Session;
            internal Fixture() => Session = NewSession();
            internal TaskInputSession NewSession() => new TaskInputSession(() => Targets, () => Available,
                (action, value) => { Calls.Add((action, value)); During?.Invoke(action, value); }, effect => Popups.Add(effect));
            internal static TaskInputState State(TaskGesture gesture = TaskGesture.NewInstance) => new TaskInputState { Gesture = gesture, HasWindow = true, GroupCount = 2 };
            public void Dispose() => Session.Dispose();
        }

        [Fact]
        public void Captured_target_dispatches_once_and_replay_has_no_effect()
        {
            using var f = new Fixture(); var ticket = f.Session.Capture();
            Assert.True(f.Session.Dispatch(Fixture.State(), ticket));
            Assert.False(f.Session.Dispatch(Fixture.State(), ticket));
            Assert.Single(f.Calls); Assert.True(ReferenceEquals(f.Targets[0].Value, f.Calls[0].Value));
        }

        [Fact]
        public void Reloaded_session_and_other_owner_reject_old_ticket()
        {
            using var f = new Fixture(); var ticket = f.Session.Capture();
            using var other = f.NewSession(); Assert.False(other.Dispatch(Fixture.State(), ticket));
            f.Session.Dispose(); using var reloaded = f.NewSession(); Assert.False(reloaded.Dispatch(Fixture.State(), ticket));
            Assert.True(reloaded.Dispatch(Fixture.State())); Assert.Single(f.Calls);
        }

        [Fact]
        public void Rebinding_membership_reorder_and_handle_changes_cancel_press()
        {
            using var f = new Fixture(); var original = f.Targets;
            foreach (var replacement in new[] { original.Reverse().ToArray(), original.Take(1).ToArray(),
                new[] { original[0] with { Handle = 3 }, original[1] }, new[] { new TaskInputTarget(new object(), 1), original[1] } })
            {
                f.Targets = original; var ticket = f.Session.Capture(); f.Targets = replacement;
                Assert.False(f.Session.Dispatch(Fixture.State(), ticket));
            }
            Assert.Empty(f.Calls);
        }

        [Fact]
        public void Invalidated_disabled_disposed_and_empty_targets_are_rejected()
        {
            using var f = new Fixture(); var ticket = f.Session.Capture(); f.Session.Invalidate();
            Assert.False(f.Session.Dispatch(Fixture.State(), ticket));
            f.Available = false; Assert.False(f.Session.Dispatch(Fixture.State()));
            f.Available = true; f.Targets = Array.Empty<TaskInputTarget>(); Assert.False(f.Session.Dispatch(Fixture.State()));
            f.Targets = new[] { new TaskInputTarget(new object(), 0) }; Assert.False(f.Session.Dispatch(Fixture.State()));
            f.Session.Dispose(); Assert.False(f.Session.Dispatch(Fixture.State())); Assert.Empty(f.Calls);
        }

        [Fact]
        public void Group_close_closes_original_members_once_despite_removal()
        {
            using var f = new Fixture(); var original = f.Targets;
            f.During = (_, value) => f.Targets = f.Targets.Where(target => !ReferenceEquals(target.Value, value)).ToArray();
            Assert.True(f.Session.Dispatch(Fixture.State(TaskGesture.Close)));
            Assert.Collection(f.Calls, call => Assert.True(ReferenceEquals(original[0].Value, call.Value)), call => Assert.True(ReferenceEquals(original[1].Value, call.Value)));
        }

        [Fact]
        public void Group_close_never_closes_added_replaced_or_retargeted_member()
        {
            using var f = new Fixture();
            f.During = (_, _) => f.Targets = new[] { new TaskInputTarget(new object(), 2) };
            Assert.True(f.Session.Dispatch(Fixture.State(TaskGesture.Close))); Assert.Single(f.Calls);
        }

        [Fact]
        public void Disposal_during_group_close_cancels_remaining_actions_and_popup()
        {
            using var f = new Fixture(); f.During = (_, _) => f.Session.Dispose();
            Assert.True(f.Session.Dispatch(Fixture.State(TaskGesture.Close))); Assert.Single(f.Calls); Assert.Empty(f.Popups);
        }

        [Fact]
        public void Duplicate_objects_and_duplicate_native_handles_are_rejected()
        {
            using var f = new Fixture(); var first = f.Targets[0];
            f.Targets = new[] { first, first }; Assert.False(f.Session.Dispatch(Fixture.State(TaskGesture.Close)));
            f.Targets = new[] { first, new TaskInputTarget(new object(), first.Handle) }; Assert.False(f.Session.Dispatch(Fixture.State(TaskGesture.Close)));
            Assert.Empty(f.Calls);
        }

        [Fact]
        public void Reentrant_dispatch_is_rejected_and_failure_recovers()
        {
            using var f = new Fixture(); f.During = (_, _) => Assert.False(f.Session.Dispatch(Fixture.State()));
            Assert.True(f.Session.Dispatch(Fixture.State())); Assert.Single(f.Calls);
            f.During = (_, _) => throw new InvalidOperationException(); Assert.False(f.Session.Dispatch(Fixture.State()));
            f.During = null; Assert.True(f.Session.Dispatch(Fixture.State()));
            Assert.Collection(f.Calls, call => Assert.Equal(TaskInputAction.LaunchInstance, call.Action),
                call => Assert.Equal(TaskInputAction.LaunchInstance, call.Action), call => Assert.Equal(TaskInputAction.LaunchInstance, call.Action));
        }

        [Fact]
        public void Descriptor_scope_and_bound_token_select_original_shortcut()
        {
            using var f = new Fixture(); f.Targets = new[] { new TaskInputTarget(new object(), 0, true) };
            var state = new TaskInputState { Surface = TaskInputSurface.Shortcut, HasShortcut = true };
            var ticket = f.Session.Capture();
            Assert.True(ticket.Bindings.Keys.All(token => ActionValidation.ValidContext(new ActionContext(ActionScope.Application, token))));
            Assert.True(f.Session.Dispatch(state, ticket)); Assert.Equal(TaskInputAction.LaunchShortcut, f.Calls[0].Action);
            Assert.True(ReferenceEquals(f.Targets[0].Value, f.Calls[0].Value));
            Assert.False(f.Session.Dispatch(Fixture.State()));
        }

        [Fact]
        public void Popup_only_sequences_revalidate_ticket_without_native_action()
        {
            using var f = new Fixture();
            Assert.True(f.Session.Dispatch(Fixture.State(TaskGesture.KeyboardActivate))); Assert.Equal(TaskPopupAction.OpenAndFocus, f.Popups[0]);
            Assert.True(f.Session.Dispatch(Fixture.State(TaskGesture.Cancel))); Assert.Equal(TaskPopupAction.Close, f.Popups[1]);
            Assert.Empty(f.Calls);
        }

        [Fact]
        public void Every_internal_descriptor_round_trips_and_validates_original_scope()
        {
            foreach (TaskInputAction action in Enum.GetValues<TaskInputAction>())
            {
                var descriptor = TaskInputSession.Describe(action);
                if (action == TaskInputAction.None) { Assert.True(descriptor == null); continue; }
                Assert.True(ActionValidation.TryReadDescriptor(ActionValidation.Serialize(descriptor), out var restored));
                Assert.Equal(descriptor.Id, restored.Id);
                var token = descriptor.Scope == ActionScope.Application ? "catalog." + new string('a', 64) : "window." + new string('a', 32);
                Assert.True(ActionValidation.TryParameters(descriptor, new ActionRequest(restored.Id, new ActionContext(restored.Scope, token), Array.Empty<ActionArgument>()), out _));
            }
            Assert.True(TaskInputSession.Describe((TaskInputAction)999) == null);
        }

        [Fact]
        public void All_operation_descriptors_drive_expected_internal_actions()
        {
            using var f = new Fixture();
            foreach (var pair in new[] { (TaskGesture.NewInstance, TaskInputAction.LaunchInstance), (TaskGesture.Pin, TaskInputAction.PinWindow),
                (TaskGesture.Close, TaskInputAction.CloseGroup), (TaskGesture.DragHoverElapsed, TaskInputAction.ActivateWindow) })
            {
                var state = Fixture.State(pair.Item1); state.InDrag = true;
                Assert.True(f.Session.Dispatch(state)); Assert.Equal(pair.Item2, f.Calls.Last().Action);
            }
            var single = Fixture.State(TaskGesture.Activate); single.GroupCount = 1; single.IsActive = true; single.CanMinimize = true;
            Assert.True(f.Session.Dispatch(single)); Assert.Equal(TaskInputAction.MinimizeWindow, f.Calls.Last().Action);
            single.Surface = TaskInputSurface.Thumbnail; single.Gesture = TaskGesture.MiddleRelease;
            Assert.True(f.Session.Dispatch(single)); Assert.Equal(TaskInputAction.CloseWindow, f.Calls.Last().Action);
            single.Gesture = TaskGesture.Activate; single.IsActive = false;
            Assert.True(f.Session.Dispatch(single)); Assert.Equal(TaskInputAction.ActivateWindow, f.Calls.Last().Action);
        }

        [Fact]
        public void Identity_and_launch_route_changes_cancel_captured_target()
        {
            using var f = new Fixture(); var ticket = f.Session.Capture();
            f.Targets = f.Targets.Select(target => target with { Identity = 2 }).ToArray();
            Assert.False(f.Session.Dispatch(Fixture.State(), ticket));
            ticket = f.Session.Capture(); f.Targets = f.Targets.Select(target => target with { Route = "changed" }).ToArray();
            Assert.False(f.Session.Dispatch(Fixture.State(), ticket)); Assert.Empty(f.Calls);
        }

        [Fact]
        public void Intervening_membership_change_cancels_even_if_originals_return()
        {
            using var f = new Fixture(); var ticket = f.Session.Capture();
            f.Session.MembershipChanged();
            Assert.False(f.Session.Dispatch(Fixture.State(), ticket));
            f.During = (_, value) => { f.Targets = f.Targets.Where(target => !ReferenceEquals(target.Value, value)).ToArray(); f.Session.MembershipChanged(); };
            Assert.True(f.Session.Dispatch(Fixture.State(TaskGesture.Close)));
            Assert.Collection(f.Calls, call => Assert.Equal(TaskInputAction.CloseGroup, call.Action), call => Assert.Equal(TaskInputAction.CloseGroup, call.Action));
        }
    }
}
