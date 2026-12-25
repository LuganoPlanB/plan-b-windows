// SPDX-License-Identifier: Apache-2.0
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;

namespace PlanBDesktop.Application.Structs
{
    public struct CommandInvokedEventArgs
    {
        public IPlanBCommandInfo CommandInfo;
        public (string name, object value)[] Parameters;
        public bool Result;
    }
}
