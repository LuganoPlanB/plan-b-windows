// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.ObjectModel;
using System.Xml;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;

namespace PlanBDesktop.AppGrabber {

    public partial class CategoryList : ObservableCollection<Category> {

        public const int MIN_CATEGORIES = 3;
        internal string DraftBaseline { get; set; }
        internal System.Collections.Generic.List<ApplicationInfo> LegacyAdminCandidates { get; } = new System.Collections.Generic.List<ApplicationInfo>();
        private int editDepth;
        public bool IsEditing => editDepth > 0;
        internal void BeginEdit() => editDepth++;
        internal void EndEdit(bool notify = true)
        {
            if (--editDepth != 0) return;
            if (!notify) return;
            base.OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
            OnCategoryChanged(this, EventArgs.Empty);
        }

        protected override void OnCollectionChanged(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (!IsEditing)
            {
                base.OnCollectionChanged(e);
                OnCategoryChanged(this, EventArgs.Empty);
            }
        }
        public event EventHandler<EventArgs> CategoryChanged;

        /// <summary>
        /// Simple wrapper around an ObservableCollection of Category objects.
        /// </summary>
        public CategoryList(bool firstStart = false) {
            // add default categories
            Add(new Category("All", true, AppCategoryType.All));

            if (firstStart)
            {
                Add(new Category("Uncategorized", false, AppCategoryType.Uncategorized));
                Add(new Category("Quick Launch", false, AppCategoryType.QuickLaunch));
            }
        }

        /// <summary>
        /// Returns the category with the specified name.
        /// </summary>
        public Category GetCategory(string categoryName) {
            foreach (Category c in this) {
                if (c.Name == categoryName) {
                    return c;
                }
            }
            return null;
        }

        /// <summary>
        /// Returns the category with the specified name.
        /// </summary>
        public Category GetSpecialCategory(AppCategoryType type)
        {
            foreach (Category c in this)
            {
                if (c.Type == type)
                {
                    return c;
                }
            }

            // category wasn't found
            Category cat;
            switch (type)
            {
                case AppCategoryType.All:
                    cat = new Category("All", true, AppCategoryType.All);
                    Add(cat);
                    return cat;
                case AppCategoryType.Uncategorized:
                    cat = new Category("Uncategorized", true, AppCategoryType.Uncategorized);
                    Add(cat);
                    return cat;
                case AppCategoryType.QuickLaunch:
                    cat = new Category("Quick Launch", true, AppCategoryType.QuickLaunch);
                    Add(cat);
                    return cat;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Add a Category object to this CategoryList.
        /// </summary>
        /// <param name="category">Category to add.</param>
        public new void Add(Category category) {
            base.Add(category);
            category.ParentCategoryList = this;
            category.CollectionChanged += Category_CollectionChanged;
        }

        /// <summary>
        /// Removes a Category object from this CategoryList.
        /// </summary>
        /// <param name="category">Category to remove.</param>
        public new void Remove(Category category)
        {
            // Don't allow removal of special categories
            if (category.Type > 0) return;

            // Move apps to uncategorized
            Category uncategorized = GetSpecialCategory(AppCategoryType.Uncategorized);
            for (int i = category.Count - 1; i >= 0; i--)
            {
                ApplicationInfo app = category[i];
                category.RemoveAt(i);
                uncategorized.Add(app);
            }

            category.CollectionChanged -= Category_CollectionChanged;
            base.Remove(category);
        }

        private void Category_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (sender is Category category && category.Type == AppCategoryType.All) return;
            OnCategoryChanged(sender, new EventArgs());
        }

        protected override void ClearItems()
        {
            foreach (var category in this)
                category.CollectionChanged -= Category_CollectionChanged;
            base.ClearItems();
        }

        /// <summary>
        /// Changes the index of the specified Category by the specified amount.
        /// Returns false if the index is outside the bounds of the list. Otherwise, true.
        /// </summary>
        /// <param name="category">Category to move.</param>
        /// <param name="delta">Number of places to move relative to starting index.</param>
        public bool MoveCategory(Category category, int delta) {
            int currentIndex = IndexOf(category);
            int requestedIndex = currentIndex + delta;
            if (requestedIndex < MIN_CATEGORIES || requestedIndex > Count - 1) {
                return false;
            } else {
                Move(currentIndex, requestedIndex);
            }
            return true;
        }

        public ObservableCollection<ApplicationInfo> FlatList {
            get {
                ObservableCollection<ApplicationInfo> rval = new ObservableCollection<ApplicationInfo>();
                foreach (Category cat in this) {
                    if (cat.Type == AppCategoryType.QuickLaunch || cat.Type == AppCategoryType.All) continue;
                    foreach (ApplicationInfo app in cat) {
                        rval.Add(app);
                    }
                }
                return rval;
            }
        }

        protected virtual void OnCategoryChanged(object sender, EventArgs e)
        {
            if (!IsEditing) CategoryChanged?.Invoke(sender, e);
        }
    }
}
