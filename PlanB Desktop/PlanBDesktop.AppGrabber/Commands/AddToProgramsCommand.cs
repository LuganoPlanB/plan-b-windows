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

namespace PlanBDesktop.AppGrabber.Commands
{
    public class AddToProgramsCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly IAppGrabber _appGrabber;
        private readonly AddToProgramsCommandInfo _info;

        public AddToProgramsCommand(IAppGrabber appGrabber)
        {
            _appGrabber = appGrabber;
            _info = new AddToProgramsCommandInfo(_appGrabber);
        }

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

            _appGrabber.AddByPath(path, AppCategoryType.Uncategorized);

            return true;
        }
    }

    public class AddToProgramsCommandInfo : IShellItemCommandInfo
    {
        public string Identifier => "AddToPrograms";

        public string Description => "Adds the specified application to the programs menu.";

        public string Label => DisplayString.sCommand_AddToPrograms;

        public bool IsAvailable => true;

        private List<PlanBCommandParameter> _parameters = new List<PlanBCommandParameter>()
        {
            new PlanBCommandParameter {
                Name = "Path",
                Description = "Application to add to the programs menu",
                IsRequired = true
            }
        };

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => _parameters;

        private readonly IAppGrabber _appGrabber;

        public AddToProgramsCommandInfo(IAppGrabber appGrabber)
        {
            _appGrabber = appGrabber;
        }

        public string LabelForShellItem(ShellItem item)
        {
            return Label;
        }

        public bool IsAvailableForShellItem(ShellItem item)
        {
            if (item.IsNavigableFolder)
            {
                return false;
            }

            return _appGrabber.CanAddPathToCategory(item.Path, AppCategoryType.All);
        }
    }
}
