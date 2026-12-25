// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.WindowsTray;
using System;
using System.Windows.Data;

namespace PlanBDesktop.MenuBarExtensions
{
    [ValueConversion(typeof(NotificationBalloon), typeof(string))]
    public class NotificationBalloonTitleConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            string title = string.Empty;

            if (value is NotificationBalloon balloon)
            {
                if (!string.IsNullOrEmpty(balloon.Info))
                {
                    title = balloon.Info;
                }
                else if (!string.IsNullOrEmpty(balloon.Title))
                {
                    title = balloon.Title;
                }
                else
                {
                    title = PlanBDesktop.Common.Localization.DisplayString.sSettings_Taskbar_GroupByApplication;
                }
            }

            return title.Replace('\n', ' ').Replace('\r', ' ');
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
