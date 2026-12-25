// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.MenuBar.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using PlanBDesktop.Common.Helpers;

namespace PlanBDesktop.MenuBar.Commands
{
    public class ToggleProgramsMenuCommand : IPlanBCommand, IDisposable
    {
        public IPlanBCommandInfo Info => _info;

        private readonly Settings _settings;
        private readonly MenuBarWindowService _windowService;
        private readonly IWindowService[] services;
        private readonly ToggleProgramsMenuCommandInfo _info = new ToggleProgramsMenuCommandInfo();

        public ToggleProgramsMenuCommand(IEnumerable<IWindowService> windowServices, Settings settings)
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
            _settings.PropertyChanged += Settings_PropertyChanged;
            MenuConfigurationState.Changed += MenuChanged;
            SetAvailable();
        }

        private void SetAvailable()
        {
            _info.IsAvailable = _settings.EnableProgramsMenu && MenuConfigurationState.Current.Roots.Any(root => root.Source == "programs");
        }
        private void MenuChanged(object sender, EventArgs args) => SetAvailable();

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e?.PropertyName == nameof(_settings.EnableProgramsMenu))
            {
                SetAvailable();
            }
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            if (BarConfigurationState.IsExplicit && _settings.EnableProgramsMenu)
            {
                foreach (var window in services.SelectMany(service => service.Windows).Where(w => w.IsVisible && !w.IsClosing)
                    .OrderByDescending(w => CursorHelper.IsCursorOnScreen(w.Screen)).ThenByDescending(w => w.Screen.Primary))
                    if (window.ToggleNavigation(true)) return true;
                return false;
            }
            if (_windowService == null || !_settings.EnableProgramsMenu)
            {
                return false;
            }

            foreach (MenuBar menuBar in _windowService.Windows)
            {
                if (!_settings.EnableMenuBarMultiMon || CursorHelper.IsCursorOnScreen(menuBar.Screen))
                {
                    return menuBar.ToggleProgramsMenu();
                }
            }

            return false;
        }

        public void Dispose()
        {
            _settings.PropertyChanged -= Settings_PropertyChanged;
            MenuConfigurationState.Changed -= MenuChanged;
        }
    }

    public class ToggleProgramsMenuCommandInfo : IPlanBCommandInfo, System.ComponentModel.INotifyPropertyChanged
    {
        public string Identifier => "ToggleProgramsMenu";

        public string Description => "Toggles the programs menu.";

        public string Label => DisplayString.sCommand_ToggleProgramsMenu;

        private bool _isAvailable;
        public bool IsAvailable
        {
            get => _isAvailable;
            internal set
            {
                if (_isAvailable == value) return;
                _isAvailable = value;
                PropertyChanged?.Invoke(this, new(nameof(IsAvailable)));
            }
        }
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
