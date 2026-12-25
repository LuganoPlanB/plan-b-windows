// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Helpers;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class DeleteFileCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly DeleteFileCommandInfo _info = new DeleteFileCommandInfo();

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

            if (KeyboardUtilities.IsKeyDown(System.Windows.Forms.Keys.ShiftKey))
            {
                return ShellHelper.SendToRecycleBin(path);
            }

            string displayName = ShellHelper.GetDisplayName(path);
            PlanBMessage.ShowOkCancel(string.Format(DisplayString.sDesktop_DeleteInfo, displayName),
                DisplayString.sDesktop_DeleteTitle, PlanBMessageImage.Warning,
                DisplayString.sInterface_Delete, DisplayString.sInterface_Cancel,
                result =>
                {
                    if (result == true)
                    {
                        ShellHelper.SendToRecycleBin(path);
                    }
                });

            return true;
        }
    }

    public class DeleteFileCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "DeleteFile";

        public string Description => "Prompts to user to the specified file.";

        public string Label => DisplayString.sInterface_Delete;

        public bool IsAvailable => true;

        private List<PlanBCommandParameter> _parameters = new List<PlanBCommandParameter>()
        {
            new PlanBCommandParameter {
                Name = "Path",
                Description = "File path to delete",
                IsRequired = true
            }
        };

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => _parameters;
    }
}
