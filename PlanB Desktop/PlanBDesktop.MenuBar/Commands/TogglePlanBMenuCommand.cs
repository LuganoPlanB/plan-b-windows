// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.MenuBar.Services;
using System.Collections.Generic;
using PlanBDesktop.Common.Helpers;
using System.Linq;

namespace PlanBDesktop.MenuBar.Commands
{
    public class TogglePlanBMenuCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly Settings _settings;
        private readonly MenuBarWindowService _windowService;
        private readonly IWindowService[] services;
        private readonly TogglePlanBMenuCommandInfo _info = new TogglePlanBMenuCommandInfo();

        public TogglePlanBMenuCommand(IEnumerable<IWindowService> windowServices, Settings settings)
        {
            services = windowServices.ToArray();
            foreach (var windowService in windowServices)
            {
                if (windowService is MenuBarWindowService menuBarWindowService)
                {
                    _windowService = menuBarWindowService;
                }
            }

            _settings = settings;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            if (BarConfigurationState.IsExplicit)
            {
                foreach (var window in services.SelectMany(service => service.Windows).Where(w => w.IsVisible && !w.IsClosing)
                    .OrderByDescending(w => CursorHelper.IsCursorOnScreen(w.Screen)).ThenByDescending(w => w.Screen.Primary))
                    if (window.ToggleNavigation(false)) return true;
                return false;
            }
            if (_windowService == null)
            {
                return false;
            }

            foreach (MenuBar menuBar in _windowService.Windows)
            {
                if (!_settings.EnableMenuBarMultiMon || CursorHelper.IsCursorOnScreen(menuBar.Screen))
                {
                    return menuBar.TogglePlanBMenu();
                }
            }

            return false;
        }
    }

    public class TogglePlanBMenuCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "TogglePlanBMenu";

        public string Description => "Toggles the Plan B Windows menu.";

        public string Label => DisplayString.sCommand_TogglePlanBMenu;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
