// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ManagedShell.Interop;
using PlanBDesktop.SupportingClasses;
using ManagedShell;
using ManagedShell.WindowsTray;
using Microsoft.Win32;
using System;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using PlanBDesktop.Infrastructure.Services;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using OpenFileDialog = System.Windows.Forms.OpenFileDialog;
using ManagedShell.Common.Enums;
using PlanBDesktop.Services;
using ManagedShell.AppBar;

namespace PlanBDesktop
{
    /// <summary>
    /// Interaction logic for SettingsUI.xaml
    /// </summary>
    public partial class SettingsUI : Window
    {
        private readonly IAppGrabber _appGrabber;
        private readonly IApplicationUpdateService _applicationUpdateService;
        private readonly IPlanBApplication _planBApplication;
        private readonly ICommandService _commandService;
        private readonly ShellManager _shellManager;
        private readonly IThemeService _themeService;
        private readonly SettingsUIService _uiService;
        private readonly Settings _settings;
        private readonly DesktopConfigurationService _configurationService;
        private readonly ApplicationAliasEditor _aliasEditor;
        private readonly SettingsControlOwnership _configurationControls = new();
        private sealed record DesktopFontOption(string Family, string Label);

        private bool _refreshingDesktopFontControls;
        private DesktopFontPreference _pendingDesktopFont;
        private bool _configurationRefreshPending;
        private bool _refreshingConfigurationControls;
        private readonly HashSet<string> _configurationRefreshProperties = new(StringComparer.Ordinal);

        internal SettingsUI(IPlanBApplication planBApplication,
            SettingsUIService uiService,
            ShellManagerService shellManagerService,
            IApplicationUpdateService applicationUpdateService,
            IAppGrabber appGrabber,
            IThemeService themeService,
            ICommandService commandService,
            Settings settings, DesktopConfigurationService configurationService = null, ApplicationAliasEditor aliasEditor = null)
        {
            InitializeComponent();

            _appGrabber = appGrabber;
            _applicationUpdateService = applicationUpdateService;
            _planBApplication = planBApplication;
            _commandService = commandService;
            _shellManager = shellManagerService.ShellManager;
            _themeService = themeService;
            _uiService = uiService;
            _settings = settings;
            _configurationService = configurationService;
            _aliasEditor = aliasEditor;
            ApplicationsAliases.Bind(aliasEditor);
            TabApplications.Visibility = aliasEditor == null ? Visibility.Collapsed : Visibility.Visible;
            configurationStatus.DataContext = configurationService;
            configurationStatus.Visibility = configurationService == null ? Visibility.Collapsed : Visibility.Visible;

            DataContext = _settings;

            loadThemes();
            LoadDesktopFonts();
            loadLanguages();
            loadRadioGroups();
            loadCategories();
            loadHotKeys();
            loadLoggingLevels();
            loadNotificationSettings();
            loadVersionDependentSettings();

            checkUpdateConfig();
            checkRunAtLogOn();
            checkIfCanHibernate();

            _settings.PropertyChanged += Settings_PropertyChanged;
            if (_settings.Configuration != null)
            {
                _settings.Configuration.OwnershipChanged += Configuration_OwnershipChanged;
                _settings.Configuration.PreferenceEditCompleted += Configuration_PreferenceEditCompleted;
                UpdateConfigurationOwnership();
            }
            _commandService = commandService;
        }

        private void Configuration_OwnershipChanged(object sender, EventArgs e) => UpdateConfigurationOwnership();

        private void Configuration_PreferenceEditCompleted(object sender, PreferenceEditEventArgs e)
        {
            if (e.Result.Applied || e.Result.Status == SettingsChangeStatus.Busy) return;
            _configurationRefreshProperties.UnionWith(e.Properties);
            if (_configurationRefreshPending) return;
            _configurationRefreshPending = true;
            // Finish the initiating control's source update first. Refresh only
            // presentation bindings; do not replay Settings/native participants.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _configurationRefreshPending = false;
                var rejectedProperties = new HashSet<string>(_configurationRefreshProperties, StringComparer.Ordinal);
                _configurationRefreshProperties.Clear();
                if (!IsLoaded) return;
                _refreshingConfigurationControls = true;
                try { RefreshBindings(this, new(), rejectedProperties); loadRadioGroups(rejectedProperties); }
                finally { _refreshingConfigurationControls = false; }
            }), DispatcherPriority.DataBind);

            void RefreshBindings(DependencyObject element, HashSet<DependencyObject> visited, HashSet<string> rejectedProperties)
            {
                if (!visited.Add(element)) return;
                var properties = new List<DependencyProperty>();
                var values = element.GetLocalValueEnumerator();
                while (values.MoveNext()) properties.Add(values.Current.Property);
                foreach (var property in properties)
                {
                    var binding = BindingOperations.GetBindingExpression(element, property);
                    var path = binding?.ParentBinding.Path?.Path;
                    if (ReferenceEquals(binding?.DataItem, _settings) && path != null &&
                        rejectedProperties.Any(name => path == name || path.StartsWith(name + "[", StringComparison.Ordinal))) binding.UpdateTarget();
                }
                // Include unselected tab contents as well as template visuals.
                foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
                    RefreshBindings(child, visited, rejectedProperties);
                if (element is Visual)
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                        RefreshBindings(VisualTreeHelper.GetChild(element, i), visited, rejectedProperties);
            }
        }

        private void UpdateConfigurationOwnership()
        {
            var configuration = _settings.Configuration;
            if (configuration == null) return;
            SetOwnership(nameof(Settings.MenuBarEdge), radMenuBarEdgeTop, radMenuBarEdgeBottom);
            SetOwnership(nameof(Settings.EnableMenuBarAutoHide), chkEnableMenuBarAutoHide);
            SetOwnership(nameof(Settings.TaskbarEdge), radTaskbarPosTop, radTaskbarPosBottom);
            SetOwnership(nameof(Settings.TaskbarMode), radTaskbarMode0, radTaskbarMode1, radTaskbarMode2);
            SetOwnership(nameof(Settings.TaskbarIconSize), radTaskbarSize0, radTaskbarSize10, radTaskbarSize1);
            SetOwnership(nameof(Settings.TaskbarGroupingStyle), radTaskbarGrouping0, radTaskbarGrouping1, radTaskbarGrouping2);
            SetOwnership(nameof(Settings.ShowTaskbarLabels), chkHideTaskbarLabels);
            SetOwnership(nameof(Settings.EnableTaskbarThumbnails), chkEnableTaskbarThumbnails);

            void SetOwnership(string property, params Control[] controls)
            {
                foreach (var control in controls)
                {
                    bool owned = configuration.IsOwned(property);
                    var source = configuration.GetProvenance(property);
                    _configurationControls.Update(control, owned, owned ? $"{source.Key} ({source.Line}:{source.Column})" : source.Key);
                }
            }
        }

        private async void ReloadConfiguration_Click(object sender, RoutedEventArgs e)
        {
            if (_configurationService != null) await _configurationService.ReloadAsync();
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(Settings.DesktopFont):
                    ResetDesktopFontPreview();
                    break;
                case "MenuBarEdge":
                case "ProgramsMenuLayout":
                case "TaskbarMode":
                case "TaskbarEdge":
                case "TaskbarIconSize":
                case "TaskbarMiddleClick":
                case "TaskbarGroupingStyle":
                case "TaskbarMultiMonMode":
                case "SysTrayAlwaysExpanded":
                    loadRadioGroups();
                    break;
            }
        }

        private void LoadDesktopFonts()
        {
            var fonts = Fonts.SystemFontFamilies
                .Select(font => font.Source)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                .Select(name => new DesktopFontOption(name, name));
            DesktopFontSelect.ItemsSource = fonts
                .Prepend(new DesktopFontOption("", DisplayString.sSettings_General_DesktopFontSystem))
                .ToArray();
            ResetDesktopFontPreview();
        }

        private void ResetDesktopFontPreview()
        {
            _pendingDesktopFont = _settings.DesktopFont;
            (_themeService as PlanBApplicationThemeService)?.EndMenuBarFontPreview();
            RefreshDesktopFontControls();
        }

        private void RefreshDesktopFontControls()
        {
            _refreshingDesktopFontControls = true;
            try
            {
                var preference = _pendingDesktopFont;
                DesktopFontSelect.SelectedItem = DesktopFontSelect.Items.OfType<DesktopFontOption>()
                    .FirstOrDefault(option => string.Equals(option.Family, preference?.Family, StringComparison.OrdinalIgnoreCase))
                    ?? DesktopFontSelect.Items[0];
                bool customFont = DesktopFontSelect.SelectedIndex > 0;
                DesktopFontBold.IsEnabled = DesktopFontItalic.IsEnabled = customFont;
                DesktopFontBold.IsChecked = customFont && preference.Bold;
                DesktopFontItalic.IsChecked = customFont && preference.Italic;
                ApplyDesktopFont.IsEnabled = DiscardDesktopFont.IsEnabled = preference != _settings.DesktopFont;
            }
            finally
            {
                _refreshingDesktopFontControls = false;
            }
        }

        private void DesktopFontSelectionChanged(object sender, RoutedEventArgs e)
        {
            if (_refreshingDesktopFontControls || DesktopFontSelect.SelectedValue is not string family) return;

            _pendingDesktopFont = family.Length == 0 ? null :
                new DesktopFontPreference(family, DesktopFontBold.IsChecked == true, DesktopFontItalic.IsChecked == true);
            var theme = _themeService as PlanBApplicationThemeService;
            if (_pendingDesktopFont == _settings.DesktopFont)
                theme?.EndMenuBarFontPreview();
            else
                theme?.PreviewMenuBarFont(_pendingDesktopFont);
            RefreshDesktopFontControls();
        }

        private void ApplyDesktopFont_Click(object sender, RoutedEventArgs e) =>
            _settings.DesktopFont = _pendingDesktopFont;

        private void DiscardDesktopFont_Click(object sender, RoutedEventArgs e) => ResetDesktopFontPreview();

        private void loadRadioGroups(ISet<string> properties = null)
        {
            if (properties == null || properties.Contains(nameof(Settings.MenuBarEdge)))
            switch (_settings.MenuBarEdge)
            {
                case AppBarEdge.Top:
                    radMenuBarEdgeTop.IsChecked = true;
                    radMenuBarEdgeBottom.IsChecked = false;
                    break;
                case AppBarEdge.Bottom:
                    radMenuBarEdgeTop.IsChecked = false;
                    radMenuBarEdgeBottom.IsChecked = true;
                    break;
                default:
                    break;
            }

            if (properties == null || properties.Contains(nameof(Settings.ProgramsMenuLayout)))
            switch (_settings.ProgramsMenuLayout)
            {
                case 0:
                    radProgramsMenuLayout0.IsChecked = true;
                    radProgramsMenuLayout1.IsChecked = false;
                    break;
                case 1:
                    radProgramsMenuLayout0.IsChecked = false;
                    radProgramsMenuLayout1.IsChecked = true;
                    break;
                default:
                    break;
            }

            if (properties == null || properties.Contains(nameof(Settings.TaskbarMode)))
            switch (_settings.TaskbarMode)
            {
                case 0:
                    radTaskbarMode0.IsChecked = true;
                    radTaskbarMode1.IsChecked = false;
                    radTaskbarMode2.IsChecked = false;
                    break;
                case 1:
                    radTaskbarMode0.IsChecked = false;
                    radTaskbarMode1.IsChecked = true;
                    radTaskbarMode2.IsChecked = false;
                    break;
                case 2:
                    radTaskbarMode0.IsChecked = false;
                    radTaskbarMode1.IsChecked = false;
                    radTaskbarMode2.IsChecked = true;
                    break;
                default:
                    break;
            }

            if (properties == null || properties.Contains(nameof(Settings.TaskbarEdge)))
            switch (_settings.TaskbarEdge)
            {
                case AppBarEdge.Bottom:
                    radTaskbarPosBottom.IsChecked = true;
                    radTaskbarPosTop.IsChecked = false;
                    break;
                case AppBarEdge.Top:
                    radTaskbarPosBottom.IsChecked = false;
                    radTaskbarPosTop.IsChecked = true;
                    break;
                default:
                    break;
            }

            if (properties == null || properties.Contains(nameof(Settings.TaskbarIconSize)))
            switch (_settings.TaskbarIconSize)
            {
                case IconSize.Large:
                    radTaskbarSize0.IsChecked = true;
                    radTaskbarSize10.IsChecked = false;
                    radTaskbarSize1.IsChecked = false;
                    break;
                case IconSize.Small:
                    radTaskbarSize0.IsChecked = false;
                    radTaskbarSize10.IsChecked = false;
                    radTaskbarSize1.IsChecked = true;
                    break;
                case IconSize.Medium:
                    radTaskbarSize0.IsChecked = false;
                    radTaskbarSize10.IsChecked = true;
                    radTaskbarSize1.IsChecked = false;
                    break;
                default:
                    break;
            }

            if (properties == null || properties.Contains(nameof(Settings.TaskbarMiddleClick)))
            switch (_settings.TaskbarMiddleClick)
            {
                case 0:
                    radTaskbarMiddleClick0.IsChecked = true;
                    radTaskbarMiddleClick1.IsChecked = false;
                    break;
                case 1:
                    radTaskbarMiddleClick0.IsChecked = false;
                    radTaskbarMiddleClick1.IsChecked = true;
                    break;
                default:
                    break;
            }

            if (properties == null || properties.Contains(nameof(Settings.TaskbarGroupingStyle)))
            switch (_settings.TaskbarGroupingStyle)
            {
                case 0:
                    radTaskbarGrouping0.IsChecked = true;
                    radTaskbarGrouping1.IsChecked = false;
                    radTaskbarGrouping2.IsChecked = false;
                    break;
                case 1:
                    radTaskbarGrouping0.IsChecked = false;
                    radTaskbarGrouping1.IsChecked = true;
                    radTaskbarGrouping2.IsChecked = false;
                    break;
                case 2:
                    radTaskbarGrouping0.IsChecked = false;
                    radTaskbarGrouping1.IsChecked = false;
                    radTaskbarGrouping2.IsChecked = true;
                    break;
                default:
                    break;
            }

            if (properties == null || properties.Contains(nameof(Settings.TaskbarMultiMonMode)))
            switch (_settings.TaskbarMultiMonMode)
            {
                case 0:
                    radTaskbarMultiMonMode0.IsChecked = true;
                    radTaskbarMultiMonMode1.IsChecked = false;
                    radTaskbarMultiMonMode2.IsChecked = false;
                    break;
                case 1:
                    radTaskbarMultiMonMode0.IsChecked = false;
                    radTaskbarMultiMonMode1.IsChecked = true;
                    radTaskbarMultiMonMode2.IsChecked = false;
                    break;
                case 2:
                    radTaskbarMultiMonMode0.IsChecked = false;
                    radTaskbarMultiMonMode1.IsChecked = false;
                    radTaskbarMultiMonMode2.IsChecked = true;
                    break;
                default:
                    break;
            }

            if (properties == null || properties.Contains(nameof(Settings.SysTrayAlwaysExpanded)))
            switch (_settings.SysTrayAlwaysExpanded)
            {
                case false:
                    radTrayMode0.IsChecked = true;
                    radTrayMode1.IsChecked = false;
                    break;
                case true:
                    radTrayMode0.IsChecked = false;
                    radTrayMode1.IsChecked = true;
                    break;
            }
        }

        private void loadThemes()
        {
            foreach (var theme in _themeService.GetThemes())
            {
                cboThemeSelect.Items.Add(theme);
            }
        }

        private void loadLanguages()
        {
            cboLangSelect.DisplayMemberPath = "Key";
            cboLangSelect.SelectedValuePath = "Value";
            foreach (KeyValuePair<string, string> lang in Common.Localization.DisplayString.Languages)
            {
                cboLangSelect.Items.Add(lang);
            }
        }

        private void loadCategories()
        {
            foreach (Category cat in _appGrabber.CategoryList)
            {
                if (cat.ShowInMenu)
                {
                    string cboCat = cat.DisplayName;
                    cboDefaultProgramsCategory.Items.Add(cboCat);
                }
            }
        }

        private void loadHotKeys()
        {
            string[] modifiers = { "Win", "Shift", "Alt", "Ctrl" };
            string[] keys = { "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "N", "O", "P", "Q", "R", "S", "T", "U", "V", "W", "X", "Y", "Z" };

            cboPlanBMenuHotKeyMod2.Items.Add("None");

            foreach (string modifier in modifiers)
            {
                cboPlanBMenuHotKeyMod1.Items.Add(modifier);
                cboPlanBMenuHotKeyMod2.Items.Add(modifier);
            }

            foreach (string key in keys)
            {
                cboPlanBMenuHotKeyKey.Items.Add(key);
            }
        }

        private void loadLoggingLevels()
        {
            foreach (string sev in Enum.GetNames(typeof(LogSeverity)))
            {
                cboLogSeverity.Items.Add(sev);
            }
        }

        private void loadNotificationSettings()
        {
            if (_settings.EnableSysTray)
            {
                PinnedIcons.ItemsSource = _shellManager.NotificationArea.PinnedIcons;
                UnpinnedIcons.ItemsSource = _shellManager.NotificationArea.UnpinnedIcons;
            }
            else
            {
                pnlTraySettings.Visibility = Visibility.Collapsed;
            }
        }

        private void loadVersionDependentSettings()
        {
            if (!EnvironmentHelper.IsWindows10OrBetter)
            {
                chkEnableMenuBarBlur.Visibility = Visibility.Collapsed;
                chkEnableMenuExtraActionCenter.Visibility = Visibility.Collapsed;
                chkEnableMenuExtraVolume.Visibility = Visibility.Collapsed;
            }
        }

        #region Notification area icon drag and drop

        private Point? startPoint = null;
        private bool inDrag = false;

        // receive drop functions
        private void UnpinnedIcons_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(NotifyIcon)))
            {
                NotifyIcon dropData = e.Data.GetData(typeof(NotifyIcon)) as NotifyIcon;

                if (dropData.IsPinned) e.Effects = DragDropEffects.Move;
                else e.Effects = DragDropEffects.None;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }

            e.Handled = true;
        }

        private void PinnedIcons_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(NotifyIcon)))
            {
                e.Effects = DragDropEffects.Move;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }

            e.Handled = true;
        }

        private void UnpinnedIcons_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(NotifyIcon)))
            {
                NotifyIcon dropData = e.Data.GetData(typeof(NotifyIcon)) as NotifyIcon;

                if (dropData.IsPinned)
                {
                    dropData.Unpin();
                    _settings.PinnedNotifyIcons = _shellManager.NotificationArea.PinnedNotifyIcons;
                }
            }

            e.Handled = true;
        }

        private void PinnedIcons_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(NotifyIcon)))
            {
                NotifyIcon dropData = e.Data.GetData(typeof(NotifyIcon)) as NotifyIcon;

                dropData.Pin();
                _settings.PinnedNotifyIcons = _shellManager.NotificationArea.PinnedNotifyIcons;
            }

            e.Handled = true;
        }

        private void icon_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(NotifyIcon)))
            {
                Border border = sender as Border;
                NotifyIcon existingNotifyIcon = border.DataContext as NotifyIcon;
                NotifyIcon dropData = e.Data.GetData(typeof(NotifyIcon)) as NotifyIcon;

                // allow move if we are dragging into pinned items, out of pinned items, or we are rearranging inside pinned items
                if (dropData.IsPinned || existingNotifyIcon.IsPinned) e.Effects = DragDropEffects.Move;
                else e.Effects = DragDropEffects.None;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }

            e.Handled = true;
        }

        private void icon_Drop(object sender, DragEventArgs e)
        {
            Border border = sender as Border;
            NotifyIcon existingNotifyIcon = border.DataContext as NotifyIcon;

            if (e.Data.GetDataPresent(typeof(NotifyIcon)))
            {
                NotifyIcon dropData = e.Data.GetData(typeof(NotifyIcon)) as NotifyIcon;

                if (existingNotifyIcon.IsPinned)
                {
                    // pinned area; allow sorting
                    dropData.Pin(existingNotifyIcon.PinOrder);
                }
                else
                {
                    // non-pinned icons area
                    dropData.Unpin();
                }

                _settings.PinnedNotifyIcons = _shellManager.NotificationArea.PinnedNotifyIcons;
            }

            e.Handled = true;
        }

        // send drag functions
        private void icon_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Store the mouse position
            startPoint = e.GetPosition(this);
        }

        private void icon_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!inDrag && startPoint != null)
            {
                inDrag = true;

                Point mousePos = e.GetPosition(this);
                Vector diff = (Point)startPoint - mousePos;

                if (mousePos.Y <= ActualHeight && ((Point)startPoint).Y <= ActualHeight && e.LeftButton == MouseButtonState.Pressed && (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance))
                {
                    Border border = sender as Border;
                    NotifyIcon notifyIcon = border.DataContext as NotifyIcon;

                    try
                    {
                        DragDrop.DoDragDrop(border, notifyIcon, DragDropEffects.Move);
                    }
                    catch { }

                    // reset the stored mouse position
                    startPoint = null;
                }
                else if (e.LeftButton != MouseButtonState.Pressed)
                {
                    // reset the stored mouse position
                    startPoint = null;
                }

                inDrag = false;
            }

            e.Handled = true;
        }

        #endregion

        #region Startup checks
        private void checkUpdateConfig()
        {
            chkEnableAutoUpdates.IsEnabled = _applicationUpdateService.IsAvailable;
            btnCheckUpdates.IsEnabled = _applicationUpdateService.IsAvailable;
            txtUpdatesUnavailable.Visibility = _applicationUpdateService.IsAvailable ? Visibility.Collapsed : Visibility.Visible;
            if (_applicationUpdateService.IsAvailable)
            {
                chkEnableAutoUpdates.IsChecked = _applicationUpdateService.AutomaticUpdatesEnabled;
            }
            else
            {
                chkEnableAutoUpdates.IsChecked = false;
            }
        }

        private void checkRunAtLogOn()
        {
            try
            {
                chkRunAtLogOn.IsChecked = StartupRegistration.IsEnabled(Registry.CurrentUser, ExePath.GetExecutablePath());
            }
            catch (Exception e)
            {
                ShellLogger.Error($"SettingsWindow: Unable to load autorun setting from registry: {e.Message}");
            }
        }

        private void checkIfCanHibernate()
        {
            if (!PowerHelper.CanHibernate())
            {
                chkShowHibernate.Visibility = Visibility.Collapsed;
            }
        }
        #endregion

        private void CheckUpdates_Click(object sender, RoutedEventArgs e)
        {
            if (_applicationUpdateService.IsAvailable)
                _applicationUpdateService.CheckForUpdates();
        }

        private void EnableAutoUpdates_Click(object sender, RoutedEventArgs e)
        {
            if (!_applicationUpdateService.IsAvailable)
            {
                chkEnableAutoUpdates.IsChecked = false;
                return;
            }
            if (chkEnableAutoUpdates.IsChecked != null)
            {
                _applicationUpdateService.AutomaticUpdatesEnabled = (bool)chkEnableAutoUpdates.IsChecked;
            }
            else
            {
                _applicationUpdateService.AutomaticUpdatesEnabled = false;
            }
        }

        private void ShowRestartButton()
        {
            btnRestart.Visibility = Visibility.Visible;
        }

        private void CheckBox_Click(object sender, RoutedEventArgs e)
        {
            ShowRestartButton();
        }

        private void DropDown_Changed(object sender, EventArgs e)
        {
            ShowRestartButton();
        }

        private void RestartPlanB(object sender, RoutedEventArgs e)
        {
            saveChanges();

            _planBApplication.RestartPlanB();
        }

        /// <summary>
        /// Handles the Closing event of the window to save the settings.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">Arguments for the event.</param>
        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            (_themeService as PlanBApplicationThemeService)?.EndMenuBarFontPreview();
            _aliasEditor?.Dispose();
            if (_settings.Configuration != null)
            {
                _settings.Configuration.OwnershipChanged -= Configuration_OwnershipChanged;
                _settings.Configuration.PreferenceEditCompleted -= Configuration_PreferenceEditCompleted;
            }
            _settings.PropertyChanged -= Settings_PropertyChanged;
            saveChanges();
            _uiService.SettingsUi = null;
        }

        private void saveChanges()
        {
            // placeholder in case we need to do extra work in the future
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            WindowInteropHelper helper = new WindowInteropHelper(this);
            NativeMethods.SetForegroundWindow(helper.Handle);

        }

        private void radMenuBarEdgeTop_Click(object sender, RoutedEventArgs e)
        {
            _settings.MenuBarEdge = AppBarEdge.Top;
        }

        private void radMenuBarEdgeBottom_Click(object sender, RoutedEventArgs e)
        {
            _settings.MenuBarEdge = AppBarEdge.Bottom;
        }

        private void radProgramsMenuLayout0_Click(object sender, RoutedEventArgs e)
        {
            _settings.ProgramsMenuLayout = 0;
        }

        private void radProgramsMenuLayout1_Click(object sender, RoutedEventArgs e)
        {
            _settings.ProgramsMenuLayout = 1;
        }

        private void radTaskbarMode0_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarMode = 0;
        }

        private void radTaskbarMode1_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarMode = 1;
        }

        private void radTaskbarMode2_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarMode = 2;
        }

        private void radTaskbarPosBottom_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarEdge = AppBarEdge.Bottom;
        }

        private void radTaskbarPosTop_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarEdge = AppBarEdge.Top;
        }

        private void radTaskbarSize0_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarIconSize = IconSize.Large;
        }

        private void radTaskbarSize1_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarIconSize = IconSize.Small;
        }

        private void radTaskbarSize10_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarIconSize = IconSize.Medium;
        }

        private void radTaskbarMiddleClick0_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarMiddleClick = 0;
        }

        private void radTaskbarMiddleClick1_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarMiddleClick = 1;
        }

        private void radTaskbarGrouping0_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarGroupingStyle = 0;
        }

        private void radTaskbarGrouping1_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarGroupingStyle = 1;
        }

        private void radTaskbarGrouping2_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarGroupingStyle = 2;
        }

        private void radTaskbarMultiMonMode0_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarMultiMonMode = 0;
        }

        private void radTaskbarMultiMonMode1_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarMultiMonMode = 1;
        }

        private void radTaskbarMultiMonMode2_Click(object sender, RoutedEventArgs e)
        {
            _settings.TaskbarMultiMonMode = 2;
        }

        private void radTrayMode0_Click(object sender, RoutedEventArgs e)
        {
            _settings.SysTrayAlwaysExpanded = false;
        }

        private void radTrayMode1_Click(object sender, RoutedEventArgs e)
        {
            _settings.SysTrayAlwaysExpanded = true;
        }

        private void cboPlanBMenuHotKey_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_refreshingConfigurationControls) return;
            if (cboPlanBMenuHotKeyMod1.SelectedValue == null || cboPlanBMenuHotKeyMod2.SelectedValue == null || cboPlanBMenuHotKeyKey.SelectedValue == null)
            {
                return;
            }
            string[] hotkey = { cboPlanBMenuHotKeyMod1.SelectedValue.ToString(), cboPlanBMenuHotKeyMod2.SelectedValue.ToString(), cboPlanBMenuHotKeyKey.SelectedValue.ToString() };

            if (_settings.PlanBMenuHotKey[0] == hotkey[0] && _settings.PlanBMenuHotKey[1] == hotkey[1] && _settings.PlanBMenuHotKey[2] == hotkey[2])
            {
                return;
            }
            _settings.PlanBMenuHotKey = hotkey;
        }

        private void btnOpenLogsFolder_OnClick(object sender, RoutedEventArgs e)
        {
            _commandService.InvokeCommand("OpenLocationInWindow", ("Path", PlanBApplication.LogsFolder));
        }

        private void OpenDesktopSearchLog_Click(object sender, RoutedEventArgs e)
        {
            string path = DesktopSearchLog.FilePath;
            if (!File.Exists(path))
            {
                PlanBMessage.Show(DisplayString.sDesktopSearch_NoLog, DisplayString.sSearch_Title,
                    MessageBoxButton.OK, PlanBMessageImage.Information);
            }
            else if (!ShellHelper.StartProcess(path))
            {
                PlanBMessage.Show(DisplayString.sError_FileNotFoundInfo, DisplayString.sSearch_Title,
                    MessageBoxButton.OK, PlanBMessageImage.Error);
            }
        }

        private void chkRunAtLogOn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var chkBox = (CheckBox)sender;
                StartupRegistration.Update(Registry.CurrentUser, ExePath.GetExecutablePath(), chkBox.IsChecked == true);
            }
            catch (Exception exception)
            {
                ShellLogger.Error($"SettingsWindow: Unable to update registry autorun setting: {exception.Message}");
                checkRunAtLogOn();
            }
        }

    }
}
