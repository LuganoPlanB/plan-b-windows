using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using System.Collections.Generic;

namespace PlanBDesktop.Commands
{
    public class LogOffCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly LogOffCommandInfo _info = new LogOffCommandInfo();
        private readonly System.Action confirm;

        public LogOffCommand() : this(SystemPower.ShowLogOffConfirmation) { }
        internal LogOffCommand(System.Action confirm) => this.confirm = confirm;

        public bool Execute(params (string name, object value)[] parameters)
        {
            confirm();

            return true;
        }
    }

    public class LogOffCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "LogOff";

        public string Description => "Opens a dialog prompting the user to log off.";

        public string Label => DisplayString.sPlanBMenu_LogOff;

        public bool IsAvailable => true;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
