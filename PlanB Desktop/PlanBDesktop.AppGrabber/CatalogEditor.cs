// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.AppGrabber
{
    // A dialog uses an editor without a commit callback over its private draft.
    // Live entry points share these rules and commit once per logical operation.
    public sealed class CatalogEditor
    {
        private readonly CategoryList categories;
        private readonly Action commit;
        private readonly AppGrabberService service;
        public CatalogSaveResult Outcome { get; private set; } = new CatalogSaveResult(CatalogSaveStatus.Unchanged);

        public CatalogEditor(CategoryList categories, Action commit = null)
        {
            this.categories = categories ?? throw new ArgumentNullException(nameof(categories));
            this.commit = commit;
        }

        private CatalogEditor(AppGrabberService service) : this(service.CategoryList) => this.service = service;

        public static CatalogEditor For(IAppGrabber appGrabber) => appGrabber is AppGrabberService service ?
            new CatalogEditor(service) : new CatalogEditor(appGrabber.CategoryList, appGrabber.Save);

        private bool Edit(Func<bool> mutation)
        {
            Outcome = new CatalogSaveResult(CatalogSaveStatus.Unchanged);
            var before = CreateDraft(categories);
            bool changed = false;
            bool publish = false;
            categories.BeginEdit();
            try
            {
                changed = mutation();
                if (!changed)
                {
                    publish = Outcome.Status == CatalogSaveStatus.Conflict;
                    return false;
                }
                if (service != null) Outcome = service.CommitCatalog();
                else
                {
                    commit?.Invoke();
                    Outcome = new CatalogSaveResult(CatalogSaveStatus.Saved);
                }
                publish = true;
                return Outcome.Succeeded;
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException)
            {
                Restore(before);
                changed = true;
                publish = true;
                Outcome = new CatalogSaveResult(CatalogSaveStatus.Failed);
                return false;
            }
            finally
            {
                categories.EndEdit(changed);
                if (publish) service?.PublishResult(Outcome);
            }
        }

        private bool Owns(Category category) => category != null && categories.Contains(category);
        private bool Editable(Category category) => Owns(category) && category.Type == AppCategoryType.Standard;
        private bool Owns(ApplicationInfo app) => app != null && Owns(app.Category) && IndexOfEntry(app.Category, app) >= 0;

        public static int IndexOfEntry(Category category, ApplicationInfo app)
        {
            for (int i = 0; i < category.Count; i++)
                if (ReferenceEquals(category[i], app)) return i;
            return -1;
        }

        public Category AddCategory(string name, ApplicationInfo app = null)
        {
            Category created = null;
            bool saved = Edit(() => {
                if (name == null || (app != null && (!Owns(app) || app.Category.Type == AppCategoryType.QuickLaunch))) return false;
                created = new Category(name);
                categories.Add(created);
                if (app != null) MoveCore(app, created);
                return true;
            });
            return saved ? created : null;
        }

        public bool Rename(Category category, string name) => Edit(() =>
        {
            if (!Editable(category) || name == null || category.Name == name) return false;
            category.Name = name;
            return true;
        });

        public bool Rename(ApplicationInfo app, string name) => Edit(() =>
        {
            if (!Owns(app) || name == null || app.Name == name) return false;
            app.Name = name;
            return true;
        });

        public bool Delete(Category category) => Edit(() =>
        {
            if (!Editable(category)) return false;
            categories.Remove(category); // legacy rule: retain its apps in Uncategorized
            return true;
        });

        public bool Reorder(Category category, int index) => Edit(() =>
        {
            int current = categories.IndexOf(category);
            if (!Editable(category) || index < CategoryList.MIN_CATEGORIES || index >= categories.Count || current == index) return false;
            categories.Move(current, index);
            return true;
        });

        public bool Move(ApplicationInfo app, Category target) => Edit(() =>
        {
            if (!Owns(app) || !Owns(target) || target.Type == AppCategoryType.All || app.Category == target) return false;
            if (target.Type == AppCategoryType.QuickLaunch)
            {
                if (target.Contains(app)) return false;
                target.Add(Copy(app));
                return true;
            }
            if (app.Category.Type == AppCategoryType.QuickLaunch) return app.Category.Remove(app);
            MoveCore(app, target);
            return true;
        });

        private static void MoveCore(ApplicationInfo app, Category target)
        {
            app.Category.Remove(app);
            target.Add(app);
        }

        public bool Delete(ApplicationInfo app) => Edit(() =>
        {
            if (!Owns(app) || app.Category.Type == AppCategoryType.All) return false;
            app.Category.Remove(app);
            return true;
        });

        public bool Add(IEnumerable<ApplicationInfo> apps, AppCategoryType type, int index = -1) => Edit(() =>
        {
            if (apps == null || type == AppCategoryType.All || index < -1) return false;
            var target = categories.GetSpecialCategory(type == AppCategoryType.Standard ? AppCategoryType.Uncategorized : type);
            if (target == null || index > target.Count) return false;
            bool changed = false;
            foreach (var app in apps.ToArray())
            {
                if (app == null || (type == AppCategoryType.QuickLaunch ? target.Contains(app) : categories.FlatList.Contains(app))) continue;
                var copy = Copy(app);
                if (index < 0) target.Add(copy);
                else target.Insert(index++, copy);
                changed = true;
            }
            return changed;
        });

        public bool Pin(ApplicationInfo app, int index = -1) => Add(new[] { app }, AppCategoryType.QuickLaunch, index);

        public bool AddToCategory(ApplicationInfo app, Category category) => Edit(() =>
        {
            if (app == null || !Owns(category) || category.Type == AppCategoryType.All || category.Type == AppCategoryType.QuickLaunch || categories.FlatList.Contains(app)) return false;
            category.Add(app.Category == null ? app : Copy(app));
            return true;
        });

        public bool AddCategorized(IEnumerable<(ApplicationInfo App, string Category)> discovered) => Edit(() =>
        {
            var entries = discovered.ToArray();
            bool changed = false;
            foreach (var entry in entries)
            {
                if (entry.App == null || entry.App.Category != null || categories.FlatList.Contains(entry.App)) continue;
                var target = string.IsNullOrEmpty(entry.Category) ? categories.GetSpecialCategory(AppCategoryType.Uncategorized) : categories.GetCategory(entry.Category);
                if (target == null)
                {
                    target = new Category(entry.Category);
                    categories.Add(target);
                }
                target.Add(entry.App);
                changed = true;
            }
            return changed;
        });

        internal static bool? Confirm(bool? confirmed, Func<bool> edit) => confirmed == true ? edit() : confirmed;

        public bool Unpin(ApplicationInfo app) => Edit(() =>
        {
            if (!Owns(app) || app.Category.Type != AppCategoryType.QuickLaunch) return false;
            return app.Category.Remove(app);
        });

        public bool ReorderPin(ApplicationInfo app, int index) => Edit(() =>
        {
            var pins = categories.GetSpecialCategory(AppCategoryType.QuickLaunch);
            int current = IndexOfEntry(pins, app);
            if (current < 0 || index < 0 || index >= pins.Count || current == index) return false;
            pins.Move(current, index);
            return true;
        });

        private static ApplicationInfo Copy(ApplicationInfo app)
        {
            return new ApplicationInfo {
                Name = app.Name, Path = app.Path, Target = app.Target,
                AllowRunAsAdmin = app.AllowRunAsAdmin,
                AskAlwaysAdmin = app.AskAlwaysAdmin, AlwaysAdmin = app.AlwaysAdmin
            };
        }

        public static CategoryList CreateDraft(CategoryList source)
        {
            var result = new CategoryList();
            result.DraftBaseline = source.ToXml();
            foreach (var category in source.Where(c => c.Type != AppCategoryType.All))
            {
                var copy = new Category(category.Name, category.ShowInMenu, category.Type);
                result.Add(copy);
                foreach (var app in category) copy.Add(Copy(app));
            }
            return result;
        }

        public bool Replace(CategoryList draft) => Edit(() =>
        {
            if (draft.DraftBaseline != null && draft.DraftBaseline != categories.ToXml())
            {
                Outcome = new CatalogSaveResult(CatalogSaveStatus.Conflict);
                return false;
            }
            Restore(draft);
            return true;
        });

        internal void Restore(CategoryList draft)
        {
            // Materialize first: discovery and cancel never mutate the live catalog.
            var copy = CreateDraft(draft);
            categories.BeginEdit();
            try
            {
                var old = categories.ToArray();
                var available = new List<Category>(old);
                var replacements = copy.Select(c => {
                    var match = available.FirstOrDefault(o => o.Type == c.Type &&
                        (c.Type != AppCategoryType.Standard || o.Name == c.Name));
                    if (match != null) available.Remove(match);
                    return match ?? new Category(c.Name, c.ShowInMenu, c.Type);
                }).ToArray();
                foreach (var category in old.Where(c => c.Type != AppCategoryType.All)) category.Clear();
                categories.GetSpecialCategory(AppCategoryType.All).Clear();
                categories.Clear();
                for (int i = 0; i < copy.Count; i++)
                {
                    var target = replacements[i];
                    categories.Add(target);
                    target.Name = copy[i].Name;
                    target.ShowInMenu = copy[i].ShowInMenu;
                    if (target.Type != AppCategoryType.All)
                        foreach (var app in copy[i]) target.Add(Copy(app));
                }
            }
            finally { categories.EndEdit(); }
        }
    }
}
