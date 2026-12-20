using CairoDesktop.Application.Interfaces;
using CairoDesktop.Infrastructure.ExtensionMethods;
using ManagedShell;
using System.Collections.Generic;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Common;

namespace CairoDesktop.MenuBarExtensions
{
    public sealed class MenuBarExtensionsShellExtension : IShellExtension
    {
        private readonly ICairoApplication _cairoApplication;
        private readonly ICommandService _commandService;
        private readonly Settings _settings;
        private readonly ShellManager _shellManager;
        private readonly WindowMetadataService _metadata;

        public List<IMenuBarExtension> MenuExtras { get; private set; }

        public MenuBarExtensionsShellExtension(ICairoApplication cairoApplication, ShellManagerService shellManagerService, ICommandService commandService, Settings settings, WindowMetadataService metadata = null)
        {
            _cairoApplication = cairoApplication;
            _commandService = commandService;
            _settings = settings;
            _shellManager = shellManagerService.ShellManager;
            _metadata = metadata;
            MenuExtras = new List<IMenuBarExtension>();
        }

        public void Start()
        {
            MenuExtras.AddRange(new SystemTrayMenuBarExtension(_shellManager.NotificationArea, _settings, _metadata),
                                new VolumeMenuBarExtension(_settings),
                                new ActionCenterMenuBarExtension(_settings),
                                new ClockMenuBarExtension(_commandService, _settings),
                                new SearchMenuBarExtension(_cairoApplication, _settings));

            MenuExtras.AddTo(_cairoApplication.MenuBarExtensions);
        }

        public void Stop()
        {
            MenuExtras.RemoveFrom(_cairoApplication.MenuBarExtensions);
            MenuExtras.Clear();
            MenuExtras = null;
        }
    }
}
