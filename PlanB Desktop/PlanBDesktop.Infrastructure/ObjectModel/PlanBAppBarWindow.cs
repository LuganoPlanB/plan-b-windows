// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Interop;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    public class PlanBAppBarWindow : AppBarWindow
    {
        private double appearanceBaseHeight;
        public virtual void ApplyAppearanceMetrics()
        {
            if (AllowClose || AppBarEdge is AppBarEdge.Left or AppBarEdge.Right) return;
            SetAppearanceHeight();
            if (IsLoaded) UpdatePosition();
        }
        private void SetAppearanceHeight()
        {
            if (AppBarEdge is AppBarEdge.Left or AppBarEdge.Right) { DesiredHeight = appearanceBaseHeight; return; }
            double font = TryFindResource("MediumFontSize") is double value ? value : 12;
            bool active = Common.AppearanceConfigurationState.Current.FontSize != null || Common.AppearanceConfigurationState.Current.Font != null || TryFindResource("AppearanceTextScale") is double scale && scale > 1;
            DesiredHeight = Common.AppearanceConfiguration.MinimumBarHeight(appearanceBaseHeight, font, active);
            if (active && TryFindResource("AppearanceMenuHeight") is double menuHeight) DesiredHeight = Math.Max(appearanceBaseHeight, menuHeight);
            if (MaxHeight < DesiredHeight) MaxHeight = DesiredHeight;
        }
        protected void SetAppearanceBaseHeight(double height) { appearanceBaseHeight = height; SetAppearanceHeight(); }
        public virtual bool IsConfigurationPopupOpen => HasOpenPopup(this);
        public virtual bool IsConfigurationMenuBar => false;
        public virtual void SuspendConfigurationPresentation(bool suspended) { }
        public virtual bool ToggleNavigation(bool programs) => false;
        public void ApplyConfigurationGeometry(AppBarScreen screen, AppBarEdge edge, double height)
        { Screen = screen; AppBarEdge = edge; appearanceBaseHeight = height; if (edge is AppBarEdge.Left or AppBarEdge.Right) DesiredHeight = height; else SetAppearanceHeight(); }
        private static bool HasOpenPopup(DependencyObject node)
        {
            if (node is Popup popup && popup.IsOpen || node is ContextMenu menu && menu.IsOpen ||
                node is MenuItem item && item.IsSubmenuOpen) return true;
            if (node is FrameworkElement element && element.ContextMenu?.IsOpen == true) return true;
            foreach (var child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject dependency && HasOpenPopup(dependency)) return true;
            return false;
        }
        protected readonly IPlanBApplication _planBApplication;
        protected readonly IWindowManager _windowManager;
        
        public PlanBAppBarWindow() : base(null, null, null, AppBarScreen.FromPrimaryScreen(), AppBarEdge.Bottom, AppBarMode.Normal, 0)
        { }

        public PlanBAppBarWindow(IPlanBApplication planBApplication, ShellManager shellManager, IWindowManager windowManager, AppBarScreen screen, AppBarEdge edge, int modeSetting, double height) : base(
            shellManager.AppBarManager, shellManager.ExplorerHelper, shellManager.FullScreenHelper, screen, edge, SettingToAppBarMode(modeSetting), height)
        {
            appearanceBaseHeight = height;
            _planBApplication = planBApplication;
            _windowManager = windowManager;
            SetAppearanceHeight();
        }

        public PlanBAppBarWindow(IPlanBApplication planBApplication, ShellManager shellManager, IWindowManager windowManager, AppBarScreen screen, AppBarEdge edge, AppBarMode mode, double height) : base(
            shellManager.AppBarManager, shellManager.ExplorerHelper, shellManager.FullScreenHelper, screen, edge, mode, height)
        {
            appearanceBaseHeight = height;
            _planBApplication = planBApplication;
            _windowManager = windowManager;
            SetAppearanceHeight();
            
            AllowsTransparency = true;
        }

        protected override void SetScreenProperties(ScreenSetupReason reason)
        {
            WindowManagerEventReason planBReason;

            // Manually map enum values so that we don't need to maintain order.
            switch (reason)
            {
                case ScreenSetupReason.DeviceChange:
                    planBReason = WindowManagerEventReason.DeviceChange;
                    break;
                case ScreenSetupReason.DpiChange:
                    planBReason = WindowManagerEventReason.DpiChange;
                    break;
                default:
                    planBReason = WindowManagerEventReason.DisplayChange;
                    break;
            }

            _windowManager.NotifyDisplayChange(planBReason); // update the desktop window list based on new screen setup
        }

        protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (Screen.Primary && ProcessScreenChanges && !AllowClose)
            {
                if (msg == (int)NativeMethods.WM.SETTINGCHANGE && wParam == (IntPtr)NativeMethods.SPI.SETWORKAREA)
                {
                    _windowManager.NotifyDisplayChange(WindowManagerEventReason.WorkArea);
                }
                else if (msg == (int)NativeMethods.WM.DWMCOMPOSITIONCHANGED)
                {
                    _windowManager.NotifyDisplayChange(WindowManagerEventReason.DwmChange);
                }
            }

            return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
        }

        protected static AppBarMode SettingToAppBarMode(int setting) =>
            Common.BarPlacement.TaskbarMode(setting);
    }
}
