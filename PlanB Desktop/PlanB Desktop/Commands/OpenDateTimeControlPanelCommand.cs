// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Helpers;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class OpenDateTimeControlPanelCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly OpenDateTimeControlPanelCommandInfo _info = new OpenDateTimeControlPanelCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            return ShellHelper.StartProcess("timedate.cpl");
        }
    }

    public class OpenDateTimeControlPanelCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "OpenDateTimeControlPanel";

        public string Description => "Opens the Date & Time control panel.";

        public string Label => DisplayString.sMenuBar_OpenDateTimeSettings;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
