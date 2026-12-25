// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.Common.Logging;
using Microsoft.Extensions.Logging;
using System;

namespace PlanBDesktop.Common.Logging.Other
{
    public class ManagedShellLogger : ILogger
    {
        private readonly ManagedShellLoggerProvider _provider;
        private readonly string _category;

        public ManagedShellLogger(ManagedShellLoggerProvider managedShellLoggerProvider, string category)
        {
            _provider = managedShellLoggerProvider;
            _category = category;
        }

        public IDisposable BeginScope<TState>(TState state)
        {
            return NullScope.Instance;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            if (logLevel == LogLevel.None)
                return false;

            if (_provider.LogLevel == LogLevel.None)
                return false;

            bool result = Convert.ToInt32(logLevel) >= Convert.ToInt32(_provider.LogLevel);

            return result;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            string message = GetCategoryPrefix(_category) + formatter(state, exception);
            ShellLogger.OnLog(new LogEventArgs(logLevel.ToManagedShellLogSeverity(), message, exception, DateTime.Now));
        }

        private string GetCategoryPrefix(string category)
        {
            if (string.IsNullOrWhiteSpace(_category))
                return string.Empty;

            return $"[{_category}] ";
        }
    }
}