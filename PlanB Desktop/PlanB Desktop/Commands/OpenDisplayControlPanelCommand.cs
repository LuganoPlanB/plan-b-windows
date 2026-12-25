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
    public class OpenDisplayControlPanelCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly OpenDisplayControlPanelCommandInfo _info = new OpenDisplayControlPanelCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            return ShellHelper.StartProcess("Rundll32.exe", "shell32.dll,Control_RunDLL desk.cpl,,3");
        }
    }

    public class OpenDisplayControlPanelCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "OpenDisplayControlPanel";

        public string Description => "Opens the Display control panel.";

        public string Label => DisplayString.sDesktop_DisplaySettings;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
