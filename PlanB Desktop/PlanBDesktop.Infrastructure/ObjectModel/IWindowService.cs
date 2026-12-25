// SPDX-License-Identifier: Apache-2.0
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.Generic;
using ManagedShell.AppBar;

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    public interface IWindowService : IDisposable
    {
        List<PlanBAppBarWindow> Windows { get; }

        void Register();

        void HandleScreenAdded(AppBarScreen screen);

        void RefreshWindows(WindowManagerEventArgs args);

        void HandleScreenRemoved(string screenDeviceName);
    }
}
