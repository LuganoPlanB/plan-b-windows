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
    public class RestartCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly RestartCommandInfo _info = new RestartCommandInfo();
        private readonly System.Action confirm;

        public RestartCommand() : this(SystemPower.ShowRebootConfirmation) { }
        internal RestartCommand(System.Action confirm) => this.confirm = confirm;

        public bool Execute(params (string name, object value)[] parameters)
        {
            confirm();

            return true;
        }
    }

    public class RestartCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "Restart";

        public string Description => "Opens a dialog prompting to restart the system.";

        public string Label => DisplayString.sPlanBMenu_Restart;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
