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
    public class CheckForUpdatesCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly IApplicationUpdateService _applicationUpdateService;
        private readonly CheckForUpdatesCommandInfo _info = new CheckForUpdatesCommandInfo();

        public CheckForUpdatesCommand(IApplicationUpdateService applicationUpdateService) {
            _applicationUpdateService = applicationUpdateService;
            _info.IsAvailable = _applicationUpdateService?.IsAvailable == true;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            if (_applicationUpdateService?.IsAvailable != true)
            {
                return false;
            }
            _applicationUpdateService.CheckForUpdates();
            return true;
        }
    }

    public class CheckForUpdatesCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "CheckForUpdates";

        public string Description => "Checks for Plan B Windows updates.";

        public string Label => DisplayString.sPlanBMenu_CheckForUpdates;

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
