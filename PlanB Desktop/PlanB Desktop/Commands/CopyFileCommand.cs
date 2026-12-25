// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common.Localization;
using System.Collections.Generic;
using System.Collections.Specialized;

namespace PlanBDesktop.Commands
{
    public class CopyFileCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly CopyFileCommandInfo _info = new CopyFileCommandInfo();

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

            System.Windows.Forms.Clipboard.SetFileDropList(new StringCollection { path });

            return true;
        }
    }

    public class CopyFileCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "CopyFile";

        public string Description => "Copies the specified file to the clipboard.";

        public string Label => DisplayString.sInterface_Copy;

        public bool IsAvailable => true;

        private List<PlanBCommandParameter> _parameters = new List<PlanBCommandParameter>()
        {
            new PlanBCommandParameter {
                Name = "Path",
                Description = "File path to copy",
                IsRequired = true
            }
        };

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => _parameters;
    }
}
