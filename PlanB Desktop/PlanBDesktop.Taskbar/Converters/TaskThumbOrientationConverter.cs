// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Windows.Controls;
using System.Windows.Data;

namespace PlanBDesktop.Taskbar.Converters
{
    [ValueConversion(typeof(bool), typeof(Orientation))]
    public class TaskThumbOrientationConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (value is bool showThumbnails)
            {
                return showThumbnails ? Orientation.Horizontal : Orientation.Vertical;
            }

            return Orientation.Horizontal;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
