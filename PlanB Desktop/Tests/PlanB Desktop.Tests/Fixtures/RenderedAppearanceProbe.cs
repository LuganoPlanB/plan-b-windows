// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlanBDesktop.Tests.Fixtures
{
    // Test tooling shared by offscreen template regressions and the native host.
    // Report geometry/counts only; never export the observed control's text.
    internal static class RenderedAppearanceProbe
    {
        internal sealed record Result(bool Fits, double NaturalWidth, double NaturalHeight, Rect Bounds, Rect? InkBounds, Rect? Visible, int InkPixels);
        internal static Size? UniformImageFit(Image image)
        {
            if (image?.Source == null || image.Stretch != Stretch.Uniform || image.StretchDirection != StretchDirection.Both ||
                !double.IsFinite(image.Width) || !double.IsFinite(image.Height) || image.Width <= 0 || image.Height <= 0 ||
                !double.IsFinite(image.Source.Width) || !double.IsFinite(image.Source.Height) || image.Source.Width <= 0 || image.Source.Height <= 0)
                return null;
            double scale = Math.Min(image.Width / image.Source.Width, image.Height / image.Source.Height);
            double width = image.Source.Width * scale, height = image.Source.Height * scale;
            return double.IsFinite(width) && double.IsFinite(height) ? new Size(width, height) : null;
        }
        internal static Rect VisibleBounds(FrameworkElement element, FrameworkElement viewport)
        {
            var bounds = element.TransformToAncestor(viewport).TransformBounds(new Rect(element.RenderSize));
            return Rect.Intersect(bounds, ClippingBounds(element, viewport));
        }
        // A layout slot is not a clip: glyphs may overhang its edge. Only
        // the viewport and actual visual/layout clips constrain the drawing.
        internal static Rect ClippingBounds(FrameworkElement element, FrameworkElement viewport)
        {
            var visible = new Rect(viewport.RenderSize);
            Rect InViewport(Visual visual, Rect bounds) => visual == viewport ? bounds : visual.TransformToAncestor(viewport).TransformBounds(bounds);
            for (DependencyObject node = element; node is Visual visual; node = VisualTreeHelper.GetParent(node))
            {
                if (node is UIElement ui && (ui.Visibility != Visibility.Visible || ui.Opacity <= 0)) return Rect.Empty;
                Geometry clip = VisualTreeHelper.GetClip(visual);
                if (clip != null) visible.Intersect(InViewport(visual, clip.Bounds));
                if (node is FrameworkElement arranged && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(arranged) is { } layoutClip)
                    visible.Intersect(InViewport(visual, layoutClip.Bounds));
                if (node is FrameworkElement frame && frame.ClipToBounds)
                    visible.Intersect(InViewport(frame, new Rect(frame.RenderSize)));
                if (node == viewport) break;
            }
            return visible;
        }
        internal static Result Text(TextBlock text, FrameworkElement viewport)
        {
            var natural = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize,
                FontStyle = text.FontStyle, FontWeight = text.FontWeight, FontStretch = text.FontStretch,
                FlowDirection = text.FlowDirection, TextWrapping = TextWrapping.NoWrap };
            TextOptions.SetTextFormattingMode(natural, TextOptions.GetTextFormattingMode(text));
            natural.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var glyphs = new FormattedText(text.Text, CultureInfo.GetCultureInfo(text.Language.IetfLanguageTag), text.FlowDirection,
                new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, Brushes.Black,
                VisualTreeHelper.GetDpi(text).PixelsPerDip).BuildGeometry(new Point()).Bounds;
            int ink = InkPixels(text); // Materialize the actual drawing first.
            var bounds = text.TransformToAncestor(viewport).TransformBounds(new Rect(text.RenderSize));
            var content = VisualTreeHelper.GetContentBounds(text);
            var inkBounds = content.IsEmpty ? Rect.Empty : text.TransformToAncestor(viewport).TransformBounds(content);
            var visible = ClippingBounds(text, viewport);
            bool fits = !visible.IsEmpty &&
                !inkBounds.IsEmpty && inkBounds.Left >= visible.Left - 0.5 && inkBounds.Top >= visible.Top - 0.5 &&
                inkBounds.Right <= visible.Right + 0.5 && inkBounds.Bottom <= visible.Bottom + 0.5 &&
                !glyphs.IsEmpty && content.Width >= glyphs.Width - 0.5 && content.Height >= glyphs.Height - 0.5 &&
                visible.Width >= glyphs.Width - 0.5 && visible.Height >= glyphs.Height - 0.5 && ink > 0;
            return new(fits, natural.DesiredSize.Width, natural.DesiredSize.Height, bounds, inkBounds.IsEmpty ? null : inkBounds, visible.IsEmpty ? null : visible, ink);
        }
        internal static int InkPixels(FrameworkElement element)
        {
            var dpi = VisualTreeHelper.GetDpi(element);
            var source = new Rect(element.RenderSize);
            var content = VisualTreeHelper.GetContentBounds(element);
            if (!content.IsEmpty) source.Union(content);
            int width = (int)Math.Ceiling(source.Width * dpi.DpiScaleX), height = (int)Math.Ceiling(source.Height * dpi.DpiScaleY);
            if (width <= 0 || height <= 0 || width > 2048 || height > 512) return 0;
            var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            // Leaf drawing content is already in local coordinates. Use its
            // cached drawing directly for offscreen probes, without a parent offset.
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                var leaf = VisualTreeHelper.GetChildrenCount(element) == 0 ? VisualTreeHelper.GetDrawing(element) : null;
                if (leaf != null)
                {
                    context.PushTransform(new TranslateTransform(-source.Left, -source.Top));
                    if (VisualTreeHelper.GetClip(element) is { } clip) context.PushClip(clip);
                    if (System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(element) is { } layoutClip) context.PushClip(layoutClip);
                    context.PushOpacity(element.Opacity);
                    context.DrawDrawing(leaf);
                }
                else context.DrawRectangle(new VisualBrush(element) { AutoLayoutContent = false, ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = source, Stretch = Stretch.Fill }, null, new Rect(source.Size));
            }
            bitmap.Render(drawing);
            var bytes = new byte[width * height * 4]; bitmap.CopyPixels(bytes, width * 4, 0);
            int count = 0; for (int i = 3; i < bytes.Length; i += 4) if (bytes[i] != 0) count++;
            return count;
        }
    }
}
