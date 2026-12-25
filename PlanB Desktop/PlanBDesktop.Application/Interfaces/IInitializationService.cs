using System;

namespace PlanBDesktop.Application.Interfaces
{
    public interface IInitializationService
    {
        void WriteApplicationDebugInfoToConsole(Version productVersion);

        void LoadCommands();

        void LoadExtensions();

        void SetTheme();

        void SetupWindowServices();
    }
}