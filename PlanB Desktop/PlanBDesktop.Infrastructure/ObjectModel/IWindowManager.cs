// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.AppBar;
using System;
using System.Collections.Generic;

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    public interface IWindowManager
    {
        event EventHandler<WindowManagerEventArgs> DwmChanged;

        event EventHandler<WindowManagerEventArgs> ScreensChanged;

        event EventHandler<EventArgs> TaskbarCreated;

        bool IsSettingDisplays { get; set; }

        List<AppBarScreen> ScreenState { get; set; }

        void InitialSetup();

        void NotifyDisplayChange(WindowManagerEventReason reason);

        void RegisterWindowService(IWindowService service);

        T GetScreenWindow<T>(List<T> windowList, AppBarScreen screen) where T : AppBarWindow;
    }
}