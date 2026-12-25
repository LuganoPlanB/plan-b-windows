// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.Interop;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PlanBDesktop.Application.Interfaces;
using ManagedShell.Common.Helpers;
using ManagedShell.UWPInterop;

namespace PlanBDesktop.MenuBarExtensions
{
    /// <summary>
    /// Interaction logic for ActionCenter.xaml
    /// </summary>
    public partial class ActionCenter : UserControl
    {
        private IntPtr _parentHwnd;

        public ActionCenter(IMenuBar host)
        {
            InitializeComponent();

            _parentHwnd = host.GetHandle();
        }

        private void miOpenActionCenter_Click(object sender, RoutedEventArgs e)
        {
            if (EnvironmentHelper.IsWindows10RS4OrBetter)
            {
                ImmersiveShellHelper.ShowActionCenter();
            }
            else
            {
                ShellHelper.ShowActionCenter();
            }
        }

        private void miOpenActionCenter_MouseEnter(object sender, MouseEventArgs e)
        {
            NativeMethods.SetWindowLong(_parentHwnd, NativeMethods.WindowLongFlags.GWL_EXSTYLE, NativeMethods.GetWindowLong(_parentHwnd, NativeMethods.WindowLongFlags.GWL_EXSTYLE) | (int)NativeMethods.ExtendedWindowStyles.WS_EX_NOACTIVATE);
        }

        private void miOpenActionCenter_MouseLeave(object sender, MouseEventArgs e)
        {
            NativeMethods.SetWindowLong(_parentHwnd, NativeMethods.WindowLongFlags.GWL_EXSTYLE, NativeMethods.GetWindowLong(_parentHwnd, NativeMethods.WindowLongFlags.GWL_EXSTYLE) & ~(int)NativeMethods.ExtendedWindowStyles.WS_EX_NOACTIVATE);
        }
    }
}