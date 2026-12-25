// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Structs;

namespace PlanBDesktop.Application.Interfaces
{
    /// <summary>Source API v1. Export through MEF with integer ApiVersion metadata = 1.
    /// A definition acquires no resources. Create returns a fresh, unparented owned instance.
    /// In-process trusted code has the user's full privileges; this is not a sandbox.</summary>
    public interface IExternalWidget
    {
        WidgetDescriptor Descriptor { get; }
        WidgetInstance Create(WidgetContext context);
    }
}
