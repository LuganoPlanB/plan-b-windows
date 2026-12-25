// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Infrastructure.ObjectModel;
using ManagedShell.AppBar;
using System;

namespace PlanBDesktop.Infrastructure.Services
{
    public class AppBarEventService
    {
        public EventHandler<AppBarEventArgs> AppBarEvent;

        public void NotifyAppBarEvent(AppBarWindow sender, AppBarEventReason reason)
        {
            AppBarEventArgs args = new AppBarEventArgs { Reason = reason };
            AppBarEvent?.Invoke(sender, args);
        }
    }
}
