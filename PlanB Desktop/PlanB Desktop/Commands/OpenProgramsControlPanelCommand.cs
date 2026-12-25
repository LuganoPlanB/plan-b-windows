using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Helpers;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class OpenProgramsControlPanelCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly OpenProgramsControlPanelCommandInfo _info = new OpenProgramsControlPanelCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            return ShellHelper.StartProcess("appwiz.cpl");
        }
    }

    public class OpenProgramsControlPanelCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "OpenProgramsControlPanel";

        public string Description => "Opens the Programs control panel.";

        public string Label => DisplayString.sProgramsMenu_UninstallAProgram;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
