// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PlanBDesktop.Common;
using PlanBDesktop.Tests.Fixtures;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class AppearanceRenderingTests
    {
        [Theory]
        [InlineData(1d)]
        [InlineData(1.25d)]
        public Task LargeMenuHeadersRenderWithoutClipping(double textScale) => MenuSourcesTests.OnSta(() =>
        {
            var prior = AppearanceConfigurationState.Current;
            try
            {
                var (root, item) = Surface();
                using var runtime = new AppearanceRuntime(root.Resources, Dispatcher.CurrentDispatcher, () => { }, () => textScale, () => false, false);
                AppearanceConfigurationState.Stage(new(FontSize: 18)); runtime.Refresh(); Layout(root);
                var text = Descendants<TextBlock>(item).First(value => value.Text == "Programs");
                var result = RenderedAppearanceProbe.Text(text, root);
                Assert.True(result.Fits, result.ToString());
                Assert.True(result.InkPixels > 0);
                Assert.Equal(root.Resources["AppearanceMenuHeaderHeight"], item.Height);
                double dpi = VisualTreeHelper.GetDpi(item).DpiScaleY;
                // Header layout rounds to device pixels. Compare the available
                // bar pixel rows rather than adding a logical DIP after rounding.
                Assert.True(Math.Round((double)root.Resources["AppearanceMenuHeight"] * dpi) > Math.Round(item.ActualHeight * dpi));
            }
            finally { AppearanceConfigurationState.Stage(prior); }
            return Task.CompletedTask;
        });

        [Fact]
        public Task MenuHeadersShareTheSystemFontAndUpdateTogether() => MenuSourcesTests.OnSta(() =>
        {
            var (root, programs) = Surface();
            var documentsText = new TextBlock { Text = "Documents" };
            var documents = new MenuItem { Header = documentsText };
            ((Menu)root.Child).Items.Add(documents);
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var menu = (Menu)root.Child;
            root.Child = row;
            row.Children.Add(menu);
            var stacks = new PlanBDesktop.MenuBar.StacksContainer
            {
                DataContext = new
                {
                    RemovableDrives = new[] { new { DisplayName = "Drive" } },
                    StackLocations = new[] { new { DisplayName = "Documents" }, new { DisplayName = "Downloads" } }
                }
            };
            var stackHost = new Grid();
            stackHost.Children.Add(stacks);
            row.Children.Add(stackHost);
            Layout(root);
            var programsText = Descendants<TextBlock>(programs).First(text => text.Text == "Programs");
            var stackNames = Descendants<TextBlock>(stacks).Where(text => text.Text is "Drive" or "Documents" or "Downloads").ToArray();
            Assert.Equal(3, stackNames.Length);
            CheckFonts(SystemFonts.MessageFontFamily, SystemFonts.MessageFontWeight, SystemFonts.MessageFontStyle);

            var selectedFont = new FontFamily("Courier New");
            root.Resources["MenuBarFontFamily"] = selectedFont;
            root.Resources["MenuBarFontWeight"] = FontWeights.Bold;
            root.Resources["MenuBarFontStyle"] = FontStyles.Italic;
            Layout(root);
            CheckFonts(selectedFont, FontWeights.Bold, FontStyles.Italic);

            root.Resources.Remove("MenuBarFontFamily");
            root.Resources.Remove("MenuBarFontWeight");
            root.Resources.Remove("MenuBarFontStyle");
            Layout(root);
            CheckFonts(SystemFonts.MessageFontFamily, SystemFonts.MessageFontWeight, SystemFonts.MessageFontStyle);
            return Task.CompletedTask;

            void CheckFonts(FontFamily family, FontWeight weight, FontStyle style)
            {
                foreach (var name in stackNames)
                    Assert.Equal(programsText.TranslatePoint(new Point(), root).Y, name.TranslatePoint(new Point(), root).Y, 1);
                foreach (var header in stackNames.Concat(new[] { programsText, documentsText }))
                {
                    Assert.Equal(family.Source, header.FontFamily.Source);
                    Assert.Equal(weight, header.FontWeight);
                    Assert.Equal(style, header.FontStyle);
                }
            }
        });

        [Fact]
        public Task MenuAndDockColorsResolveIndependentlyAndRestoreTheTheme() => MenuSourcesTests.OnSta(() =>
        {
            var (root, item) = Surface();
            var themeBackground = (Brush)root.FindResource("MenuBarBackground");
            var themeDockBackground = (Brush)root.FindResource("TaskbarBottomBackground");
            var themeText = (Brush)root.FindResource("MenuHeaderForeground");
            BarColorPreference menu = null;
            BarColorPreference dock = null;
            bool highContrast = false;
            using var runtime = new AppearanceRuntime(root.Resources, Dispatcher.CurrentDispatcher, () => { },
                () => 1, () => highContrast, false, () => (menu, dock));
            runtime.Refresh();
            Assert.Same(themeBackground, root.FindResource("MenuBarBackground"));
            Assert.Same(themeDockBackground, root.FindResource("TaskbarBottomBackground"));

            menu = new(BarBackgroundStyle.Both, Text: 0x224466, Start: 0x000000, End: 0xFFFFFF,
                Left: 0xFF0000, Middle: 0x00FF00, Right: 0x0000FF);
            dock = new(BarBackgroundStyle.Solid, Text: 0xFFFF00, Start: 0x000077);
            runtime.Refresh();
            Layout(root);
            Assert.Equal(Color.FromRgb(0x22, 0x44, 0x66), Assert.IsType<SolidColorBrush>(item.Foreground).Color);
            Assert.Equal(Color.FromRgb(0x00, 0x00, 0x77), Assert.IsType<SolidColorBrush>(root.FindResource("TaskbarBottomBackground")).Color);
            Assert.Equal(Colors.Yellow, Assert.IsType<SolidColorBrush>(root.FindResource("TaskbarItemForeground")).Color);

            var combined = Assert.IsType<DrawingBrush>(root.FindResource("MenuBarBackground"));
            var layers = Assert.IsType<DrawingGroup>(combined.Drawing).Children;
            var vertical = Assert.IsType<LinearGradientBrush>(Assert.IsType<GeometryDrawing>(layers[0]).Brush);
            var horizontal = Assert.IsType<LinearGradientBrush>(Assert.IsType<GeometryDrawing>(layers[1]).Brush);
            Assert.Equal(new Point(0, 1), vertical.EndPoint);
            Assert.Equal(Colors.Black, vertical.GradientStops[0].Color);
            Assert.Equal(Colors.White, vertical.GradientStops[1].Color);
            Assert.Equal(new Point(1, 0), horizontal.EndPoint);
            Assert.Equal(0.5, horizontal.GradientStops[1].Offset);
            Assert.Equal(Color.FromArgb(128, 0, 255, 0), horizontal.GradientStops[1].Color);

            highContrast = true;
            runtime.Refresh();
            Assert.Same(SystemColors.WindowBrush, root.FindResource("MenuBarBackground"));
            Assert.Same(SystemColors.WindowTextBrush, root.FindResource("TaskbarItemForeground"));

            highContrast = false;
            menu = null;
            dock = null;
            runtime.Refresh();
            Assert.Same(themeBackground, root.FindResource("MenuBarBackground"));
            Assert.Same(themeDockBackground, root.FindResource("TaskbarBottomBackground"));
            Assert.Same(themeText, item.Foreground);
            return Task.CompletedTask;
        });

        [Fact]
        public Task RenderedTextProbeDetectsTheLegacyFixedHeightClip() => MenuSourcesTests.OnSta(() =>
        {
            var prior = AppearanceConfigurationState.Current;
            try
            {
                var (root, item) = Surface();
                using var runtime = new AppearanceRuntime(root.Resources, Dispatcher.CurrentDispatcher, () => { }, () => 1.25, () => false, false);
                AppearanceConfigurationState.Stage(new(FontSize: 18)); runtime.Refresh();
                item.Height = 22; Layout(root);
                var text = Descendants<TextBlock>(item).First(value => value.Text == "Programs");
                Assert.False(RenderedAppearanceProbe.Text(text, root).Fits);
                item.ClearValue(FrameworkElement.HeightProperty); Layout(root);
                Assert.True(RenderedAppearanceProbe.Text(text, root).Fits);
            }
            finally { AppearanceConfigurationState.Stage(prior); }
            return Task.CompletedTask;
        });

        [Fact]
        public Task RenderedTextProbeAllowsOverhangUntilAnActualClipCutsItsInk() => MenuSourcesTests.OnSta(() =>
        {
            var canvas = new Canvas();
            var root = new Border { Width = 500, Height = 100, Child = canvas };
            var text = new TextBlock { Text = "f", FontFamily = new FontFamily("Arial"), FontStyle = FontStyles.Italic,
                FontSize = 48, Foreground = Brushes.Black };
            // The parent offset exceeds the narrow text slot: pixel probing
            // must render locally, while clipping still uses viewport coordinates.
            Canvas.SetLeft(text, 20); Canvas.SetTop(text, 10); canvas.Children.Add(text); Layout(root);
            var result = RenderedAppearanceProbe.Text(text, root);
            Assert.True(result.InkBounds.Value.Right > result.Bounds.Right + 0.5, result.ToString());
            Assert.True(result.Fits, result.ToString());
            var clip = new RectangleGeometry(new Rect(0, 0, text.ActualWidth, text.ActualHeight));
            text.Clip = clip; Layout(root);
            Assert.False(RenderedAppearanceProbe.Text(text, root).Fits);
            text.Clip = null;
            canvas.Clip = new RectangleGeometry(new Rect(0, 0, result.Bounds.Right, 100)); Layout(root);
            Assert.False(RenderedAppearanceProbe.Text(text, root).Fits);
            canvas.Clip = null;
            root.Clip = new RectangleGeometry(new Rect(0, 0, result.Bounds.Right, 100)); Layout(root);
            Assert.False(RenderedAppearanceProbe.Text(text, root).Fits);
            root.Clip = null; Layout(root);
            Assert.True(RenderedAppearanceProbe.Text(text, root).Fits);
            return Task.CompletedTask;
        });
        [Fact]
        public Task TaskListIconUsesTheSourceAspectRatioInsideItsDeclaredSlot() => MenuSourcesTests.OnSta(() =>
        {
            var resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") };
            var source = (ImageSource)resources["TaskListMenuIcon"];
            var image = new Image { Source = source, Width = 14, Height = 12 };
            var canvas = new Canvas(); var root = new Border { Width = 500, Height = 100, Child = canvas };
            Canvas.SetLeft(image, 120); Canvas.SetTop(image, 30); canvas.Children.Add(image); Layout(root);
            var expected = RenderedAppearanceProbe.UniformImageFit(image);
            Assert.NotNull(expected);
            Assert.Equal(source.Width, source.Height);
            Assert.Equal(12, expected.Value.Width); Assert.Equal(12, expected.Value.Height);
            var dpi = VisualTreeHelper.GetDpi(image);
            Assert.True(Math.Abs(image.ActualWidth - expected.Value.Width) * dpi.DpiScaleX <= 1);
            Assert.True(Math.Abs(image.ActualHeight - expected.Value.Height) * dpi.DpiScaleY <= 1);
            Assert.True(RenderedAppearanceProbe.InkPixels(image) > 0);
            Assert.Equal(new Size(image.ActualWidth, image.ActualHeight), RenderedAppearanceProbe.VisibleBounds(image, root).Size);
            image.Stretch = Stretch.Fill;
            Assert.Null(RenderedAppearanceProbe.UniformImageFit(image));
            return Task.CompletedTask;
        });
        private static (Border Root, MenuItem Item) Surface()
        {
            var root = new Border { Width = 500, Height = 100 };
            root.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
            var menu = new Menu { VerticalAlignment = VerticalAlignment.Top };
            menu.SetResourceReference(FrameworkElement.StyleProperty, "PlanBMenuBarMainContainerStyle");
            var item = new MenuItem { Header = "Programs" }; item.Items.Add(new MenuItem { Header = "Owned synthetic entry" });
            menu.Items.Add(item); root.Child = menu;
            return (root, item);
        }
        private static void Layout(FrameworkElement root) { root.Measure(new Size(500, 100)); root.Arrange(new Rect(0, 0, 500, 100)); root.UpdateLayout(); }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        { if (root is T value) yield return value; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child; }
    }
}
