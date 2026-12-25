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
    public class SleepCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly SleepCommandInfo _info = new SleepCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            PowerHelper.Sleep();

            return true;
        }
    }

    public class SleepCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "Sleep";

        public string Description => "Puts the system to sleep.";

        public string Label => DisplayString.sPlanBMenu_Sleep;

        public bool IsAvailable => PowerHelper.CanSleep();

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
