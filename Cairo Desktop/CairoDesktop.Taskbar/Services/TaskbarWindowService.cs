using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Taskbar.SupportingClasses;
using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using System;
using System.ComponentModel;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Linq;

namespace CairoDesktop.Taskbar.Services
{
    public class TaskbarWindowService : AppBarWindowService
    {
        private readonly IAppGrabber _appGrabber;
        private readonly IDesktopManager _desktopManager;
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

        public TaskbarWindowService(ICairoApplication cairoApplication,
            AppBarEventService appBarEventService,
            ShellManagerService shellManagerService,
            IWindowManager windowManager,
            IDesktopManager desktopManager, 
            IAppGrabber appGrabber,
            ICommandService commandService,
            Settings settings,
            WindowMetadataService metadata, bool initializeTaskInventory = true, TaskWidgetRuntime widgets = null)
            : base(cairoApplication, appBarEventService, shellManagerService, windowManager, settings)
        {
            _appGrabber = appGrabber;
            _desktopManager = desktopManager;
            _commandService = commandService;
            _metadata = metadata;
            this.initializeTaskInventory = initializeTaskInventory;
            this.widgets = widgets ?? new TaskWidgetRuntime(); ownsWidgets = widgets == null;
            nameLifetime = new(CreateNames, _ => StopNames(), () => _settings.EnableTaskbar);
            _appGrabber.CategoryList.CategoryChanged += CategoriesChanged;
            RefreshCategories();

            EnableMultiMon = _settings.EnableTaskbarMultiMon;
            EnableService = _settings.EnableTaskbar;

            _appBarEventService.AppBarEvent += AppBarEvent;

            if (EnableService)
            {
                initTasks();
                _shellManager.ExplorerHelper.HideExplorerTaskbar = true;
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
                        _shellManager.ExplorerHelper.HideExplorerTaskbar = _settings.EnableTaskbar;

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

                if (sender is CairoAppBarWindow otherBar)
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
            Taskbar newTaskbar = new Taskbar(_cairoApplication, _shellManager, _windowManager, _desktopManager, _appGrabber, _commandService, _settings, screen, _settings.TaskbarEdge, _settings.TaskbarMode, _names, _categories, widgets);
            Windows.Add(newTaskbar);
            newTaskbar.Show();
        }
        internal TaskBarPresentation CreatePresentation(CairoAppBarWindow owner, HorizontalRegionHost surface, IReadOnlyList<string> ids,
            Func<IReadOnlyList<string>> windowMonitors, Action<bool> popupState)
        {
            return new TaskBarPresentation(owner, surface, _settings, _windowManager, _shellManager, _desktopManager,
                _appGrabber, _commandService, _categories, widgets, ids, windowMonitors, popupState,
                nameLifetime.Acquire, stage => PresentationCheckpoint(stage));
        }
        public override void Dispose()
        {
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
            var previous = _names; _names = null; previous?.Dispose();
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
                _names = next; _identityTimer = timer; return next;
            }
            catch
            {
                if (timer != null) { timer.Stop(); timer.Tick -= RefreshNames; }
                next?.Dispose(); throw;
            }
        }

        private void RefreshNames(object sender, EventArgs args) => _names?.RefreshIdentities();

        private void CategoriesChanged(object sender, EventArgs args)
        {
            if (_appGrabber.CategoryList.IsEditing) return;
            if (args is PropertyChangedEventArgs property && property.PropertyName != "DisplayName") return;
            RefreshCategories();
        }
        private void RefreshCategories()
        {
            var current = new HashSet<Category>(_appGrabber.CategoryList, ReferenceEqualityComparer.Instance);
            foreach (var removed in _observedCategories.Where(category => !current.Contains(category)).ToArray())
            { removed.PropertyChanged -= CategoriesChanged; _observedCategories.Remove(removed); }
            foreach (var added in current.Where(category => !_observedCategories.Contains(category)))
            { added.PropertyChanged += CategoriesChanged; _observedCategories.Add(added); }
            _categories.Update(current.Select(category => category.DisplayName).Concat(new[]
            { "Plan-B Windows", "Windows", Common.Localization.DisplayString.sAppGrabber_Uncategorized }));
        }

        private ITaskCategoryProvider getTaskCategoryProvider()
        {
            if (TaskbarLayout.UsesProgramCategories(_settings.TaskbarGroupingStyle))
            {
                return new AppGrabberTaskCategoryProvider(_appGrabber, _shellManager);
            }
            else
            {
                return new ApplicationTaskCategoryProvider();
            }
        }
    }
}
