// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: 2026-2027 Denis Roio, Plan B foundation
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System.Windows;
using System.Windows.Media;

namespace PlanBDesktop.Common
{
    public enum BarBackgroundStyle { Theme, Solid, Vertical, Horizontal, Both }

    public sealed record BarColorPreference(BarBackgroundStyle Background = BarBackgroundStyle.Theme,
        uint? Text = null, uint? Start = null, uint? End = null, uint? Left = null, uint? Middle = null, uint? Right = null)
    {
        internal static Color FromRgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        internal static Color Sample(Brush brush, bool end, Color fallback)
        {
            if (brush is SolidColorBrush solid) return solid.Color;
            if (brush is GradientBrush { GradientStops.Count: > 0 } gradient)
                return (end ? gradient.GradientStops[^1] : gradient.GradientStops[0]).Color;
            return fallback;
        }

        internal static SolidColorBrush TextBrush(uint rgb)
        {
            var brush = new SolidColorBrush(FromRgb(rgb));
            brush.Freeze();
            return brush;
        }

        internal Brush BackgroundBrush(Brush theme)
        {
            Color start = Start is uint first ? FromRgb(first) : Sample(theme, false, Colors.Black);
            Color end = End is uint last ? FromRgb(last) : Sample(theme, true, start);
            Brush brush = Background switch
            {
                BarBackgroundStyle.Solid => new SolidColorBrush(start),
                BarBackgroundStyle.Vertical => VerticalGradient(start, end),
                BarBackgroundStyle.Horizontal => HorizontalGradient(
                    Left is uint left ? FromRgb(left) : Sample(theme, false, Colors.Black),
                    Middle is uint middle ? FromRgb(middle) : null,
                    Right is uint right ? FromRgb(right) : Sample(theme, true, Colors.White)),
                BarBackgroundStyle.Both => LayerGradients(start, end),
                _ => null
            };
            brush?.Freeze();
            return brush;
        }

        private static LinearGradientBrush VerticalGradient(Color start, Color end) =>
            new(start, end, new Point(0, 0), new Point(0, 1));

        private static LinearGradientBrush HorizontalGradient(Color left, Color? middle, Color right)
        {
            var brush = new LinearGradientBrush(left, right, new Point(0, 0), new Point(1, 0));
            if (middle is Color color) brush.GradientStops.Insert(1, new GradientStop(color, 0.5));
            return brush;
        }

        private Brush LayerGradients(Color top, Color bottom)
        {
            Color left = Tint(Left);
            Color right = Tint(Right);
            Color? middle = Middle.HasValue ? Tint(Middle) : null;
            var bounds = new RectangleGeometry(new Rect(0, 0, 1, 1));
            return new DrawingBrush(new DrawingGroup
            {
                Children = new DrawingCollection
                {
                    new GeometryDrawing(VerticalGradient(top, bottom), null, bounds),
                    new GeometryDrawing(HorizontalGradient(left, middle, right), null, bounds)
                }
            });
        }

        private static Color Tint(uint? rgb) =>
            rgb is uint color ? Color.FromArgb(128, (byte)(color >> 16), (byte)(color >> 8), (byte)color)
                : Color.FromArgb(0, 0, 0, 0);
    }
}
