// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

namespace PlanBDesktop.Infrastructure.Services
{
    public class CommandService : ICommandService, ICommandRegistryState
    {
        private readonly IHost _host;
        private readonly ILogger<CommandService> _logger;

        private CommandRegistry _registry;
        private bool _starting;
        private bool _disposed;
        private static readonly IReadOnlyCollection<IPlanBCommandInfo> Empty = Array.AsReadOnly(Array.Empty<IPlanBCommandInfo>());

        public IReadOnlyCollection<IPlanBCommandInfo> Commands => _registry?.Commands ?? Empty;

        internal bool IsActive => !_disposed && _registry != null;
        public bool IsStarted => IsActive;

        internal bool TryGetRegistered(string identifier, out CommandRegistry.Entry entry)
        {
            entry = null;
            return IsActive && _registry.TryGet(identifier, out entry);
        }

        public event EventHandler<CommandInvokedEventArgs> CommandInvoked;

        public CommandService(ILogger<CommandService> logger, IHost host)
        {
            _host = host;
            _logger = logger;
        }

        public void Start()
        {
            if (_disposed || _registry != null || _starting)
                return;

            // Retrieve all commands. We get them here rather than via the constructor to prevent a circular dependency
            // when a command depends on a service that also invokes commands.
            _starting = true;
            try
            {
                var registry = new CommandRegistry(_host.Services.GetServices<IPlanBCommand>(),
                    reason => _logger.LogError("Unable to register command: {Reason}", reason));
                if (!_disposed)
                    _registry = registry;
            }
            finally
            {
                _starting = false;
            }
        }

        public bool InvokeCommand(string identifier, params (string name, object value)[] parameters)
        {
            if (_disposed || _registry == null)
            {
                _logger.LogError("Unable to execute command: No commands are registered.");
                return false;
            }

            return TryGetRegistered(identifier, out var entry) && InvokeRegistered(entry, parameters);
        }

        internal bool InvokeRegistered(CommandRegistry.Entry entry, (string name, object value)[] parameters)
        {
            try
            {
                if (entry == null || !TryGetRegistered(entry.Info.Identifier, out var current) || !ReferenceEquals(entry, current))
                    return false;

                if (!entry.Info.IsAvailable)
                {
                    _logger.LogError("Unable to execute command: The command is currently unavailable.");
                    return false;
                }

                // Plugin availability getters can call back into the service.
                if (_disposed)
                    return false;

                var result = entry.Command.Execute(parameters);

                CommandInvoked?.Invoke(this, new CommandInvokedEventArgs
                {
                    CommandInfo = entry.Info,
                    Parameters = parameters,
                    Result = result
                });

                return result;
            }
            catch (Exception)
            {
                _logger.LogError("Unable to execute command: Invocation failed.");
            }

            return false;
        }

        public void Dispose()
        {
            // Commands are owned and disposed by the host service provider.
            // Do not double-dispose them or retain an invokable disposed index.
            _disposed = true;
            _registry = null;
            CommandInvoked = null;
        }
    }
}
