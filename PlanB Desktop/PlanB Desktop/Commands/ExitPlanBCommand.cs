// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Helpers; // This using is required when running as release
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class ExitPlanBCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly IPlanBApplication _planBApplication;
        private readonly ExitPlanBCommandInfo _info = new ExitPlanBCommandInfo();

        public ExitPlanBCommand(IPlanBApplication planBApplication) {
            _planBApplication = planBApplication;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            PlanBMessage.ShowOkCancel(DisplayString.sExitPlanB_Info, DisplayString.sExitPlanB_Title,
                PlanBMessageImage.Default, DisplayString.sExitPlanB_ExitPlanB, DisplayString.sInterface_Cancel,
                result =>
                {
                    if (result == true)
                    {
                        if (KeyboardUtilities.IsKeyDown(System.Windows.Forms.Keys.ShiftKey))
                        {
                            _planBApplication?.RestartPlanB();
                        }
                        else
                        {
                            _planBApplication?.ExitPlanB();
                        }
                    }
                });

            return _planBApplication != null;
        }
    }

    public class ExitPlanBCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "ExitPlanB";

        public string Description => "Opens the Exit Plan B Windows window.";

        public string Label => DisplayString.sPlanBMenu_ExitPlanB;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
