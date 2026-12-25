// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using ManagedShell;
using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PlanBDesktop.Infrastructure.ObjectModel;
using ManagedShell.AppBar;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.Interop;
using NativeMethods = ManagedShell.Interop.NativeMethods;
using System.Windows.Threading;
using Microsoft.Extensions.Hosting;
using PlanBDesktop.Infrastructure.Services;
using System.Collections.Generic;

namespace PlanBDesktop.MenuBar
{
    public partial class MenuBar : PlanBAppBarWindow, IMenuBar
    {
        public override bool IsConfigurationMenuBar => true;
        internal readonly IAppGrabber _appGrabber;
        private readonly IApplicationUpdateService _applicationUpdateService;
        private readonly ISettingsUIService _settingsUiService;
        internal readonly ICommandService _commandService;
        internal readonly IHost _host;
        private readonly Settings _settings;
        private readonly ShellManager _menuShell;
        private readonly AppBarEventService _appBarEventService;
        private readonly MenuBarWidgetService _widgets;
        private NavigationContext _navigationContext;
        private NavigationMenus _navigation;
        private MenuRenderer _menuRenderer => _navigation?.Renderer;
        private NavigationWidgetHost _stackWidgets;
        private StacksContainer stacksContainer;
        private ForegroundApplicationCaption _foregroundApplication;

        private MenuBarShadow shadow;
        private DispatcherTimer pendingNavigation;
        public override bool ToggleNavigation(bool programs) => programs ? ToggleProgramsMenu() : TogglePlanBMenu();
        public override void SuspendConfigurationPresentation(bool suspended)
        {
            pendingNavigation?.Stop(); pendingNavigation = null;
            if (suspended)
            {
                foreach (MenuItem root in ComposedMenu.Items.OfType<MenuItem>()) root.IsSubmenuOpen = false;
                StopMenuBarExtensions(); closeShadow();
            }
            else { SetupMenuBarExtensions(); setupShadow(); }
        }

        // Retain the constructor signature used by existing extensions.
        public MenuBar(IPlanBApplication planBApplication, AppBarEventService appBarEventService, ShellManager shellManager, IWindowManager windowManager, IHost host, IAppGrabber appGrabber, IApplicationUpdateService applicationUpdateService, ISettingsUIService settingsUiService, ICommandService commandService, Settings settings, AppBarScreen screen, AppBarEdge edge, AppBarMode mode)
            : this(planBApplication, appBarEventService, shellManager, windowManager, host, appGrabber, applicationUpdateService, settingsUiService, commandService, settings, screen, edge, mode,
                host?.Services.GetService(typeof(MenuBarWidgetService)) as MenuBarWidgetService) { }

        public MenuBar(IPlanBApplication planBApplication, AppBarEventService appBarEventService, ShellManager shellManager, IWindowManager windowManager, IHost host, IAppGrabber appGrabber, IApplicationUpdateService applicationUpdateService, ISettingsUIService settingsUiService, ICommandService commandService, Settings settings, AppBarScreen screen, AppBarEdge edge, AppBarMode mode, MenuBarWidgetService widgets = null) : base(planBApplication, shellManager, windowManager, screen, edge, mode, 23)
        {
            _appBarEventService = appBarEventService;
            _appGrabber = appGrabber;
            _applicationUpdateService = applicationUpdateService;
            _settingsUiService = settingsUiService;
            _commandService = commandService;
            _host = host;
            _settings = settings;
            _menuShell = shellManager;
            _widgets = widgets;

            object menuBarWindowAllowsTransparencyResource = TryFindResource("MenuBarWindowAllowsTransparency");
            if (menuBarWindowAllowsTransparencyResource is bool resourceValue)
                AllowsTransparency = resourceValue;

            InitializeComponent();
            ApplyAppearanceMetrics();

            AutoHideShowDelayMs = _settings.AutoHideShowDelayMs;
            RequiresScreenEdge = true;

            setupChildren();
            _navigation = new NavigationMenus(_navigationContext, _planBApplication, ComposedMenu,
                PlanBMenu, ProgramsMenu, PlacesMenu, programsMenuControl,
                _host?.Services.GetService(typeof(IConfigurableActionService)) as IConfigurableActionService,
                _host?.Services.GetService(typeof(IConfigurableActionTargets)) as IConfigurableActionTargets,
                _menuShell.Tasks.GroupedWindows as System.Collections.Specialized.INotifyCollectionChanged);

            _settings.PropertyChanged += Settings_PropertyChanged;

            // Set element that should be transformed for auto-hide
            AutoHideElement = MenuBarWindow;
        }

        private void setupChildren()
        {
            _navigationContext = new NavigationContext(_appGrabber, _commandService, _settings, StacksManager.Instance,
                () => Width,
                OpenProgramsMenu, (catalog, app) =>
                {
                    var integration = _host?.Services.GetService(typeof(PlanBDesktop.MenuBar.Services.MenuConfigurationIntegration)) as PlanBDesktop.MenuBar.Services.MenuConfigurationIntegration;
                    if (integration != null) integration.LaunchProgram(catalog, app); else catalog.LaunchProgram(app);
                }, Screen.DeviceName);
            stacksContainer = new StacksContainer { Context = _navigationContext };
            RegisterName("stacksContainer", stacksContainer);
            _stackWidgets = new NavigationWidgetHost(null, NavigationFillHost, Screen.DeviceName);
            _stackWidgets.Reconcile(new[] { ("stacks", "stacks", (object)stacksContainer, (Action)(() => stacksContainer.Context = null)) });
            programsMenuControl.Context = _navigationContext;

            setupPlacesMenu();
            setupProgramsMenu();
        }

        private void setupPlacesMenu()
        {
            PlacesMenu.Visibility = _settings.EnablePlacesMenu ? Visibility.Visible : Visibility.Collapsed;
            _menuRenderer?.SourceVisibility("places", _settings.EnablePlacesMenu);
        }

        private void SetupMenuBarExtensions()
        {
            try
            {
                if (_widgets == null) return; // Isolated bar fixtures may intentionally omit extensions.
                foreach (var failure in _widgets.Refresh(this, MenuExtrasHost, Screen.DeviceName))
                    ShellLogger.Error($"Unable to mount menu widget: {failure.Error.GetType().Name}");
            }
            catch (Exception error) { ShellLogger.Error($"Unable to reconcile menu widgets: {error.GetType().Name}"); }
        }

        private void StopMenuBarExtensions()
        {
            try { _widgets?.Remove(this); }
            catch (Exception error) { ShellLogger.Error($"Unable to stop menu widgets: {error.GetType().Name}"); }
        }

        private void setupShadow()
        {
            if (_settings.EnableMenuBarShadow && shadow == null && AppBarMode != AppBarMode.AutoHide)
            {
                shadow = new MenuBarShadow(_planBApplication, _windowManager, this);
                shadow.Show();
            }
        }

        protected override void OnSourceInitialized(object sender, EventArgs e)
        {
            base.OnSourceInitialized(sender, e);

            if (_host?.Services.GetService(typeof(WindowMetadataService)) is WindowMetadataService metadata)
                _foregroundApplication = new ForegroundApplicationCaption(ActiveApplication, metadata);

            SetupMenuBarExtensions();

            SetBlur(_settings.EnableMenuBarBlur);

            setupShadow();
        }

        #region Programs menu
        private void setupProgramsMenu()
        {
            ProgramsMenu.Visibility = _settings.EnableProgramsMenu ? Visibility.Visible : Visibility.Collapsed;
            _menuRenderer?.SourceVisibility("programs", _settings.EnableProgramsMenu);
        }

        internal void OpenProgramsMenu()
        {
            var root = _menuRenderer?.FindSource("programs");
            if (root == null || root.IsSubmenuOpen || !_settings.EnableProgramsMenu) { return; }

            NativeMethods.SetForegroundWindow(Handle);
            UnAutoHideBeforeAction(() => _menuRenderer?.FindSource("programs")?.SetCurrentValue(MenuItem.IsSubmenuOpenProperty, true));
        }

        internal bool ToggleProgramsMenu()
        {
            var root = _menuRenderer?.FindSource("programs");
            if (root == null || !_settings.EnableProgramsMenu) return false;
            if (!root.IsSubmenuOpen)
            {
                OpenProgramsMenu();
            }
            else
            {
                root.IsSubmenuOpen = false;
            }
            return true;
        }

        #endregion

        #region Events

        public override bool UpdatePosition()
        {
            var changed = base.UpdatePosition();

            if (changed)
            {
                setShadowPosition();
            }

            return changed;
        }

        private void setShadowPosition()
        {
            shadow?.SetPosition();
        }

        private void closeShadow()
        {
            if (shadow != null && !shadow.IsClosing)
            {
                shadow.AllowClose = true;
                shadow.Close();
                shadow = null;
            }
        }

        private void Window_LocationChanged(object sender, EventArgs e)
        {
            setShadowPosition();
        }

        protected override void CustomClosing()
        {
            if (!_windowManager.IsSettingDisplays && !AllowClose)
            {
                return;
            }

            closeShadow();
            pendingNavigation?.Stop(); pendingNavigation = null;
            _settings.PropertyChanged -= Settings_PropertyChanged;
            StopMenuBarExtensions();
            _foregroundApplication?.Dispose();
            _navigationContext?.Revoke();
            _navigation?.Dispose();
            _stackWidgets?.Dispose();
        }

        private void UnAutoHideBeforeAction(Action action)
        {
            pendingNavigation?.Stop(); pendingNavigation = null;
            if (AppBarMode == AppBarMode.AutoHide && AllowAutoHide)
            {
                DispatcherTimer timer = pendingNavigation = new DispatcherTimer();
                timer.Interval = TimeSpan.FromMilliseconds(AutoHideShowAnimationMs);
                timer.Tick += (object sender, EventArgs e) =>
                {
                    timer.Stop();
                    if (!ReferenceEquals(pendingNavigation, timer) || IsClosing || !IsVisible) return;
                    pendingNavigation = null; action();
                };

                PeekDuringAutoHide();
                timer.Start();
            }
            else
            {
                action();
            }
        }

        internal bool TogglePlanBMenu()
        {
            var root = _menuRenderer?.MainRoot;
            if (root == null) return false;
            if (!root.IsSubmenuOpen)
            {
                NativeMethods.SetForegroundWindow(Handle);
                UnAutoHideBeforeAction(() => _menuRenderer?.MainRoot?.SetCurrentValue(MenuItem.IsSubmenuOpenProperty, true));
            }
            else
            {
                root.IsSubmenuOpen = false;
            }
            return true;
        }

        private void keyboardListener_OnKeyPressed(object sender, Common.KeyEventArgs e)
        {
            if (e.Key == Key.LWin || e.Key == Key.RWin)
            {
                ShellLogger.Debug(e.Key.ToString() + " Key Pressed");
                ToggleProgramsMenu();
                e.Handled = true;
            }
        }

        private void MenuBar_OnMouseEnter(object sender, MouseEventArgs e)
        {
            _appBarEventService.NotifyAppBarEvent(this, AppBarEventReason.MouseEnter);
        }

        private void MenuBar_OnMouseLeave(object sender, MouseEventArgs e)
        {
            _appBarEventService.NotifyAppBarEvent(this, AppBarEventReason.MouseLeave);
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e != null && !string.IsNullOrWhiteSpace(e.PropertyName))
            {
                switch (e.PropertyName)
                {
                    case nameof(Settings.EnableMenuBarBlur):
                        SetBlur(_settings.EnableMenuBarBlur);
                        break;
                    case nameof(Settings.EnableMenuBarShadow):
                        if (_settings.EnableMenuBarShadow)
                        {
                            setupShadow();
                        }
                        else
                        {
                            closeShadow();
                        }
                        break;
                    case nameof(Settings.EnableMenuBarAutoHide):
                        AppBarMode = BarPlacement.MenuMode(_settings.EnableMenuBarAutoHide);
                        if (AppBarMode == AppBarMode.AutoHide)
                        {
                            closeShadow();
                        }
                        else
                        {
                            setupShadow();
                        }
                        break;
                    case nameof(Settings.AutoHideShowDelayMs):
                        AutoHideShowDelayMs = _settings.AutoHideShowDelayMs;
                        break;
                    case nameof(Settings.Theme):
                        PeekDuringAutoHide();
                        break;
                    case nameof(Settings.MenuBarEdge):
                        PeekDuringAutoHide();
                        AppBarEdge = _settings.MenuBarEdge;
                        UpdatePosition();

                        break;
                    case nameof(_settings.EnableMenuExtraActionCenter):
                    case nameof(_settings.EnableMenuExtraClock):
                    case nameof(_settings.EnableMenuExtraSearch):
                    case nameof(_settings.EnableMenuExtraVolume):
                    case nameof(_settings.EnableSysTray):
                        SetupMenuBarExtensions();
                        break;
                    case nameof(_settings.EnablePlacesMenu):
                        setupPlacesMenu();
                        break;
                    case nameof(_settings.EnableProgramsMenu):
                        setupProgramsMenu();
                        break;
                }
            }
        }

        #endregion

        #region IMenuExtraHost
        public IntPtr GetHandle()
        {
            return Handle;
        }

        public bool GetIsPrimaryDisplay()
        {
            return Screen.Primary;
        }

        public MenuBarDimensions GetDimensions()
        {
            return new MenuBarDimensions
            {
                ScreenEdge = (int)AppBarEdge,
                DpiScale = DpiScale,
                Height = Height,
                Width = Width,
                Left = Left,
                Top = Top
            };
        }
        #endregion

        #region IMenuBar
        void IMenuBar.PeekDuringAutoHide(int msToPeek)
        {
            PeekDuringAutoHide(msToPeek);
        }
        #endregion
    }
}
