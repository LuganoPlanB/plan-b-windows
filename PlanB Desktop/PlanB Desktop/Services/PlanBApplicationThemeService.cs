// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.Interop;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Extensions.Logging;
using System.Management;
using PlanBDesktop.SupportingClasses;

namespace PlanBDesktop.Services
{
    public sealed class PlanBApplicationThemeService : IThemeService, IDisposable
    {
        private const string THEME_DEFAULT_FILE = "PlanB";
        private const string THEME_DEFAULT = "Default";
        private const string THEME_FOLDER = "Themes";
        private const string THEME_EXT = "xaml";

        private static readonly string[] THEME_LOCATIONS = {
            AppDomain.CurrentDomain.BaseDirectory,
            PlanBApplication.PlanBApplicationDataFolder
        };
        private readonly ILogger<PlanBApplicationThemeService> _logger;
        private readonly Settings _settings;
        private RegistryEventWatcher _watcher;
        private AppearanceRuntime _appearance;
        private (bool Active, DesktopFontPreference Font) _menuBarFontPreview;

        public PlanBApplicationThemeService(ILogger<PlanBApplicationThemeService> logger, Settings settings)
        {
            _logger = logger;
            _settings = settings;
            MigrateSettings();
            _settings.PropertyChanged += Settings_PropertyChanged;
        }

        private void MigrateSettings()
        {
            if (_settings.Theme.EndsWith(".xaml"))
            {
                _settings.Theme = _settings.Theme.Replace(".xaml", "");
            }
        }

        public void SetThemeFromSettings()
        {
            SetTheme(THEME_DEFAULT);

            if (LifecycleRecovery.Current?.IsRecovery != true && _settings.Theme != THEME_DEFAULT)
            {
                SetTheme(_settings.Theme);
            }

            SetDarkMode();
            RefreshAppearance();
            RefreshDesktopFont();
        }

        public void SetTheme(string theme)
        {
            if (LifecycleRecovery.Current?.IsRecovery == true && theme != THEME_DEFAULT) return;
            string themeFilePath = "";

            if (theme == THEME_DEFAULT)
            {
                themeFilePath = Path.ChangeExtension(Path.Combine(THEME_FOLDER, THEME_DEFAULT_FILE), THEME_EXT);
            }
            else
            {
                foreach (var location in THEME_LOCATIONS)
                {
                    themeFilePath = Path.ChangeExtension(Path.Combine(location, THEME_FOLDER, theme), THEME_EXT);

                    if (File.Exists(themeFilePath))
                    {
                        break;
                    }
                }

                if (string.IsNullOrEmpty(themeFilePath))
                {
                    return;
                }
            }

            ResourceDictionary[] previous = null;
            try
            {
                ResourceDictionary dictionary;
                if (theme == THEME_DEFAULT)
                    dictionary = new ResourceDictionary { Source = new Uri(themeFilePath, UriKind.RelativeOrAbsolute) };
                else
                {
                    // Own the stream even when the XAML parser fails. ResourceDictionary.Source
                    // can retain its URI stream after malformed custom XAML throws.
                    using var stream = File.OpenRead(themeFilePath);
                    dictionary = (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream,
                        new System.Windows.Markup.ParserContext { BaseUri = new Uri(Path.GetFullPath(themeFilePath)) });
                }
                previous = PlanBApplication.Current.Resources.MergedDictionaries.ToArray();
                if (theme == THEME_DEFAULT) PlanBApplication.Current.Resources.MergedDictionaries.Clear();
                PlanBApplication.Current.Resources.MergedDictionaries.Add(dictionary);
                CheckForDynamicColor();
                RefreshAppearance();
            }
            catch (Exception e)
            {
                if (previous != null)
                {
                    PlanBApplication.Current.Resources.MergedDictionaries.Clear();
                    foreach (var retained in previous) PlanBApplication.Current.Resources.MergedDictionaries.Add(retained);
                }
                LifecycleRecovery.Current?.RequireRecovery("theme load failed: " + theme);
                ShellLogger.Error($"ThemeService: Unable to load theme {theme}: {e.Message}");
            }
        }

        /// <summary>
        /// Looks up the merged dictionaries for the <b>FollowThemeColors</b> boolean value.<br/>
        /// If found, the event watcher is defined and starts looking for changes to the AccentColor<br/>
        /// in the Windows Registry.
        /// </summary>
        private void CheckForDynamicColor()
        {
            bool doesThemeFollowColors = PlanBApplication.Current.Resources.MergedDictionaries.Where(d =>
                    d.Contains("FollowThemeColors") && (Boolean)d["FollowThemeColors"]).LongCount() > 0L;

            if (doesThemeFollowColors)
            {
                if (_watcher == null) _watcher = new RegistryEventWatcher(RegistryChangedEvent);
                _watcher.StartWatcher();
            }
            else
            {
                if(_watcher != null ) _watcher.Dispose();
            }
        }

        /// <summary>
        /// Raised by the RegistryEventWatcher.<br/>
        /// Reloads the theme to update the color
        /// </summary>
        /// <param name="sender">The object responsible for raising the event</param>
        /// <param name="e">Additional arguments passed by the event</param>
        private void RegistryChangedEvent(object sender, EventArrivedEventArgs e)
        {
            if (_isDisposed || PlanBApplication.Current?.IsShuttingDown == true) return;
            PlanBApplication.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_isDisposed && PlanBApplication.Current?.IsShuttingDown != true) SetThemeFromSettings();
            }));
        }

        private void RefreshAppearance()
        {
            var application = System.Windows.Application.Current;
            if (application == null) return;
            _appearance ??= new AppearanceRuntime(application.Resources, application.Dispatcher, () =>
            {
                foreach (Window window in application.Windows)
                {
                    if (window is PlanBDesktop.Infrastructure.ObjectModel.PlanBAppBarWindow bar) bar.ApplyAppearanceMetrics();
                    window.InvalidateMeasure();
                }
            }, barColors: () => (_settings.MenuBarColors, _settings.DockColors));
            _appearance.Refresh();
        }

        public List<string> GetThemes()
        {
            List<string> themes = new List<string>
            {
                THEME_DEFAULT
            };

            foreach (var location in THEME_LOCATIONS)
            {
                string themePath = Path.Combine(location, THEME_FOLDER);
                if (ShellHelper.Exists(themePath))
                {
                    foreach (string subStr in Directory.GetFiles(themePath).Where(s => Path.GetExtension(s).Contains(THEME_EXT)))
                    {
                        string theme = Path.GetFileNameWithoutExtension(subStr);
                        if (!themes.Contains(theme))
                        {
                            themes.Add(theme);
                        }
                    }
                }
            }

            return themes;
        }

        private void SetDarkMode()
        {
            // Enable dark mode support if specified by theme

            if (!EnvironmentHelper.IsWindows10DarkModeSupported)
            {
                return;
            }

            // Unfortunately, the dark mode API does not allow setting this more than once,
            // so once we go dark, there's no going back. As such, there's no reason to
            // specify light mode here for now (as that's the default).
            bool? darkMode = PlanBApplication.Current.FindResource("EnableDarkMode") as bool?;
            if (darkMode == true)
            {
                WindowHelper.SetDarkModePreference(NativeMethods.PreferredAppMode.ForceDark);
            }
        }

        internal void PreviewMenuBarFont(DesktopFontPreference font)
        {
            _menuBarFontPreview = (true, font);
            SetFontResources("MenuBarFont", font);
        }

        internal void EndMenuBarFontPreview()
        {
            if (!_menuBarFontPreview.Active) return;
            _menuBarFontPreview = default;
            SetFontResources("MenuBarFont", _settings.DesktopFont);
        }

        private void RefreshDesktopFont()
        {
            SetFontResources("DesktopFont", _settings.DesktopFont);
            SetFontResources("MenuBarFont", _menuBarFontPreview.Active ? _menuBarFontPreview.Font : _settings.DesktopFont);
        }

        private static void SetFontResources(string prefix, DesktopFontPreference preference)
        {
            var resources = PlanBApplication.Current.Resources;
            var family = string.IsNullOrWhiteSpace(preference?.Family) ? null :
                System.Windows.Media.Fonts.SystemFontFamilies.FirstOrDefault(font =>
                    string.Equals(font.Source, preference.Family, StringComparison.OrdinalIgnoreCase));
            if (family == null)
            {
                resources.Remove(prefix + "Family");
                resources.Remove(prefix + "Weight");
                resources.Remove(prefix + "Style");
                return;
            }

            resources[prefix + "Family"] = family;
            resources[prefix + "Weight"] = preference.Bold ? FontWeights.Bold : FontWeights.Normal;
            resources[prefix + "Style"] = preference.Italic ? FontStyles.Italic : FontStyles.Normal;
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e?.PropertyName)
            {
                case nameof(Settings.Theme):
                    SetThemeFromSettings();
                    break;
                case nameof(Settings.MenuBarColors):
                case nameof(Settings.DockColors):
                    RefreshAppearance();
                    break;
                case nameof(Settings.DesktopFont):
                    RefreshDesktopFont();
                    break;
            }
        }

        public void Dispose()
        {
            Dispose(true);
            if(_watcher != null) _watcher.Dispose();
            GC.SuppressFinalize(this);
        }

        // The bulk of the clean-up code is implemented in Dispose(bool)
        private bool _isDisposed;

        private void Dispose(bool disposing)
        {
            if (_isDisposed)
            {
                return;
            }

            if (disposing)
            {
                // free managed resources
                _settings.PropertyChanged -= Settings_PropertyChanged;
                _appearance?.Dispose();
            }

            // free native resources if there are any.

            _isDisposed = true;
        }

        ~PlanBApplicationThemeService()
        {
            // Finalizer calls Dispose(false)
            Dispose(false);
        }
    }
}
