// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using ManagedShell.Common.Helpers;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace PlanBDesktop.MenuBarExtensions
{
    public partial class Search : UserControl
    {
        internal IMenuBar Host;

        public Search(IMenuBar host, ObjectDataProvider provider)
        {
            InitializeComponent();

            Host = host;

            SetSearchProvider(provider);
        }

        internal void SetSearchProvider(ObjectDataProvider provider)
        {
            if (provider == null)
            {
                return;
            }

            PlanBSearchMenu.DataContext = provider;

            Binding bSearchText = new Binding("SearchText")
            {
                Mode = BindingMode.Default,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            };

            Binding bSearchResults = new Binding("Results")
            {
                Mode = BindingMode.OneWay,
                IsAsync = true
            };

            searchStr.SetBinding(TextBox.TextProperty, bSearchText);
            lstSearchResults.SetBinding(ListView.ItemsSourceProperty, bSearchResults);

            PlanBSearchMenu.Visibility = Visibility.Visible;
        }

        private void btnViewResults_Click(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartProcess("search:query=" + searchStr.Text);
        }

        private void searchStr_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Return)
            {
                ShellHelper.StartProcess("search:query=" + searchStr.Text);
            }
        }

        private void searchStr_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (PlanBSearchMenu.IsKeyboardFocusWithin)
            {
                e.Handled = true;
            }
        }

        private void btnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            searchStr.Clear();
            FocusSearchBox(sender, e);
        }

        public void FocusSearchBox(object sender, RoutedEventArgs e)
        {
            searchStr.Dispatcher.BeginInvoke(new Action(FocusSearchBox), DispatcherPriority.Render);
        }

        private void FocusSearchBox()
        {
            if (Host == null || !IsLoaded) return;
            searchStr.Focusable = true;
            searchStr.Focus();
            Keyboard.Focus(searchStr);
        }
        internal void Stop()
        {
            PlanBSearchMenu.IsSubmenuOpen = false;
            BindingOperations.ClearBinding(searchStr, TextBox.TextProperty);
            BindingOperations.ClearBinding(lstSearchResults, ListView.ItemsSourceProperty);
            PlanBSearchMenu.DataContext = null;
        }

        internal void ToggleSearch()
        {
            if (PlanBSearchMenu.Visibility != Visibility.Visible)
            {
                return;
            }

            PlanBSearchMenu.IsSubmenuOpen = !PlanBSearchMenu.IsSubmenuOpen;
        }
    }
}
