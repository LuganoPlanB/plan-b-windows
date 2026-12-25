// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using PlanBDesktop.Taskbar.SupportingClasses;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class TaskInputPolicyTests
    {
        public static IEnumerable<object[]> LegacyCases()
        {
            foreach (var surface in new[] { TaskInputSurface.Task, TaskInputSurface.Thumbnail })
            foreach (int mode in new[] { 0, 1, -1, 23 })
            foreach (var modifiers in new[] { TaskInputModifiers.None, TaskInputModifiers.Shift, TaskInputModifiers.Control | TaskInputModifiers.Alt | TaskInputModifiers.Windows, TaskInputModifiers.Shift | TaskInputModifiers.Control | TaskInputModifiers.Alt })
            foreach (int count in new[] { 0, 1, 3 })
            foreach (bool hasWindow in new[] { false, true })
            foreach (var gesture in new[] { TaskGesture.Activate, TaskGesture.KeyboardActivate, TaskGesture.MiddleRelease, TaskGesture.PointerActivate })
                yield return new object[] { surface, mode, modifiers, count, hasWindow, gesture };
        }

        [Theory]
        [MemberData(nameof(LegacyCases))]
        public void Legacy_decision_table(TaskInputSurface surface, int mode, TaskInputModifiers modifiers, int count, bool hasWindow, TaskGesture gesture)
        {
            var input = new TaskInputState { Surface = surface, MiddleClickMode = mode, Modifiers = modifiers, GroupCount = count, HasWindow = hasWindow, Gesture = gesture };
            // Independent transcription of the pre-extraction branches at start SHA
            // 96d369a: TaskButton.SelectWindow/MouseUp and TaskThumbnail.SelectWindow/MouseUp.
            var expectedAction = TaskInputAction.None;
            var expectedPopup = TaskPopupAction.None;
            bool shift = (modifiers & TaskInputModifiers.Shift) != 0;
            if (gesture == TaskGesture.MiddleRelease)
            {
                if (surface == TaskInputSurface.Thumbnail)
                {
                    if (hasWindow) { expectedAction = TaskInputAction.CloseWindow; expectedPopup = TaskPopupAction.CloseIfSingle; }
                }
                // Empty closeWindows had no effects. Do not retain an executable
                // close request that could later resolve to a replacement group.
                else if (mode == 0 && shift || mode == 1 && !shift) expectedAction = hasWindow ? TaskInputAction.CloseGroup : TaskInputAction.None;
                else if (hasWindow) expectedAction = TaskInputAction.LaunchInstance;
            }
            else if (surface == TaskInputSurface.Task && count > 1)
                expectedPopup = gesture == TaskGesture.KeyboardActivate ? TaskPopupAction.OpenAndFocus : TaskPopupAction.Open;
            else if (hasWindow)
            {
                expectedAction = shift ? TaskInputAction.LaunchInstance : TaskInputAction.ActivateWindow;
                if (!shift) expectedPopup = TaskPopupAction.Close;
            }
            else if (surface == TaskInputSurface.Task) expectedPopup = TaskPopupAction.Close;
            AssertIntent(input, expectedAction, expectedPopup);
        }

        [Theory]
        [InlineData(false, false, TaskInputAction.ActivateWindow)]
        [InlineData(false, true, TaskInputAction.ActivateWindow)]
        [InlineData(true, false, TaskInputAction.ActivateWindow)]
        [InlineData(true, true, TaskInputAction.MinimizeWindow)]
        public void Activation_uses_active_and_minimizable_state(bool active, bool minimizable, TaskInputAction expected)
        {
            foreach (var surface in new[] { TaskInputSurface.Task, TaskInputSurface.Thumbnail })
            foreach (bool uwp in new[] { false, true })
                AssertIntent(new TaskInputState { Surface = surface, HasWindow = true, IsActive = active, CanMinimize = minimizable, IsUwp = uwp }, expected, TaskPopupAction.Close);
        }

        [Theory]
        [InlineData(TaskGesture.Activate)]
        [InlineData(TaskGesture.KeyboardActivate)]
        public void Group_list_does_not_launch_or_open_even_with_shift(TaskGesture gesture)
        { AssertIntent(new TaskInputState { Gesture = gesture, GroupCount = 2, ListMode = true, HasWindow = true, Modifiers = TaskInputModifiers.Shift }, TaskInputAction.None); }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, true)]
        public void Hover_requires_previews_or_group(bool previews, bool group, bool opens)
        {
            var input = new TaskInputState { Gesture = TaskGesture.HoverElapsed, HasWindow = true, HoverCurrent = true, PointerOver = true, PreviewsEnabled = previews, GroupCount = group ? 2 : 1 };
            AssertIntent(input, TaskInputAction.None, opens ? TaskPopupAction.Open : TaskPopupAction.None);
            input.ListMode = true; AssertIntent(input, TaskInputAction.None);
            input.ListMode = false; input.HoverCurrent = false; AssertIntent(input, TaskInputAction.None);
            input.HoverCurrent = true; input.PointerOver = false; AssertIntent(input, TaskInputAction.None);
        }

        [Theory]
        [InlineData(0, false, 100, 0)]
        [InlineData(400, false, 100, 400)]
        [InlineData(400, true, 250, 650)]
        [InlineData(-1, true, -1, 0)]
        public void Preview_and_drag_delay_preserve_valid_settings(int hover, bool autoHide, int extra, int expected)
        { Assert.Equal(TimeSpan.FromMilliseconds(expected), TaskInputPolicy.HoverDelay(TimeSpan.FromMilliseconds(hover), autoHide, extra)); }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void Drag_hover_activates_first_window_without_shift_or_group_navigation(bool drag, bool window)
        { AssertIntent(new TaskInputState { Gesture = TaskGesture.DragHoverElapsed, InDrag = drag, HasWindow = window, GroupCount = 3, Modifiers = TaskInputModifiers.Shift }, drag && window ? TaskInputAction.ActivateWindow : TaskInputAction.None); }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void Shortcut_activation_and_release_after_drag(bool hasShortcut, bool dragged)
        {
            var input = new TaskInputState { Surface = TaskInputSurface.Shortcut, HasShortcut = hasShortcut, ReleaseAfterDrag = dragged };
            AssertIntent(input, hasShortcut && !dragged ? TaskInputAction.LaunchShortcut : TaskInputAction.None);
            input.Gesture = TaskGesture.KeyboardActivate;
            AssertIntent(input, hasShortcut ? TaskInputAction.LaunchShortcut : TaskInputAction.None);
            input.Gesture = TaskGesture.MiddleRelease; AssertIntent(input, TaskInputAction.None);
        }

        [Fact]
        public void Shortcut_drag_thresholds_are_strict_and_release_cancels()
        {
            Assert.True(TaskInputPolicy.BeginShortcutDrag(false, true, true, 2, 2, 20, 5, 0, 4, 4));
            Assert.True(TaskInputPolicy.BeginShortcutDrag(false, true, true, 2, 2, 20, 0, -5, 4, 4));
            Assert.False(TaskInputPolicy.BeginShortcutDrag(false, true, true, 2, 2, 20, 4, -4, 4, 4));
            Assert.False(TaskInputPolicy.BeginShortcutDrag(true, true, true, 2, 2, 20, 5, 5, 4, 4));
            Assert.False(TaskInputPolicy.BeginShortcutDrag(false, false, true, 2, 2, 20, 5, 5, 4, 4));
            Assert.False(TaskInputPolicy.BeginShortcutDrag(false, true, false, 2, 2, 20, 5, 5, 4, 4));
            Assert.False(TaskInputPolicy.BeginShortcutDrag(false, true, true, 21, 2, 20, 5, 5, 4, 4));
            Assert.False(TaskInputPolicy.BeginShortcutDrag(false, true, true, 2, 21, 20, 5, 5, 4, 4));
        }

        [Fact]
        public void Explicit_pin_close_launch_and_cancel_keep_target_scope()
        {
            var input = new TaskInputState { HasWindow = true, Gesture = TaskGesture.Pin };
            AssertIntent(input, TaskInputAction.PinWindow);
            input.IsPinned = true; AssertIntent(input, TaskInputAction.None);
            input.Gesture = TaskGesture.NewInstance; input.IsUwp = true; AssertIntent(input, TaskInputAction.LaunchInstance);
            input.Gesture = TaskGesture.Close; AssertIntent(input, TaskInputAction.CloseGroup);
            input.Surface = TaskInputSurface.Thumbnail; AssertIntent(input, TaskInputAction.CloseWindow, TaskPopupAction.CloseIfSingle);
            input.Gesture = TaskGesture.Cancel; AssertIntent(input, TaskInputAction.None, TaskPopupAction.Close);
            input.HasWindow = false; input.Gesture = TaskGesture.NewInstance; AssertIntent(input, TaskInputAction.None);
            input.Gesture = TaskGesture.Close; AssertIntent(input, TaskInputAction.None);
            input.Surface = TaskInputSurface.Shortcut; AssertIntent(input, TaskInputAction.None);
        }

        [Fact]
        public void Null_unknown_and_unavailable_inputs_have_no_effect()
        {
            AssertIntent(null, TaskInputAction.None);
            AssertIntent(new TaskInputState { Surface = (TaskInputSurface)999, HasWindow = true }, TaskInputAction.None);
            AssertIntent(new TaskInputState { Gesture = (TaskGesture)999, HasWindow = true }, TaskInputAction.None);
            foreach (TaskGesture gesture in Enum.GetValues<TaskGesture>())
                AssertIntent(new TaskInputState { Available = false, HasWindow = true, HasShortcut = true, Gesture = gesture }, TaskInputAction.None);
        }

        [Fact]
        public void Empty_task_has_no_executable_close_or_hover_intent()
        {
            var input = new TaskInputState { Gesture = TaskGesture.Close };
            AssertIntent(input, TaskInputAction.None);
            input.Gesture = TaskGesture.MiddleRelease; input.MiddleClickMode = 1;
            AssertIntent(input, TaskInputAction.None);
            input.MiddleClickMode = 0; input.Modifiers = TaskInputModifiers.Shift;
            AssertIntent(input, TaskInputAction.None);
            input.Gesture = TaskGesture.HoverElapsed; input.PreviewsEnabled = true; input.PointerOver = true; input.HoverCurrent = true;
            AssertIntent(input, TaskInputAction.None);
        }

        private static void AssertIntent(TaskInputState input, TaskInputAction action, TaskPopupAction popup = TaskPopupAction.None)
        {
            var intent = TaskInputPolicy.Choose(input);
            Assert.Equal(action, intent.Action);
            Assert.Equal(popup, intent.Popup);
        }
    }
}
