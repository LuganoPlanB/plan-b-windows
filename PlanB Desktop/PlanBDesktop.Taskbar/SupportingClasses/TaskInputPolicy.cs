// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    public enum TaskInputSurface { Task, Thumbnail, Shortcut }
    public enum TaskGesture { Activate, KeyboardActivate, MiddleRelease, HoverElapsed, DragHoverElapsed, NewInstance, Close, Pin, Cancel, PointerActivate }
    [Flags]
    public enum TaskInputModifiers { None = 0, Shift = 1, Control = 2, Alt = 4, Windows = 8 }
    public enum TaskInputAction { None, ActivateWindow, MinimizeWindow, LaunchInstance, LaunchShortcut, CloseWindow, CloseGroup, PinWindow }
    public enum TaskPopupAction { None, Open, OpenAndFocus, Close, CloseIfSingle }

    // Values are snapshots, never display labels or native objects. Adapters resolve the
    // target again when dispatching; the policy cannot authorize a stale window.
    public sealed class TaskInputState
    {
        public TaskInputSurface Surface { get; set; }
        public TaskGesture Gesture { get; set; }
        public TaskInputModifiers Modifiers { get; set; }
        public int MiddleClickMode { get; set; }
        public int GroupCount { get; set; }
        public bool HasWindow { get; set; }
        public bool HasShortcut { get; set; }
        public bool IsActive { get; set; }
        public bool CanMinimize { get; set; }
        public bool IsUwp { get; set; }
        public bool ListMode { get; set; }
        public bool PreviewsEnabled { get; set; }
        public bool PointerOver { get; set; }
        public bool HoverCurrent { get; set; }
        public bool InDrag { get; set; }
        public bool ReleaseAfterDrag { get; set; }
        public bool IsPinned { get; set; }
        public bool Available { get; set; } = true;
    }

    public readonly struct TaskInputIntent
    {
        public TaskInputAction Action { get; }
        public TaskPopupAction Popup { get; }
        public TaskInputIntent(TaskInputAction action, TaskPopupAction popup = TaskPopupAction.None)
        { Action = action; Popup = popup; }
    }

    public static class TaskInputPolicy
    {
        public static TaskInputIntent Choose(TaskInputState input)
        {
            if (input == null || !input.Available || !Enum.IsDefined(input.Surface)) return default;
            bool task = input.Surface == TaskInputSurface.Task;
            bool thumbnail = input.Surface == TaskInputSurface.Thumbnail;
            bool group = input.GroupCount > 1;
            bool shift = (input.Modifiers & TaskInputModifiers.Shift) != 0;
            switch (input.Gesture)
            {
                case TaskGesture.Cancel:
                    return new TaskInputIntent(TaskInputAction.None, TaskPopupAction.Close);
                case TaskGesture.HoverElapsed:
                    return task && input.HasWindow && input.HoverCurrent && input.PointerOver && !input.ListMode && (input.PreviewsEnabled || group)
                        ? new TaskInputIntent(TaskInputAction.None, TaskPopupAction.Open) : default;
                case TaskGesture.DragHoverElapsed:
                    return task && input.InDrag && input.HasWindow ? new TaskInputIntent(TaskInputAction.ActivateWindow) : default;
                case TaskGesture.Pin:
                    return task && input.HasWindow && !input.IsPinned ? new TaskInputIntent(TaskInputAction.PinWindow) : default;
                case TaskGesture.NewInstance:
                    return (task || thumbnail) && input.HasWindow ? new TaskInputIntent(TaskInputAction.LaunchInstance) : default;
                case TaskGesture.Close:
                    return task && input.HasWindow ? new TaskInputIntent(TaskInputAction.CloseGroup) : thumbnail && input.HasWindow
                        ? new TaskInputIntent(TaskInputAction.CloseWindow, TaskPopupAction.CloseIfSingle) : default;
                case TaskGesture.MiddleRelease:
                    // Unknown saved modes historically launch, even with Shift.
                    if (task && ((input.MiddleClickMode == 0 && shift) || (input.MiddleClickMode == 1 && !shift)))
                        return input.HasWindow ? new TaskInputIntent(TaskInputAction.CloseGroup) : default;
                    if (task && input.HasWindow) return new TaskInputIntent(TaskInputAction.LaunchInstance);
                    if (thumbnail && input.HasWindow) return new TaskInputIntent(TaskInputAction.CloseWindow, TaskPopupAction.CloseIfSingle);
                    return default;
                case TaskGesture.Activate:
                case TaskGesture.PointerActivate:
                case TaskGesture.KeyboardActivate:
                    if (input.Surface == TaskInputSurface.Shortcut)
                        return input.HasShortcut && (!input.ReleaseAfterDrag || input.Gesture == TaskGesture.KeyboardActivate)
                            ? new TaskInputIntent(TaskInputAction.LaunchShortcut) : default;
                    // Group navigation precedes Shift and the first-window lookup. List
                    // buttons retain their no-popup behavior, including keyboard use.
                    if (task && group) return input.ListMode ? default : new TaskInputIntent(TaskInputAction.None,
                        input.Gesture == TaskGesture.KeyboardActivate ? TaskPopupAction.OpenAndFocus : TaskPopupAction.Open);
                    if (!input.HasWindow) return task ? new TaskInputIntent(TaskInputAction.None, TaskPopupAction.Close) : default;
                    if (shift) return new TaskInputIntent(TaskInputAction.LaunchInstance);
                    return new TaskInputIntent(input.IsActive && input.CanMinimize ? TaskInputAction.MinimizeWindow : TaskInputAction.ActivateWindow,
                        TaskPopupAction.Close);
                default:
                    return default;
            }
        }

        public static TimeSpan HoverDelay(TimeSpan systemHover, bool autoHide, int showDelayMs)
        {
            // Clamp malformed runtime settings without changing valid saved values.
            return (systemHover < TimeSpan.Zero ? TimeSpan.Zero : systemHover).Add(TimeSpan.FromMilliseconds(autoHide ? Math.Max(0, showDelayMs) : 0));
        }

        public static bool BeginShortcutDrag(bool alreadyDragging, bool hasStart, bool leftPressed,
            double startY, double pointerY, double height, double deltaX, double deltaY, double minimumX, double minimumY)
        {
            return !alreadyDragging && hasStart && leftPressed && pointerY <= height && startY <= height &&
                (Math.Abs(deltaX) > minimumX || Math.Abs(deltaY) > minimumY);
        }
    }
}
