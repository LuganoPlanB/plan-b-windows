// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;

namespace PlanBDesktop.Services
{
    public class SettingsUIService : ISettingsUIService
    {
        private readonly IAppGrabber _appGrabber;
        private readonly IPlanBApplication _planBApplication;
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
        public SettingsUIService(IPlanBApplication planBApplication, IAppGrabber appGrabber, IApplicationUpdateService updateService, ShellManagerService shellManager, IThemeService themeService, ICommandService commandService, Settings settings, WindowMetadataService metadata = null, DesktopConfigurationService configuration = null, ApplicationDiscoveryService discovery = null, AliasEditorStore aliases = null)
        {
            _appGrabber = appGrabber;
            _planBApplication = planBApplication;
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
                }, PlanBDesktop.Common.Localization.DisplayString.sSettings_Taskbar_GroupByApplication);
                try
                {
                    SettingsUi = new SettingsUI(_planBApplication, this, _shellManager, _updateService, _appGrabber, _themeService, _commandService, _settings, _configuration, editor);
                }
                catch
                {
                    editor?.Dispose();
                    throw;
                }

                PlanBDesktop.MenuBarExtensions.TrayApplicationName.SetMetadata(SettingsUi, _metadata);
            }

            SettingsUi.Show();
            SettingsUi.Activate();
        }

    }
}
