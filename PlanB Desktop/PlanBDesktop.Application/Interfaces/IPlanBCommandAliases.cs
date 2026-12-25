// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System.Collections.Generic;

namespace PlanBDesktop.Application.Interfaces
{
    /// <summary>
    /// Optional explicit invocation aliases on command metadata. Aliases do not
    /// grant configurable exposure or change the command's canonical identifier.
    /// The service snapshots these alongside the identifier at Start.
    /// </summary>
    public interface IPlanBCommandAliases
    {
        IReadOnlyCollection<string> Aliases { get; }
    }
}
