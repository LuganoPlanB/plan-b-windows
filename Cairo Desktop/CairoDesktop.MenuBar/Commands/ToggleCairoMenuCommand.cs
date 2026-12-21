using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.MenuBar.Services;
using System.Collections.Generic;
using CairoDesktop.Common.Helpers;
using System.Linq;

namespace CairoDesktop.MenuBar.Commands
{
    public class ToggleCairoMenuCommand : ICairoCommand
    {
        public ICairoCommandInfo Info => _info;

        private readonly Settings _settings;
        private readonly MenuBarWindowService _windowService;
        private readonly IWindowService[] services;
        private readonly ToggleCairoMenuCommandInfo _info = new ToggleCairoMenuCommandInfo();

        public ToggleCairoMenuCommand(IEnumerable<IWindowService> windowServices, Settings settings)
        {
            services = windowServices.ToArray();
            foreach (var windowService in windowServices)
            {
                if (windowService is MenuBarWindowService menuBarWindowService)
                {
                    _windowService = menuBarWindowService;
                }
            }

            _settings = settings;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            if (BarConfigurationState.IsExplicit)
            {
                foreach (var window in services.SelectMany(service => service.Windows).Where(w => w.IsVisible && !w.IsClosing)
                    .OrderByDescending(w => CursorHelper.IsCursorOnScreen(w.Screen)).ThenByDescending(w => w.Screen.Primary))
                    if (window.ToggleNavigation(false)) return true;
                return false;
            }
            if (_windowService == null)
            {
                return false;
            }

            foreach (MenuBar menuBar in _windowService.Windows)
            {
                if (!_settings.EnableMenuBarMultiMon || CursorHelper.IsCursorOnScreen(menuBar.Screen))
                {
                    return menuBar.ToggleCairoMenu();
                }
            }

            return false;
        }
    }

    public class ToggleCairoMenuCommandInfo : ICairoCommandInfo
    {
        public string Identifier => "ToggleCairoMenu";

        public string Description => "Toggles the Plan-B Windows menu.";

        public string Label => DisplayString.sCommand_ToggleCairoMenu;

        public bool IsAvailable => true;

        public IReadOnlyCollection<CairoCommandParameter> Parameters => null;
    }
}
