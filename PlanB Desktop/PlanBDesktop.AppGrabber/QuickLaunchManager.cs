// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using ManagedShell.Common.Helpers;
using ManagedShell.UWPInterop;
using ManagedShell.WindowsTasks;
using PlanBDesktop.Common;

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
            var aumid = GetWindowApplicationId(window);
            if (!string.IsNullOrEmpty(aumid))
                foreach (ApplicationInfo app in _appGrabber.QuickLaunch)
                    if (app.Target == aumid) return app;
            // it would be nice to cache this, but need to handle case of user adding/removing app via various means after first access
            foreach (ApplicationInfo ai in _appGrabber.QuickLaunch)
            {
                if (StableTaskIdentity.Matches(ai.Target, window.WinFileName, aumid))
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

        private static string GetWindowApplicationId(ApplicationWindow window) =>
            GetWindowApplicationId(window.AppUserModelID, () => ShellHelper.GetAppUserModelIdForHandle(window.Handle));

        internal static string GetWindowApplicationId(string windowId, Func<string> readProcessId) =>
            string.IsNullOrEmpty(windowId) ? readProcessId() : windowId;

        public void AddWindowToQuickLaunch(ApplicationWindow window) =>
            AddWindowToQuickLaunch(GetWindowApplicationId(window), window.WinFileName, window.IsUWP, id =>
            {
                var registered = StoreAppHelper.AppList.GetAppByAumid(id);
                return registered == null ? null : ApplicationInfo.FromStoreApp(registered);
            });

        internal void AddWindowToQuickLaunch(string aumid, string image, bool isUwp, Func<string, ApplicationInfo> findRegistered)
        {
            // A packaged desktop app can own its window without ApplicationFrameHost.
            var registered = string.IsNullOrEmpty(aumid) ? null : findRegistered(aumid);
            if (registered != null)
                AddToQuickLaunch(registered);
            else if (!isUwp && !string.IsNullOrEmpty(image))
                AddToQuickLaunch(false, image);
        }

        public void Dispose() => settings.PropertyChanged -= Settings_PropertyChanged;
    }
}
