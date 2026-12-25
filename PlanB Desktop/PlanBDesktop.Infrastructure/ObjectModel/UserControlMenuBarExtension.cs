// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using System.Windows.Controls;
using PlanBDesktop.Application.Structs;

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    public abstract class UserControlMenuBarExtension : IMenuBarExtension<UserControl>
    {
        // Null preserves legacy registration-order placement through the compatibility slot.
        public virtual WidgetDescriptor WidgetDescriptor => null;
        protected static WidgetDescriptor Describe(string id) => new(id, new[] { WidgetLocation.MenuBar },
            WidgetMultiplicity.PerMonitor, requiredServices: new[] { typeof(IMenuBar) }, minimumWidth: 16, minimumHeight: 23);
        public virtual bool IsEnabled(IMenuBar host) => true;
        public abstract UserControl StartControl(IMenuBar host);

        // Optional as some controls may not need to do anything to stop
        public virtual void StopControl(IMenuBar host, UserControl control) { }
    }
}
