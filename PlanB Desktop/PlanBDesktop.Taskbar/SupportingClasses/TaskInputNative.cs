// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using ManagedShell.Common.Helpers;
using ManagedShell.WindowsTasks;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    internal static class TaskInputNative
    {
        internal static void Invoke(TaskInputAction action, ApplicationWindow window)
        {
            switch (action)
            {
                case TaskInputAction.ActivateWindow: window.BringToFront(); break;
                case TaskInputAction.MinimizeWindow: window.Minimize(); break;
                case TaskInputAction.CloseWindow:
                case TaskInputAction.CloseGroup: window.Close(); break;
                case TaskInputAction.LaunchInstance:
                    ShellHelper.StartProcess(window.IsUWP ? "appx:" + window.AppUserModelID : window.WinFileName); break;
            }
        }
    }
}
