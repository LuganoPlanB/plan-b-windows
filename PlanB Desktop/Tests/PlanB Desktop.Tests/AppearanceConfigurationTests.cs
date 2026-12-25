// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class AppearanceConfigurationTests
    {
        private static TomlReadResult Parse(string text, string name = "desktop.toml") => DesktopTomlReader.Parse(name, Encoding.UTF8.GetBytes("schema=1\n" + text));
        private static DesktopConfigurationCandidate Compile(string text, string palette = null)
        {
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            var files = new Dictionary<string, TomlReadResult> { ["desktop.toml"] = Parse(text) };
            if (palette != null) files.Add("themes/test.toml", Parse(palette, "themes/test.toml"));
            return DesktopConfigurationCompiler.Compile(files, owner);
        }

        [Fact]
        public void DefaultsLeaveCompiledResourcesAndClockPreferencesUntouched()
        {
            var value = Compile("");
            Assert.True(value.Success);
            Assert.Equal(AppearanceDocument.Default, value.Appearance);
            Assert.Empty(value.Appearance.CreateResources(false));
        }

        [Fact]
        public void EveryApprovedTokenProducesTypedResourcesAndLegacyAliases()
        {
            var candidate = Compile("[appearance]\nbackground='#123456'\nforeground='#abcdef'\naccent='#0000ff'\nfont='Segoe UI'\nfont_size=18\nopacity=0.8\nspacing=6\n[clock]\nformat='HH:mm'\ndate='ddd dd MMM WW'");
            Assert.True(candidate.Success, candidate.Diagnostic?.ToString());
            var resources = candidate.Appearance.CreateResources(false);
            Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), ((SolidColorBrush)resources["MenuBarBackground"]).Color);
            Assert.Same(resources["MenuBarBackground"], resources["TaskbarBottomBackground"]);
            Assert.Same(resources["MenuItemForeground"], resources["MenuHeaderForeground"]);
            Assert.True(((SolidColorBrush)resources["TaskbarItemActiveBackground"]).IsFrozen);
            Assert.Equal("Segoe UI", ((FontFamily)resources["GlobalFontFamily"]).Source);
            Assert.Equal(18d, resources["MediumFontSize"]);
            Assert.Equal(15d, resources["SmallFontSize"]);
            Assert.Equal(21d, resources["LargeFontSize"]);
            Assert.Equal(0.8d, resources["AppearanceOpacity"]);
            Assert.Equal(new Thickness(6, 0, 6, 0), resources["AppearanceSpacing"]);
            Assert.Equal("HH:mm", candidate.Appearance.ClockFormat);
            Assert.Equal("ddd dd MMM WW", candidate.Appearance.ClockDate);
        }

        [Theory]
        [InlineData("background='red'", "appearance.background")]
        [InlineData("foreground='#fff'", "appearance.foreground")]
        [InlineData("accent='#GG0000'", "appearance.accent")]
        [InlineData("opacity=nan", "appearance.opacity")]
        [InlineData("opacity=inf", "appearance.opacity")]
        [InlineData("opacity=0.39", "appearance.opacity")]
        [InlineData("opacity=1.01", "appearance.opacity")]
        [InlineData("spacing=-1", "appearance.spacing")]
        [InlineData("spacing=25", "appearance.spacing")]
        [InlineData("font_size=7", "appearance.font_size")]
        [InlineData("font_size=9223372036854775807", "appearance.font_size")]
        [InlineData("font='Missing Synthetic Font 9821'", "appearance.font")]
        [InlineData("font='https://invalid/font'", "appearance.font")]
        [InlineData("font='<FontFamily/>'", "appearance.font")]
        [InlineData("font=''", "appearance.font")]
        public void InvalidFinalTokenRejectsWholeCandidateWithoutPartialResources(string token, string key)
        {
            var candidate = Compile("taskbar.labels=false\n[appearance]\nbackground='#123456'\n" + token.Replace("background=", "foreground="));
            Assert.False(candidate.Success);
            Assert.Null(candidate.Appearance);
            Assert.Null(candidate.Overrides);
            Assert.Equal(key == "appearance.background" ? "appearance.foreground" : key, candidate.Diagnostic.Key);
            Assert.Equal(5, candidate.Diagnostic.Line);
        }

        [Theory]
        [InlineData("'", false)]
        [InlineData("%", false)]
        [InlineData("Q", false)]
        [InlineData("", false)]
        [InlineData("HH:mm", true)]
        [InlineData("ddd dd MMM", true)]
        [InlineData("WW", true)]
        [InlineData("W", true)]
        [InlineData("dddd, dd MMMM yyyy '日本語' WW", true)]
        public void ClockFormatsUseBoundedLocalizedDotNetAndIsoWeekSemantics(string format, bool valid) =>
            Assert.Equal(valid, AppearanceConfiguration.ValidFormat(format));

        [Fact]
        public void ClockFormatsRejectLongOrControlTextAndLocateBothKeys()
        {
            Assert.False(AppearanceConfiguration.ValidFormat(new string('M', 129)));
            Assert.False(AppearanceConfiguration.ValidFormat("HH\nmm"));
            Assert.False(AppearanceConfiguration.ValidFormat(null));
            Assert.Equal("clock.date", Compile("[clock]\nformat='HH:mm'\ndate=4").Diagnostic.Key);
            Assert.Equal("clock.format", Compile("[clock]\nformat='Q'").Diagnostic.Key);
            Assert.Equal("01", AppearanceConfiguration.Format(new DateTime(2026, 1, 1), "WW", CultureInfo.InvariantCulture));
            Assert.Equal("1", AppearanceConfiguration.Format(new DateTime(2026, 1, 1), "W", CultureInfo.InvariantCulture));
            Assert.Equal("52", AppearanceConfiguration.Format(new DateTime(2027, 1, 1).AddDays(-7), "W", CultureInfo.InvariantCulture));
        }

        [Theory]
        [InlineData("../escape")]
        [InlineData("file.xaml")]
        [InlineData("https://invalid")]
        [InlineData("a/b")]
        [InlineData("C:\\private")]
        [InlineData("")]
        [InlineData("CON")]
        [InlineData("aux")]
        [InlineData("COM1")]
        [InlineData("LPT9")]
        public void PaletteNamesCannotEscapeOrExecute(string name)
        {
            var candidate = Compile("[appearance]\npalette='" + name + "'");
            Assert.Equal("appearance.palette", candidate.Diagnostic.Key);
            Assert.Equal("invalid-palette-name", candidate.Diagnostic.Code);
        }

        [Fact]
        public void SelectedPaletteSupportsAllTomlFormsAndDesktopPrecedence()
        {
            foreach (string text in new[] { "appearance.palette='test'", "appearance={palette='test'}", "[appearance]\npalette='test'" })
                Assert.Equal("test", AppearanceConfiguration.SelectedPalette(Parse(text).Document));
            Assert.Null(AppearanceConfiguration.SelectedPalette(null));
            Assert.Equal("palette-missing", Compile("appearance.palette='test'").Diagnostic.Code);
            var candidate = Compile("appearance={palette='test',background='#ffffff'}", "[appearance]\nbackground='#000000'\nspacing=3");
            Assert.True(candidate.Success);
            Assert.Equal(0xffffffffu, candidate.Appearance.Background);
            Assert.Equal(3d, candidate.Appearance.Spacing);
        }

        [Theory]
        [InlineData("appearance={background='#000000',font_size=20}")]
        [InlineData("appearance.background='#000000'")]
        [InlineData("[appearance]\nbackground='#000000'")]
        public void PaletteFormsShareOneGrammar(string palette) => Assert.True(Compile("appearance.palette='test'", palette).Success);

        [Theory]
        [InlineData("[clock]\nformat='HH:mm'")]
        [InlineData("[appearance]\npalette='other'")]
        [InlineData("appearance.font_size=99")]
        [InlineData("[appearance]\nbackground='red'")]
        [InlineData("[[appearance]]\nfont_size=12")]
        [InlineData("syntax = '")]
        [InlineData("'appearance.background'='#ffffff'")]
        public void InvalidPaletteCannotHideBehindValidDesktopOverride(string palette)
        {
            var candidate = Compile("appearance={palette='test',background='#ffffff',font_size=14}", palette);
            Assert.False(candidate.Success);
            Assert.Equal("themes/test.toml", candidate.Diagnostic.File);
            Assert.Null(candidate.Appearance);
        }

        [Fact]
        public void HighContrastOverridesEveryCustomColorAndOpacityWithSystemResources()
        {
            var value = Compile("appearance={background='#ff0000',foreground='#0000ff',accent='#00ff00',opacity=0.4,font_size=22}").Appearance;
            var resources = value.CreateResources(true);
            Assert.Same(SystemColors.WindowBrush, resources["MenuBarBackground"]);
            Assert.Same(SystemColors.WindowTextBrush, resources["MenuItemForeground"]);
            Assert.Same(SystemColors.WindowBrush, resources["TaskbarItemActiveBackground"]);
            Assert.Equal(1d, resources["AppearanceOpacity"]);
            Assert.Equal(22d, resources["MediumFontSize"]); // DIP metrics retain OS text scaling.
            Assert.Same(SystemColors.WindowBrush, AppearanceDocument.Default.CreateResources(true)["TaskbarTopBackground"]);
        }

        [Fact]
        public void BadLastValueCannotPartiallyReplaceKnownGoodResources()
        {
            var known = Compile("appearance={background='#123456',font_size=14}").Appearance.CreateResources(false);
            var original = known["MenuBarBackground"];
            var rejected = Compile("appearance={background='#ffffff',font_size=99}");
            Assert.False(rejected.Success);
            Assert.Null(rejected.Appearance);
            Assert.Equal("appearance.font_size", rejected.Diagnostic.Key);
            Assert.Same(original, known["MenuBarBackground"]);
            Assert.Equal(14d, known["MediumFontSize"]);
        }
    }
}
