using PlanBDesktop.Application.Interfaces;

namespace PlanBDesktop.Application.Structs
{
    public struct CommandInvokedEventArgs
    {
        public IPlanBCommandInfo CommandInfo;
        public (string name, object value)[] Parameters;
        public bool Result;
    }
}
