// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;

namespace PlanBDesktop.Application.Interfaces
{
    public interface IPlanBCommand
    {
        /// <summary>
        /// Metadata to describe the command, including its unique identifier
        /// </summary>
        IPlanBCommandInfo Info { get; }

        /// <summary>
        /// Called by the CommandService when the command is invoked
        /// </summary>
        /// <param name="parameters"></param>
        /// <returns></returns>
        bool Execute(params (string name, object value)[] parameters);
    }
}