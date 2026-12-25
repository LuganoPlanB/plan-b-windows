// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class ShutDownCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly ShutDownCommandInfo _info = new ShutDownCommandInfo();
        private readonly System.Action confirm;

        public ShutDownCommand() : this(SystemPower.ShowShutdownConfirmation) { }
        internal ShutDownCommand(System.Action confirm) => this.confirm = confirm;

        public bool Execute(params (string name, object value)[] parameters)
        {
            confirm();

            return true;
        }
    }

    public class ShutDownCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "ShutDown";

        public string Description => "Opens a dialog prompting to shut down the system.";

        public string Label => DisplayString.sPlanBMenu_ShutDown;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
