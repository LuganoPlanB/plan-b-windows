// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PlanBDesktop.MenuBar
{
    internal sealed record MenuCatalogLaunch(bool Dispatched, bool Succeeded);
    // Reads live object references, never AppGrabber.ProgramList/QuickLaunch or
    // CatalogEditor drafts. No duplicate storage or implicit save is created.
    internal sealed class MenuCatalogSource : IDisposable
    {
        private readonly IAppGrabber catalog;
        private readonly Func<ApplicationInfo, bool> launch;
        private CategoryList observed;
        private readonly AppGrabberService service;
        private bool disposed;
        private long generation;
        internal event EventHandler Changed;
        internal MenuCatalogSource(IAppGrabber catalog, Action<ApplicationInfo> launch = null, Func<ApplicationInfo, bool> tryLaunch = null)
        {
            this.catalog = catalog;
            service = catalog as AppGrabberService;
            if (tryLaunch != null) this.launch = tryLaunch;
            else if (launch != null) this.launch = app => { launch(app); return true; };
            else if (service != null) this.launch = service.LaunchProgramWithOutcome;
            else this.launch = app => { catalog.LaunchProgram(app); return false; };
            if (service != null) service.EditCompleted += Edited;
            CatalogApplicationNames.Changed += ChangedNames;
            Observe();
        }
        private void Observe()
        {
            if (ReferenceEquals(observed, catalog.CategoryList)) return;
            Interlocked.Increment(ref generation);
            if (observed != null) observed.CategoryChanged -= ChangedNames;
            observed = catalog.CategoryList;
            if (observed != null) observed.CategoryChanged += ChangedNames;
        }
        private void Edited(object sender, CatalogSaveResult result) { Observe(); ChangedNames(sender, EventArgs.Empty); }
        private void ChangedNames(object sender, EventArgs args) { Interlocked.Increment(ref generation); Changed?.Invoke(this, EventArgs.Empty); }
        internal Category[] Categories()
        {
            Observe();
            if (disposed || observed == null || observed.Count > 128) return [];
            return observed.Where(c => c.Type is not (AppCategoryType.All or AppCategoryType.QuickLaunch) && c.ShowInMenu).ToArray();
        }
        internal ApplicationInfo[] Applications()
        {
            Observe();
            if (disposed || observed == null || observed.Count > 128) return [];
            var apps = observed.Where(c => c.Type != AppCategoryType.All).SelectMany(c => c).Take(1025).ToArray();
            return apps.Length > 1024 ? [] : apps.Distinct<ApplicationInfo>(ReferenceEqualityComparer.Instance).ToArray();
        }
        internal static string CategoryId(Category category) => "category." + Digest(((int)category.Type) + ":" + category.Name);
        internal static string ApplicationId(ApplicationInfo app) => "catalog." + Digest(app.Target);
        private static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? ""))).ToLowerInvariant();
        private static string Revision(ApplicationInfo app) => string.Join("\0", app.Path, app.Target, app.AlwaysAdmin, app.AllowRunAsAdmin);
        internal Func<MenuCatalogLaunch> Capture(ApplicationInfo app)
        {
            var owner = catalog.CategoryList;
            var category = app.Category;
            var revision = Revision(app);
            long admitted = generation;
            return () =>
            {
                if (disposed || admitted != generation || !ReferenceEquals(owner, catalog.CategoryList) || category == null || !owner.Contains(category) ||
                    !ReferenceEquals(app.Category, category) || !category.Any(candidate => ReferenceEquals(candidate, app)) || Revision(app) != revision) return new(false, false);
                return new(true, launch(app));
            };
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            if (observed != null) observed.CategoryChanged -= ChangedNames;
            if (service != null) service.EditCompleted -= Edited;
            CatalogApplicationNames.Changed -= ChangedNames;
            Changed = null;
        }
    }
}
