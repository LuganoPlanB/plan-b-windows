// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.MenuBar;
using PlanBDesktop.MenuBar.Commands;
using PlanBDesktop.MenuBar.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class MenuRendererTests
    {
        private static MenuDefinition Root(string id, params MenuReference[] items) => new(id, new(id), null, items);
        private static MenuDefinition Source(string id, string source) => new(id, new(), source, []);
        private static string Text(MenuItem item) => item.Header is TextBlock block ? block.Text : item.Header?.ToString();
        private static MenuItem[] Rows(MenuItem root) => root.Items.OfType<MenuItem>().ToArray();
        private static void Open(MenuItem root) => root.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, root));
        private static void Close(MenuItem root) => root.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuClosedEvent, root));
        private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        private static async Task Drain() => await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        private static IAppGrabber Catalog(out SourceCatalog proxy)
        {
            var value = DispatchProxy.Create<IAppGrabber, SourceCatalog>(); proxy = (SourceCatalog)(object)value;
            proxy.Source = new CategoryList(); return value;
        }
        private static MenuSources Sources(IAppGrabber catalog, Runtime commands, MenuSourceConfiguration configuration,
            Folders folders = null, ObservableCollection<object> windows = null) => new(new MenuCatalogSource(catalog), commands, commands, commands,
                configuration, folders ?? new(), (_, _) => Task.FromResult(new AppNameInput(ExecutableLeaf: "Code.exe")), new(), windows);
        private static MenuRenderer Renderer(Menu menu, Runtime commands, IAppGrabber catalog = null,
            Folders folders = null, ObservableCollection<object> windows = null, Func<MenuDefinition, bool, MenuItem> special = null,
            IReadOnlyList<(string Label, RoutedEventHandler Click)> extensions = null) =>
            new(menu, commands, commands, doc => Sources(catalog ?? Catalog(out _), commands, doc.Sources, folders, windows),
                special ?? ((_, _) => null), () => extensions ?? []);

        [Fact]
        public Task DefaultOrderExtensionsAndSeparatorsSurviveMissingCommandWithoutFixedIndexes() => MenuSourcesTests.OnSta(() =>
        {
            var commands = new Runtime();
            foreach (var reference in MenuDocument.Default.Roots[0].Items.Where(item => item.Kind == MenuReferenceKind.LegacyCommand && item.Target != "OpenWindowsSettings"))
                commands.Infos.Add(new(reference.Target));
            var menu = new Menu(); int extensionCalls = 0;
            using var renderer = Renderer(menu, commands, extensions: [("Extension_One", (_, _) => extensionCalls++), ("Extension Two", (_, _) => { })]);
            renderer.Render(MenuDocument.Default);
            var root = renderer.FindRoot("plan-b");
            Assert.Equal(new[] { "plan-b", "programs", "places" }, MenuDocument.Default.Roots.Select(item => item.Id));
            var labels = Rows(root).Select(Text).ToArray();
            Assert.Equal(new[] { "AboutPlanB", "CheckForUpdates", "OpenAppGrabber", "OpenPlanBSettings", "OpenControlPanel", "Extension_One", "Extension Two", "ShowRunDialog", "StartTaskManager", "ExitPlanB", "Sleep", "Hibernate", "Restart", "ShutDown", "Lock", "LogOff" }, labels);
            var visible = root.Items.OfType<UIElement>().Where(item => item.Visibility == Visibility.Visible).ToArray();
            Assert.IsNotType<Separator>(visible[0]); Assert.IsNotType<Separator>(visible[^1]);
            Assert.DoesNotContain(Enumerable.Range(1, visible.Length - 1), i => visible[i] is Separator && visible[i - 1] is Separator);
            Click(Rows(root)[5]); Assert.Equal(1, extensionCalls);
            commands.Infos[0].Change(available: false); Assert.Equal(Visibility.Collapsed, Rows(root)[0].Visibility);
            renderer.SourceVisibility("programs", false); Assert.Equal(Visibility.Collapsed, renderer.FindSource("programs").Visibility);
            renderer.SourceVisibility("programs", true); Assert.Equal(Visibility.Visible, renderer.FindSource("programs").Visibility);
            Assert.Same(root, renderer.MainRoot);
            return Task.CompletedTask;
        });

        [Fact]
        public Task RepeatedCommandsShareOneLiveSubscriptionAndEveryOccurrenceDispatchesOnce() => MenuSourcesTests.OnSta(() =>
        {
            var commands = new Runtime(); var info = new Info("shell.about"); commands.Infos.Add(info);
            var menu = new Menu(); var renderer = Renderer(menu, commands);
            var doc = new MenuDocument([Root("tools", new MenuReference(MenuReferenceKind.Command, info.Identifier), new(MenuReferenceKind.Command, info.Identifier))]);
            renderer.Render(doc); var root = renderer.FindRoot("tools");
            Assert.Equal(1, info.Subscribers); Assert.Equal(1, renderer.CommandSubscriptionCount);
            info.Change("Updated", false);
            Assert.All(Rows(root), item => { Assert.Equal("Updated", Text(item)); Assert.False(item.IsEnabled); Assert.Equal(Visibility.Visible, item.Visibility); });
            info.Change(available: true); foreach (var item in Rows(root)) Click(item);
            Assert.Equal(2, commands.Invocations); Assert.Same(root, renderer.FindRoot("tools"));
            renderer.Render(doc); Assert.Same(root, renderer.FindRoot("tools")); Assert.Equal(1, info.Subscribers);
            renderer.Dispose(); renderer.Dispose(); Assert.Equal(0, info.Subscribers);
            foreach (var item in Rows(root)) Click(item); Assert.Equal(2, commands.Invocations);
            using var recreated = Renderer(new Menu(), commands); recreated.Render(doc); Assert.Equal(1, info.Subscribers);
            return Task.CompletedTask;
        });

        [Fact]
        public Task UnchangedRootsSurviveOtherBranchesAndFailedReconciliationRestoresSubscriptions() => MenuSourcesTests.OnSta(() =>
        {
            var commands = new Runtime(); var info = new Info("shell.about"); commands.Infos.Add(info);
            var menu = new Menu(); var occupied = new MenuItem(); var other = new Menu(); other.Items.Add(occupied);
            using var renderer = Renderer(menu, commands, special: (definition, _) => definition.Id == "bad" ? occupied : null);
            var stable = Root("stable", new MenuReference(MenuReferenceKind.Command, info.Identifier));
            renderer.Render(new([stable, Root("other")])); var prior = renderer.FindRoot("stable");
            renderer.Render(new([stable, Root("other", new MenuReference(MenuReferenceKind.Command, info.Identifier))]));
            Assert.Same(prior, menu.Items[0]); Assert.Equal(1, info.Subscribers);
            var before = menu.Items.Cast<object>().ToArray();
            Assert.Throws<InvalidOperationException>(() => renderer.Render(new([stable, Root("new", new MenuReference(MenuReferenceKind.Command, info.Identifier)), Root("bad")])));
            Assert.Equal(before, menu.Items.Cast<object>()); Assert.Equal(1, info.Subscribers);
            Assert.Equal(2, renderer.RootCount); Click(Rows(prior)[0]); Assert.Equal(1, commands.Invocations);
            return Task.CompletedTask;
        });

        [Fact]
        public Task FailedPreparationReleasesNewCommandHandlersAndKeepsPreviousView() => MenuSourcesTests.OnSta(() =>
        {
            var commands = new Runtime(); var info = new Info("shell.about"); commands.Infos.Add(info);
            var menu = new Menu();
            using var renderer = Renderer(menu, commands, special: (definition, _) => definition.Id == "bad" ? throw new InvalidOperationException("synthetic") : null);
            renderer.Render(new([Root("stable")])); var prior = menu.Items[0];
            Assert.Throws<InvalidOperationException>(() => renderer.Render(new([Root("new", new MenuReference(MenuReferenceKind.Command, info.Identifier)), Root("bad")])));
            Assert.Same(prior, Assert.Single(menu.Items.Cast<object>())); Assert.Equal(0, info.Subscribers);
            return Task.CompletedTask;
        });

        [Fact]
        public Task NestedLegacySourcesTrackVisibilityAndNormalizeTheirParentSeparators() => MenuSourcesTests.OnSta(() =>
        {
            var runtime = new Runtime(); runtime.Infos.Add(new("shell.about")); int released = 0;
            var menu = new Menu();
            using var renderer = new MenuRenderer(menu, runtime, runtime, _ => throw new InvalidOperationException("Legacy source must use its real control factory"),
                (definition, _) => definition.Source is "programs" or "places" ? new MenuItem { Header = definition.Id, Items = { new MenuItem { Header = "Existing control" } } } : null,
                () => [], _ => released++);
            renderer.Render(new([Root("tools", new MenuReference(MenuReferenceKind.Command, "shell.about"), new(MenuReferenceKind.Separator),
                new(MenuReferenceKind.Submenu, "programs"), new(MenuReferenceKind.Separator), new(MenuReferenceKind.Submenu, "places"),
                new(MenuReferenceKind.Separator), new(MenuReferenceKind.Command, "shell.about")), Source("programs", "programs"), Source("places", "places")]));
            var root = renderer.FindRoot("tools"); var programs = Rows(root).Single(item => Text(item) == "programs"); var places = Rows(root).Single(item => Text(item) == "places");
            renderer.SourceVisibility("programs", false); renderer.SourceVisibility("places", false);
            Assert.Equal(Visibility.Collapsed, programs.Visibility); Assert.Equal(Visibility.Collapsed, places.Visibility);
            Assert.Equal(3, root.Items.OfType<UIElement>().Count(item => item.Visibility == Visibility.Visible));
            renderer.SourceVisibility("programs", true); Assert.Equal(Visibility.Visible, programs.Visibility);
            Assert.Equal(5, root.Items.OfType<UIElement>().Count(item => item.Visibility == Visibility.Visible));
            renderer.Dispose(); Assert.Equal(2, released); Assert.Equal(0, runtime.Infos[0].Subscribers);
            return Task.CompletedTask;
        });

        [Fact]
        public Task DirectReferencesUseSafeLiteralCaptionsAndBatchApplicationsWithoutWrapperSubmenus() => MenuSourcesTests.OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); var category = new Category("制作_工具"); proxy.Source.Add(category);
            var app = new ApplicationInfo { Path = @"C:\Apps\Code.exe", Target = @"C:\Apps\Code.exe", Name = "Budget-private-2026.xlsx" }; category.Add(app);
            _ = app.DisplayName; await CatalogApplicationNames.For(app).Pending;
            string id = MenuCatalogSource.ApplicationId(app); var commands = new Runtime { Apps = [id] };
            var config = new MenuSourceConfiguration([new("work", @"C:\Private\Docs", "Work_Files")]);
            var doc = new MenuDocument([Root("Tools_Underscore", new MenuReference(MenuReferenceKind.Application, id), new(MenuReferenceKind.Application, id),
                new(MenuReferenceKind.Category, MenuCatalogSource.CategoryId(category)), new(MenuReferenceKind.Folder, "work"))], config);
            using var renderer = Renderer(new Menu(), commands, catalog); renderer.Render(doc); var root = renderer.FindRoot("Tools_Underscore");
            Assert.Equal("Tools_Underscore", Text(root)); Open(root); await Drain(); var rows = Rows(root);
            Assert.Equal(new[] { "Code", "Code", "制作_工具", "Work_Files" }, rows.Select(Text));
            Assert.Empty(rows[0].Items); Assert.Equal("Code", AutomationProperties.GetName(rows[0]));
            Assert.Equal(1, commands.CatalogReads); Click(rows[0]); Assert.Equal(1, commands.Invocations);
            Assert.DoesNotContain(rows, item => Text(item).Contains("Budget-private"));
            Close(root); await Drain(); Click(rows[1]); Assert.Equal(1, commands.Invocations);
        });

        [Fact]
        public Task PopupCloseBeforeDeferredClickAdmitsAsyncFolderOnceAndKeepsItsPinLifetime() => MenuSourcesTests.OnSta(async () =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var folders = new Folders { Open = async token => { entered.TrySetResult(); await release.Task; Assert.False(token.IsCancellationRequested); return true; } };
            var config = new MenuSourceConfiguration([new("work", @"C:\Work")]);
            using var renderer = Renderer(new Menu(), new(), folders: folders);
            renderer.Render(new([Source("work", "folder:work")], config)); var root = renderer.FindRoot("work"); Open(root); await Drain();
            var row = Rows(root)[0]; Close(root); Click(row); Click(row);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); await Drain(); Assert.Equal(1, folders.Opens);
            release.TrySetResult(); await Drain(); Assert.Equal(0, folders.Active); Click(row); Assert.Equal(1, folders.Opens);
        });

        [Fact]
        public Task DirectApplicationReopenCannotTransferDeferredClickToANewBinding() => MenuSourcesTests.OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); var category = new Category("制作"); proxy.Source.Add(category);
            var app = new ApplicationInfo { Path = @"C:\Apps\Code.exe", Target = @"C:\Apps\Code.exe" }; category.Add(app);
            _ = app.DisplayName; await CatalogApplicationNames.For(app).Pending;
            var runtime = new Runtime { Apps = [MenuCatalogSource.ApplicationId(app)] };
            using var renderer = Renderer(new Menu(), runtime, catalog);
            renderer.Render(new([Root("apps", new MenuReference(MenuReferenceKind.Application, runtime.Apps[0]))]));
            var root = renderer.FindRoot("apps"); Open(root); await Drain(); var old = Rows(root)[0];
            Close(root); Open(root); Click(old); Assert.Equal(0, runtime.Invocations);
            await Drain(); var current = Rows(root)[0]; Assert.NotSame(old, current); Click(current); Assert.Equal(1, runtime.Invocations);
            Assert.True(category.Remove(app)); Assert.False(current.IsEnabled); Click(current); Assert.Equal(1, runtime.Invocations);
        });

        [Fact]
        public Task BackgroundAvailabilityAndChangedFolderDefinitionsRefreshOnlyTheirOwnedControls() => MenuSourcesTests.OnSta(async () =>
        {
            var runtime = new Runtime(); var info = new Info("shell.about"); runtime.Infos.Add(info); var folders = new Folders();
            using var renderer = Renderer(new Menu(), runtime, folders: folders);
            var stable = Root("tools", new MenuReference(MenuReferenceKind.Command, info.Identifier));
            renderer.Render(new([stable, Source("work", "folder:work")], new([new("work", @"C:\Work", "First_Work")])));
            var root = renderer.FindRoot("tools"); var folder = renderer.FindRoot("work"); Open(folder); await Drain(); var old = Rows(folder)[0];
            await Task.Run(() => info.Change("Background update", false)); await Drain(); Assert.False(Rows(root)[0].IsEnabled); Assert.Equal("Background update", Text(Rows(root)[0]));
            renderer.Render(new([stable, Source("work", "folder:work")], new([new("work", @"C:\Other", "Second_Work")])));
            Assert.Same(root, renderer.FindRoot("tools")); Assert.NotSame(folder, renderer.FindRoot("work"));
            Assert.Equal("Second_Work", Text(renderer.FindRoot("work"))); Click(old); Assert.Equal(0, folders.Opens);
            Open(renderer.FindRoot("work")); await Drain(); Click(Rows(renderer.FindRoot("work"))[0]); Assert.Equal(1, folders.Opens);
        });

        [Fact]
        public Task RapidCloseReopenRevokesOldRowsWithoutDrainingDispatcher() => MenuSourcesTests.OnSta(async () =>
        {
            var folders = new Folders(); var config = new MenuSourceConfiguration([new("work", @"C:\Work")]);
            using var renderer = Renderer(new Menu(), new(), folders: folders); renderer.Render(new([Source("work", "folder:work")], config));
            var root = renderer.FindRoot("work"); Open(root); await Drain(); var old = Rows(root)[0];
            Close(root); Open(root); Click(old); Assert.Equal(0, folders.Opens);
            await Drain(); Click(Rows(root)[0]); Assert.Equal(1, folders.Opens);
            Close(root); await Drain(); Assert.Equal(0, folders.Active);
        });

        [Fact]
        public Task TruncatedFolderKeepsUsefulRowsAndShowsAnAccessibleLimitNotice() => MenuSourcesTests.OnSta(async () =>
        {
            var folders = new Folders { Limited = true };
            using var renderer = Renderer(new Menu(), new(), folders: folders);
            renderer.Render(new([Source("work", "folder:work")], new([new("work", @"C:\Work")])));
            var root = renderer.FindRoot("work"); Open(root); await Drain(); var rows = Rows(root);
            Assert.Equal(3, rows.Length); Assert.True(rows[0].IsEnabled); Assert.True(rows[1].IsEnabled);
            Assert.False(rows[2].IsEnabled); Assert.Equal(PlanBDesktop.Common.Localization.DisplayString.sMenus_Limited, Text(rows[2]));
            Click(rows[0]); Assert.Equal(1, folders.Opens);
        });

        [Fact]
        public Task ActiveSelectionSurvivesReopenButOldSiblingAndOldAncestorCannotAdmitAnotherAction() => MenuSourcesTests.OnSta(async () =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var folders = new Folders { Open = async token => { entered.TrySetResult(); await release.Task; Assert.False(token.IsCancellationRequested); return true; } };
            using var renderer = Renderer(new Menu(), new(), folders: folders);
            renderer.Render(new([Source("work", "folder:work")], new([new("work", @"C:\Work")])));
            var root = renderer.FindRoot("work"); Open(root); await Drain(); var oldRootOpen = Rows(root)[0]; var child = Rows(root)[1];
            Open(child); await Drain(); var childOpen = Rows(child)[0]; Close(child); Close(root); Click(childOpen);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); Open(root); Click(oldRootOpen); Click(childOpen); await Drain(); Assert.Equal(1, folders.Opens);
            release.TrySetResult(); await Drain(); Assert.Equal(0, folders.Active);
        });

        [Fact]
        public Task WindowInvalidationLeavesUnrelatedFolderAndCollectionsOpeningsLive() => MenuSourcesTests.OnSta(async () =>
        {
            var windows = new ObservableCollection<object>(); var folders = new Folders(); var catalog = Catalog(out _); var commands = new Runtime();
            using var source = Sources(catalog, commands, new([new("work", @"C:\Work")], collections: [new("selected", "Editors", [])]), folders, windows);
            using var folder = await source.OpenAsync(new("folder", "work")); using var choices = await source.OpenAsync(new("collections"));
            using var running = await source.OpenAsync(new("running")); windows.Add(new object());
            Assert.True(running.Token.IsCancellationRequested); Assert.False(folder.Token.IsCancellationRequested); Assert.False(choices.Token.IsCancellationRequested);
            Assert.True(await folder.Rows[0].ActivateAsync()); Assert.Equal(1, folders.Opens);
            using var selected = await source.OpenAsync(choices.Rows[0].Children); Assert.Null(selected.Status);
        });

        [Fact]
        public Task RunningBranchInvalidationDisablesOldRowsAndReopensAtASafeBoundary() => MenuSourcesTests.OnSta(async () =>
        {
            var windows = new ObservableCollection<object>(); var runtime = new Runtime
            { Windows = [new("window." + new string('b', 32), new object())] };
            using var renderer = Renderer(new Menu(), runtime, windows: windows); renderer.Render(new([Source("running", "running")]));
            var root = renderer.FindSource("running"); Open(root); await Drain(); var row = Assert.Single(Rows(root));
            Assert.Equal("Code", Text(row)); Assert.True(row.IsEnabled);
            runtime.Windows = []; windows.Add(new object()); Assert.False(row.IsEnabled); Click(row); Assert.Equal(0, runtime.Invocations);
            Close(root); Open(root); await Drain(); Assert.False(Assert.Single(Rows(root)).IsEnabled);
        });

        [Fact]
        public Task DisposeCancelsActiveAsyncFolderAndLateEnumerationCannotPublishAfterClose() => MenuSourcesTests.OnSta(async () =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var folders = new Folders { Open = async token => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); return true; } };
            var renderer = Renderer(new Menu(), new(), folders: folders); renderer.Render(new([Source("work", "folder:work")], new([new("work", @"C:\Work")])));
            var root = renderer.FindRoot("work"); Open(root); await Drain(); Click(Rows(root)[0]); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            renderer.Dispose(); await Drain(); Assert.Equal(0, folders.Active);
            var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            folders = new Folders { Read = async token => { reading.TrySetResult(); await release.Task; } };
            using var next = Renderer(new Menu(), new(), folders: folders); next.Render(new([Source("work", "folder:work")], new([new("work", @"C:\Work")])));
            root = next.FindRoot("work"); Open(root); await reading.Task; Close(root); await Drain(); release.TrySetResult(); await Drain();
            Assert.Equal(0, folders.Opens); Assert.False(Assert.Single(Rows(root)).IsEnabled);
        });

        [Fact]
        public Task BindingUsesOnlyNeededInventoriesAndAgreesWithVisibleCategoriesAndLocalPlaces() => MenuSourcesTests.OnSta(() =>
        {
            var catalog = Catalog(out var proxy); var commands = new Runtime(); commands.Infos.Add(new("shell.about"));
            for (int i = 0; i < 130; i++) proxy.Source.Add(new Category("Synthetic " + i));
            Assert.Null(MenuConfigurationIntegration.Validate(new([Root("tools", new MenuReference(MenuReferenceKind.Command, "shell.about"))]), commands, catalog, commands, commands));
            Assert.Equal(0, commands.CatalogReads);
            commands.IsStarted = false;
            Assert.Equal("command-registry-unavailable", MenuConfigurationIntegration.Validate(new([Root("tools")]), commands, catalog, commands, commands).Code);
            commands.IsStarted = true; proxy.Source = new CategoryList();
            var shown = new Category("Shown"); var hidden = new Category("Hidden") { ShowInMenu = false }; var quick = new Category("Quick") { Type = AppCategoryType.QuickLaunch };
            proxy.Source.Add(shown); proxy.Source.Add(hidden); proxy.Source.Add(quick);
            Assert.Null(MenuConfigurationIntegration.Validate(new([Root("tools", new MenuReference(MenuReferenceKind.Category, MenuCatalogSource.CategoryId(shown)))]), commands, catalog, commands, commands));
            foreach (var category in new[] { hidden, quick })
                Assert.NotNull(MenuConfigurationIntegration.Validate(new([Root("tools", new MenuReference(MenuReferenceKind.Category, MenuCatalogSource.CategoryId(category)))]), commands, catalog, commands, commands));
            foreach (string id in MenuSources.PlaceIds)
                Assert.Null(MenuConfigurationIntegration.Validate(new([Root("tools", new MenuReference(MenuReferenceKind.Folder, id))]), commands, catalog, commands, commands));
            return Task.CompletedTask;
        });

        [Fact]
        public void ProgramsHotkeyInfoRaisesAvailabilityNotificationOnlyWhenChanged()
        {
            var info = new ToggleProgramsMenuCommandInfo(); int changes = 0;
            info.PropertyChanged += (_, args) => { Assert.Equal(nameof(info.IsAvailable), args.PropertyName); changes++; };
            info.IsAvailable = true; info.IsAvailable = true; info.IsAvailable = false;
            Assert.Equal(2, changes);
            var previous = MenuConfigurationState.Current; var settings = new Settings();
            MenuConfigurationState.Stage(MenuDocument.Default);
            using var command = new ToggleProgramsMenuCommand(Array.Empty<IWindowService>(), settings);
            try
            {
                Assert.True(command.Info.IsAvailable); Assert.False(command.Execute());
                MenuConfigurationState.Stage(new([Root("only")]));
                foreach (var notification in MenuConfigurationState.Notifications()) notification.Run(settings);
                Assert.False(command.Info.IsAvailable);
                settings.EnableProgramsMenu = false; MenuConfigurationState.Stage(MenuDocument.Default);
                foreach (var notification in MenuConfigurationState.Notifications()) notification.Run(settings);
                Assert.False(command.Info.IsAvailable); settings.EnableProgramsMenu = true;
                Assert.True(command.Info.IsAvailable);
            }
            finally { MenuConfigurationState.Stage(previous); }
        }

        [Theory]
        [InlineData(true, false, false, true, 1)]
        [InlineData(false, false, false, true, 0)]
        [InlineData(true, true, false, true, 0)]
        [InlineData(true, false, true, true, 0)]
        [InlineData(true, false, false, false, 0)]
        public Task ProgramsLaunchBoundaryRecordsOnlySuccessfulReplayableConsentGeneration(bool success, bool clear, bool shortcut, bool enabled, int expected) => MenuSourcesTests.OnSta(() =>
        {
            var history = MenuRecentApplications.Session; history.Disable(); if (enabled) history.Enable();
            var catalog = Catalog(out var proxy);
            var app = new ApplicationInfo { Path = shortcut ? @"C:\Private\link.lnk" : @"C:\Apps\Code.exe", Target = @"C:\Apps\Code.exe" };
            var runtime = new Runtime { Apps = [MenuCatalogSource.ApplicationId(app)] };
            using var integration = new MenuConfigurationIntegration(runtime, catalog, runtime, runtime, () => { });
            try
            {
                int dispatches = 0;
                integration.LaunchProgram(catalog, app, original =>
                { Assert.Same(app, original); dispatches++; if (clear) history.Clear(); return success; });
                Assert.Equal(1, dispatches); Assert.Equal(expected, history.Read().Count);
                history.Clear(); integration.LaunchProgram(catalog, app); Assert.Equal(1, proxy.Launches); Assert.Empty(history.Read());
                integration.LaunchProgram(catalog, null); Assert.Equal(1, proxy.Launches);
            }
            finally { history.Disable(); }
            return Task.CompletedTask;
        });

        [Fact]
        public Task LateStartupBindingIsRegisteredBeforeCompletionAndRejectsFailedRegistryWithoutPublication() => MenuSourcesTests.OnSta(() =>
        {
            var catalog = Catalog(out _); var runtime = new Runtime(); runtime.Infos.Add(new("shell.about"));
            var oldAliases = ApplicationAliases.Current; var oldMenus = MenuConfigurationState.Current;
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new InvalidOperationException());
            var document = new MenuDocument([Root("tools", new MenuReference(MenuReferenceKind.Command, "shell.about"))]);
            var candidate = new DesktopConfigurationCandidate(new(Labels: new(false)), Menus: document, Aliases: AppNameAliases.Empty);
            int completed = 0;
            using var integration = new MenuConfigurationIntegration(runtime, catalog, runtime, runtime, () =>
            {
                completed++; Assert.True(MenuConfigurationState.BindingReady);
                owner.PendingStartupCandidate = candidate;
                var error = owner.CompleteStartupCandidate();
                if (runtime.IsStarted) Assert.Null(error); else Assert.Equal("command-registry-unavailable", error.Code);
            });
            try
            {
                runtime.IsStarted = false; integration.CompleteStartup();
                Assert.Same(oldMenus, MenuConfigurationState.Current); Assert.Same(oldAliases, ApplicationAliases.Current); Assert.True(owner.Effective.ShowTaskbarLabels);
                runtime.IsStarted = true; integration.CompleteStartup(); Assert.Equal(2, completed);
                Assert.Same(document, MenuConfigurationState.Current); Assert.False(owner.Effective.ShowTaskbarLabels);
            }
            finally { MenuConfigurationState.Stage(oldMenus); ApplicationAliases.Publish(oldAliases); }
            return Task.CompletedTask;
        });

        private sealed class Info(string id) : IPlanBCommandInfo, INotifyPropertyChanged
        {
            private PropertyChangedEventHandler changed;
            internal int Subscribers;
            public string Identifier { get; } = id;
            public string Description => "Synthetic action";
            public string Label { get; private set; } = id;
            public bool IsAvailable { get; private set; } = true;
            public IReadOnlyCollection<PlanBCommandParameter> Parameters => [];
            public event PropertyChangedEventHandler PropertyChanged { add { changed += value; Subscribers++; } remove { changed -= value; Subscribers--; } }
            internal void Change(string label = null, bool? available = null)
            {
                if (label != null) Label = label; if (available.HasValue) IsAvailable = available.Value;
                changed?.Invoke(this, new(null));
            }
        }
        private sealed class Runtime : ICommandService, ICommandRegistryState, IConfigurableActionService, IConfigurableActionPresentation, IConfigurableActionTargets, IWindowActionInventory
        {
            internal readonly List<Info> Infos = new(); internal int Invocations, CatalogReads; internal string[] Apps = [];
            internal WindowActionReference[] Windows = [];
            public bool IsStarted { get; set; } = true;
            public IReadOnlyCollection<IPlanBCommandInfo> Commands => Infos;
            public IReadOnlyCollection<ActionDescriptor> Descriptors => Infos.Select(info => new ActionDescriptor(info.Identifier, ActionScope.Shell, false, [])).ToArray();
            public IPlanBCommandInfo GetCommandInfo(string id) => Infos.FirstOrDefault(info => info.Identifier == id);
            public bool Validate(ActionRequest request) => request.Id == "catalog.launch" ? Apps.Contains(request.Context.Target) :
                request.Id == "window.activate" ? CanActivate(request.Context.Target) : Infos.Any(info => info.Identifier == request.Id && info.IsAvailable);
            public bool Invoke(ActionRequest request) { if (!Validate(request)) return false; Invocations++; return true; }
            public bool InvokeCommand(string id, params (string name, object value)[] args) { if (!Infos.Any(info => info.Identifier == id && info.IsAvailable)) return false; Invocations++; return true; }
            public void Start() { } public void Dispose() { }
            public event EventHandler<CommandInvokedEventArgs> CommandInvoked { add { } remove { } }
            public IReadOnlyCollection<string> CatalogReferences { get { CatalogReads++; return Apps; } }
            public IReadOnlyCollection<string> WindowReferences => Windows.Select(window => window.Reference).ToArray();
            public IReadOnlyList<WindowActionReference> CaptureWindowReferences() => Windows;
            public bool CanLaunch(string id) => Apps.Contains(id);
            public bool CanActivate(string id) => Windows.Any(window => window.Reference == id);
            public bool Launch(string id, Func<bool> admission) => false;
            public bool Activate(string id, Func<bool> admission) => false;
        }
        private sealed class Folders : IMenuFolderSource
        {
            internal Func<CancellationToken, Task> Read;
            internal Func<CancellationToken, Task<bool>> Open;
            internal int Opens, Active; internal bool Limited;
            public async Task<MenuFolderSnapshot> ReadAsync(string path, MenuFolderToken expected, CancellationToken token)
            {
                if (Read != null) await Read(token);
                return new(new(path, "original"), [new("Child", new(path + "\\Child", "original"))], Limited);
            }
            public async Task<bool> OpenAsync(MenuFolderToken folder, Func<string, bool> callback, CancellationToken token)
            {
                Opens++; Active++;
                try { return Open == null || await Open(token); }
                finally { Active--; }
            }
        }
    }
}
