// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;
using PlanBDesktop.MenuBarExtensions;
using ManagedShell.WindowsTray;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class AppLabelSurfaceTests
    {
        private static bool Unsafe(string text) => Regex.IsMatch(text,
            @"(?:ToolTip|AutomationProperties\.(?:Name|HelpText))\s*=\s*""\{Binding\s+(?:Path=)?(?:Title|Path|Identifier)(?:\}|[ ,])") ||
            text.Contains("balloon.NotifyIcon.Title", StringComparison.Ordinal);
        [Fact]
        public void GuardRejectsDeliberatelyUnsafeStatusPathAndHelpBindings()
        {
            foreach (string value in new[] { "ToolTip=\"{Binding Path=Title}\"", "AutomationProperties.Name=\"{Binding Identifier}\"", "AutomationProperties.HelpText=\"{Binding Path=Path}\"", "balloon.NotifyIcon.Title" }) Assert.True(Unsafe(value));
            Assert.False(Unsafe("ToolTip=\"{Binding Path=(tray:TrayApplicationName.Name), RelativeSource={RelativeSource Self}}\""));
        }
        [Theory]
        [InlineData("PlanB Desktop/PlanBDesktop.MenuBarExtensions/SystemTrayIcon.xaml")]
        [InlineData("PlanB Desktop/PlanB Desktop/SettingsUI.xaml")]
        [InlineData("PlanB Desktop/PlanBDesktop.MenuBarExtensions/NotificationBalloonTitleConverter.cs")]
        public void ProductionTraySettingsAndEmptyNotificationHaveNoRawFallback(string path) => Assert.False(Unsafe(Read(path)));
        [Theory]
        [InlineData("PlanB.xaml")] [InlineData("White.xaml")] [InlineData("Flat.xaml")]
        [InlineData("Flat Accent.xaml")] [InlineData("Fade.xaml")] [InlineData("MiniMeow.xaml")]
        public void BuiltInAlternateTemplatesHaveNoRawApplicationNameBindings(string theme)
        {
            string text = Read("PlanB Desktop/PlanB Desktop/Themes/" + theme);
            Assert.False(Unsafe(text));
            Assert.DoesNotContain("{Binding Path=Title}", text);
        }
        [Fact]
        public void LauncherPackagedDisplayUsesVerifiedL2EntryPoint()
        {
            string text = Read("PlanB Desktop/PlanBDesktop.AppGrabber/ApplicationInfo.cs");
            int start = text.IndexOf("internal static async Task<AppNameInput> ReadDisplayMetadata", StringComparison.Ordinal);
            int end = text.IndexOf("internal void NotifyDisplayChanged", start, StringComparison.Ordinal);
            string body = text.Substring(start, end - start);
            Assert.DoesNotContain("StoreAppHelper", body); Assert.Contains("ReadPackageAsync", body);
        }
        [Fact]
        public void EmptyNotificationIsNeutralAndActualNotificationContentRemainsContent()
        {
            var converter = new NotificationBalloonTitleConverter();
            var balloon = new NotificationBalloon();
            Assert.Equal("Application", converter.Convert(balloon, typeof(string), null, CultureInfo.InvariantCulture));
            typeof(NotificationBalloon).GetProperty("Title").SetValue(balloon, "Actual notification\ntitle");
            Assert.Equal("Actual notification title", converter.Convert(balloon, typeof(string), null, CultureInfo.InvariantCulture));
            typeof(NotificationBalloon).GetProperty("Info").SetValue(balloon, "Actual notification\rbody");
            Assert.Equal("Actual notification body", converter.Convert(balloon, typeof(string), null, CultureInfo.InvariantCulture));
            Assert.Equal("", converter.Convert(null, typeof(string), null, CultureInfo.InvariantCulture));
            Assert.Same(System.Windows.Data.Binding.DoNothing, converter.ConvertBack(null, typeof(object), null, CultureInfo.InvariantCulture));
        }
        private static string Read(string relative)
        {
            for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir != null; dir = dir.Parent)
            {
                string path = Path.Combine(dir.FullName, relative);
                if (File.Exists(path)) return File.ReadAllText(path);
            }
            throw new FileNotFoundException("Repository source required by app-label regression guard.");
        }
    }
}
