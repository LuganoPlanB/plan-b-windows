// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.WindowsTasks;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    public class ApplicationTaskCategoryProvider : ITaskCategoryProvider
    {
        private TaskCategoryChangeDelegate categoryChangeDelegate;
        private readonly System.Func<ApplicationWindow, string> resolve;

        public ApplicationTaskCategoryProvider()
        {
        }
        internal ApplicationTaskCategoryProvider(System.Func<ApplicationWindow, string> resolve) => this.resolve = resolve;

        public void Dispose()
        {
        }

        public string GetCategory(ApplicationWindow window)
        {
            if (resolve != null) return resolve(window);
            return RuleConfigurationState.Current.Resolve(StableTaskIdentity.Keys(window.WinFileName, window.AppUserModelID), null,
                StableTaskIdentity.Group(window.WinFileName, window.AppUserModelID, DisplayString.sAppGrabber_Uncategorized), true).Group.Value;
        }

        public void SetCategoryChangeDelegate(TaskCategoryChangeDelegate changeDelegate)
        {
            if (changeDelegate == null)
            {
                return;
            }

            categoryChangeDelegate = changeDelegate;

            // request new categories in case of preference change
            categoryChangeDelegate?.Invoke();
        }
    }
}
