// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common.Localization;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace PlanBDesktop.MenuBarExtensions
{
    public partial class Search : UserControl
    {
        private const int InitialLimit = 8;
        private const int MoreResults = 32;
        private readonly DesktopSearchIndex index;
        private CancellationTokenSource request;
        private int limit = InitialLimit;
        internal IMenuBar Host;

        internal Search(IMenuBar host, DesktopSearchIndex index)
        {
            this.index = index;
            InitializeComponent();

            Host = host;
            index.Changed += OnIndexChanged;
            searchStr.TextChanged += searchStr_TextChanged;
            PlanBSearchMenu.SubmenuClosed += (_, _) => request?.Cancel();
            ShowIndexState();
        }

        private void ShowIndexState()
        {
            bool ready = index.IsBuilt;
            btnBuildIndex.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
            btnBuildIndex.IsEnabled = !index.IsBuilding;
            searchStr.IsEnabled = ready;
            btnClearSearch.IsEnabled = ready;
        }

        private async void BuildIndex_Click(object sender, RoutedEventArgs e)
        {
            if (index.IsBuilt || index.IsBuilding)
                return;
            btnBuildIndex.IsEnabled = false;
            SetStatus(DisplayString.sDesktopSearch_Building);
            try
            {
                await index.BuildAsync();
                if (Host != null)
                {
                    ShowIndexState();
                    SetStatus("");
                    FocusSearchBox();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or
                InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
            {
                if (Host != null)
                {
                    ShowIndexState();
                    SetStatus(DisplayString.sDesktopSearch_Unavailable);
                }
            }
        }

        private async void searchStr_TextChanged(object sender, TextChangedEventArgs e)
        {
            limit = InitialLimit;
            lstSearchResults.ItemsSource = null;
            await RefreshResultsAsync(debounce: true);
        }

        private async Task RefreshResultsAsync(bool debounce = false)
        {
            request?.Cancel();
            btnViewResults.Visibility = Visibility.Collapsed;
            string term = searchStr.Text.Trim();
            if (Host == null || !index.IsBuilt || term.Length == 0)
            {
                SetStatus("");
                return;
            }

            var current = new CancellationTokenSource();
            request = current;
            SetStatus(DisplayString.sDesktopSearch_Searching);
            try
            {
                if (debounce)
                    await Task.Delay(TimeSpan.FromMilliseconds(150), current.Token);
                var page = await index.SearchAsync(term, limit, current.Token);
                if (current.IsCancellationRequested || Host == null)
                    return;

                lstSearchResults.ItemsSource = page.Matches;
                btnViewResults.Visibility = page.HasMore ? Visibility.Visible : Visibility.Collapsed;
                SetStatus(page.Matches.Count == 0 ? DisplayString.sDesktopSearch_NoMatches : "");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException)
            {
                if (!current.IsCancellationRequested && Host != null)
                    SetStatus(DisplayString.sDesktopSearch_Unavailable);
            }
            finally
            {
                if (ReferenceEquals(request, current))
                    request = null;
                current.Dispose();
            }
        }

        private void SetStatus(string status)
        {
            searchStatus.Text = status;
            searchStatus.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void btnViewResults_Click(object sender, RoutedEventArgs e) => await ShowMoreAsync();

        private async Task ShowMoreAsync()
        {
            if (btnViewResults.Visibility != Visibility.Visible)
                return;
            limit += MoreResults;
            await RefreshResultsAsync();
        }

        private async void searchStr_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != Key.Return)
                return;
            e.Handled = true;
            await ShowMoreAsync();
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

        public async void FocusSearchBox(object sender, RoutedEventArgs e)
        {
            if (!index.IsBuilt && !index.IsBuilding)
            {
                btnBuildIndex.IsEnabled = false;
                try { await index.RestoreAsync(); }
                catch (OperationCanceledException) { return; }
            }
            if (Host == null || !PlanBSearchMenu.IsSubmenuOpen)
                return;

            ShowIndexState();
            if (!index.IsBuilt)
            {
                if (index.IsBuilding)
                    SetStatus(DisplayString.sDesktopSearch_Building);
                else
                    btnBuildIndex.Focus();
                return;
            }
            _ = searchStr.Dispatcher.BeginInvoke(new Action(FocusSearchBox), DispatcherPriority.Render);
            await RefreshResultsAsync();
        }

        private void OnIndexChanged()
        {
            _ = Dispatcher.InvokeAsync(async () =>
            {
                if (Host == null || !PlanBSearchMenu.IsSubmenuOpen)
                    return;
                ShowIndexState();
                await RefreshResultsAsync();
            });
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
            index.Changed -= OnIndexChanged;
            request?.Cancel();
            PlanBSearchMenu.IsSubmenuOpen = false;
            searchStr.TextChanged -= searchStr_TextChanged;
            lstSearchResults.ItemsSource = null;
        }

        internal void ToggleSearch()
        {
            PlanBSearchMenu.IsSubmenuOpen = !PlanBSearchMenu.IsSubmenuOpen;
        }
    }
}
