// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Windows;
using System.Windows.Data;
using PlanBDesktop.Common.Helpers;
using ManagedShell.WindowsTasks;

namespace PlanBDesktop.Taskbar.Converters
{
    [ValueConversion(typeof(bool), typeof(Style))]
    public class TaskButtonStyleConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (!(values[0] is FrameworkElement fxElement))
            {
                return null;
            }

            // Default style is Inactive...
            var fxStyle = fxElement.FindResource("PlanBTaskbarButtonInactiveStyle");
            if (values[1] == DependencyProperty.UnsetValue || values[1] == null)
            {
                // Default - couldn't get window state.
                return fxStyle;
            }

            EnumUtility.TryCast(values[1], out ApplicationWindow.WindowState winState, ApplicationWindow.WindowState.Inactive);

            if (winState == ApplicationWindow.WindowState.Active)
            {
                fxStyle = fxElement.FindResource("PlanBTaskbarButtonActiveStyle");
            }

            return fxStyle;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
