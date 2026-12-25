// SPDX-License-Identifier: Apache-2.0
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

namespace PlanBDesktop.Application.Interfaces
{
    public interface IMenuBarExtension<out T> : IMenuBarExtension
    {
        T StartControl(IMenuBar host);
    }
}