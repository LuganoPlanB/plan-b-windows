// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace PlanBDesktop.Commands
{
    public class AboutPlanBCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly AboutPlanBCommandInfo _info = new AboutPlanBCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            System.Reflection.Assembly assembly = System.Reflection.Assembly.GetExecutingAssembly();
            FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(assembly.Location);
            string version = VersionLabel(fvi.ProductVersion, fvi.FileVersion);

            var dialog = new PlanBMessage
            {
                Message = DisplayString.sAbout_Version + " " + version
                    + "\n\n" + string.Format(DisplayString.sAbout_Copyright, DateTime.Now.Year.ToString()),
                Title = Common.ApplicationIdentity.DisplayName,
                Image = PlanBMessageImage.Default,
                Buttons = System.Windows.MessageBoxButton.OK
            };
            dialog.UseDesktopTypography();
            dialog.Show();

            return true;
        }

        internal static string VersionLabel(string product, string file) =>
            Version.TryParse(product, out var version) && version.Build >= 0 && version.Revision < 0 &&
            file == product + ".0" ? product : file + " - " + DisplayString.sAbout_PreRelease;
    }

    public class AboutPlanBCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "AboutPlanB";

        public string Description => "Opens the About Plan B Windows window.";

        public string Label => DisplayString.sPlanBMenu_AboutPlanB;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
