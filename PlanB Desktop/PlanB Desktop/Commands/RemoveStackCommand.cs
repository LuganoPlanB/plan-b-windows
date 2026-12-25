// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ManagedShell.ShellFolders;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Commands
{
    public class RemoveStackCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly RemoveStackCommandInfo _info = new RemoveStackCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            string path = "";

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

            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            StacksManager.Instance.RemoveLocation(path);

            return true;
        }
    }

    public class RemoveStackCommandInfo : IShellItemCommandInfo, IShellFolderCommandInfo
    {
        public string Identifier => "RemoveStack";

        public string Description => "Removes the specified folder as a stack.";

        public string Label => DisplayString.sInterface_RemoveFromStacks;

        public bool IsAvailable => true;

        private List<PlanBCommandParameter> _parameters = new List<PlanBCommandParameter>()
        {
            new PlanBCommandParameter {
                Name = "Path",
                Description = "Location to remove as a stack",
                IsRequired = true
            }
        };

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => _parameters;

        public string LabelForShellFolder(ShellFolder folder)
        {
            return Label;
        }

        public string LabelForShellItem(ShellItem item)
        {
            return Label;
        }

        public bool IsAvailableForShellItem(ShellItem item)
        {
            if (!item.IsNavigableFolder)
            {
                return false;
            }
            return StacksManager.Instance.StackLocations.Any(location => location.Path == item.Path);
        }

        public bool IsAvailableForShellFolder(ShellFolder folder)
        {
            return StacksManager.Instance.StackLocations.Any(location => location.Path == folder.Path);
        }
    }
}
