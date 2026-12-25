// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.Generic;
using System.Windows;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Helpers;

namespace PlanBDesktop
{
    /// <summary>
    /// Interaction logic for Welcome.xaml
    /// </summary>
    public partial class Welcome : Window
    {
        private readonly IAppGrabber _appGrabber;
        private readonly IPlanBApplication _planBApplication;
        private readonly Settings _settings;

        const int maxSize = 780;
        string _initialLanguage = "en_US";

        public Welcome(IPlanBApplication planBApplication, IAppGrabber appGrabber, Settings settings)
        {
            _appGrabber = appGrabber;
            _planBApplication = planBApplication;
            _settings = settings;

            InitializeComponent();

            cboLangSelect.DataContext = _settings;

            SetSizeAndLocation();

            LoadLanguages();
        }

        private void SetSizeAndLocation()
        {
            SetSize();
            SetLocation();
        }

        private void SetSize()
        {
            double screenHeight = ScreenHelper.PrimaryMonitorDeviceSize.Height / DpiHelper.DpiScale;
            double size = screenHeight - 100;
            if (size >= maxSize)
            {
                Height = maxSize;
            }
            else
            {
                Height = size;
            }

            MaxHeight = screenHeight;
        }

        private void SetLocation()
        {
            var screenSize = ScreenHelper.PrimaryMonitorDeviceSize;
            Left = ((screenSize.Width / DpiHelper.DpiScale) - Width) / 2;
            Top = ((screenSize.Height / DpiHelper.DpiScale) - Height) / 2;

            WindowStartupLocation = WindowStartupLocation.Manual;
        }

        private void LoadLanguages()
        {
            _initialLanguage = _settings.Language;

            cboLangSelect.DisplayMemberPath = "Key";
            cboLangSelect.SelectedValuePath = "Value";

            foreach (KeyValuePair<string, string> lang in DisplayString.Languages)
            {
                cboLangSelect.Items.Add(lang);
            }

            cboLangSelect.SelectedValue = _settings.Language;
        }

        private void btnGoPage2_Click(object sender, RoutedEventArgs e)
        {
            bdrWelcome.Visibility = Visibility.Collapsed;
            bdrMenuBar.Visibility = Visibility.Visible;
        }

        private void btnGoPage3_Click(object sender, RoutedEventArgs e)
        {
            bdrMenuBar.Visibility = Visibility.Collapsed;
            bdrTaskbar.Visibility = Visibility.Visible;
        }

        private void btnAppGrabber_Click(object sender, RoutedEventArgs e)
        {
            _settings.IsFirstRun = false;
            _appGrabber?.ShowDialog();
            Close();
        }

        private void cboLangSelect_DropDownClosed(object sender, EventArgs e)
        {
            if (_settings.Language != _initialLanguage)
            {
                PlanBMessage.Show(DisplayString.sWelcome_ChangingLanguageText, DisplayString.sWelcome_ChangingLanguage, MessageBoxButton.OK, PlanBMessageImage.Information,
                    result =>
                    {
                        if (result == true)
                        {
                            _planBApplication?.RestartPlanB();
                        }
                    });
            }
        }
    }
}
