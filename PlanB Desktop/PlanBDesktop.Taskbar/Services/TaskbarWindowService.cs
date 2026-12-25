// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Taskbar.SupportingClasses;
using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using System;
using System.ComponentModel;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Taskbar.Services
{
    public class TaskbarWindowService : AppBarWindowService
    {
        private readonly IAppGrabber _appGrabber;
        private readonly ICommandService _commandService;
        private readonly TaskWidgetRuntime widgets;
        private readonly bool ownsWidgets;

        private bool tasksInitialized;
        private readonly bool initializeTaskInventory;
        private readonly WindowMetadataService _metadata;
        private TaskDisplayNames _names;
        private readonly TaskNameLifetime<TaskDisplayNames> nameLifetime;
        internal Action<string> PresentationCheckpoint { get; set; } = _ => { };
        internal (bool NamesLive, bool TimerLive, int Users, int Holds, bool InventoryInitialized) PresentationResources =>
            (_names != null, _identityTimer?.IsEnabled == true, nameLifetime.Users, nameLifetime.Holds, tasksInitialized);
        internal TaskDisplayNames PresentationNames => nameLifetime.Current;
        internal IDisposable HoldLayoutResources() => nameLifetime.Hold();
        private DispatcherTimer _identityTimer;
        private readonly TaskCategoryNames _categories = new TaskCategoryNames(Array.Empty<string>());
        private readonly HashSet<Category> _observedCategories = new HashSet<Category>(ReferenceEqualityComparer.Instance);
        private readonly IDisposable ruleBinding;

        public TaskbarWindowService(IPlanBApplication planBApplication,
            AppBarEventService appBarEventService,
            ShellManagerService shellManagerService,
            IWindowManager windowManager,
            IAppGrabber appGrabber,
            ICommandService commandService,
            Settings settings,
            WindowMetadataService metadata, bool initializeTaskInventory = true, TaskWidgetRuntime widgets = null)
            : base(planBApplication, appBarEventService, shellManagerService, windowManager, settings)
        {
            _appGrabber = appGrabber;
            _commandService = commandService;
            _metadata = metadata;
            this.initializeTaskInventory = initializeTaskInventory;
            this.widgets = widgets ?? new TaskWidgetRuntime(); ownsWidgets = widgets == null;
            nameLifetime = new(CreateNames, _ => StopNames(), () => _settings.EnableTaskbar);
            ruleBinding = RuleConfigurationState.Bind(document => document.ValidateCategories(_appGrabber.CategoryList.Select(category => category.DisplayName)));
            RuleConfigurationState.Changed += RulesChanged;
            _appGrabber.CategoryList.CategoryChanged += CategoriesChanged;
            RefreshCategories();

            EnableMultiMon = _settings.EnableTaskbarMultiMon;
            EnableService = _settings.EnableTaskbar;

            _appBarEventService.AppBarEvent += AppBarEvent;

            if (EnableService)
            {
                initTasks();
                _shellManager.ExplorerHelper.HideExplorerTaskbar = BarPlacement.ShouldHideExplorerTaskbar(true, LifecycleRecovery.Current?.IsRecovery == true);
            }
        }

        protected override void HandleSettingChange(string setting)
        {
            switch (setting)
            {
                case nameof(Settings.EnableTaskbar):
                    if (_settings.EnableTaskbar)
                    {
                        initTasks();
                    }
                    else
                    {
                        nameLifetime.Trim();
                    }
                    if (!BarConfigurationState.IsExplicit && !BarConfigurationState.IsTransitioning)
                        _shellManager.ExplorerHelper.HideExplorerTaskbar = BarPlacement.ShouldHideExplorerTaskbar(_settings.EnableTaskbar, LifecycleRecovery.Current?.IsRecovery == true);

                    HandleEnableServiceChanged(_settings.EnableTaskbar);
                    break;
                case nameof(Settings.EnableTaskbarMultiMon):
                    HandleEnableMultiMonChanged(_settings.EnableTaskbarMultiMon);
                    break;
                case nameof(Settings.TaskbarGroupingStyle):
                    _shellManager.Tasks.SetTaskCategoryProvider(getTaskCategoryProvider());
                    break;
            }
        }

        private void AppBarEvent(object sender, AppBarEventArgs e)
        {
            if (EnableService && BarPlacement.TaskbarAutoHides(_settings.TaskbarMode))
            {
                if (sender is Taskbar)
                {
                    return;
                }

                if (sender is PlanBAppBarWindow otherBar)
                {
                    var taskbar = (Taskbar)_windowManager.GetScreenWindow(Windows, otherBar.Screen);

                    if (taskbar == null)
                    {
                        return;
                    }

                    if (taskbar.AppBarEdge != otherBar.AppBarEdge)
                    {
                        return;
                    }

                    if (e.Reason == AppBarEventReason.MouseEnter)
                    {
                        taskbar.DisableAutoHide = true;
                    }
                    else if (e.Reason == AppBarEventReason.MouseLeave)
                    {
                        taskbar.DisableAutoHide = false;
                    }
                }
            }
        }

        protected override void OpenWindow(AppBarScreen screen)
        {
            Taskbar newTaskbar = new Taskbar(_planBApplication, _shellManager, _windowManager, _appGrabber, _commandService, _settings, screen, _settings.TaskbarEdge, _settings.TaskbarMode, _names, _categories, widgets);
            Windows.Add(newTaskbar);
            newTaskbar.Show();
        }
        internal TaskBarPresentation CreatePresentation(PlanBAppBarWindow owner, HorizontalRegionHost surface, IReadOnlyList<string> ids,
            Func<IReadOnlyList<string>> windowMonitors, Action<bool> popupState)
        {
            return new TaskBarPresentation(owner, surface, _settings, _windowManager, _shellManager,
                _appGrabber, _commandService, _categories, widgets, ids, windowMonitors, popupState,
                nameLifetime.Acquire, stage => PresentationCheckpoint(stage));
        }
        public override void Dispose()
        {
            RuleConfigurationState.Changed -= RulesChanged; ruleBinding.Dispose();
            nameLifetime.Dispose();
            _appGrabber.CategoryList.CategoryChanged -= CategoriesChanged;
            foreach (var category in _observedCategories) category.PropertyChanged -= CategoriesChanged;
            _observedCategories.Clear();
            base.Dispose();
            if (ownsWidgets) widgets.Dispose();

            _appBarEventService.AppBarEvent -= AppBarEvent;

            if (EnableService)
            {
                _shellManager.ExplorerHelper.HideExplorerTaskbar = false;
            }
        }

        private void StopNames()
        {
            if (_identityTimer != null)
            {
                _identityTimer.Stop();
                _identityTimer.Tick -= RefreshNames;
                _identityTimer = null;
            }
            var previous = _names; _names = null;
            if (previous != null) previous.RulePresentationChanged -= RefreshRuleGroups;
            previous?.Dispose();
        }

        private void initTasks() => nameLifetime.Ensure();
        private TaskDisplayNames CreateNames()
        {
            if (!tasksInitialized)
            {
                // The native inventory remains one session owner. Pins alone
                // never start it; first task demand initializes it once.
                if (initializeTaskInventory) _shellManager.Tasks.Initialize(getTaskCategoryProvider(), true);
                tasksInitialized = true;
            }
            TaskDisplayNames next = null; DispatcherTimer timer = null;
            try
            {
                next = new TaskDisplayNames(_shellManager.Tasks.GroupedWindows, _metadata,
                    window => ((ApplicationWindow)window).Handle,
                    new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher),
                    new AppNameResolver(genericLabel: Common.Localization.DisplayString.sSettings_Taskbar_GroupByApplication));
                timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += RefreshNames; timer.Start();
                _names = next; _identityTimer = timer;
                next.RulePresentationChanged += RefreshRuleGroups;
                RefreshRuleGroups(null, EventArgs.Empty);
                return next;
            }
            catch
            {
                if (timer != null) { timer.Stop(); timer.Tick -= RefreshNames; }
                next?.Dispose(); throw;
            }
        }

        private void RefreshNames(object sender, EventArgs args) => _names?.RefreshIdentities();
        private void RulesChanged(object sender, EventArgs args) { RefreshCategories(); RefreshRuleGroups(sender, args); }
        private void RefreshRuleGroups(object sender, EventArgs args)
        {
            if (args is TaskDisplayNames.RuleChanges { Layout: false }) return;
            var affected = args is TaskDisplayNames.RuleChanges changes ? changes.Windows : _shellManager.Tasks.GroupedWindows.Cast<object>().ToArray();
            foreach (ApplicationWindow window in affected.OfType<ApplicationWindow>().ToArray())
            {
                string group = GetRuleGroup(window);
                if (window.Category != group) window.Category = group;
            }
        }
        private string GetRuleGroup(ApplicationWindow window)
        {
            var state = _names?.GetName(window);
            var keys = state?.IdentityKeys;
            string image = keys == null ? window.WinFileName : state.IdentityImagePath;
            string aumid = keys == null ? window.AppUserModelID : keys.ExactAumid;
            var category = TaskbarLayout.UsesProgramCategories(_settings.TaskbarGroupingStyle)
                ? AppGrabberTaskCategoryProvider.CatalogCategory(_appGrabber, image, aumid) : null;
            string fallback = TaskbarLayout.UsesProgramCategories(_settings.TaskbarGroupingStyle)
                ? Common.Localization.DisplayString.sAppGrabber_Uncategorized
                : StableTaskIdentity.Group(image, aumid, Common.Localization.DisplayString.sAppGrabber_Uncategorized);
            return RuleConfigurationState.Current.Resolve(keys == null ? null : new(keys.ExecutableLeaf, keys.ExactAumid),
                category, fallback, true, keys == null).Group.Value;
        }

        private void CategoriesChanged(object sender, EventArgs args)
        {
            if (_appGrabber.CategoryList.IsEditing) return;
            if (args is PropertyChangedEventArgs property && property.PropertyName != "DisplayName") return;
            RefreshCategories();
            RefreshRuleGroups(sender, args);
        }
        private void RefreshCategories()
        {
            var current = new HashSet<Category>(_appGrabber.CategoryList, ReferenceEqualityComparer.Instance);
            foreach (var removed in _observedCategories.Where(category => !current.Contains(category)).ToArray())
            { removed.PropertyChanged -= CategoriesChanged; _observedCategories.Remove(removed); }
            foreach (var added in current.Where(category => !_observedCategories.Contains(category)))
            { added.PropertyChanged += CategoriesChanged; _observedCategories.Add(added); }
            _categories.Update(current.Select(category => category.DisplayName).Concat(new[]
            { "Plan B Windows", "Windows", Common.Localization.DisplayString.sAppGrabber_Uncategorized })
                .Concat(RuleConfigurationState.Current.Rules.SelectMany(rule => new[] { rule.Category, rule.Group }).Where(label => label != null)));
        }

        private ITaskCategoryProvider getTaskCategoryProvider()
        {
            return new ApplicationTaskCategoryProvider(GetRuleGroup);
        }
    }
}
