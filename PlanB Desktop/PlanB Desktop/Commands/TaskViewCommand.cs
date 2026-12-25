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
    public class TaskViewCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly TaskViewCommandInfo _info = new TaskViewCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            ShellHelper.ShowWindowSwitcher();
            return true;
        }
    }

    public class TaskViewCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "TaskView";

        public string Description => "Shows the Windows Task View.";

        public string Label => DisplayString.sTaskbar_TaskView;

        public bool IsAvailable => EnvironmentHelper.IsWindows10OrBetter;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
