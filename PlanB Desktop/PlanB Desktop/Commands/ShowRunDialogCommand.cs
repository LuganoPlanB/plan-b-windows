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
    public class ShowRunDialogCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly ShowRunDialogCommandInfo _info = new ShowRunDialogCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            ShellHelper.ShowRunDialog(DisplayString.sRun_Title, DisplayString.sRun_Info);
            return true;
        }
    }

    public class ShowRunDialogCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "ShowRunDialog";

        public string Description => "Opens the Run dialog window.";

        public string Label => DisplayString.sPlanBMenu_Run;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
