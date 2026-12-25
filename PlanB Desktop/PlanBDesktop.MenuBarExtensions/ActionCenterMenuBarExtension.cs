using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using ManagedShell.Common.Helpers;
using System.Windows.Controls;

namespace PlanBDesktop.MenuBarExtensions
{
    class ActionCenterMenuBarExtension : UserControlMenuBarExtension
    {
        private readonly Settings _settings;
        public override PlanBDesktop.Application.Structs.WidgetDescriptor WidgetDescriptor => Describe("action-center");
        public override bool IsEnabled(IMenuBar host) => _settings.EnableMenuExtraActionCenter && EnvironmentHelper.IsWindows10OrBetter;

        internal ActionCenterMenuBarExtension(Settings settings)
        {
            _settings = settings;
        }

        public override UserControl StartControl(IMenuBar host)
        {
            if (_settings.EnableMenuExtraActionCenter && EnvironmentHelper.IsWindows10OrBetter)
            {
                return new ActionCenter(host);
            }

            return null;
        }
    }
}
