// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System.Collections.Generic;
using PlanBDesktop.Application.Structs;

namespace PlanBDesktop.Application.Interfaces
{
    public interface IPlanBCommandInfo
    {
        /// <summary>
        /// Stable, ordinal, case-sensitive identifier (1-128 ASCII letters,
        /// digits, dots, underscores or hyphens). The service snapshots this at
        /// Start. Duplicate identifiers and conflicting aliases reject the
        /// whole registration. Labels and availability remain live.
        /// </summary>
        string Identifier { get; }

        /// <summary>
        /// Short description of the command. May be shown in configuration windows or tooltips.
        /// </summary>
        string Description { get; }

        /// <summary>
        /// Short label which will be the primary visual identification of the command.
        /// </summary>
        string Label { get; }

        /// <summary>
        /// Returns whether or not the command is available to be invoked.
        /// </summary>
        bool IsAvailable { get; }

        /// <summary>
        /// List of parameters that can be passed when invoking the command.
        /// </summary>
        IReadOnlyCollection<PlanBCommandParameter> Parameters { get; }
    }
}
