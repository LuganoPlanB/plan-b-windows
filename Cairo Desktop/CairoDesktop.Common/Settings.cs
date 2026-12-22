using CairoDesktop.Common.Logging;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using ManagedShell.WindowsTray;
using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace CairoDesktop.Common
{
    public class Settings : INotifyPropertyChanged
    {
        private SettingsConfiguration _configuration;
        private bool _configurationWrite;
        private List<SettingsNotification> _configurationNotifications;

        [System.Text.Json.Serialization.JsonIgnore]
        public SettingsConfiguration Configuration => _configuration;

        public static Settings Instance => _startup.Value;
        public static ConfigurationDiagnostic StartupConfigurationDiagnostic => _startup.Diagnostic;

        private static string _settingsPath = ApplicationIdentity.Profile.SettingsFile;
        private static readonly Lazy<SettingsFile<Settings>> _settingsFileOwner = new(() => new SettingsFile<Settings>(_settingsPath, new Settings(),
            value => value != null && SettingsValidation.RequiredFields(value.Theme,
                value.DesktopOverlayHotKey, value.CairoMenuHotKey)));
        private static SettingsFile<Settings> _settingsFile => _settingsFileOwner.Value;
        private static readonly SettingsStartup _startup = new(() => new SettingsConfiguration(
            _settingsFile.Settings, _settingsFile.LoadedProperties, preferences => _settingsFile.Settings = preferences),
            Path.Combine(ApplicationIdentity.Profile.RoamingDirectory, "config"));

        public static bool Flush(TimeSpan timeout) => _settingsFile.Flush(timeout);
        
        public event PropertyChangedEventHandler PropertyChanged;

        // This should not be used directly! Unfortunately it must be public for JsonSerializer.
        public Settings()
        {
            PropertyChanged += Settings_PropertyChanged;
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_configuration != null)
            {
                _configuration.PreferenceChanged(e.PropertyName);
                return;
            }
            if (!ReferenceEquals(this, _startup?.Published))
            {
                return;
            }

            _settingsFile.Settings = this;
        }

        private void OnPropertyChanged([CallerMemberName] string propertyName = "")
        {
            if (_configurationNotifications != null)
            {
                foreach (var handler in PropertyChanged?.GetInvocationList() ?? Array.Empty<Delegate>())
                    _configurationNotifications.Add(new(propertyName, (PropertyChangedEventHandler)handler));
                return;
            }
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        internal IReadOnlyList<SettingsNotification> CaptureConfigurationNotifications(Action change)
        {
            if (_configurationNotifications != null) throw new InvalidOperationException("Nested configuration staging.");
            var notifications = new List<SettingsNotification>();
            _configurationNotifications = notifications;
            try { change(); return notifications; }
            finally { _configurationNotifications = null; }
        }

        protected void Set<T>(ref T field, T value, [CallerMemberName] string propertyName = "")
        {
            if (RouteConfigurationEdit(propertyName, value)) return;
            SetCore(ref field, value, propertyName);
        }

        private void SetCore<T>(ref T field, T value, string propertyName)
        {
            if (field?.Equals(value) != true)
            {
                field = value;
                OnPropertyChanged(propertyName);
            }
        }

        protected void SetEnum<T>(ref T field, T value, [CallerMemberName] string propertyName = "") where T : Enum
        {
            if (!Enum.IsDefined(typeof(T), value)) return;
            // Equal selections also cancel/replace a deferred edit of this key.
            if (RouteConfigurationEdit(propertyName, value)) return;
            if (!field.Equals(value))
            {
                field = value;
                OnPropertyChanged(propertyName);
            }
        }

        private bool RouteConfigurationEdit(string propertyName, object value)
        {
            if (_configurationWrite) { _configurationWrite = false; return false; }
            return _configuration?.RouteEdit(propertyName, value) == true;
        }

        internal void AttachConfiguration(SettingsConfiguration configuration)
        {
            if (_configuration != null && configuration != null)
                throw new InvalidOperationException("Settings already have a configuration owner.");
            _configuration = configuration;
        }

        internal void ApplyConfigurationValue(string propertyName, object value)
        {
            _configurationWrite = true;
            try { typeof(Settings).GetProperty(propertyName).SetValue(this, value); }
            finally { _configurationWrite = false; }
        }

        internal Settings CopyPreferences()
        {
            // Copy stored fields without replaying interdependent setters or
            // serializing an unsavable edit before SettingsFile can reject it.
            var copy = (Settings)MemberwiseClone();
            copy._configuration = null;
            copy._configurationWrite = false;
            copy._configurationNotifications = null;
            copy.PropertyChanged = null;
            copy.PropertyChanged += copy.Settings_PropertyChanged;
            copy._desktopOverlayHotKey = (string[])_desktopOverlayHotKey?.Clone();
            copy._cairoMenuHotKey = (string[])_cairoMenuHotKey?.Clone();
            copy._pinnedNotifyIcons = (string[])_pinnedNotifyIcons?.Clone();
            return copy;
        }

        internal void SetBarPreferences(BarSettings bars)
        {
            _menuBarEdge = bars.MenuEdge;
            _TaskbarEdge = bars.TaskbarEdge;
            _taskbarMode = bars.TaskbarMode.Raw;
            _enableMenuBarAutoHide = bars.MenuAutoHide;
        }

        #region Public properties

        #region General
        private bool _isFirstRun = true;
        public bool IsFirstRun
        {
            get => _isFirstRun;
            set => Set(ref _isFirstRun, value);
        }

        private string _theme = "Default";
        public string Theme
        {
            get => _theme;
            set => Set(ref _theme, value);
        }

        private string _language = "";
        public string Language
        {
            get
            {
                // if we are Null or Empty, use the process's culture
                if (string.IsNullOrEmpty(_language))
                {
                    _language = CultureInfo.CurrentUICulture.Name.Replace('-', '_');
                }

                return _language;
            }
            set
            {
                // if we are Null or Empty, use the process's culture
                if (string.IsNullOrEmpty(value))
                {
                    Set(ref _language, CultureInfo.CurrentUICulture.Name.Replace('-', '_'));
                }
                else if (_language != value)
                {
                    Set(ref _language, value);
                }
            }
        }

        private bool _foldersOpenDesktopOverlay = true;
        public bool FoldersOpenDesktopOverlay
        {
            get => _foldersOpenDesktopOverlay;
            set => Set(ref _foldersOpenDesktopOverlay, value);
        }
        #endregion

        #region Desktop
        private bool _enableDesktop = true;
        public bool EnableDesktop
        {
            get => _enableDesktop;
            set => Set(ref _enableDesktop, value);
        }

        private bool _enableDynamicDesktop = true;
        public bool EnableDynamicDesktop
        {
            get => _enableDynamicDesktop;
            set => Set(ref _enableDynamicDesktop, value);
        }

        private System.Windows.Point _desktopNavigationToolbarLocation = new System.Windows.Point(0.5, 0.8);
        public System.Windows.Point DesktopNavigationToolbarLocation
        {
            get => _desktopNavigationToolbarLocation;
            set => Set(ref _desktopNavigationToolbarLocation, value);
        }

        private string _desktopDirectory;
        public string DesktopDirectory
        {
            get => _desktopDirectory;
            set => Set(ref _desktopDirectory, value);
        }

        private int _desktopLabelPosition;
        public int DesktopLabelPosition
        {
            get => _desktopLabelPosition;
            set => Set(ref _desktopLabelPosition, value);
        }

        private IconSize _desktopIconSize = IconSize.ExtraLarge;
        public IconSize DesktopIconSize
        {
            get => _desktopIconSize;
            set => SetEnum(ref _desktopIconSize, value);
        }

        private bool _enableDesktopOverlayHotKey = true;
        public bool EnableDesktopOverlayHotKey
        {
            get => _enableDesktopOverlayHotKey;
            set => Set(ref _enableDesktopOverlayHotKey, value);
        }

        private string[] _desktopOverlayHotKey = { "Win", "Shift", "D" };
        public string[] DesktopOverlayHotKey
        {
            get => _desktopOverlayHotKey;
            set => Set(ref _desktopOverlayHotKey, value);
        }

        private string _desktopBackgroundType = "windowsDefaultBackground";
        public string DesktopBackgroundType
        {
            get => _desktopBackgroundType;
            set => Set(ref _desktopBackgroundType, value);
        }

        private int _bingWallpaperStyle = 4;
        public int BingWallpaperStyle
        {
            get => _bingWallpaperStyle;
            set => Set(ref _bingWallpaperStyle, value);
        }

        private string _cairoBackgroundImagePath;
        public string CairoBackgroundImagePath
        {
            get => _cairoBackgroundImagePath;
            set => Set(ref _cairoBackgroundImagePath, value);
        }

        private int _cairoBackgroundImageStyle = 4;
        public int CairoBackgroundImageStyle
        {
            get => _cairoBackgroundImageStyle;
            set => Set(ref _cairoBackgroundImageStyle, value);
        }

        private string _cairoBackgroundVideoPath;
        public string CairoBackgroundVideoPath
        {
            get => _cairoBackgroundVideoPath;
            set => Set(ref _cairoBackgroundVideoPath, value);
        }
        #endregion

        #region Taskbar
        private bool _enableTaskbar = true;
        public bool EnableTaskbar
        {
            get => _enableTaskbar;
            set => Set(ref _enableTaskbar, value);
        }

        private int _taskbarMode;
        public int TaskbarMode
        {
            get => _taskbarMode;
            set => ApplyBarChange(BarSetting.TaskbarMode, value);
        }

        private AppBarEdge _TaskbarEdge = AppBarEdge.Bottom;
        public AppBarEdge TaskbarEdge
        {
            get => _TaskbarEdge;
            set => ApplyBarChange(BarSetting.TaskbarEdge, (int)value);
        }

        private IconSize _taskbarIconSize = IconSize.Medium;
        public IconSize TaskbarIconSize
        {
            get => _taskbarIconSize;
            set => SetEnum(ref _taskbarIconSize, value);
        }

        private int _taskbarGroupingStyle;
        public int TaskbarGroupingStyle
        {
            get => _taskbarGroupingStyle;
            set => Set(ref _taskbarGroupingStyle, value);
        }

        private bool _showTaskbarBadges = true;
        public bool ShowTaskbarBadges
        {
            get => _showTaskbarBadges;
            set => Set(ref _showTaskbarBadges, value);
        }

        private bool _showTaskbarLabels = true;
        public bool ShowTaskbarLabels
        {
            get => _showTaskbarLabels;
            set => Set(ref _showTaskbarLabels, value);
        }

        private int _taskbarButtonWidth = 140;
        public int TaskbarButtonWidth
        {
            get => _taskbarButtonWidth;
            set => Set(ref _taskbarButtonWidth, value);
        }

        private int _taskbarButtonHeight = 29;
        public int TaskbarButtonHeight
        {
            get => _taskbarButtonHeight;
            set => Set(ref _taskbarButtonHeight, value);
        }

        private bool _enableTaskbarMultiMon;
        public bool EnableTaskbarMultiMon
        {
            get => _enableTaskbarMultiMon;
            set => Set(ref _enableTaskbarMultiMon, value);
        }

        private bool _fullWidthTaskBar;
        public bool FullWidthTaskBar
        {
            get => _fullWidthTaskBar;
            set => Set(ref _fullWidthTaskBar, value);
        }

        private int _taskbarMiddleClick;
        public int TaskbarMiddleClick
        {
            get => _taskbarMiddleClick;
            set => Set(ref _taskbarMiddleClick, value);
        }

        private bool _enableTaskbarThumbnails = true;
        public bool EnableTaskbarThumbnails
        {
            get => _enableTaskbarThumbnails;
            set => Set(ref _enableTaskbarThumbnails, value);
        }

        private int _taskbarMultiMonMode = 1;
        public int TaskbarMultiMonMode
        {
            get => _taskbarMultiMonMode;
            set => Set(ref _taskbarMultiMonMode, value);
        }
        #endregion

        #region Menu Bar
        private string _defaultProgramsCategory = "All";
        public string DefaultProgramsCategory
        {
            get => _defaultProgramsCategory;
            set => Set(ref _defaultProgramsCategory, value);
        }

        private bool _enableMenuBar = true;
        public bool EnableMenuBar
        {
            get => _enableMenuBar;
            set => Set(ref _enableMenuBar, value);
        }

        private bool _enablePlacesMenu = true;
        public bool EnablePlacesMenu
        {
            get => _enablePlacesMenu;
            set => Set(ref _enablePlacesMenu, value);
        }

        private bool _enableProgramsMenu = true;
        public bool EnableProgramsMenu
        {
            get => _enableProgramsMenu;
            set => Set(ref _enableProgramsMenu, value);
        }

        private bool _enableMenuBarShadow = true;
        public bool EnableMenuBarShadow
        {
            get => _enableMenuBarShadow;
            set => Set(ref _enableMenuBarShadow, value);
        }

        private bool _enableSysTray = true;
        public bool EnableSysTray
        {
            get => _enableSysTray;
            set => Set(ref _enableSysTray, value);
        }

        private bool _sysTrayAlwaysExpanded;
        public bool SysTrayAlwaysExpanded
        {
            get => _sysTrayAlwaysExpanded;
            set => Set(ref _sysTrayAlwaysExpanded, value);
        }

        private bool _enableCairoMenuHotKey = true;
        public bool EnableCairoMenuHotKey
        {
            get => _enableCairoMenuHotKey;
            set => Set(ref _enableCairoMenuHotKey, value);
        }

        private string[] _cairoMenuHotKey = { "Win", "Shift", "Z" };
        public string[] CairoMenuHotKey
        {
            get => _cairoMenuHotKey;
            set => Set(ref _cairoMenuHotKey, value);
        }

        private bool _enableMenuBarBlur = true;
        public bool EnableMenuBarBlur
        {
            get => _enableMenuBarBlur;
            set => Set(ref _enableMenuBarBlur, value);
        }

        private bool _enableMenuBarMultiMon;
        public bool EnableMenuBarMultiMon
        {
            get => _enableMenuBarMultiMon;
            set => Set(ref _enableMenuBarMultiMon, value);
        }

        private bool _showHibernate;
        public bool ShowHibernate
        {
            get => _showHibernate;
            set => Set(ref _showHibernate, value);
        }

        private int _programsMenuLayout;
        public int ProgramsMenuLayout
        {
            get => _programsMenuLayout;
            set => Set(ref _programsMenuLayout, value);
        }

        private string[] _pinnedNotifyIcons = { NotificationArea.HEALTH_GUID, NotificationArea.POWER_GUID, NotificationArea.NETWORK_GUID, NotificationArea.VOLUME_GUID };
        public string[] PinnedNotifyIcons
        {
            get => _pinnedNotifyIcons;
            set => Set(ref _pinnedNotifyIcons, value);
        }

        private bool _enableMenuExtraVolume = true;
        public bool EnableMenuExtraVolume
        {
            get => _enableMenuExtraVolume;
            set => Set(ref _enableMenuExtraVolume, value);
        }

        private bool _enableMenuExtraActionCenter = true;
        public bool EnableMenuExtraActionCenter
        {
            get => _enableMenuExtraActionCenter;
            set => Set(ref _enableMenuExtraActionCenter, value);
        }

        private bool _enableMenuExtraClock = true;
        public bool EnableMenuExtraClock
        {
            get => _enableMenuExtraClock;
            set => Set(ref _enableMenuExtraClock, value);
        }

        private bool _enableMenuExtraSearch = true;
        public bool EnableMenuExtraSearch
        {
            get => _enableMenuExtraSearch;
            set => Set(ref _enableMenuExtraSearch, value);
        }

        private bool _enableMenuBarAutoHide;
        // Write the edge before enabling auto-hide, so a valid Bottom menu and
        // Top taskbar survives reload. Legacy input still follows its own order.
        [System.Text.Json.Serialization.JsonPropertyOrder(1)]
        public bool EnableMenuBarAutoHide
        {
            get => _enableMenuBarAutoHide;
            set => ApplyBarChange(BarSetting.MenuAutoHide, value ? 1 : 0);
        }

        private AppBarEdge _menuBarEdge = AppBarEdge.Top;
        public AppBarEdge MenuBarEdge
        {
            get => _menuBarEdge;
            set => ApplyBarChange(BarSetting.MenuEdge, (int)value);
        }

        private void ApplyBarChange(BarSetting setting, int value)
        {
            string propertyName = setting switch
            {
                BarSetting.MenuAutoHide => nameof(EnableMenuBarAutoHide),
                BarSetting.MenuEdge => nameof(MenuBarEdge),
                BarSetting.TaskbarMode => nameof(TaskbarMode),
                _ => nameof(TaskbarEdge)
            };
            object requested = setting == BarSetting.MenuAutoHide ? (object)(value == 1)
                : setting == BarSetting.TaskbarMode ? value : (AppBarEdge)value;
            if (RouteConfigurationEdit(propertyName, requested)) return;
            foreach (var change in BarSettingsPolicy.Change(BarSettings.Capture(this), setting, value))
            {
                switch (change.Setting)
                {
                    case BarSetting.MenuAutoHide:
                        SetCore(ref _enableMenuBarAutoHide, change.Value == 1, nameof(EnableMenuBarAutoHide));
                        break;
                    case BarSetting.MenuEdge:
                        SetCore(ref _menuBarEdge, (AppBarEdge)change.Value, nameof(MenuBarEdge));
                        break;
                    case BarSetting.TaskbarMode:
                        SetCore(ref _taskbarMode, change.Value, nameof(TaskbarMode));
                        break;
                    case BarSetting.TaskbarEdge:
                        SetCore(ref _TaskbarEdge, (AppBarEdge)change.Value, nameof(TaskbarEdge));
                        break;
                }
            }
        }

        private bool _showStacksRemovableDrives = false;
        public bool ShowStacksRemovableDrives
        {
            get => _showStacksRemovableDrives;
            set => Set(ref _showStacksRemovableDrives, value);
        }

        private bool _enableWinKey = true;
        public bool EnableWinKey
        {
            get => _enableWinKey;
            set => Set(ref _enableWinKey, value);
        }
        #endregion

        #region Advanced
        private string _timeFormat;
        public string TimeFormat
        {
            get
            {
                // if Null or Empty, get CurrentCulture
                if (string.IsNullOrEmpty(_timeFormat))
                {
                    _timeFormat = $"ddd {CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern}";
                }

                return _timeFormat;
            }
            set
            {
                if (string.IsNullOrEmpty(value))
                {
                    Set(ref _timeFormat, $"ddd {CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern}");
                }
                else if (_timeFormat != value)
                {
                    Set(ref _timeFormat, value);
                }
            }
        }

        private string _dateFormat = "D";
        public string DateFormat
        {
            get => _dateFormat;
            set
            {
                if (string.IsNullOrEmpty(value))
                {
                    Set(ref _dateFormat, "D");
                }
                else if (_dateFormat != value)
                {
                    Set(ref _dateFormat, value);
                }
            }
        }

        private string _fileManager = "%WINDIR%\\explorer.exe";
        public string FileManager
        {
            get => _fileManager;
            set => Set(ref _fileManager, value);
        }

        private bool _forceSoftwareRendering;
        public bool ForceSoftwareRendering
        {
            get => _forceSoftwareRendering;
            set => Set(ref _forceSoftwareRendering, value);
        }

        private int _autoHideShowDelayMs = 250;
        public int AutoHideShowDelayMs
        {
            get => _autoHideShowDelayMs;
            set => Set(ref _autoHideShowDelayMs, value);
        }
        
        private LogSeverity _logSeverity = LogSeverity.Info;
        public LogSeverity LogSeverity
        {
            get => _logSeverity;
            set => SetEnum(ref _logSeverity, value);
        }
        #endregion

        #endregion
    }
}
