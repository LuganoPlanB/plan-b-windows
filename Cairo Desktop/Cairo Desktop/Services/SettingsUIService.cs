using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;

namespace CairoDesktop.Services
{
    public class SettingsUIService : ISettingsUIService
    {
        private readonly IAppGrabber _appGrabber;
        private readonly ICairoApplication _cairoApplication;
        private readonly ICommandService _commandService;
        private readonly ShellManagerService _shellManager;
        private readonly IThemeService _themeService;
        private readonly IApplicationUpdateService _updateService;
        private readonly Settings _settings;
        private readonly WindowMetadataService _metadata;
        private readonly DesktopConfigurationService _configuration;
        private readonly ApplicationDiscoveryService _discovery;
        private readonly AliasEditorStore _aliases;
        internal SettingsUI SettingsUi;
        public SettingsUIService(ICairoApplication cairoApplication, IAppGrabber appGrabber, IApplicationUpdateService updateService, ShellManagerService shellManager, IThemeService themeService, ICommandService commandService, Settings settings, WindowMetadataService metadata = null, DesktopConfigurationService configuration = null, ApplicationDiscoveryService discovery = null, AliasEditorStore aliases = null)
        {
            _appGrabber = appGrabber;
            _cairoApplication = cairoApplication;
            _commandService = commandService;
            _shellManager = shellManager;
            _themeService = themeService;
            _updateService = updateService;
            _settings = settings;
            _metadata = metadata;
            _configuration = configuration;
            _discovery = discovery;
            _aliases = aliases;
        }

        public void Show()
        {
            if (SettingsUi == null)
            {
                ApplicationAliasEditor editor = _discovery == null || _aliases == null ? null : new(_discovery, _aliases, _settings.Configuration, async () =>
                {
                    if (_configuration == null)
                        return;
                    await _configuration.ReloadAsync();
                    await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        if (_configuration.Diagnostic != null)
                            throw new System.InvalidOperationException("Alias reload rejected.");
                    }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                }, CairoDesktop.Common.Localization.DisplayString.sSettings_Taskbar_GroupByApplication);
                try
                {
                    SettingsUi = new SettingsUI(_cairoApplication, this, _shellManager, _updateService, _appGrabber, _themeService, _commandService, _settings, _configuration, editor);
                }
                catch
                {
                    editor?.Dispose();
                    throw;
                }

                CairoDesktop.MenuBarExtensions.TrayApplicationName.SetMetadata(SettingsUi, _metadata);
            }

            SettingsUi.Show();
            SettingsUi.Activate();
        }

        public void Show(string tabIdentifier)
        {
            // Eventually extensions should be able to add their own tab to the settings window. To show their tab, they pass their extension GUID here.
            Show();
            switch (tabIdentifier)
            {
                case "desktop":
                    SettingsUi.TabDesktop.IsSelected = true;
                    break;
            }
        }
    }
}
