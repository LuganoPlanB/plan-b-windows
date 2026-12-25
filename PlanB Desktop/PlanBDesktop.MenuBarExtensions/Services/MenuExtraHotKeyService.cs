// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.DependencyInjection;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;

namespace PlanBDesktop.MenuBarExtensions.Services
{
    public sealed class MenuExtraHotKeyService : PlanBBackgroundService
    {
        private HotKey _calendarHotKey;
        private HotKey _searchHotKey;
        private bool disposed;
        private readonly Dispatcher dispatcher;

        private readonly ICommandService _commandService;
        private readonly Settings _settings;

        public MenuExtraHotKeyService(IPlanBApplication planBApplication, ICommandService commandService, Settings settings)
        {
            _settings = settings;
            dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            _settings.PropertyChanged += Settings_PropertyChanged;

            ServiceStartTask = new Task(RegisterHotkeys);
            _commandService = commandService;
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.PropertyName)) return;

            switch (e.PropertyName)
            {
                case nameof(_settings.EnableMenuExtraClock):
                    if (_settings.EnableMenuExtraClock)
                    {
                        RegisterCalendarHotKey();
                    }
                    else
                    {
                        UnregisterCalendarHotKey();
                    }

                    break;
                case nameof(_settings.EnableMenuExtraSearch):
                    if (_settings.EnableMenuExtraSearch)
                    {
                        RegisterSearchHotKey();
                    }
                    else
                    {
                        UnregisterSearchHotKey();
                    }

                    break;
            }
        }

        private void RegisterHotkeys()
        {
            try { RegisterCalendarHotKey(); }
            catch { System.Diagnostics.Trace.TraceWarning("Calendar hotkey unavailable at startup."); }
            try { RegisterSearchHotKey(); }
            catch { System.Diagnostics.Trace.TraceWarning("Search hotkey unavailable at startup."); }
        }

        private void RegisterCalendarHotKey()
        {
            OnDispatcher(() =>
            {
                if (disposed) return;
                _calendarHotKey = HotKeyManager.Replace(_calendarHotKey,
                    new HotKey(Key.D, HotKeyModifier.Win | HotKeyModifier.Alt | HotKeyModifier.NoRepeat, OnToggleCalendar, false), _settings.EnableMenuExtraClock);
            });
        }

        private void UnregisterCalendarHotKey()
        {
            _calendarHotKey?.Unregister();
            _calendarHotKey?.Dispose();
            _calendarHotKey = null;
        }

        private void RegisterSearchHotKey()
        {
            OnDispatcher(() =>
            {
                if (disposed) return;
                _searchHotKey = HotKeyManager.Replace(_searchHotKey,
                    new HotKey(Key.S, HotKeyModifier.Win | HotKeyModifier.NoRepeat, OnToggleSearch, false), _settings.EnableMenuExtraSearch);
            });
        }

        private void UnregisterSearchHotKey()
        {
            _searchHotKey?.Unregister();
            _searchHotKey?.Dispose();
            _searchHotKey = null;
        }

        public override void Dispose()
        {
            disposed = true;
            _settings.PropertyChanged -= Settings_PropertyChanged;
            try
            {
                OnDispatcher(() =>
                {
                    try { UnregisterCalendarHotKey(); }
                    finally { UnregisterSearchHotKey(); }
                });
            }
            finally { base.Dispose(); }
        }

        private void OnDispatcher(System.Action action)
        {
            if (dispatcher.CheckAccess()) action();
            else dispatcher.Invoke(action);
        }

        private void OnToggleCalendar(HotKey obj)
        {
            _commandService.InvokeCommand("ToggleCalendar");
        }

        private void OnToggleSearch(HotKey obj)
        {
            _commandService.InvokeCommand("ToggleSearch");
        }
    }
}
