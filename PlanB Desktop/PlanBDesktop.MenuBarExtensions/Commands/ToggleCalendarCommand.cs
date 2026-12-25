// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using System.Collections.Generic;

namespace PlanBDesktop.MenuBarExtensions.Commands
{
    public class ToggleCalendarCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly Settings _settings;
        private readonly MenuBarExtensionsShellExtension _menuExtrasExtension;
        private readonly ToggleCalendarCommandInfo _info = new ToggleCalendarCommandInfo();

        public ToggleCalendarCommand(IEnumerable<IShellExtension> shellExtensions, Settings settings)
        {
            foreach (var shellExtension in shellExtensions)
            {
                if (shellExtension is MenuBarExtensionsShellExtension menuExtrasExtension)
                {
                    _menuExtrasExtension = menuExtrasExtension;
                }
            }

            _settings = settings;
            _settings.PropertyChanged += Settings_PropertyChanged;
            SetAvailable();
        }

        private void SetAvailable()
        {
            _info.IsAvailable = _settings.EnableMenuExtraClock;
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e?.PropertyName == nameof(_settings.EnableMenuExtraClock))
            {
                SetAvailable();
            }
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            if (_menuExtrasExtension == null || !_settings.EnableMenuExtraClock)
            {
                return false;
            }

            foreach (IMenuBarExtension menuExtra in _menuExtrasExtension.MenuExtras)
            {
                if (menuExtra is ClockMenuBarExtension clockMenuExtra)
                {
                    clockMenuExtra.OnShowClock();
                    return true;
                }
            }

            return false;
        }

        public void Dispose()
        {
            _settings.PropertyChanged -= Settings_PropertyChanged;
        }
    }

    public class ToggleCalendarCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "ToggleCalendar";

        public string Description => "Toggles the calendar.";

        public string Label => DisplayString.sCommand_ToggleCalendar;

        public bool IsAvailable { get; internal set; }

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
