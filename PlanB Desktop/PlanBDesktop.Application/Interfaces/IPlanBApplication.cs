using System;
using System.Collections.Generic;

namespace PlanBDesktop.Application.Interfaces
{
    public interface IPlanBApplication
    {
        List<IMenuItem> PlanBMenu { get; }

        List<IShellExtension> Extensions { get; }

        List<IMenuBarExtension> MenuBarExtensions { get; }

        List<IMenuItem> Places { get; }

        string AppVersion { get; }
        
        bool IsShuttingDown { get; }

        void ExitPlanB();

        void RestartPlanB();

        int Run();

        void Dispatch(Action action);
    }
}