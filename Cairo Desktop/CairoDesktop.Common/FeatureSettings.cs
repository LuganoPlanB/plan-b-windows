// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;

namespace CairoDesktop.Common
{
    public enum TaskbarDisplayMode { Reserved = 0, Unreserved = 1, AutoHide = 2 }
    public enum TaskGroupingMode { Programs = 0, Application = 1, CollapsedApplication = 2 }
    public enum TaskMonitorMode { All = 0, PerMonitor = 1, AllOnPrimary = 2 }
    public enum MiddleClickMode { Launch = 0, Close = 1 }
    public enum ProgramsLayoutMode { Right = 0, Left = 1 }
    public enum DesktopLabelMode { Below = 0, Beside = 1 }
    public enum DesktopBackgroundMode { Windows, Image, Video, Bing, Color }

    public readonly record struct SavedBackgroundMode(string Raw)
    {
        // Match the exact persisted identifiers used by the desktop adapter.
        public DesktopBackgroundMode? Known => Raw switch
        {
            "windowsDefaultBackground" => DesktopBackgroundMode.Windows,
            "cairoImageWallpaper" => DesktopBackgroundMode.Image,
            "cairoVideoWallpaper" => DesktopBackgroundMode.Video,
            "bingWallpaper" => DesktopBackgroundMode.Bing,
            "colorWallpaper" => DesktopBackgroundMode.Color,
            _ => null
        };
        public DesktopBackgroundMode Effective => Known ?? DesktopBackgroundMode.Windows;
    }

    // Unknown numbers are retained, never silently normalized or written back.
    // Consumers keep their existing fallback when Known is null (not necessarily
    // the default mode: unknown middle-click modes launch even with Shift).
    public readonly record struct SavedMode<T>(int Raw) where T : struct, Enum
    {
        public T? Known => Enum.IsDefined(typeof(T), Raw) ? (T)Enum.ToObject(typeof(T), Raw) : null;
    }

    public sealed record BarSettings(bool MenuEnabled, bool TaskbarEnabled, bool MenuAutoHide,
        AppBarEdge MenuEdge, AppBarEdge TaskbarEdge, SavedMode<TaskbarDisplayMode> TaskbarMode,
        bool MenuMultiMonitor, bool TaskbarMultiMonitor, bool FullWidth, int AutoHideDelayMs)
    {
        public static BarSettings Capture(Settings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            return new(settings.EnableMenuBar, settings.EnableTaskbar, settings.EnableMenuBarAutoHide,
                settings.MenuBarEdge, settings.TaskbarEdge, new(settings.TaskbarMode),
                settings.EnableMenuBarMultiMon, settings.EnableTaskbarMultiMon,
                settings.FullWidthTaskBar, settings.AutoHideShowDelayMs);
        }
    }

    public sealed record TaskSettings(SavedMode<TaskGroupingMode> Grouping, SavedMode<TaskMonitorMode> Monitors,
        bool Labels, bool Badges, int ButtonWidth, int ButtonHeight, IconSize IconSize,
        string DefaultCategory, SavedMode<ProgramsLayoutMode> ProgramsLayout);

    public sealed record InputSettings(SavedMode<MiddleClickMode> MiddleClick, bool WinKey,
        bool OverlayHotKeyEnabled, IReadOnlyList<string> OverlayHotKey,
        bool MenuHotKeyEnabled, IReadOnlyList<string> MenuHotKey);

    public sealed record AppearanceSettings(string Theme, string Language, IconSize DesktopIconSize,
        SavedMode<DesktopLabelMode> DesktopLabel, SavedBackgroundMode BackgroundType,
        SavedMode<CairoWallpaperStyle> ImageStyle, SavedMode<CairoWallpaperStyle> BingStyle,
        bool MenuShadow, bool MenuBlur);

    public sealed record PrivacySettings(bool TaskPreviews);

    // Compatibility projection only: no file access, subscriptions or reverse
    // mapping. Capture on the Settings owning thread, then pass immutable values
    // to feature consumers. Catalog entries and runtime/native objects stay out.
    public sealed record FeatureSettings(BarSettings Bars, TaskSettings Tasks, InputSettings Input,
        AppearanceSettings Appearance, PrivacySettings Privacy)
    {
        public static FeatureSettings Capture(Settings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            return new(BarSettings.Capture(settings),
                new(new(settings.TaskbarGroupingStyle), new(settings.TaskbarMultiMonMode),
                    settings.ShowTaskbarLabels, settings.ShowTaskbarBadges, settings.TaskbarButtonWidth,
                    settings.TaskbarButtonHeight, settings.TaskbarIconSize, settings.DefaultProgramsCategory,
                    new(settings.ProgramsMenuLayout)),
                new(new(settings.TaskbarMiddleClick), settings.EnableWinKey,
                    settings.EnableDesktopOverlayHotKey, Copy(settings.DesktopOverlayHotKey),
                    settings.EnableCairoMenuHotKey, Copy(settings.CairoMenuHotKey)),
                new(settings.Theme, settings.Language, settings.DesktopIconSize,
                    new(settings.DesktopLabelPosition), new(settings.DesktopBackgroundType),
                    new(settings.CairoBackgroundImageStyle), new(settings.BingWallpaperStyle),
                    settings.EnableMenuBarShadow, settings.EnableMenuBarBlur),
                new(settings.EnableTaskbarThumbnails));
        }

        private static IReadOnlyList<string> Copy(string[] values) =>
            values == null ? null : Array.AsReadOnly((string[])values.Clone());
    }
}
