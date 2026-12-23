using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace CairoDesktop.Commands
{
    public class AboutCairoCommand : ICairoCommand
    {
        public ICairoCommandInfo Info => _info;

        private readonly AboutCairoCommandInfo _info = new AboutCairoCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            System.Reflection.Assembly assembly = System.Reflection.Assembly.GetExecutingAssembly();
            FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(assembly.Location);
            string version = VersionLabel(fvi.ProductVersion, fvi.FileVersion);

            CairoMessage.Show(
                DisplayString.sAbout_Version + " " + version
                + "\n\n" + string.Format(DisplayString.sAbout_Copyright, DateTime.Now.Year.ToString()),
                Common.ApplicationIdentity.DisplayName, CairoMessageImage.Default);

            return true;
        }

        internal static string VersionLabel(string product, string file) =>
            Version.TryParse(product, out var version) && version.Build >= 0 && version.Revision < 0 &&
            file == product + ".0" ? product : file + " - " + DisplayString.sAbout_PreRelease;
    }

    public class AboutCairoCommandInfo : ICairoCommandInfo
    {
        public string Identifier => "AboutCairo";

        public string Description => "Opens the About Plan-B Windows window.";

        public string Label => DisplayString.sCairoMenu_AboutCairo;

        public bool IsAvailable => true;

        public IReadOnlyCollection<CairoCommandParameter> Parameters => null;
    }
}
