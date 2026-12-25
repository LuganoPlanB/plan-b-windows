// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Common;
using ManagedShell;
using System;
using System.ComponentModel;

namespace PlanBDesktop.Infrastructure.Services
{
    public class ShellManagerService : IDisposable
    {
        private readonly Settings _settings;

        public ShellManager ShellManager { get; }

        public void EnsureNotificationAreaStarted()
        {
            if (ShellManager.NotificationArea.Handle == IntPtr.Zero) ShellManager.NotificationArea.Initialize();
        }

        public ShellManagerService(Settings settings)
        {
            _settings = settings;

            ShellManager = ConfigureShellManager();

            _settings.PropertyChanged += Settings_PropertyChanged;
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.PropertyName))
                return;

            switch (e.PropertyName)
            {
                case "TaskbarIconSize":
                    ShellManager.TasksService.TaskIconSize = _settings.TaskbarIconSize;
                    break;
            }
        }

        private ShellManager ConfigureShellManager()
        {
            ShellConfig config = new ShellConfig()
            {
                EnableTasksService = true,
                AutoStartTasksService = false,
                TaskIconSize = _settings.TaskbarIconSize,

                // Construct one lazy owner even when presentations start disabled. Enabling
                // a widget later must reuse this service, never create another native owner.
                EnableTrayService = true,
                AutoStartTrayService = false,
                PinnedNotifyIcons = _settings.PinnedNotifyIcons
            };

            return new ShellManager(config);
        }

        public void Dispose()
        {
            _settings.PropertyChanged -= Settings_PropertyChanged;
            ShellManager.Dispose();
        }
    }
}
