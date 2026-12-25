// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: 2026-2027 Denis Roio, Plan B foundation
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using Forms = System.Windows.Forms;

namespace PlanBDesktop
{
    public partial class BarColorEditor : UserControl
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(BarColorPreference), typeof(BarColorEditor),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                (control, _) => ((BarColorEditor)control).Refresh()));

        private sealed record DialogOwner(IntPtr Handle) : Forms.IWin32Window;
        private sealed record BackgroundOption(BarBackgroundStyle Style, string Label);
        private bool _refreshing;

        public BarColorPreference Value
        {
            get => (BarColorPreference)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public string TextResourceKey { get; set; }
        public string BackgroundResourceKey { get; set; }

        public BarColorEditor()
        {
            InitializeComponent();
            BackgroundMode.DisplayMemberPath = nameof(BackgroundOption.Label);
            BackgroundMode.SelectedValuePath = nameof(BackgroundOption.Style);
            BackgroundMode.ItemsSource = new[]
            {
                new BackgroundOption(BarBackgroundStyle.Theme, DisplayString.sSettings_Appearance_ThemeDefault),
                new BackgroundOption(BarBackgroundStyle.Solid, DisplayString.sSettings_Appearance_Solid),
                new BackgroundOption(BarBackgroundStyle.Vertical, DisplayString.sSettings_Appearance_Vertical),
                new BackgroundOption(BarBackgroundStyle.Horizontal, DisplayString.sSettings_Appearance_Horizontal),
                new BackgroundOption(BarBackgroundStyle.Both, DisplayString.sSettings_Appearance_Both)
            };
            Refresh();
        }

        private void Refresh()
        {
            if (BackgroundMode == null) return;
            _refreshing = true;
            try
            {
                var value = Value ?? new BarColorPreference();
                BackgroundMode.SelectedValue = value.Background;
                if (BackgroundMode.SelectedIndex < 0) BackgroundMode.SelectedIndex = 0;
                var mode = (BarBackgroundStyle)BackgroundMode.SelectedValue;
                bool horizontal = mode is BarBackgroundStyle.Horizontal or BarBackgroundStyle.Both;
                bool vertical = mode is BarBackgroundStyle.Vertical or BarBackgroundStyle.Both;
                StartColor.Visibility = vertical || mode == BarBackgroundStyle.Solid ? Visibility.Visible : Visibility.Collapsed;
                EndColor.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
                HorizontalColors.Visibility = horizontal ? Visibility.Visible : Visibility.Collapsed;
                StartColor.Content = vertical ? DisplayString.sSettings_Appearance_TopColor : DisplayString.sSettings_Appearance_FillColor;
                TextColor.Tag = Swatch(value.Text);
                StartColor.Tag = Swatch(value.Start);
                EndColor.Tag = Swatch(value.End);
                LeftColor.Tag = Swatch(value.Left);
                MiddleColor.Tag = Swatch(value.Middle);
                RightColor.Tag = Swatch(value.Right);
                ResetText.IsEnabled = value.Text.HasValue;
                ResetMiddle.IsEnabled = value.Middle.HasValue;
            }
            finally { _refreshing = false; }
        }

        private static Brush Swatch(uint? color) => color is uint rgb ? BarColorPreference.TextBrush(rgb) : Brushes.Transparent;

        private void BackgroundModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_refreshing && BackgroundMode.SelectedValue is BarBackgroundStyle mode)
                SetCurrentValue(ValueProperty, (Value ?? new BarColorPreference()) with { Background = mode });
        }

        private void ResetTextColor(object sender, RoutedEventArgs e) =>
            SetCurrentValue(ValueProperty, (Value ?? new BarColorPreference()) with { Text = null });

        private void ResetMiddleColor(object sender, RoutedEventArgs e) =>
            SetCurrentValue(ValueProperty, (Value ?? new BarColorPreference()) with { Middle = null });

        private void ChooseColor(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            var value = Value ?? new BarColorPreference();
            uint? current = button.Name switch
            {
                nameof(TextColor) => value.Text,
                nameof(StartColor) => value.Start,
                nameof(EndColor) => value.End,
                nameof(LeftColor) => value.Left,
                nameof(MiddleColor) => value.Middle,
                nameof(RightColor) => value.Right,
                _ => null
            };
            bool text = button == TextColor;
            var brush = TryFindResource(text ? TextResourceKey : BackgroundResourceKey) as Brush;
            Color initial = current is uint rgbValue ? BarColorPreference.FromRgb(rgbValue) :
                BarColorPreference.Sample(brush, button == EndColor || button == RightColor, text ? Colors.White : Colors.Black);

            using var dialog = new Forms.ColorDialog
            {
                FullOpen = true,
                AnyColor = true,
                Color = System.Drawing.Color.FromArgb(initial.R, initial.G, initial.B)
            };
            var owner = new DialogOwner(new WindowInteropHelper(Window.GetWindow(this)).Handle);
            if (dialog.ShowDialog(owner) != Forms.DialogResult.OK) return;

            var color = dialog.Color;
            uint rgb = (uint)((color.R << 16) | (color.G << 8) | color.B);
            SetCurrentValue(ValueProperty, button.Name switch
            {
                nameof(TextColor) => value with { Text = rgb },
                nameof(StartColor) => value with { Start = rgb },
                nameof(EndColor) => value with { End = rgb },
                nameof(LeftColor) => value with { Left = rgb },
                nameof(MiddleColor) => value with { Middle = rgb },
                nameof(RightColor) => value with { Right = rgb },
                _ => value
            });
        }
    }
}
