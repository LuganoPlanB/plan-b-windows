// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.MenuBar.Services
{
    // Host-owned late binding; registered once after command admission and before
    // any menu bar exists. No native task ingestion or action is started here.
    public sealed class MenuConfigurationIntegration : IDisposable
    {
        private readonly ICommandService commands;
        private readonly IAppGrabber catalog;
        private readonly IConfigurableActionService actions;
        private readonly IConfigurableActionTargets targets;
        private readonly Action completeStartup;
        private IDisposable binding;
        public MenuConfigurationIntegration(ICommandService commands, IAppGrabber catalog,
            IConfigurableActionService actions, IConfigurableActionTargets targets, DesktopConfigurationService coordinator)
            : this(commands, catalog, actions, targets, coordinator.CompleteStartupMenuConfiguration) { }
        internal MenuConfigurationIntegration(ICommandService commands, IAppGrabber catalog,
            IConfigurableActionService actions, IConfigurableActionTargets targets, Action completeStartup)
        { this.commands = commands; this.catalog = catalog; this.actions = actions; this.targets = targets; this.completeStartup = completeStartup; }
        public void CompleteStartup()
        {
            Bind();
            completeStartup();
        }
        public void Bind() => binding ??= MenuConfigurationState.Bind(document => Validate(document, commands, catalog, actions, targets));
        internal static ConfigurationDiagnostic Validate(MenuDocument document, ICommandService commands, IAppGrabber catalog,
            IConfigurableActionService actions, IConfigurableActionTargets targets)
        {
            if (commands is not ICommandRegistryState { IsStarted: true })
                return new("menus.toml", 1, 1, "$", "command-registry-unavailable");
            var categoryIds = new HashSet<string>(StringComparer.Ordinal);
            if (document.Menus.Any(menu => menu.Items.Any(item => item.Kind == MenuReferenceKind.Category)))
            {
                var categories = catalog.CategoryList;
                if (categories == null || categories.Count > 128)
                    return new("menus.toml", 1, 1, "$", "catalog-unavailable");
                categoryIds = categories.Where(c => c.Type is not (AppCategoryType.All or AppCategoryType.QuickLaunch) && c.ShowInMenu)
                    .Select(MenuCatalogSource.CategoryId).ToHashSet(StringComparer.Ordinal);
            }
            MenuConfigurationBinding.Bind(document, actions, targets, categoryIds, MenuSources.PlaceIds, out var error);
            return error;
        }
        internal void LaunchProgram(IAppGrabber source, ApplicationInfo app)
            => LaunchProgram(source, app, source is AppGrabberService service ? service.LaunchProgramWithOutcome : null);
        internal void LaunchProgram(IAppGrabber source, ApplicationInfo app, Func<ApplicationInfo, bool> tryLaunch)
        {
            if (app == null) return;
            var history = MenuRecentApplications.Session;
            long consent = history.Capture();
            string id = MenuCatalogSource.ApplicationId(app);
            bool eligible = consent >= 0 && ReferenceEquals(source, catalog) && string.Equals(app.Path, app.Target, StringComparison.Ordinal) && targets.CanLaunch(id);
            bool succeeded = false;
            if (tryLaunch != null) succeeded = tryLaunch(app);
            else source.LaunchProgram(app); // compatibility: void cannot prove success
            if (succeeded && eligible && targets.CanLaunch(id)) history.Record(id, consent);
        }
        public void Dispose() { binding?.Dispose(); binding = null; }
    }
}
