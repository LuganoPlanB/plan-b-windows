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
    public class LockCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly LockCommandInfo _info = new LockCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            ShellHelper.Lock();

            return true;
        }
    }

    public class LockCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "Lock";

        public string Description => "Locks the workstation.";

        public string Label => DisplayString.sPlanBMenu_Lock;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
