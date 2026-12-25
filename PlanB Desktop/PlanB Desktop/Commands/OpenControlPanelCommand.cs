// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Enums;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class OpenControlPanelCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly ICommandService _commandService;
        private readonly OpenControlPanelCommandInfo _info = new OpenControlPanelCommandInfo();

        public OpenControlPanelCommand(ICommandService commandService)
        {
            _commandService = commandService;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            return _commandService.InvokeCommand("OpenLocationInWindow", ("Path", ShellFolderPath.ControlPanelFolder.Value));
        }
    }

    public class OpenControlPanelCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "OpenControlPanel";

        public string Description => "Opens the Windows Control Panel.";

        public string Label => DisplayString.sPlanBMenu_WindowsControlPanel;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
