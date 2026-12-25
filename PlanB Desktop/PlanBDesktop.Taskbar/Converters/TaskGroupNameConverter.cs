// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.Taskbar.SupportingClasses;
using System;
using System.Windows.Data;

namespace PlanBDesktop.Taskbar.Converters
{
    [ValueConversion(typeof(CollectionViewGroup), typeof(string))]
    public class TaskGroupNameConverter : IValueConverter
    {
        public TaskDisplayNames Names { get; set; }
        public Settings Settings { get; set; }
        public TaskCategoryNames Categories { get; set; }
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (value is CollectionViewGroup group && group.ItemCount > 0)
            {
                if (Settings != null && TaskbarLayout.UsesProgramCategories(Settings.TaskbarGroupingStyle) && Categories != null && Categories.TryGetLabel(group.Name, out var category))
                {
                    return category;
                }

                return Names?.GetDisplayName(group.Items) ?? Fallback();
            }

            return Fallback();
        }
        private static string Fallback() => new AppNameResolver(genericLabel: DisplayString.sSettings_Taskbar_GroupByApplication).Resolve(new AppNameInput()).Label;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
