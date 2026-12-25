// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.DependencyInjection;
using ManagedShell.Common.Helpers;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;

namespace PlanBDesktop.MenuBar.Services
{
    public sealed class MenuBarHotKeyService : PlanBBackgroundService
    {
        private HotKey planBMenuHotKey;
        private bool disposed;
        private readonly Dispatcher dispatcher;

        // private LowLevelKeyboardListener keyboardListener; // temporarily removed due to stuck key issue, commented out to prevent warnings

        private readonly ICommandService _commandService;
        private readonly Settings _settings;

        public MenuBarHotKeyService(IPlanBApplication planBApplication, ICommandService commandService, Settings settings)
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
                case nameof(_settings.PlanBMenuHotKey):
                case nameof(_settings.EnablePlanBMenuHotKey):
                    registerPlanBMenuHotKey();
                    break;
            }
        }

        private void RegisterHotkeys()
        {
            try { registerPlanBMenuHotKey(); }
            catch { System.Diagnostics.Trace.TraceWarning("Menu hotkey unavailable at startup."); }
        }

        private void registerPlanBMenuHotKey()
        {
            OnDispatcher(() =>
            {
                if (!disposed) planBMenuHotKey = HotKeyManager.Replace(planBMenuHotKey, _settings.PlanBMenuHotKey, OnTogglePlanBMenu, _settings.EnablePlanBMenuHotKey);
            });
        }

        private void unregisterPlanBMenuHotKey()
        {
            planBMenuHotKey?.Unregister();
            planBMenuHotKey?.Dispose();
            planBMenuHotKey = null;
        }

        public override void Dispose()
        {
            disposed = true;
            _settings.PropertyChanged -= Settings_PropertyChanged;
            try
            {
                OnDispatcher(() =>
                {
                    unregisterPlanBMenuHotKey();
                });
            }
            finally { base.Dispose(); }
        }

        private void OnDispatcher(System.Action action)
        {
            if (dispatcher.CheckAccess()) action();
            else dispatcher.Invoke(action);
        }

        private void OnTogglePlanBMenu(HotKey obj)
        {
            _commandService.InvokeCommand("TogglePlanBMenu");
        }

    }
}
