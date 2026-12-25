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
    public class AddToQuickLaunchCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly IAppGrabber _appGrabber;
        private readonly AddToQuickLaunchCommandInfo _info;

        public AddToQuickLaunchCommand(IAppGrabber appGrabber)
        {
            _appGrabber = appGrabber;
            _info = new AddToQuickLaunchCommandInfo(_appGrabber);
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

            _appGrabber.AddByPath(path, AppCategoryType.QuickLaunch);

            return true;
        }
    }

    public class AddToQuickLaunchCommandInfo : IShellItemCommandInfo
    {
        public string Identifier => "AddToQuickLaunch";

        public string Description => "Adds the specified application to quick launch.";

        public string Label => DisplayString.sCommand_AddToQuickLaunch;

        public bool IsAvailable => true;

        private List<PlanBCommandParameter> _parameters = new List<PlanBCommandParameter>()
        {
            new PlanBCommandParameter {
                Name = "Path",
                Description = "Application to add to quick launch",
                IsRequired = true
            }
        };

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => _parameters;

        private readonly IAppGrabber _appGrabber;

        public AddToQuickLaunchCommandInfo(IAppGrabber appGrabber)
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

            return _appGrabber.CanAddPathToCategory(item.Path, AppCategoryType.QuickLaunch);
        }
    }
}
