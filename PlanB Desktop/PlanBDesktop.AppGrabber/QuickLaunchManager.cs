// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Common;
using ManagedShell.WindowsTasks;

namespace PlanBDesktop.AppGrabber
{
    public class QuickLaunchManager : System.IDisposable
    {
        private readonly IAppGrabber _appGrabber;
        private readonly Settings settings;
        
        public QuickLaunchManager(IAppGrabber appGrabber) : this(appGrabber, Settings.Instance) { }

        public QuickLaunchManager(IAppGrabber appGrabber, Settings settings)
        {
            _appGrabber = appGrabber;
            this.settings = settings;
            settings.PropertyChanged += Settings_PropertyChanged;
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(e.PropertyName))
            {
                return;
            }

            switch (e.PropertyName)
            {
                case "TaskbarIconSize":
                    updateIconSize();
                    break;
            }
        }

        private void updateIconSize()
        {
            foreach (var app in _appGrabber.QuickLaunch)
            {
                app.Icon = null;
            }
        }

        public ApplicationInfo GetQuickLaunchApplicationInfo(ApplicationWindow window)
        {
            if (!string.IsNullOrEmpty(window.AppUserModelID))
                foreach (ApplicationInfo app in _appGrabber.QuickLaunch)
                    if (app.Target == window.AppUserModelID) return app;
            // it would be nice to cache this, but need to handle case of user adding/removing app via various means after first access
            foreach (ApplicationInfo ai in _appGrabber.QuickLaunch)
            {
                if (StableTaskIdentity.Matches(ai.Target, window.WinFileName, window.AppUserModelID))
                {
                    return ai;
                }
                
            }

            return null;
        }

        public void AddToQuickLaunch(bool isUWP, string path)
        {
            if (isUWP)
            {
                // store app, do special stuff
                _appGrabber.AddStoreApp(path, AppCategoryType.QuickLaunch);
            }
            else
            {
                _appGrabber.AddByPath(path, AppCategoryType.QuickLaunch);
            }
        }

        public void AddToQuickLaunch(ApplicationInfo app)
        {
            CatalogEditor.For(_appGrabber).Pin(app);
        }

        public void Dispose() => settings.PropertyChanged -= Settings_PropertyChanged;
    }
}
