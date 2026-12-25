using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Helpers;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class OpenPersonalizeControlPanelCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly OpenPersonalizeControlPanelCommandInfo _info = new OpenPersonalizeControlPanelCommandInfo();


        public bool Execute(params (string name, object value)[] parameters)
        {
            return ShellHelper.StartProcess("Rundll32.exe", "shell32.dll,Control_RunDLL desk.cpl,,2");
        }
    }

    public class OpenPersonalizeControlPanelCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "OpenPersonalizeControlPanel";

        public string Description => "Opens the Personalize control panel.";

        public string Label => DisplayString.sDesktop_Personalize;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
