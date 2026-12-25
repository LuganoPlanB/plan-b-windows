// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Structs;
using System;
using System.Collections.Generic;

namespace PlanBDesktop.Application.Interfaces
{
    public interface ICommandRegistryState { bool IsStarted { get; } }
   public interface ICommandService : IDisposable
    {
        /// <summary>
        /// List of registered commands which can be invoked via the InvokeCommand method
        /// </summary>
        IReadOnlyCollection<IPlanBCommandInfo> Commands { get; }

        /// <summary>
        /// Resolves commands after host/extension registration and publishes one
        /// immutable ordered snapshot. Repeated calls and calls after Dispose
        /// do nothing. Command instances remain owned by their DI provider.
        /// </summary>
        void Start();

        /// <summary>
        /// Invokes a registered command using the specified parameters.
        /// </summary>
        /// <param name="identifier">Unique identifier of command to invoke</param>
        /// <param name="parameters">Parameters to pass to the command, as defined in the command info</param>
        /// <returns></returns>
        bool InvokeCommand(string identifier, params (string name, object value)[] parameters);

        /// <summary>
        /// Emitted after a command is invoked.
        /// </summary>
        event EventHandler<CommandInvokedEventArgs> CommandInvoked;
   }
}
