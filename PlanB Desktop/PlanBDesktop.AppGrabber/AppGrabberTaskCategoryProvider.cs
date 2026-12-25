// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.
using System;
using System.ComponentModel;
using System.Linq;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ManagedShell;
using ManagedShell.WindowsTasks;

namespace PlanBDesktop.AppGrabber
{
    public class AppGrabberTaskCategoryProvider : ITaskCategoryProvider
    {
        private readonly IAppGrabber catalog;
        private TaskCategoryChangeDelegate changed;
        private readonly System.Collections.Generic.HashSet<Category> observed = new();
        public AppGrabberTaskCategoryProvider(IAppGrabber catalog, ShellManager shell)
        {
            this.catalog = catalog;
            catalog.CategoryList.CategoryChanged += CategoriesChanged;
            catalog.CategoryList.CollectionChanged += CollectionChanged;
            Observe();
        }
        // Explicit associations only. Conflicting saved associations cannot be
        // resolved by discovery order, a process peer, a title or a display alias.
        public static string CatalogCategory(IAppGrabber catalog, string image, string aumid)
        {
            var matches = catalog.CategoryList.FlatList.Where(app => app.Category != null &&
                StableTaskIdentity.Matches(app.Target, image, aumid)).ToArray();
            var exact = matches.Where(app => app.Target == aumid).ToArray();
            var categories = (exact.Length > 0 ? exact : matches).Select(app => app.Category.DisplayName).Distinct(StringComparer.Ordinal).ToArray();
            return categories.Length == 1 ? categories[0] : null;
        }
        public string GetCategory(ApplicationWindow window) => Resolve(catalog, window.WinFileName, window.AppUserModelID);
        public static string Resolve(IAppGrabber catalog, string image, string aumid) =>
            RuleConfigurationState.Current.Resolve(StableTaskIdentity.Keys(image, aumid), CatalogCategory(catalog, image, aumid),
                DisplayString.sAppGrabber_Uncategorized, true).Group.Value;
        public void SetCategoryChangeDelegate(TaskCategoryChangeDelegate value) { changed = value; changed?.Invoke(); }
        private void Observe()
        {
            foreach (var old in observed.Where(category => !catalog.CategoryList.Contains(category)).ToArray())
            { old.PropertyChanged -= PropertyChanged; observed.Remove(old); }
            foreach (var category in catalog.CategoryList)
                if (observed.Add(category)) category.PropertyChanged += PropertyChanged;
        }
        private void CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) { Observe(); CategoriesChanged(sender, args); }
        private void PropertyChanged(object sender, PropertyChangedEventArgs args) { if (args.PropertyName == "DisplayName") CategoriesChanged(sender, args); }
        private void CategoriesChanged(object sender, EventArgs args) { if (!catalog.CategoryList.IsEditing) changed?.Invoke(); }
        public void Dispose()
        {
            catalog.CategoryList.CategoryChanged -= CategoriesChanged; catalog.CategoryList.CollectionChanged -= CollectionChanged;
            foreach (var category in observed) category.PropertyChanged -= PropertyChanged;
            observed.Clear(); changed = null;
        }
    }
}
