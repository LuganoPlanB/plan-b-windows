using CairoDesktop.Application.Interfaces;
using CairoDesktop.Infrastructure.ExtensionMethods;
using ManagedShell;
using System.Collections.Generic;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Common;
using System;
using System.Linq;

namespace CairoDesktop.MenuBarExtensions
{
    public sealed class MenuBarExtensionsShellExtension : IShellExtension
    {
        private readonly ICairoApplication _cairoApplication;
        private readonly ICommandService _commandService;
        private readonly Settings _settings;
        private readonly ShellManagerService _shellManager;
        private readonly WindowMetadataService _metadata;
        private readonly MenuBarWidgetService _widgets;
        private bool _started;

        public List<IMenuBarExtension> MenuExtras { get; private set; }

        public MenuBarExtensionsShellExtension(ICairoApplication cairoApplication, ShellManagerService shellManagerService, ICommandService commandService, Settings settings, WindowMetadataService metadata)
            : this(cairoApplication, shellManagerService, commandService, settings, metadata, null) { }

        public MenuBarExtensionsShellExtension(ICairoApplication cairoApplication, ShellManagerService shellManagerService, ICommandService commandService, Settings settings, WindowMetadataService metadata = null, MenuBarWidgetService widgets = null)
        {
            _cairoApplication = cairoApplication;
            _commandService = commandService;
            _settings = settings;
            _shellManager = shellManagerService;
            _metadata = metadata;
            _widgets = widgets;
            MenuExtras = new List<IMenuBarExtension>();
        }

        public void Start()
        {
            if (_started) return;
            MenuExtras.AddRange(new SystemTrayMenuBarExtension(_shellManager, _settings, _metadata),
                                new VolumeMenuBarExtension(_settings),
                                new ActionCenterMenuBarExtension(_settings),
                                new ClockMenuBarExtension(_commandService, _settings),
                                new SearchMenuBarExtension(_cairoApplication, _settings));

            MenuExtras.AddTo(_cairoApplication.MenuBarExtensions);
            _started = true;
        }

        public void Stop()
        {
            if (!_started) return;
            _started = false;
            var errors = new System.Collections.Generic.List<Exception>();
            try { _widgets?.Reset(); } catch (Exception error) { errors.Add(error); }
            MenuExtras.RemoveFrom(_cairoApplication.MenuBarExtensions);
            foreach (var disposable in MenuExtras.OfType<IDisposable>())
                try { disposable.Dispose(); } catch (Exception error) { errors.Add(error); }
            MenuExtras.Clear();
            if (errors.Count != 0) throw new AggregateException(errors);
        }
    }
}
