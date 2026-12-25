// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Infrastructure.ObjectModel;
using ManagedShell.Common.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;

namespace PlanBDesktop
{
    public class PlanBApplicationInitializationService : IInitializationService
    {
        private readonly IHost _host;
        private readonly ILogger<PlanBApplicationInitializationService> _logger;
        private readonly IThemeService _themeService;

        public PlanBApplicationInitializationService(
            IHost host,
            ILogger<PlanBApplicationInitializationService> logger,
            IThemeService themeService)
        {
            _host = host;
            _logger = logger;
            _themeService = themeService;
        }

        void IInitializationService.LoadCommands()
        {
            try
            {
                var commandService = _host.Services.GetService<ICommandService>();
                commandService?.Start();
            }
            catch (Exception ex)
            {
                _logger.LogError($"Unable to start command service due to exception in {ex.TargetSite?.Module}: {ex.Message}");
            }
            // Even failed admission must complete late validation as a located
            // rejection, never publish an unbound startup menu generation.
            _host.Services.GetRequiredService<HorizontalBarWindowService>();
            _host.Services.GetRequiredService<PlanBDesktop.MenuBar.Services.MenuConfigurationIntegration>().Bind();
        }

        void IInitializationService.LoadExtensions()
        {
            try
            {
                var pluginService = _host.Services.GetService<IExtensionService>();
                pluginService?.Start();
            }
            catch (Exception ex)
            {
                _logger.LogError($"Unable to start extension service due to exception in {ex.TargetSite?.Module}: {ex.Message}");
                PlanBDesktop.Common.LifecycleRecovery.Current?.RequireRecovery("extension initialization failed: " + ex.GetType().Name);
            }
        }

        void IInitializationService.WriteApplicationDebugInfoToConsole(Version productVersion)
        {
            _logger.LogInformation($"Version: {productVersion}");
            _logger.LogInformation($"Operating System: {EnvironmentHelper.WindowsProductName} {Environment.OSVersion.Version}");
            _logger.LogInformation($"Processor Type: {(IntPtr.Size == 8 || EnvironmentHelper.IsWow64 ? 64 : 32)}-bit");
            _logger.LogInformation($"Running As: {IntPtr.Size * 8}-bit Process");
            _logger.LogInformation("Running alongside Explorer");
        }

        void IInitializationService.SetTheme()
        {
            _themeService.SetThemeFromSettings();
        }

        void IInitializationService.SetupWindowServices()
        {
            foreach (var service in _host.Services.GetServices<IWindowService>())
            {
                service.Register();
            }

            _host.Services.GetService<IWindowManager>()?.InitialSetup();
            // A failed explicit startup layout can now restore real legacy
            // owners and their measured work area, rather than an empty shell.
            _host.Services.GetRequiredService<PlanBDesktop.MenuBar.Services.MenuConfigurationIntegration>().CompleteStartup();
        }
    }
}
