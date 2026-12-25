// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System.Windows;
using System.Windows.Controls;
using PlanBDesktop.Common;
using ManagedShell.Common.Helpers;

namespace PlanBDesktop.MenuBarExtensions
{
    /// <summary>
    /// Interaction logic for MenuExtraSearchResult.xaml
    /// </summary>
    public partial class SearchResult : UserControl
    {
        public SearchResult()
        {
            InitializeComponent();
        }

        private void MenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem)
            {
                if (menuItem.CommandParameter is ManagedShell.Common.SupportingClasses.SearchResult searchObj)
                {
                    if (!ShellHelper.StartProcess(searchObj.Path))
                    {
                        PlanBMessage.Show(Common.Localization.DisplayString.sSearch_Error,
                            Common.Localization.DisplayString.sError_OhNo, MessageBoxButton.OK, PlanBMessageImage.Error);
                    }
                }
            }
        }
    }
}
