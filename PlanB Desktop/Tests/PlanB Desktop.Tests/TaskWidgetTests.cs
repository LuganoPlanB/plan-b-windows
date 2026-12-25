// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Taskbar;
using PlanBDesktop.Taskbar.SupportingClasses;
using ManagedShell.WindowsTasks;
using ManagedShell.Interop;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Bar layout runtime")]
    public class TaskWidgetTests
    {
        [Fact]
        public void GeometrySelectsOneEligiblePresentationAndTransfersAfterRemoval()
        {
            var geometry = new TaskGeometryOwners(); var target = new object(); var primary = new object(); var secondary = new object();
            bool primaryEligible = true, secondaryEligible = false;
            var first = geometry.Track(target, primary, () => primaryEligible); var second = geometry.Track(target, secondary, () => secondaryEligible);
            Assert.Equal(2, geometry.ClaimCount);
            Assert.True(geometry.IsOwner(target, primary)); Assert.False(geometry.IsOwner(target, secondary));
            secondaryEligible = true; Assert.False(geometry.IsOwner(target, secondary));
            primaryEligible = false; Assert.True(geometry.IsOwner(target, secondary));
            first.Dispose(); first.Dispose(); Assert.True(geometry.IsOwner(target, secondary));
            second.Dispose(); Assert.False(geometry.IsOwner(target, secondary)); Assert.Equal(0, geometry.TargetCount); Assert.Equal(0, geometry.ClaimCount);
        }
        [Fact]
        public void GeometryUsesWindowIdentityAndReleasesIndependentTargets()
        {
            var geometry = new TaskGeometryOwners(); var first = new object(); var second = new object(); var view = new object();
            using var a = geometry.Track(first, view, () => true); var b = geometry.Track(second, view, () => true);
            Assert.True(geometry.IsOwner(first, view)); Assert.True(geometry.IsOwner(second, view)); Assert.Equal(2, geometry.TargetCount);
            b.Dispose(); Assert.True(geometry.IsOwner(first, view)); Assert.False(geometry.IsOwner(second, view)); Assert.False(geometry.IsOwner(null, view));
        }
        [Fact]
        public void GeometryRejectsMissingIdentityPresenterAndEligibility()
        {
            var geometry = new TaskGeometryOwners();
            Assert.Throws<ArgumentNullException>(() => geometry.Track(null, new object(), () => true));
            Assert.Throws<ArgumentNullException>(() => geometry.Track(new object(), null, () => true));
            Assert.Throws<ArgumentNullException>(() => geometry.Track(new object(), new object(), null)); Assert.Equal(0, geometry.TargetCount);
        }
        [Fact]
        public void PartialGroupOverlapReportsTheQueriedWindowAndHandsOffIndependently()
        {
            var geometry = new TaskGeometryOwners(); var a = new object(); var b = new object(); var old = new object(); var group = new object();
            var oldLease = geometry.Track(a, old, () => true);
            using var groupA = geometry.Track(a, group, () => true); using var groupB = geometry.Track(b, group, () => true);
            Assert.False(geometry.IsOwner(a, group)); Assert.True(geometry.IsOwner(b, group));
            oldLease.Dispose(); Assert.True(geometry.IsOwner(a, group)); Assert.True(geometry.IsOwner(b, group));
        }
        [Fact]
        public void GroupBoundsRelayPreservesQueriedWindowIdentityAndUnsubscribes()
        {
            var a = new ApplicationWindow(null, new IntPtr(101)); var b = new ApplicationWindow(null, new IntPtr(102));
            var icon = System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[4], 4);
            icon.Freeze(); a.Icon = b.Icon = icon;
            var members = new ObservableCollection<object> { a, b };
            using var group = new TaskGroup(new ReadOnlyObservableCollection<object>(members), null, imagePath: _ => "", loadIcon: (_, _) => null);
            ApplicationWindow queried = null;
            group.GetWindowButtonRect += (ApplicationWindow target, ref NativeMethods.ShortRect rect) => { queried = target; rect.Left = 73; };
            var field = typeof(ApplicationWindow).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Single(info => info.FieldType.Name == "GetButtonRectEventHandler");
            var args = new object[] { new NativeMethods.ShortRect() };
            ((Delegate)field.GetValue(b)).DynamicInvoke(args);
            Assert.Same(b, queried); Assert.Equal(73, ((NativeMethods.ShortRect)args[0]).Left);
            members.Remove(b); Assert.Null(field.GetValue(b));
            group.Dispose(); Assert.Null(field.GetValue(a));
        }
        [Fact]
        public Task ContextRoutesLiveOperationsAndRevokesExactlyOnce() => MenuSourcesTests.OnSta(() =>
        {
            int calls = 0, revoked = 0; var running = new ObservableCollection<object>(); var popup = new ObservableCollection<object>();
            var catalog = Catalog(); var settings = new Settings(); var owner = new Window(); var geometry = new TaskGeometryOwners();
            var context = Context(settings, catalog, owner, running, popup, geometry, () => calls++);
            context.Revoked += (_, _) => revoked++;
            int layouts = 0; context.LayoutInvalidated += (_, _) => layouts++;
            context.InvalidateLayout(); Assert.Equal(1, layouts); Assert.True(context.IsActive);
            Assert.Same(settings, context.Settings); Assert.Same(catalog, context.Catalog); Assert.Same(owner, context.Owner);
            Assert.Same(running, context.Running); Assert.Same(popup, context.Popup); Assert.NotSame(context.Running, context.Popup);
            Assert.Same(geometry, context.Geometry); Assert.Null(context.Names); Assert.Null(context.Categories);
            Assert.Equal("primary", context.MonitorId); Assert.Equal(800, context.Bounds().Width); Assert.Equal(120, context.ButtonWidth()); Assert.True(context.ReportsBounds);
            context.Focus(); context.Resize(); context.AnchorPopup(); context.SetPopup(true); context.Invoke("TaskView"); Assert.Equal(5, calls);
            context.Revoke(); context.Revoke(); Assert.Equal(6, calls); Assert.Equal(1, revoked); Assert.False(context.ReportsBounds);
            context.InvalidateLayout(); Assert.Equal(1, layouts);
            context.Focus(); context.Resize(); context.AnchorPopup(); context.SetPopup(true); context.Invoke("TaskView"); Assert.Equal(6, calls);
            return Task.CompletedTask;
        });
        [Fact]
        public Task ContextRequiresAnExplicitOwnerAndMonitor() => MenuSourcesTests.OnSta(() =>
        {
            var catalog = Catalog(); var settings = new Settings(); var source = new ObservableCollection<object>();
            Assert.Throws<ArgumentNullException>(() => Context(settings, catalog, null, source, source, new(), () => { }));
            Assert.Throws<ArgumentException>(() => Context(settings, catalog, new Window(), source, source, new(), () => { }, ""));
            return Task.CompletedTask;
        });
        [Fact]
        public Task RuntimePreservesInstancesThroughRefreshAndRemovesOneMonitor() => MenuSourcesTests.OnSta(() =>
        {
            using var runtime = new TaskWidgetRuntime(); var left = new Host("primary"); var right = new Host("secondary");
            Assert.Empty(runtime.Refresh(left)); Assert.Empty(runtime.Refresh(right)); Assert.Equal(3, left.Panel.Children.Count); Assert.Equal(3, left.Creates);
            var original = runtime.Views(left.BarId).ToArray(); Assert.Empty(runtime.Refresh(left)); Assert.Equal(3, left.Creates);
            Assert.Equal(original, runtime.Views(left.BarId)); Assert.NotSame(original[0], runtime.Views(right.BarId)[0]);
            runtime.Remove(right.BarId); runtime.Remove(right.BarId); Assert.Empty(right.Panel.Children); Assert.Equal(3, right.Stops); Assert.Equal(original, runtime.Views(left.BarId));
            runtime.Dispose(); runtime.Dispose(); Assert.Empty(left.Panel.Children); Assert.Equal(3, left.Stops);
            return Task.CompletedTask;
        });
        [Fact]
        public Task RuntimeRejectsIneligibleLocationsMissingServiceAndDuplicateMonitor() => MenuSourcesTests.OnSta(() =>
        {
            using var runtime = new TaskWidgetRuntime(); var bad = new Host("primary") { Location = WidgetLocation.MenuBar };
            Assert.Throws<ArgumentException>(() => runtime.Refresh(bad)); Assert.Equal(0, bad.Creates);
            bad.Location = WidgetLocation.Taskbar; bad.Enabled = false; Assert.Throws<ArgumentException>(() => runtime.Refresh(bad));
            var good = new Host("primary"); runtime.Refresh(good);
            Assert.Throws<ArgumentException>(() => runtime.Refresh(new Host("primary"))); Assert.Equal(3, good.Creates);
            return Task.CompletedTask;
        });
        [Fact]
        public Task RealPresentationsUseDistinctSourcesAndIndependentParents() => MenuSourcesTests.OnSta(() =>
        {
            var resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") };
            using var runtime = new TaskWidgetRuntime(); using var view = new TaskbarWidgets(resources);
            var running = new ObservableCollection<object>(); var popup = new ObservableCollection<object>();
            var context = Context(new Settings(), Catalog(), new Window(), running, popup, runtime.Geometry, () => { });
            view.Mount(runtime, context); var children = runtime.Views(view.BarId).ToArray();
            Assert.Equal(3, children.Length); Assert.Same(running, view.Windows.ItemsSource); Assert.Same(popup, view.PopupList.ItemsSource);
            Assert.Same(context, view.Windows.Context); Assert.Same(context, view.PopupList.Context); Assert.True(view.PopupList.PopupMode);
            view.Mount(runtime, context); Assert.Equal(children, runtime.Views(view.BarId));
            runtime.Refresh(view, TaskWidgetRuntime.Ids.Where(id => id != "task-list").Select(id => new WidgetPlacement(id, id)).ToArray());
            Assert.True(System.Windows.Data.BindingOperations.IsDataBound(view.Popup, System.Windows.Controls.Primitives.Popup.IsOpenProperty));
            view.Mount(runtime, context);
            Assert.True(System.Windows.Data.BindingOperations.IsDataBound(view.Popup, System.Windows.Controls.Primitives.Popup.IsOpenProperty));
            Assert.Same(view.Windows, ((Panel)view.Windows.Parent).Children.Cast<object>().Last());
            view.Dispose(); Assert.False(context.IsActive); Assert.Empty(runtime.Views(view.BarId)); Assert.Null(view.Windows.ItemsSource);
            Assert.Throws<ObjectDisposedException>(() => view.Mount(runtime, context));
            return Task.CompletedTask;
        });
        [Fact]
        public Task RetainedTaskViewsBindFromNullToLiveNames() => MenuSourcesTests.OnSta(() =>
        {
            var resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") };
            using var runtime = new TaskWidgetRuntime(); using var view = new TaskbarWidgets(resources);
            var source = new ObservableCollection<object>(); var context = Context(new Settings(), Catalog(), new Window(), source, source, runtime.Geometry, () => { });
            view.Mount(runtime, context); var roots = runtime.Views(view.BarId).ToArray();
            Assert.Null(view.Windows.Names); Assert.Null(view.PopupList.Names);
            using var names = new TaskDisplayNames(source, null, _ => IntPtr.Zero, new System.Threading.SynchronizationContext());
            int changes = 0; context.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(TaskWidgetContext.Names)) changes++; };
            context.SetNames(names); view.RefreshNames();
            Assert.Same(names, context.Names); Assert.Same(names, view.Windows.Names); Assert.Same(names, view.PopupList.Names);
            Assert.Equal(roots, runtime.Views(view.BarId)); Assert.Equal(1, changes);
            context.SetNames(names); Assert.Equal(1, changes);
            context.SetNames(null); view.RefreshNames();
            Assert.Null(view.Windows.Names); Assert.Null(view.PopupList.Names);
            Assert.Equal(roots, runtime.Views(view.BarId)); Assert.Equal(2, changes);
            view.Dispose(); Assert.False(System.Windows.Data.BindingOperations.IsDataBound(view.Windows, TaskWindowList.NamesProperty));
            return Task.CompletedTask;
        });
        private static IAppGrabber Catalog() => DispatchProxy.Create<IAppGrabber, WidgetCatalog>();
        private static TaskWidgetContext Context(Settings settings, IAppGrabber catalog, Window owner, System.Collections.IEnumerable running,
            System.Collections.IEnumerable popup, TaskGeometryOwners geometry, Action action, string monitor = "primary") =>
            new(settings, catalog, null, null, owner, monitor, running, popup, geometry, () => new Rect(0, 0, 800, 40), () => 120,
                () => true, action, action, action, _ => action(), _ => action());
        public class WidgetCatalog : DispatchProxy
        {
            private readonly CategoryList categories = new(true);
            protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
            { "get_CategoryList" => categories, "get_QuickLaunch" => categories.GetSpecialCategory(AppCategoryType.QuickLaunch), _ => throw new InvalidOperationException() };
        }
        private sealed class Host(string monitor) : ITaskWidgetPresentation
        {
            internal readonly Grid Panel = new(); internal int Creates, Stops; internal bool Enabled = true;
            public string BarId { get; } = Guid.NewGuid().ToString("N"); public string MonitorId => monitor;
            public WidgetLocation Location { get; set; } = WidgetLocation.Taskbar;
            public bool HasService(Type type) => Enabled && type == typeof(ITaskWidgetPresentation);
            public bool CanAttach(object view) => view is FrameworkElement element && element.Parent == null;
            public void Attach(object view) => Panel.Children.Add((UIElement)view);
            public void Detach(object view) => Panel.Children.Remove((UIElement)view);
            public WidgetInstance CreateWidget(string id) { Creates++; return new FakeInstance(() => Stops++); }
        }
        private sealed class FakeInstance(Action stop) : WidgetInstance
        {
            public override object View { get; } = new Border();
            protected override void OnAttach(WidgetContext context) { } protected override void OnUpdate(WidgetContext context) { }
            protected override void OnDetach() { } protected override void OnDispose() => stop();
        }
    }
}
