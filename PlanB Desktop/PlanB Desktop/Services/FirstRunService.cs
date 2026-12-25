// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.DependencyInjection;
using PlanBDesktop.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Threading.Tasks;

namespace PlanBDesktop.Services
{
    class FirstRunService : PlanBBackgroundService
    {
        private readonly IAppGrabber _appGrabber;
        private readonly IPlanBApplication _planBApplication;
        private readonly ILogger<FirstRunService> _logger;
        private readonly Settings _settings;

        private readonly bool _forceTour;

        public FirstRunService(IPlanBApplication planBApplication, IAppGrabber appGrabber, ILogger<FirstRunService> logger, IOptionsMonitor<CommandLineOptions> options, Settings settings)
        {
            _appGrabber = appGrabber;
            _planBApplication = planBApplication;
            _logger = logger;
            _settings = settings;

            try
            {
                _forceTour = options.CurrentValue.Tour;
            }
            catch (Exception e)
            {
                _logger.LogError($"Unable to read tour command line option: {e.Message}");
            }

            ServiceStartTask = new Task(FirstRun);
        }

        private void FirstRun()
        {
            if (_settings.IsFirstRun || _forceTour)
            {
                _planBApplication.Dispatch(() =>
                {
                    ShowWelcome();
                });
            }
        }

        private void ShowWelcome()
        {
            Welcome welcome = new Welcome(_planBApplication, _appGrabber, _settings);
            welcome.Show();
        }
    }
}
