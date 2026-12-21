using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using ManagedShell.AppBar;
using Microsoft.Extensions.Hosting;

namespace CairoDesktop.MenuBar.Services
{
    public class MenuBarWindowService : AppBarWindowService
    {
        private readonly IAppGrabber _appGrabber;
        private readonly ISettingsUIService _settingsUiService;
        private readonly IApplicationUpdateService _updateService;
        private readonly ICommandService _commandService;
        private readonly IHost _host;
        private readonly MenuBarWidgetService _widgets;

        public MenuBarWindowService(ICairoApplication cairoApplication, IHost host, AppBarEventService appBarEventService, ShellManagerService shellManagerService, IWindowManager windowManager, IAppGrabber appGrabber, IApplicationUpdateService updateService, ISettingsUIService settingsUiService, ICommandService commandService, Settings settings)
            : this(cairoApplication, host, appBarEventService, shellManagerService, windowManager, appGrabber, updateService, settingsUiService, commandService, settings,
                host?.Services.GetService(typeof(MenuBarWidgetService)) as MenuBarWidgetService) { }

        public MenuBarWindowService(ICairoApplication cairoApplication, IHost host, AppBarEventService appBarEventService, ShellManagerService shellManagerService, IWindowManager windowManager, IAppGrabber appGrabber, IApplicationUpdateService updateService, ISettingsUIService settingsUiService, ICommandService commandService, Settings settings, MenuBarWidgetService widgets = null) : base(cairoApplication, appBarEventService, shellManagerService, windowManager, settings)
        {
            _appGrabber = appGrabber;
            _settingsUiService = settingsUiService;
            _updateService = updateService;
            _commandService = commandService;
            _host = host;
            _widgets = widgets;

            EnableMultiMon = _settings.EnableMenuBarMultiMon;
            EnableService = _settings.EnableMenuBar;
        }

        protected override void HandleSettingChange(string setting)
        {
            switch (setting)
            {
                case nameof(Settings.EnableMenuBar):
                    HandleEnableServiceChanged(_settings.EnableMenuBar);
                    break;
                case nameof(Settings.EnableMenuBarMultiMon):
                    HandleEnableMultiMonChanged(_settings.EnableMenuBarMultiMon);
                    break;
            }
        }

        protected override void OpenWindow(AppBarScreen screen)
        {
            MenuBar newMenuBar = new MenuBar(_cairoApplication, _appBarEventService, _shellManager, _windowManager, _host, _appGrabber, _updateService, _settingsUiService, _commandService, _settings, screen, _settings.MenuBarEdge, BarPlacement.MenuMode(_settings.EnableMenuBarAutoHide), _widgets);
            Windows.Add(newMenuBar);
            newMenuBar.Show();
        }
    }
}
