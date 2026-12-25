using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Helpers;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class OpenDateTimeControlPanelCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly OpenDateTimeControlPanelCommandInfo _info = new OpenDateTimeControlPanelCommandInfo();

        public bool Execute(params (string name, object value)[] parameters)
        {
            return ShellHelper.StartProcess("timedate.cpl");
        }
    }

    public class OpenDateTimeControlPanelCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "OpenDateTimeControlPanel";

        public string Description => "Opens the Date & Time control panel.";

        public string Label => DisplayString.sMenuBar_OpenDateTimeSettings;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
