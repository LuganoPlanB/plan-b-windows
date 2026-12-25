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
    public class StartTaskManagerCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly StartTaskManagerCommandInfo _info = new StartTaskManagerCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            ShellHelper.StartTaskManager();
            return true;
        }
    }

    public class StartTaskManagerCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "StartTaskManager";

        public string Description => "Starts Task Manager.";

        public string Label => DisplayString.sPlanBMenu_TaskManager;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
