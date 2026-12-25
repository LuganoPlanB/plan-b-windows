// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.Infrastructure.ObjectModel;
using ManagedShell.ShellFolders;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class OpenLocationCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly ICommandService _commandService;
        private readonly OpenLocationCommandInfo _info = new OpenLocationCommandInfo();

        public OpenLocationCommand(ICommandService commandService)
        {
            _commandService = commandService;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            string path = null;

            foreach (var parameter in parameters)
            {
                switch (parameter.name)
                {
                    case "Path":
                        if (parameter.value is string _path)
                        {
                            path = _path;
                        }
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            return _commandService.InvokeCommand("OpenLocationInWindow", ("Path", path));
        }
    }

    public class OpenLocationCommandInfo : IShellItemCommandInfo
    {
        public string Identifier => "OpenLocation";

        public string Description => "Opens the specified location in the configured file manager.";

        public string Label => DisplayString.sCommand_OpenLocation;

        public bool IsAvailable => true;

        private List<PlanBCommandParameter> _parameters = new List<PlanBCommandParameter>()
        {
            new PlanBCommandParameter {
                Name = "Path",
                Description = "Path to open",
                IsRequired = true
            }
        };

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => _parameters;

        public string LabelForShellItem(ShellItem item)
        {
            return DisplayString.sStacks_OpenInNewWindow;
        }

        public bool IsAvailableForShellItem(ShellItem item)
        {
            return item?.IsNavigableFolder == true;
        }
    }
}
