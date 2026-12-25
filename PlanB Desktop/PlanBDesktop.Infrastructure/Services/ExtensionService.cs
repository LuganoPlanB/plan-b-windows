// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

namespace PlanBDesktop.Infrastructure.Services
{
    public sealed class ExtensionService : IExtensionService
    {
        private readonly IPlanBApplication _app;
        private readonly IEnumerable<IShellExtension> _extensions;
        private readonly ILogger<ExtensionService> _logger;
        private readonly List<IShellExtension> _started = new List<IShellExtension>();
        private bool _stopped;

        public ExtensionService(IPlanBApplication app, ILogger<ExtensionService> logger, IEnumerable<IShellExtension> extensions)
        {
            _app = app;
            _extensions = extensions;
            _logger = logger;
        }

        public void Start()
        {
            if (_stopped) return;
            foreach (var shellExtension in _extensions)
            {
                try
                {
                    // A failed Start may already have acquired resources.
                    _started.Add(shellExtension);
                    shellExtension.Start();
                    _app.Extensions.Add(shellExtension);
                }
                catch (Exception ex)
                {
                    PlanBDesktop.Common.LifecycleRecovery.Current?.RequireRecovery("extension initialization failed: " + ex.GetType().Name);
                    _logger.LogError($"Unable to start shell extension: {ex.Message}");
                }
            }
        }

        public void Stop()
        {
            if (_stopped) return;
            _stopped = true;
            foreach (var shellExtension in _started)
            {
                _app.Extensions.Remove(shellExtension);
                try { shellExtension.Stop(); }
                catch (Exception ex)
                {
                    try { _logger.LogError($"Unable to stop shell extension: {ex.Message}"); }
                    catch { /* Continue cleanup if the logging provider has already failed. */ }
                }
            }
            _started.Clear();
        }
    }
}
