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
    public class OpenWindowsSettingsCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly OpenWindowsSettingsCommandInfo _info = new OpenWindowsSettingsCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            return ShellHelper.StartProcess("ms-settings://");
        }
    }

    public class OpenWindowsSettingsCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "OpenWindowsSettings";

        public string Description => "Opens the Windows Settings app.";

        public string Label => DisplayString.sPlanBMenu_WindowsSettings;

        public bool IsAvailable => EnvironmentHelper.IsWindows10OrBetter;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
