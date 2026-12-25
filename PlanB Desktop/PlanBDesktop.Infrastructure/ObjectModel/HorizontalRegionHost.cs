// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ManagedShell.AppBar;

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    /// <summary>One region engine for every configured bar.</summary>
    public sealed class HorizontalRegionHost : Grid, IDisposable
    {
        private sealed record Slot(string Token, string Widget, FrameworkElement View, FrameworkElement Container);
        private readonly Dictionary<string, Slot> slots = new(StringComparer.Ordinal);
        private readonly RegionPanel visible;
        private readonly StackPanel overflow = new();
        private readonly ToggleButton toggle = new() { Content = "\u2026", Width = 28, HorizontalAlignment = HorizontalAlignment.Right };
        private readonly Popup popup;
        private string[][] regions = { Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>() };
        private bool updating, disposed;
        private FlowDirection widgetFlow;
        public bool IsVertical { get; private set; }
        public PlacementMode PopupPlacement { get; private set; } = PlacementMode.Bottom;
        public bool IsOverflowOpen => popup.IsOpen;
        public event EventHandler LayoutChanged;
        public HorizontalRegionHost()
        {
            visible = new RegionPanel(this);
            ClipToBounds = true;
            AutomationProperties.SetName(toggle, DisplayString.sMenus_Menu);
            Children.Add(visible); Children.Add(toggle);
            popup = new Popup { PlacementTarget = toggle, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
                Child = new Border { Background = SystemColors.MenuBrush, Child = new ScrollViewer { MaxHeight = 400, Content = overflow } } };
            Children.Add(popup);
            toggle.Checked += Toggle; toggle.Unchecked += Toggle;
            popup.Closed += Closed;
            SizeChanged += Resize;
            PreviewKeyDown += OnNavigationKey;
            toggle.Visibility = Visibility.Collapsed;
        }
        public void Configure(IReadOnlyList<string> start, IReadOnlyList<string> center, IReadOnlyList<string> end)
        {
            Dispatcher.VerifyAccess();
            regions = new[] { start.ToArray(), center.ToArray(), end.ToArray() };
            Refresh();
        }
        public bool Includes(string id) => regions.Any(r => r.Contains(id, StringComparer.Ordinal));
        public static Style CreateLauncherFocusVisual()
        {
            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(IsHitTestVisibleProperty, false);
            foreach (var color in new[] { Brushes.Black, Brushes.White })
            {
                var outline = new FrameworkElementFactory(typeof(System.Windows.Shapes.Rectangle));
                outline.SetValue(System.Windows.Shapes.Shape.StrokeProperty, color);
                outline.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, color == Brushes.Black ? 3d : 1d);
                outline.SetValue(MarginProperty, new Thickness(2));
                if (color == Brushes.White) outline.SetValue(System.Windows.Shapes.Shape.StrokeDashArrayProperty, new DoubleCollection { 2, 1 });
                grid.AppendChild(outline);
            }
            var style = new Style(typeof(Control));
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = grid }));
            return style;
        }
        public void SetEdge(AppBarEdge edge)
        {
            IsVertical = BarGeometry.IsVertical(edge);
            PopupPlacement = edge switch { AppBarEdge.Left => PlacementMode.Right, AppBarEdge.Right => PlacementMode.Left,
                AppBarEdge.Bottom => PlacementMode.Top, _ => PlacementMode.Bottom };
            popup.Placement = PopupPlacement;
            if (IsVertical) toggle.FocusVisualStyle = CreateLauncherFocusVisual(); else toggle.ClearValue(Control.FocusVisualStyleProperty);
            toggle.Width = IsVertical ? double.NaN : 28; toggle.Height = IsVertical ? 28 : double.NaN;
            toggle.HorizontalAlignment = IsVertical ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            toggle.VerticalAlignment = IsVertical ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
            Refresh();
        }
        public void SetWidgetFlow(FlowDirection direction)
        {
            widgetFlow = direction;
            foreach (var slot in slots.Values) ((FrameworkElement)((Border)slot.Container).Child).SetCurrentValue(FlowDirectionProperty, direction);
        }
        public void Attach(string token, string widget, FrameworkElement view)
        {
            Dispatcher.VerifyAccess();
            if (slots.ContainsKey(token)) return;
            FrameworkElement content = view;
            if (view is MenuItem root)
            {
                var menu = new Menu(); menu.SetResourceReference(StyleProperty, "PlanBMenuBarMainContainerStyle");
                menu.Items.Add(root); content = menu;
            }
            FrameworkElement container = new Border { Child = content, ClipToBounds = true };
            content.SetCurrentValue(FlowDirectionProperty, widgetFlow);
            slots.Add(token, new(token, widget, view, container));
            visible.Children.Add(container); Refresh();
        }
        public void Detach(string token)
        {
            if (!slots.Remove(token, out var slot)) return;
            visible.Children.Remove(slot.Container); overflow.Children.Remove(slot.Container);
            if (slot.Container is Border border)
            {
                if (border.Child is Menu menu && slot.View is MenuItem root) { root.IsSubmenuOpen = false; menu.Items.Remove(root); }
                // The runtime retains the view for later reattachment. Removing
                // only its wrapper from a panel leaves the logical parent set.
                border.Child = null;
            }
            Refresh();
        }
        public void CloseOverflow() { toggle.IsChecked = false; popup.IsOpen = false; }
        public void Reveal(FrameworkElement view)
        {
            var slot = slots.Values.FirstOrDefault(slot => ReferenceEquals(slot.View, view));
            if (slot != null && overflow.Children.Contains(slot.Container))
            { toggle.IsChecked = true; popup.Child?.UpdateLayout(); }
        }
        private void Toggle(object sender, RoutedEventArgs args) { BoundPopup(); popup.IsOpen = toggle.IsChecked == true; LayoutChanged?.Invoke(this, EventArgs.Empty); }
        private void BoundPopup()
        {
            if (!IsVertical) return;
            if (Window.GetWindow(this) is not PlanBAppBarWindow owner || owner.ActualWidth <= 0 || owner.ActualHeight <= 0) return;
            var screen = owner.Screen.Bounds;
            var room = BarGeometry.PopupRoom(new(screen.Left / owner.DpiScale, screen.Top / owner.DpiScale,
                screen.Width / owner.DpiScale, screen.Height / owner.DpiScale),
                new(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight), owner.AppBarEdge);
            popup.Child.SetCurrentValue(MaxWidthProperty, room.Width);
            popup.Child.SetCurrentValue(MaxHeightProperty, room.Height);
        }
        private void Closed(object sender, EventArgs args) { toggle.IsChecked = false; LayoutChanged?.Invoke(this, EventArgs.Empty); }
        private void Resize(object sender, SizeChangedEventArgs args) => Refresh();
        private void OnNavigationKey(object sender, System.Windows.Input.KeyEventArgs args)
        {
            if (IsVertical && !popup.IsOpen && args.Key is Key.Up or Key.Down)
            {
                // An open widget popup owns its own arrow navigation.
                if (Keyboard.FocusedElement is ToggleButton { IsChecked: true } checkedButton &&
                    slots.Values.Any(slot => slot.Widget == "task-list" && slot.Container.IsAncestorOf(checkedButton))) return;
                var buttons = Descendants(visible).OfType<ButtonBase>().Where(b => b.IsVisible && b.IsEnabled && b.Focusable).OrderBy(b => b.TranslatePoint(new Point(), visible).Y).ToList();
                if (toggle.IsVisible) buttons.Add(toggle);
                int current = buttons.FindIndex(b => ReferenceEquals(b, Keyboard.FocusedElement));
                if (current >= 0 && buttons.Count > 1)
                {
                    buttons[(current + (args.Key == Key.Down ? 1 : buttons.Count - 1)) % buttons.Count].Focus();
                    args.Handled = true; return;
                }
            }
            if (args.Key is Key.Left or Key.Right && Keyboard.FocusedElement is MenuItem root && !root.IsSubmenuOpen)
            {
                var roots = regions.SelectMany(region => region.SelectMany(id => slots.Values.Where(slot => slot.Widget == id && slot.View is MenuItem && slot.Container.IsVisible)))
                    .Select(slot => (MenuItem)slot.View).ToArray();
                int current = Array.IndexOf(roots, root);
                if (current >= 0 && roots.Length > 1)
                { roots[(current + (args.Key == Key.Right ? 1 : roots.Length - 1)) % roots.Length].Focus(); args.Handled = true; return; }
            }
            if (args.Key == Key.Escape && popup.IsOpen) { CloseOverflow(); toggle.Focus(); args.Handled = true; }
            else if ((args.Key == Key.Down || IsVertical && args.Key == Key.Enter) && ReferenceEquals(Keyboard.FocusedElement, toggle) && toggle.Visibility == Visibility.Visible)
            { toggle.IsChecked = true; overflow.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); args.Handled = true; }
        }
        private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i); yield return child;
                foreach (var descendant in Descendants(child)) yield return descendant;
            }
        }
        public void Refresh()
        {
            if (updating || disposed) return;
            updating = true;
            try
            {
                var focused = Keyboard.FocusedElement as UIElement;
                bool ownsFocus = focused != null && (IsAncestorOf(focused) || overflow.IsAncestorOf(focused));
                var ordered = regions.SelectMany((region, index) => region.SelectMany(id => slots.Values.Where(s => s.Widget == id).Select(s => (Slot: s, Region: index)))).ToArray();
                foreach (var slot in slots.Values) slot.Container.Visibility = ordered.Any(s => ReferenceEquals(s.Slot, slot)) ? slot.View.Visibility : Visibility.Collapsed;
                for (int i = 0; i < ordered.Length; i++)
                {
                    KeyboardNavigation.SetTabIndex(ordered[i].Slot.Container, i);
                    KeyboardNavigation.SetTabIndex(ordered[i].Slot.View, i);
                    ((Border)ordered[i].Slot.Container).Child.Measure(IsVertical
                        ? new Size(Math.Max(32, ActualWidth), double.PositiveInfinity)
                        : new Size(double.PositiveInfinity, Math.Max(23, ActualHeight)));
                }
                var allocations = HorizontalRegionLayout.Allocate(ordered.Select(item => new RegionMeasure(item.Slot.Token, item.Region,
                    item.Slot.View.Visibility == Visibility.Collapsed ? 0 : Math.Max(item.Slot.Widget is "windows" or "stacks" ? 32 : 0, (IsVertical ? ((Border)item.Slot.Container).Child.DesiredSize.Height : ((Border)item.Slot.Container).Child.DesiredSize.Width)), item.Slot.Widget is "windows" or "stacks")).ToArray(), Math.Max(0, IsVertical ? ActualHeight : ActualWidth));
                toggle.Visibility = allocations.Any(a => a.Overflow) ? Visibility.Visible : Visibility.Collapsed;
                foreach (var allocation in allocations)
                {
                    var slot = slots[allocation.Token];
                    if (allocation.Overflow)
                    {
                        if (!overflow.Children.Contains(slot.Container)) { visible.Children.Remove(slot.Container); overflow.Children.Add(slot.Container); }
                        slot.Container.Width = IsVertical ? Math.Max(32, ActualWidth) : double.NaN;
                        slot.Container.Height = IsVertical ? double.NaN : Math.Max(23, ActualHeight);
                    }
                    else
                    {
                        if (!visible.Children.Contains(slot.Container)) { overflow.Children.Remove(slot.Container); visible.Children.Add(slot.Container); }
                        slot.Container.Width = IsVertical ? Math.Max(32, ActualWidth) : double.NaN;
                        slot.Container.Height = IsVertical ? double.NaN : Math.Max(23, ActualHeight);
                        visible.SetAllocation(slot.Container, allocation.Left, allocation.Width);
                    }
                }
                if (ownsFocus && focused.IsVisible && focused.IsEnabled && !ReferenceEquals(Keyboard.FocusedElement, focused)) Keyboard.Focus(focused);
                else if (ownsFocus && !focused.IsVisible && allocations.Any(a => a.Overflow)) toggle.Focus();
            }
            finally { updating = false; }
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }
        private sealed class RegionPanel(HorizontalRegionHost owner) : Panel
        {
            private readonly Dictionary<UIElement, (double Left, double Width)> allocations = new();
            internal void SetAllocation(UIElement view, double left, double width)
            { allocations[view] = (left, width); InvalidateArrange(); }
            protected override Size MeasureOverride(Size availableSize)
            {
                foreach (UIElement child in Children.Cast<UIElement>().ToArray()) child.Measure(owner.IsVertical ? new Size(availableSize.Width, double.PositiveInfinity) : new Size(double.PositiveInfinity, availableSize.Height));
                owner.Refresh();
                return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : owner.IsVertical ? Children.Cast<UIElement>().Select(c => c.DesiredSize.Width).DefaultIfEmpty(32).Max() : Children.Cast<UIElement>().Sum(c => c.DesiredSize.Width),
                    double.IsFinite(availableSize.Height) ? availableSize.Height : owner.IsVertical ? Children.Cast<UIElement>().Sum(c => c.DesiredSize.Height) : Children.Cast<UIElement>().Select(c => c.DesiredSize.Height).DefaultIfEmpty(23).Max());
            }
            protected override Size ArrangeOverride(Size finalSize)
            {
                foreach (UIElement child in Children)
                    if (allocations.TryGetValue(child, out var slot)) child.Arrange(owner.IsVertical ? new Rect(0, slot.Left, finalSize.Width, slot.Width) : new Rect(slot.Left, 0, slot.Width, finalSize.Height));
                foreach (var view in allocations.Keys.Where(view => !Children.Contains(view)).ToArray()) allocations.Remove(view);
                return finalSize;
            }
        }
        public void Dispose()
        {
            if (disposed) return;
            CloseOverflow(); disposed = true;
            foreach (string token in slots.Keys.ToArray()) Detach(token);
            SizeChanged -= Resize; PreviewKeyDown -= OnNavigationKey;
            toggle.Checked -= Toggle; toggle.Unchecked -= Toggle; popup.Closed -= Closed;
        }
    }
}
