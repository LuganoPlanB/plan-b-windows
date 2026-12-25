// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common.Localization;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class OpenPlanBSettingsCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly ISettingsUIService _settingsUIService;
        private readonly OpenPlanBSettingsCommandInfo _info = new OpenPlanBSettingsCommandInfo();

        public OpenPlanBSettingsCommand(ISettingsUIService settingsUIService)
        {
            _settingsUIService = settingsUIService;
            _info.IsAvailable = _settingsUIService != null;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            if (parameters.Length != 0) return false;
            _settingsUIService?.Show();

            return _settingsUIService != null;
        }
    }

    public class OpenPlanBSettingsCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "OpenPlanBSettings";

        public string Description => "Opens the Plan B Windows settings window.";

        public string Label => DisplayString.sPlanBMenu_PlanBSettings;

        private bool _isAvailable;
        public bool IsAvailable
        {
            get => _isAvailable;
            internal set
            {
                _isAvailable = value;
            }
        }

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
