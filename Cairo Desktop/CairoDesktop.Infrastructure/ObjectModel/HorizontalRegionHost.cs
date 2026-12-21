// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ManagedShell.AppBar;

namespace CairoDesktop.Infrastructure.ObjectModel
{
    /// <summary>One region engine for every configured horizontal bar.</summary>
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
        public void SetEdge(AppBarEdge edge) => popup.Placement = edge == AppBarEdge.Bottom ? PlacementMode.Top : PlacementMode.Bottom;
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
                var menu = new Menu(); menu.SetResourceReference(StyleProperty, "CairoMenuBarMainContainerStyle");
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
            if (slot.Container is Border { Child: Menu menu } && slot.View is MenuItem root) { root.IsSubmenuOpen = false; menu.Items.Remove(root); }
            Refresh();
        }
        public void CloseOverflow() { toggle.IsChecked = false; popup.IsOpen = false; }
        public void Reveal(FrameworkElement view)
        {
            var slot = slots.Values.FirstOrDefault(slot => ReferenceEquals(slot.View, view));
            if (slot != null && overflow.Children.Contains(slot.Container))
            { toggle.IsChecked = true; popup.Child?.UpdateLayout(); }
        }
        private void Toggle(object sender, RoutedEventArgs args) { popup.IsOpen = toggle.IsChecked == true; LayoutChanged?.Invoke(this, EventArgs.Empty); }
        private void Closed(object sender, EventArgs args) { toggle.IsChecked = false; LayoutChanged?.Invoke(this, EventArgs.Empty); }
        private void Resize(object sender, SizeChangedEventArgs args) => Refresh();
        private void OnNavigationKey(object sender, System.Windows.Input.KeyEventArgs args)
        {
            if (args.Key is Key.Left or Key.Right && Keyboard.FocusedElement is MenuItem root && !root.IsSubmenuOpen)
            {
                var roots = regions.SelectMany(region => region.SelectMany(id => slots.Values.Where(slot => slot.Widget == id && slot.View is MenuItem && slot.Container.IsVisible)))
                    .Select(slot => (MenuItem)slot.View).ToArray();
                int current = Array.IndexOf(roots, root);
                if (current >= 0 && roots.Length > 1)
                { roots[(current + (args.Key == Key.Right ? 1 : roots.Length - 1)) % roots.Length].Focus(); args.Handled = true; return; }
            }
            if (args.Key == Key.Escape && popup.IsOpen) { CloseOverflow(); toggle.Focus(); args.Handled = true; }
            else if (args.Key == Key.Down && ReferenceEquals(Keyboard.FocusedElement, toggle) && toggle.Visibility == Visibility.Visible)
            { toggle.IsChecked = true; overflow.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); args.Handled = true; }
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
                    ((Border)ordered[i].Slot.Container).Child.Measure(new Size(double.PositiveInfinity, Math.Max(23, ActualHeight)));
                }
                var allocations = HorizontalRegionLayout.Allocate(ordered.Select(item => new RegionMeasure(item.Slot.Token, item.Region,
                    item.Slot.View.Visibility == Visibility.Collapsed ? 0 : Math.Max(item.Slot.Widget is "windows" or "stacks" ? 32 : 0, ((Border)item.Slot.Container).Child.DesiredSize.Width), item.Slot.Widget is "windows" or "stacks")).ToArray(), Math.Max(0, ActualWidth));
                toggle.Visibility = allocations.Any(a => a.Overflow) ? Visibility.Visible : Visibility.Collapsed;
                foreach (var allocation in allocations)
                {
                    var slot = slots[allocation.Token];
                    if (allocation.Overflow)
                    {
                        if (!overflow.Children.Contains(slot.Container)) { visible.Children.Remove(slot.Container); overflow.Children.Add(slot.Container); }
                        slot.Container.Width = double.NaN; slot.Container.Height = Math.Max(23, ActualHeight);
                    }
                    else
                    {
                        if (!visible.Children.Contains(slot.Container)) { overflow.Children.Remove(slot.Container); visible.Children.Add(slot.Container); }
                        slot.Container.Width = double.NaN; slot.Container.Height = Math.Max(23, ActualHeight);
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
                foreach (UIElement child in Children.Cast<UIElement>().ToArray()) child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                owner.Refresh();
                return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : Children.Cast<UIElement>().Sum(c => c.DesiredSize.Width),
                    double.IsFinite(availableSize.Height) ? availableSize.Height : Children.Cast<UIElement>().Select(c => c.DesiredSize.Height).DefaultIfEmpty(23).Max());
            }
            protected override Size ArrangeOverride(Size finalSize)
            {
                foreach (UIElement child in Children)
                    if (allocations.TryGetValue(child, out var slot)) child.Arrange(new Rect(slot.Left, 0, slot.Width, finalSize.Height));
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
