// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Infrastructure.ObjectModel;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Xunit;

namespace PlanBDesktop.Tests
{
    // This test must live outside the application suite: LifecycleTests shuts
    // down a real Application, irreversibly changing WPF state in that process.
    [CollectionDefinition("Horizontal region focus", DisableParallelization = true)]
    public sealed class HorizontalRegionFocusCollection { }
    [Collection("Horizontal region focus")]
    public sealed class HorizontalRegionHostFocusTests
    {
        [Fact]
        public Task RegionReorderPreservesRealViewsBindingsAndUnrelatedFocus() => OnSta(async () =>
        {
            using var surface = new HorizontalRegionHost { Width = 400, Height = 40 };
            surface.Configure(new[] { "programs", "places" }, Array.Empty<string>(), Array.Empty<string>());
            var first = new Button { Content = "Programs", Width = 80 };
            var second = new Button { Content = "Places", Width = 80, IsEnabled = false };
            second.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(Button.Visibility)) { Source = first });
            surface.Attach("first", "programs", first); surface.Attach("second", "places", second);
            var outside = new TextBox { Text = "Owned focus fixture" };
            var panel = new StackPanel(); panel.Children.Add(outside); panel.Children.Add(surface);
            var window = new Window { Width = 500, Height = 150, Content = panel, ShowInTaskbar = false };
            try
            {
                window.Show();
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (!window.IsLoaded || !outside.IsLoaded || !outside.IsVisible || PresentationSource.FromVisual(outside) == null)
                {
                    Assert.True(DateTime.UtcNow < deadline, $"Outside focus fixture did not load into its input presentation (windowLoaded={window.IsLoaded}, outsideLoaded={outside.IsLoaded}, visible={outside.IsVisible}, presentation={PresentationSource.FromVisual(outside)!=null}, interactive={Environment.UserInteractive}, sessionNonzero={System.Diagnostics.Process.GetCurrentProcess().SessionId>0}, dispatcherShutdown={window.Dispatcher.HasShutdownStarted}).");
                    await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Input);
                    await Task.Delay(20);
                }
                deadline = DateTime.UtcNow.AddSeconds(5);
                while (!ReferenceEquals(Keyboard.FocusedElement, outside))
                {
                    Assert.True(DateTime.UtcNow < deadline, "Outside focus fixture could not acquire actual keyboard focus.");
                    ManagedShell.Interop.NativeMethods.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle);
                    window.Activate();
                    if (outside.Focus()) Keyboard.Focus(outside);
                    await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Input);
                    if (!ReferenceEquals(Keyboard.FocusedElement, outside)) await Task.Delay(20);
                }
                Assert.Same(outside, Keyboard.FocusedElement);
                surface.Configure(new[] { "places" }, Array.Empty<string>(), new[] { "programs" }); surface.UpdateLayout();
                Assert.Same(outside, Keyboard.FocusedElement); Assert.False(second.IsEnabled);
                Assert.True(BindingOperations.IsDataBound(second, UIElement.VisibilityProperty));
                first.Visibility = Visibility.Collapsed; surface.Refresh();
                Assert.Equal(Visibility.Collapsed, second.Visibility); Assert.Equal(Visibility.Collapsed, first.Visibility);
                first.Visibility = Visibility.Visible; surface.Refresh(); Assert.Equal(Visibility.Visible, second.Visibility);
                Assert.True(first.IsDescendantOf(surface));
            }
            finally { window.Close(); }
        });
        [Theory]
        [InlineData(ManagedShell.AppBar.AppBarEdge.Left)] [InlineData(ManagedShell.AppBar.AppBarEdge.Right)]
        public Task VerticalRegionsArrangeWithoutRotationAndKeepViewsThroughOverflow(ManagedShell.AppBar.AppBarEdge edge) => OnSta(async () =>
        {
            using var surface = new HorizontalRegionHost { Width = 64, Height = 220 };
            surface.SetEdge(edge);
            surface.Configure(new[] { "quicklaunch" }, new[] { "windows" }, new[] { "task-list" });
            var pins = new Button { Content = "Pinned", Height = 40 };
            var windows = new Button { Content = "Windows", Height = 40, IsEnabled = false };
            var tasks = new Button { Content = "Tasks", Height = 40 };
            surface.Attach("pins", "quicklaunch", pins); surface.Attach("windows", "windows", windows); surface.Attach("tasks", "task-list", tasks);
            var window = new Window { Width = 200, Height = 300, Content = surface, ShowInTaskbar = false };
            try
            {
                window.Show();
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (!tasks.IsLoaded || !tasks.IsVisible || tasks.ActualHeight <= 0)
                {
                    Assert.True(DateTime.UtcNow < deadline, "Side fixture did not realize its actual controls.");
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input); await Task.Delay(20);
                }
                surface.UpdateLayout();
                Assert.True(surface.IsVertical); Assert.Equal(64, pins.ActualWidth); Assert.Equal(40, pins.ActualHeight);
                Assert.True(pins.TranslatePoint(new Point(), surface).Y < windows.TranslatePoint(new Point(), surface).Y);
                Assert.True(windows.TranslatePoint(new Point(), surface).Y < tasks.TranslatePoint(new Point(), surface).Y);
                Assert.False(windows.IsEnabled);
                Assert.Equal(edge == ManagedShell.AppBar.AppBarEdge.Left ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.Left, surface.PopupPlacement);
                surface.Height = 64; surface.UpdateLayout(); surface.Refresh(); surface.UpdateLayout();
                var parent = System.Windows.Media.VisualTreeHelper.GetParent(tasks);
                surface.Reveal(tasks); surface.UpdateLayout();
                Assert.True(surface.IsOverflowOpen); Assert.True(tasks.IsVisible); Assert.Same(parent, System.Windows.Media.VisualTreeHelper.GetParent(tasks));
                surface.CloseOverflow();
                surface.Height = 220; surface.SetEdge(edge == ManagedShell.AppBar.AppBarEdge.Left ? ManagedShell.AppBar.AppBarEdge.Right : ManagedShell.AppBar.AppBarEdge.Left);
                surface.UpdateLayout(); surface.Refresh(); surface.UpdateLayout();
                Assert.True(tasks.IsDescendantOf(surface)); Assert.Equal(40, tasks.ActualHeight); Assert.Equal(64, tasks.ActualWidth);
                Assert.False(windows.IsEnabled);
                surface.SetEdge(ManagedShell.AppBar.AppBarEdge.Top); surface.Width = 220; surface.Height = 40;
                surface.UpdateLayout(); surface.Refresh(); surface.UpdateLayout(); Assert.False(surface.IsVertical);
                Assert.Equal(System.Windows.Controls.Primitives.PlacementMode.Bottom, surface.PopupPlacement);
            }
            finally { window.Close(); }
        });
        [Theory]
        [InlineData(false, false)] [InlineData(true, false)]
        [InlineData(false, true)] [InlineData(true, true)]
        public Task DetachedAndDisposedRegionsReleaseRealViewsForReattachment(bool inOverflow, bool menuRoot) => OnSta(async () =>
        {
            using var surface = new HorizontalRegionHost { Width = inOverflow ? 40 : 320, Height = 40 };
            surface.Configure(new[] { "programs" }, Array.Empty<string>(), Array.Empty<string>());
            FrameworkElement view = menuRoot
                ? new MenuItem { Header = "Synthetic root", Width = 80, Height = 32 }
                : new Button { Content = "Synthetic widget", Width = 80, Height = 32 };
            if (view is MenuItem root) root.Items.Add(new MenuItem { Header = "Synthetic child" });
            var source = new Button { Content = "Synthetic retained binding" };
            view.SetBinding(FrameworkElement.TagProperty, new Binding(nameof(Button.Content)) { Source = source });
            var window = new Window { Width = 400, Height = 150, Content = surface, ShowInTaskbar = false };
            Border Container() => Assert.IsType<Border>(menuRoot ? Assert.IsType<Menu>(view.Parent).Parent : view.Parent);
            async Task Ready()
            {
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (!view.IsLoaded || !view.IsVisible || PresentationSource.FromVisual(view) == null)
                {
                    Assert.True(DateTime.UtcNow < deadline, "Retained region view did not realize in its actual presentation.");
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input); await Task.Delay(20);
                }
            }
            void Released(Border wrapper)
            {
                Assert.Null(wrapper.Child); Assert.Null(view.Parent);
                Assert.Null(System.Windows.Media.VisualTreeHelper.GetParent(view));
                Assert.True(BindingOperations.IsDataBound(view, FrameworkElement.TagProperty));
                Assert.Equal("Synthetic retained binding", view.Tag);
                if (view is MenuItem root) Assert.False(root.IsSubmenuOpen);
            }
            try
            {
                surface.Attach("retained", "programs", view); window.Show(); surface.UpdateLayout(); surface.Reveal(view);
                await Ready(); Assert.Equal(inOverflow, surface.IsOverflowOpen);
                var first = Container(); Assert.Equal(inOverflow, first.Parent is StackPanel);
                surface.Detach("retained"); surface.UpdateLayout();
                Released(first);
                surface.Attach("retained", "programs", view); surface.UpdateLayout(); surface.Reveal(view);
                await Ready(); Assert.Equal(inOverflow, surface.IsOverflowOpen);
                var second = Container(); Assert.NotSame(first, second);
                Assert.Equal(inOverflow, second.Parent is StackPanel);
                surface.Dispose(); Released(second);
                using var replacement = new HorizontalRegionHost { Width = 320, Height = 40 };
                replacement.Configure(new[] { "programs" }, Array.Empty<string>(), Array.Empty<string>());
                window.Content = replacement; replacement.Attach("retained", "programs", view); replacement.UpdateLayout();
                await Ready(); Assert.Same(replacement, Window.GetWindow(view)?.Content);
                Assert.NotSame(second, Container());
                Assert.True(BindingOperations.IsDataBound(view, FrameworkElement.TagProperty));
                Assert.Equal("Synthetic retained binding", view.Tag);
            }
            finally { window.Close(); }
        });
        private static async Task OnSta(Func<Task> test)
        {
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher dispatcher = null;
            var thread = new Thread(() =>
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                dispatcher.BeginInvoke(new Action(async () =>
                {
                    try { await test(); completed.TrySetResult(); }
                    catch (Exception error) { completed.TrySetException(error); }
                    finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
                }));
                Dispatcher.Run();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            try { await completed.Task.WaitAsync(TimeSpan.FromSeconds(30)); }
            finally
            {
                if (dispatcher != null && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished) dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                Assert.True(await Task.Run(() => thread.Join(TimeSpan.FromSeconds(10))));
            }
        }
    }
}
