// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using ManagedShell;
using ManagedShell.AppBar;

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    public abstract class AppBarWindowService : IWindowService
    {
        public bool EnableMultiMon { get; protected set; }
        public bool EnableService { get; protected set; }

        public List<PlanBAppBarWindow> Windows { get; } = new List<PlanBAppBarWindow>();

        protected readonly AppBarEventService _appBarEventService;
        protected readonly IPlanBApplication _planBApplication;
        protected readonly ShellManager _shellManager;
        protected readonly IWindowManager _windowManager;
        protected readonly Settings _settings;

        protected AppBarWindowService(IPlanBApplication planBApplication, AppBarEventService appBarEventService, ShellManagerService shellManagerService, IWindowManager windowManager, Settings settings)
        {
            _appBarEventService = appBarEventService;
            _planBApplication = planBApplication;
            _shellManager = shellManagerService.ShellManager;
            _windowManager = windowManager;
            _settings = settings;

            _settings.PropertyChanged += Settings_PropertyChanged;
            _windowManager.TaskbarCreated += WindowManager_TaskbarCreated;
        }

        public void Register()
        {
            _windowManager?.RegisterWindowService(this);
        }

        public virtual void Dispose()
        {
            _settings.PropertyChanged -= Settings_PropertyChanged;
            if (_windowManager != null)
            {
                _windowManager.TaskbarCreated -= WindowManager_TaskbarCreated;
            }
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.PropertyName)) return;

            HandleSettingChange(e.PropertyName);
        }

        private void WindowManager_TaskbarCreated(object sender, EventArgs e)
        {
            if (!EnableService) return;
            HandleEnableServiceChanged(false);
            HandleEnableServiceChanged(true);
        }

        public void HandleScreenAdded(AppBarScreen screen)
        {
            if (BarConfigurationState.IsExplicit) return;
            if (EnableService && (EnableMultiMon || (screen.Primary && Windows.Count < 1)))
            {
                OpenWindow(screen);
            }
        }

        public void HandleScreenRemoved(string screenDeviceName)
        {
            if (EnableService)
            {
                CloseScreenWindow(screenDeviceName);
            }
        }

        public void RefreshWindows(WindowManagerEventArgs args)
        {
            if (BarConfigurationState.IsExplicit) return;
            // update screens of stale windows
            if (!EnableService)
            {
                return;
            }

            if (EnableMultiMon && !args.IsFastSetup)
            {
                foreach (AppBarScreen screen in _windowManager.ScreenState)
                {
                    PlanBAppBarWindow window = _windowManager.GetScreenWindow(Windows, screen);

                    if (window != null)
                    {
                        window.Screen = screen;
                        window.UpdatePosition();
                    }
                }
            }
            else if (Windows.Count > 0)
            {
                Windows[0].Screen = AppBarScreen.FromPrimaryScreen();
                Windows[0].UpdatePosition();
            }
        }

        protected void HandleEnableMultiMonChanged(bool newValue)
        {
            EnableMultiMon = newValue;
            if (BarConfigurationState.IsExplicit || BarConfigurationState.IsTransitioning) return;
            
            if (!EnableService)
            {
                return;
            }

            if (EnableMultiMon)
            {
                foreach (var screen in _windowManager.ScreenState)
                {
                    bool exists = false;

                    foreach (var window in Windows)
                    {
                        if (window.Screen != null && window.Screen.DeviceName == screen.DeviceName)
                        {
                            exists = true;
                            break;
                        }
                    }

                    if (exists)
                    {
                        continue;
                    }

                    HandleScreenAdded(screen);
                }
            }
            else
            {
                foreach (var screen in _windowManager.ScreenState)
                {
                    if (screen.Primary)
                    {
                        continue;
                    }

                    CloseScreenWindow(screen.DeviceName);
                }
            }
        }

        protected void HandleEnableServiceChanged(bool newValue)
        {
            EnableService = newValue;
            if (BarConfigurationState.IsExplicit || BarConfigurationState.IsTransitioning) return;
            
            if (EnableService)
            {
                foreach (var screen in _windowManager.ScreenState)
                {
                    HandleScreenAdded(screen);
                }
            }
            else
            {
                foreach (var window in Windows)
                {
                    CloseWindow(window);
                }

                Windows.Clear();
            }
        }

        protected void CloseScreenWindow(string screenDeviceName)
        {
            PlanBAppBarWindow windowToClose = null;

            foreach (var window in Windows)
            {
                if (window.Screen != null && window.Screen.DeviceName == screenDeviceName)
                {
                    windowToClose = window;
                    break;
                }
            }

            if (windowToClose != null)
            {
                CloseWindow(windowToClose);

                Windows.Remove(windowToClose);
            }
        }

        protected void CloseWindow(PlanBAppBarWindow window)
        {
            if (!window.IsClosing)
            {
                window.AllowClose = true;
                window.Close();
            }
        }
        // The layout transaction prepares missing legacy owners before retiring
        // the previous generation. It alone performs final teardown on commit.
        public IReadOnlyList<PlanBAppBarWindow> PrepareLegacyPresentation()
        {
            var desired = new List<PlanBAppBarWindow>();
            if (!EnableService) return desired;
            foreach (var screen in _windowManager.ScreenState.Where(screen => EnableMultiMon || screen.Primary))
            {
                var existing = Windows.FirstOrDefault(window => window.Screen.DeviceName == screen.DeviceName && !window.IsClosing);
                if (existing == null) { OpenWindow(screen); existing = Windows.Last(); }
                desired.Add(existing);
            }
            return desired;
        }

        protected abstract void OpenWindow(AppBarScreen screen);

        protected abstract void HandleSettingChange(string setting);
    }
}
