// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using CairoDesktop.MenuBar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace CairoDesktop.Tests
{
    public class NavigationWidgetTests
    {
        [Fact]
        public Task ContextSharesCatalogButRevocationOnlyClosesItsOwnOperations() => MenuSourcesTests.OnSta(() =>
        {
            var catalog = DispatchProxy.Create<IAppGrabber, SourceCatalog>();
            var commands = DispatchProxy.Create<ICommandService, NoCalls>();
            var settings = new Settings(); var app = new ApplicationInfo(); int first = 0, second = 0;
            var left = Context(catalog, commands, settings, () => first++);
            var right = Context(catalog, commands, settings, () => second++);
            Assert.Same(catalog, left.Catalog); Assert.Same(left.Catalog, right.Catalog);
            Assert.Same(commands, left.Commands); Assert.Same(settings, left.Settings);
            Assert.Equal(800, left.PopupWidth()); Assert.False(left.DesktopAvailable()); Assert.Null(left.Stacks);
            left.OpenPrograms(); left.Launch(app); Assert.Equal(2, first);
            left.Revoke(); left.Revoke(); left.OpenPrograms(); left.Launch(app);
            Assert.False(left.IsActive); Assert.True(right.IsActive); Assert.Equal(2, first);
            right.OpenPrograms(); right.Launch(app); Assert.Equal(2, second);
            return Task.CompletedTask;
        });

        [Fact]
        public Task InvalidContextsFailBeforeAcquiringResources() => MenuSourcesTests.OnSta(() =>
        {
            var catalog = DispatchProxy.Create<IAppGrabber, SourceCatalog>(); var commands = DispatchProxy.Create<ICommandService, NoCalls>();
            var settings = new Settings(); Action open = () => { }; Action<IAppGrabber, ApplicationInfo> launch = (_, _) => { };
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(null, commands, settings, null, () => 1, () => false, open, launch));
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(catalog, null, settings, null, () => 1, () => false, open, launch));
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(catalog, commands, null, null, () => 1, () => false, open, launch));
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(catalog, commands, settings, null, null, () => false, open, launch));
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(catalog, commands, settings, null, () => 1, null, open, launch));
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(catalog, commands, settings, null, () => 1, () => false, null, launch));
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(catalog, commands, settings, null, () => 1, () => false, open, null));
            return Task.CompletedTask;
        });

        [Fact]
        public Task TwoScreensOwnIndependentViewsAndClosingOnePreservesTheOther() => MenuSourcesTests.OnSta(() =>
        {
            var left = new Menu(); var right = new Menu(); var shared = new object(); int released = 0;
            using var first = new NavigationWidgetHost(left, null, "primary"); using var second = new NavigationWidgetHost(right, null, "secondary");
            var a = new MenuItem { Header = "Programs", DataContext = shared }; var b = new MenuItem { Header = "Programs", DataContext = shared };
            first.Reconcile(new[] { ("programs", "programs", (object)a, (Action)(() => released++)) });
            second.Reconcile(new[] { ("programs", "programs", (object)b, (Action)(() => released++)) });
            Assert.Same(left, a.Parent); Assert.Same(right, b.Parent); Assert.Same(a.DataContext, b.DataContext);
            first.Dispose(); first.Dispose(); Assert.Empty(left.Items); Assert.Single(right.Items); Assert.Equal(1, released);
            Assert.True(b.IsEnabled); second.Dispose(); Assert.Equal(2, released);
            return Task.CompletedTask;
        });

        [Fact]
        public Task DefaultOrderReorderRetainsViewsAndDisabledMenuState() => MenuSourcesTests.OnSta(() =>
        {
            var menu = new Menu(); using var host = new NavigationWidgetHost(menu, null, "primary");
            var entries = new[] { "plan-b", "programs", "places" }.Select(id =>
                (id, id, (object)new MenuItem { Header = id, IsEnabled = id != "places" }, (Action)(() => { }))).ToArray();
            host.Reconcile(entries); Assert.Equal(new[] { "plan-b", "programs", "places" }, menu.Items.Cast<MenuItem>().Select(item => item.Header));
            host.Reconcile(entries.Reverse().ToArray()); Assert.Same(entries[0].Item3, menu.Items[2]);
            Assert.False(((MenuItem)menu.Items[0]).IsEnabled); Assert.Equal(5, NavigationWidgetHost.Ids.Length);
            return Task.CompletedTask;
        });

        [Fact]
        public Task OccupiedParentIsRejectedBeforeRetiringExistingRoots() => MenuSourcesTests.OnSta(() =>
        {
            var menu = new Menu(); var other = new Menu(); using var host = new NavigationWidgetHost(menu, null, "primary");
            int releases = 0; var root = new MenuItem(); var occupied = new MenuItem(); other.Items.Add(occupied);
            host.Reconcile(new[] { ("plan-b", "plan-b", (object)root, (Action)(() => releases++)) });
            Assert.Throws<InvalidOperationException>(() => host.Reconcile(new[] { ("places", "places", (object)occupied, (Action)(() => { })) }));
            Assert.Same(root, Assert.Single(menu.Items.Cast<object>())); Assert.Single(other.Items); Assert.Equal(0, releases);
            return Task.CompletedTask;
        });

        [Fact]
        public Task StacksHostUsesTheRemainingWidthAndReleasesOnlyTheView() => MenuSourcesTests.OnSta(() =>
        {
            var dock = new DockPanel { LastChildFill = true }; var left = new Border { Width = 180 }; var right = new Border { Width = 120 };
            DockPanel.SetDock(right, Dock.Right); dock.Children.Add(left); dock.Children.Add(right);
            var fill = new Grid(); dock.Children.Add(fill); using var host = new NavigationWidgetHost(null, fill, "primary");
            var view = new Border(); host.Reconcile(new[] { ("stacks", "stacks", (object)view, (Action)(() => { })) });
            dock.Measure(new Size(900, 24)); dock.Arrange(new Rect(0, 0, 900, 24)); Assert.Equal(600, view.ActualWidth);
            dock.Measure(new Size(240, 24)); dock.Arrange(new Rect(0, 0, 240, 24)); Assert.True(view.ActualWidth >= 0);
            host.Dispose(); Assert.Empty(fill.Children); Assert.Equal(3, dock.Children.Count);
            return Task.CompletedTask;
        });

        private static NavigationContext Context(IAppGrabber catalog, ICommandService commands, Settings settings, Action action) =>
            new(catalog, commands, settings, null, () => 800, () => false, action, (_, _) => action());

        [Fact]
        public Task FailedAttachmentRestoresHostBookkeepingAndLivePreviousRoots() => MenuSourcesTests.OnSta(() =>
        {
            var menu = new Menu(); using var host = new NavigationWidgetHost(menu, null, "secondary");
            var old = new MenuItem { Header = "Programs" }; var next = new MenuItem { Header = "Places" }; int released = 0;
            var prior = new[] { ("programs", "programs", (object)old, (Action)(() => released++)) };
            host.Reconcile(prior); bool fail = true;
            ((System.Collections.Specialized.INotifyCollectionChanged)menu.Items).CollectionChanged += (_, args) =>
            {
                if (fail && args.NewItems?.Contains(next) == true) { fail = false; throw new InvalidOperationException("synthetic attach failure"); }
            };
            Assert.Throws<AggregateException>(() => host.Reconcile(new[] { ("places", "places", (object)next, (Action)(() => { })) }));
            Assert.Same(old, Assert.Single(menu.Items.Cast<object>())); Assert.Same(menu, old.Parent); Assert.Equal(0, released);
            host.Reconcile(prior); Assert.Same(old, Assert.Single(menu.Items.Cast<object>()));
            host.Reconcile(new[] { ("places", "places", (object)next, (Action)(() => { })) });
            Assert.Same(next, Assert.Single(menu.Items.Cast<object>())); Assert.Equal(1, released); Assert.Equal("secondary", host.MonitorId);
            return Task.CompletedTask;
        });
        public class NoCalls : DispatchProxy
        {
            protected override object Invoke(MethodInfo method, object[] args) => throw new InvalidOperationException("Unexpected operation");
        }

        [Fact]
        public Task BothProgramsRootsUseTheSameDropPolicyAndRejectRevokedEvents() => MenuSourcesTests.OnSta(() =>
        {
            var catalog = DispatchProxy.Create<IAppGrabber, DropCatalog>(); var proxy = (DropCatalog)(object)catalog;
            var commands = DispatchProxy.Create<ICommandService, NoCalls>(); var context = Context(catalog, commands, new Settings(), () => { });
            var files = new DataObject(DataFormats.FileDrop, new[] { @"C:\Synthetic\Code.exe" });
            var app = new DataObject(typeof(ApplicationInfo), new ApplicationInfo { Path = @"C:\Synthetic\Firefox.exe" });
            Assert.Equal(DragDropEffects.Link, context.ProgramsDragEffects(files, DragDropEffects.None));
            Assert.Equal(DragDropEffects.Move, context.ProgramsDragEffects(app, DragDropEffects.Move));
            Assert.Equal(DragDropEffects.None, context.ProgramsDragEffects(new DataObject(), DragDropEffects.Copy));
            context.DropPrograms(files); context.DropPrograms(app); Assert.Equal(2, proxy.Adds);
            Assert.Equal(@"C:\Synthetic\Firefox.exe", proxy.Path); Assert.Equal(AppCategoryType.Uncategorized, proxy.Category);
            context.Revoke(); Assert.Equal(DragDropEffects.None, context.ProgramsDragEffects(app, DragDropEffects.Move));
            context.DropPrograms(files); context.DropPrograms(app); Assert.Equal(2, proxy.Adds);
            return Task.CompletedTask;
        });
        public class DropCatalog : DispatchProxy
        {
            internal int Adds; internal string Path; internal AppCategoryType Category;
            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (method.Name != "AddByPath") throw new InvalidOperationException();
                Adds++; Path = args[0] as string; Category = (AppCategoryType)args[1]; return null;
            }
        }
        [Fact]
        public Task StandaloneProgramsSelectionUsesExplicitImportedAndLocalizedPreferences() => MenuSourcesTests.OnSta(() =>
        {
            var categories = new CategoryList(); var imported = new Category("Imported"); var localized = new Category("制作");
            categories.Add(imported); categories.Add(localized);
            Assert.Same(imported, ProgramsMenu.PreferredCategory(categories, new Settings { DefaultProgramsCategory = "Imported" }));
            Assert.Same(localized, ProgramsMenu.PreferredCategory(categories, new Settings { DefaultProgramsCategory = "制作" }));
            Assert.Same(categories.First(category => category.ShowInMenu), ProgramsMenu.PreferredCategory(categories, null));
            return Task.CompletedTask;
        });
    }
}
