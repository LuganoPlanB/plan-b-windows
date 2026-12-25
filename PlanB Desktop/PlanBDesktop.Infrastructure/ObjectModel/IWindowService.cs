using System;
using System.Collections.Generic;
using ManagedShell.AppBar;

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    public interface IWindowService : IDisposable
    {
        List<PlanBAppBarWindow> Windows { get; }

        void Register();

        void HandleScreenAdded(AppBarScreen screen);

        void RefreshWindows(WindowManagerEventArgs args);

        void HandleScreenRemoved(string screenDeviceName);
    }
}
