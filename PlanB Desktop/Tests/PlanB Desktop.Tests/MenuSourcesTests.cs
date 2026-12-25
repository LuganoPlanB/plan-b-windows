// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.MenuBar;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class MenuSourcesTests
    {
        private static readonly string App = "catalog." + new string('a', 64);
        private static readonly string Window = "window." + new string('b', 32);
        internal static async Task OnSta(Func<Task> test)
        {
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher dispatcher = null;
            var thread = new Thread(() =>
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
                        await test();
                        completed.TrySetResult();
                    }
                    catch (Exception error) { completed.TrySetException(error); }
                    finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
                }));
                Dispatcher.Run();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            try { await completed.Task.WaitAsync(TimeSpan.FromSeconds(30)); }
            finally
            {
                if (dispatcher != null && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                Assert.True(await Task.Run(() => thread.Join(TimeSpan.FromSeconds(10))));
            }
        }
        private static IAppGrabber Catalog(out SourceCatalog proxy)
        {
            var result = DispatchProxy.Create<IAppGrabber, SourceCatalog>(); proxy = (SourceCatalog)(object)result;
            proxy.Source = new CategoryList(); return result;
        }
        private static async Task<ApplicationInfo> Add(CategoryList list, string target = @"C:\Apps\Code.exe", string path = @"C:\Apps\Code.exe")
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var category = new Category("制作"); list.Add(category);
            var app = new ApplicationInfo { Path = path, Target = target, Name = "Budget-private-2026.xlsx" }; category.Add(app);
            _ = app.AccessibleName; await CatalogApplicationNames.For(app).Pending;
            Assert.True(dispatcher.CheckAccess());
            return app;
        }
        private static MenuSources Service(IAppGrabber catalog, Actions actions = null, Folders folders = null,
            MenuSourceConfiguration configuration = null, MenuRecentApplications recent = null,
            Func<object, CancellationToken, Task<AppNameInput>> read = null, ObservableCollection<object> windows = null) =>
            new(new MenuCatalogSource(catalog), actions ?? new(), actions ?? new(), actions ?? new(), configuration ?? MenuSourceConfiguration.Empty,
                folders ?? new(), read ?? ((_, _) => Task.FromResult(new AppNameInput(ExecutableLeaf: "Code.exe"))), recent ?? new(), windows);
        [Fact]
        public Task EmptyCatalogIsReadOnlyAndNeverRequestsMutatingGetters() => OnSta(async () =>
        {
            var catalog = Catalog(out var proxy);
            using var source = Service(catalog);
            using var programs = await source.OpenAsync(new("programs"));
            Assert.Empty(programs.Rows); Assert.Single(proxy.Source);
            Assert.Equal(0, proxy.Launches);
            Assert.Empty(source.CategoryIds);
            using var collections = await source.OpenAsync(new("collections")); Assert.Empty(collections.Rows);
            using var bookmarks = await source.OpenAsync(new("bookmarks")); Assert.Empty(bookmarks.Rows);
        });
        [Fact]
        public Task ProgramsRetainExactOriginalActionAndRejectRetargetRemovalReaddAndClosedPopups() => OnSta(async () =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var catalog = Catalog(out var proxy); var app = await Add(proxy.Source, path: @"C:\Private\misleading.lnk");
            using var source = Service(catalog);
            using var programs = await source.OpenAsync(new("programs"));
            Assert.Equal("制作", Assert.Single(programs.Rows).Label);
            using var category = await source.OpenAsync(programs.Rows[0].Children);
            Assert.Equal("Code", Assert.Single(category.Rows).Label);
            Assert.Equal(0, proxy.Launches);
            Assert.True(await category.Rows[0].ActivateAsync()); Assert.Same(app, proxy.Launched);
            app.Target = @"C:\Apps\Other.exe";
            Assert.False(await category.Rows[0].ActivateAsync()); Assert.Equal(1, proxy.Launches);
            app.Target = @"C:\Apps\Code.exe";
            _ = app.DisplayName; await CatalogApplicationNames.For(app).Pending;
            Assert.True(dispatcher.CheckAccess());
            var owner = app.Category;
            using var fresh = await source.OpenAsync(new("category", MenuCatalogSource.CategoryId(owner)));
            Assert.True(await fresh.Rows[0].ActivateAsync()); Assert.Equal(2, proxy.Launches);
            using var catalogLifetime = new MenuCatalogSource(catalog);
            var captured = catalogLifetime.Capture(app);
            Assert.True(owner.Remove(app));
            Assert.DoesNotContain(owner, item => ReferenceEquals(item, app));
            Assert.Null(app.Category);
            owner.Add(app);
            Assert.Same(owner, app.Category);
            Assert.Single(owner, item => ReferenceEquals(item, app));
            Assert.Equal(@"C:\Apps\Code.exe", app.Target);
            Assert.Equal(@"C:\Private\misleading.lnk", app.Path);
            Assert.True(fresh.Token.IsCancellationRequested);
            Assert.False(captured().Dispatched);
            Assert.False(await fresh.Rows[0].ActivateAsync()); Assert.Equal(2, proxy.Launches);
            using var current = await source.OpenAsync(new("category", MenuCatalogSource.CategoryId(owner)));
            Assert.True(await current.Rows[0].ActivateAsync()); Assert.Equal(3, proxy.Launches);
            using var closed = await source.OpenAsync(new("categories")); closed.Dispose();
            Assert.False(await closed.Rows[0].ActivateAsync());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.OpenAsync(closed.Rows[0].Children));
        });
        [Fact]
        public Task ConfiguredCollectionsAreExplicitAndUnavailableAppsNeverDispatch() => OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); var app = await Add(proxy.Source);
            string id = MenuCatalogSource.ApplicationId(app);
            var actions = new Actions { Apps = new[] { id } };
            var configuration = new MenuSourceConfiguration(collections: new[] { new MenuCollectionDefinition("selected", "Editors", new[] { id }) });
            using var source = Service(catalog, actions, configuration: configuration);
            using var choices = await source.OpenAsync(new("collections"));
            Assert.Equal("Editors", Assert.Single(choices.Rows).Label);
            using var selected = await source.OpenAsync(choices.Rows[0].Children);
            Assert.Equal(1, actions.CatalogReads);
            Assert.True(await Assert.Single(selected.Rows).ActivateAsync()); Assert.Equal(1, actions.Invocations);
            actions.Apps = [];
            Assert.False(await selected.Rows[0].ActivateAsync());
            using var unavailable = await source.OpenAsync(choices.Rows[0].Children);
            Assert.False(unavailable.Rows[0].Available); Assert.False(await unavailable.Rows[0].ActivateAsync());
            Assert.Equal(1, actions.Invocations); Assert.Equal(0, proxy.Launches);
        });
        [Fact]
        public Task BookmarksChooseLazyRootsAndOpenOnlyOnExplicitActivation() => OnSta(async () =>
        {
            var catalog = Catalog(out _); var folders = new Folders();
            var configuration = new MenuSourceConfiguration(new[] { new MenuFolderDefinition("work", @"C:\Work") },
                bookmarks: new[] { new MenuBookmarkDefinition("selected", "Workspace", "work") });
            using var source = Service(catalog, folders: folders, configuration: configuration);
            using var bookmarks = await source.OpenAsync(new("bookmarks"));
            Assert.Equal("Workspace", Assert.Single(bookmarks.Rows).Label); Assert.Equal(0, folders.Reads);
            using var root = await source.OpenAsync(bookmarks.Rows[0].Children);
            Assert.Equal(1, folders.Reads); Assert.Equal(0, folders.Opens); Assert.Equal(2, root.Rows.Count);
            Assert.True(await root.Rows[0].ActivateAsync()); Assert.Equal(1, folders.Opens);
            using var child = await source.OpenAsync(root.Rows[1].Children); Assert.Equal(2, folders.Reads);
            Assert.True(await child.Rows[0].ActivateAsync()); Assert.Equal(2, folders.Opens);
            folders.Revision = "replaced"; Assert.False(await root.Rows[0].ActivateAsync());
        });
        [Fact]
        public Task FolderFailuresDepthEscapesAndUnknownSourcesHaveOpaqueStatuses() => OnSta(async () =>
        {
            var catalog = Catalog(out _); var folders = new Folders { Fail = true };
            var configuration = new MenuSourceConfiguration(new[] { new MenuFolderDefinition("work", @"C:\Work") });
            using var source = Service(catalog, folders: folders, configuration: configuration);
            foreach (var request in new[] { new MenuSourceRequest("folder", "missing"), new("folder", "work", Depth: 9),
                new("folder", "work", new(@"C:\Private\Docs", "x")), new("folder", "work"), new("unknown") })
            {
                using var result = await source.OpenAsync(request);
                Assert.Empty(result.Rows); Assert.NotNull(result.Status); Assert.DoesNotContain("Private", result.Status);
            }
            Assert.Equal(1, folders.Reads);
        });
        [Fact]
        public Task ClosingDuringEnumerationRejectsLateCompletionAndDisposalRevokesEveryRow() => OnSta(async () =>
        {
            var catalog = Catalog(out _); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var folders = new Folders { Read = async _ => { entered.SetResult(); await release.Task; } };
            using var source = Service(catalog, folders: folders, configuration: new(new[] { new MenuFolderDefinition("work", @"C:\Work") }));
            using var cancel = new CancellationTokenSource();
            var work = source.OpenAsync(new("folder", "work"), cancel.Token);
            try { await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); cancel.Cancel(); }
            finally { release.TrySetResult(); }
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal(0, folders.Active);
            source.Dispose(); source.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => source.OpenAsync(new("bookmarks")));
        });
        [Fact]
        public Task RunningSourceUsesSafeMetadataAndExistingWindowContextRevocation() => OnSta(async () =>
        {
            var catalog = Catalog(out _); var actions = new Actions { Windows = new[] { new WindowActionReference(Window, new object()) } };
            var windows = new ObservableCollection<object>();
            using var source = Service(catalog, actions, windows: windows);
            using var result = await source.OpenAsync(new("running"));
            Assert.Equal(2, actions.WindowReads); Assert.Equal(0, actions.WindowProbes);
            Assert.Equal("Code", Assert.Single(result.Rows).Label); Assert.Equal(0, actions.Invocations);
            Assert.True(await result.Rows[0].ActivateAsync()); Assert.Equal(1, actions.Invocations);
            actions.Windows = []; Assert.False(await result.Rows[0].ActivateAsync());
            windows.Add(new object()); Assert.True(result.Token.IsCancellationRequested);
            Assert.False(await result.Rows[0].ActivateAsync());
        });
        [Fact]
        public Task WindowChangesDuringMetadataReadCancelLateRowsAndDrainBoundedReaders() => OnSta(async () =>
        {
            var catalog = Catalog(out _); var actions = new Actions { Windows = Enumerable.Range(0, 20).Select(i => new WindowActionReference("window." + i.ToString("x32"), new object())).ToArray() };
            var windows = new ObservableCollection<object>();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int active = 0, maximum = 0;
            using var source = Service(catalog, actions, windows: windows, read: async (_, _) =>
            {
                int count = Interlocked.Increment(ref active); maximum = Math.Max(maximum, count); if (count == 8) entered.TrySetResult();
                try { await release.Task; return new(ExecutableLeaf: "Code.exe", ProductName: "Budget-private-2026.xlsx"); }
                finally { Interlocked.Decrement(ref active); }
            });
            var work = source.OpenAsync(new("running"));
            try { await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); windows.Add(new object()); }
            finally { release.TrySetResult(); }
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal(8, maximum); Assert.Equal(0, active);
        });
        [Fact]
        public Task RecentControlsShareConsentAcrossBarsAndClearRevokesInflightRecording() => OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); var app = await Add(proxy.Source); string id = MenuCatalogSource.ApplicationId(app);
            var actions = new Actions { Apps = new[] { id } }; var history = new MenuRecentApplications();
            using var first = Service(catalog, actions, recent: history); using var second = Service(catalog, actions, recent: history);
            using var disabled = await first.OpenAsync(new("recent")); Assert.Single(disabled.Rows); Assert.False(history.Enabled);
            Assert.True(await disabled.Rows[0].ActivateAsync()); Assert.True(history.Enabled);
            using var appRows = await second.OpenAsync(new("application", id)); Assert.True(await appRows.Rows[0].ActivateAsync());
            using var recent = await first.OpenAsync(new("recent")); Assert.Equal(3, recent.Rows.Count); Assert.Equal("Code", recent.Rows[0].Label);
            Assert.True(await recent.Rows[1].ActivateAsync()); Assert.Empty(history.Read());
            Assert.False(await recent.Rows[0].ActivateAsync());
            using var current = await second.OpenAsync(new("recent")); Assert.Equal(2, current.Rows.Count);
            Assert.True(await current.Rows[1].ActivateAsync()); Assert.False(history.Enabled); Assert.Empty(history.Read());
        });
        [Fact]
        public Task SourceCloseAndAliasRefreshReleaseSubscriptionsAndNeverPublishRawLabels() => OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); await Add(proxy.Source);
            var previous = ApplicationAliases.Current;
            using var source = Service(catalog);
            int changes = 0; source.Changed += (_, _) => changes++;
            using var result = await source.OpenAsync(new("category", MenuCatalogSource.CategoryId(proxy.Source[1])));
            try
            {
                ApplicationAliases.Publish(new(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
                Assert.True(result.Token.IsCancellationRequested);
                using var refreshed = await source.OpenAsync(new("category", MenuCatalogSource.CategoryId(proxy.Source[1])));
                Assert.Equal("Editor", refreshed.Rows[0].Label);
                source.Dispose(); int before = changes;
                proxy.Source.Add(new Category("Other")); ApplicationAliases.Publish(previous);
                Assert.Equal(before, changes);
            }
            finally { ApplicationAliases.Publish(previous); }
        });

        [Fact]
        public void ImportedCatalogMenuRetainsBytesTargetsAndSelectedOriginalObjects()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                string directory = Path.Combine(Path.GetTempPath(), "PlanB-Menu-Catalog-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
                try
                {
                    string path = Path.Combine(directory, "catalog.xml");
                    const string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'/><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作' ShowInMenu='True'><Application AllowRunAsAdmin='False'><Name>Budget-private-2026.xlsx</Name><Path>C:\\Private\\misleading.lnk</Path><Target>C:\\Apps\\Code.exe</Target></Application></Category></CategoryList>";
                    File.WriteAllText(path, xml); File.WriteAllText(path + ".bak", xml);
                    using var catalog = new AppGrabberService(path);
                    var app = catalog.CategoryList.SelectMany(c => c).First(a => a.Target == @"C:\Apps\Code.exe");
                    _ = app.DisplayName; CatalogApplicationNames.For(app).Pending.GetAwaiter().GetResult();
                    ApplicationInfo launched = null;
                    var actions = new Actions();
                    using var source = new MenuSources(new MenuCatalogSource(catalog, item => launched = item), actions, actions, actions,
                        MenuSourceConfiguration.Empty, new Folders(), (_, _) => Task.FromResult(new AppNameInput()), new());
                    using var roots = source.OpenAsync(new("programs")).GetAwaiter().GetResult();
                    using var applications = source.OpenAsync(Assert.Single(roots.Rows).Children).GetAwaiter().GetResult();
                    Assert.Equal("Code", Assert.Single(applications.Rows).Label);
                    Assert.True(applications.Rows[0].ActivateAsync().GetAwaiter().GetResult()); Assert.Same(app, launched);
                    Assert.Equal(@"C:\Private\misleading.lnk", launched.Path);
                    Assert.Equal(xml, File.ReadAllText(path)); Assert.Equal(xml, File.ReadAllText(path + ".bak"));
                    Assert.Equal(2, Directory.GetFiles(directory).Length);
                    int attempts = 0, errors = 0;
                    Assert.True(catalog.LaunchProgramWithOutcome(app, (_, _, _) => { attempts++; return true; }, _ => throw new Exception(), () => errors++));
                    Assert.Equal(1, attempts);
                    attempts = 0;
                    Assert.False(catalog.LaunchProgramWithOutcome(app, (_, _, _) => { attempts++; return false; }, _ => throw new Exception(), () => errors++));
                    Assert.Equal(2, attempts); Assert.Equal(1, errors);
                    attempts = 0;
                    Assert.True(catalog.LaunchProgramWithOutcome(app, (_, _, _) => ++attempts == 2, _ => throw new Exception(), () => errors++));
                    Assert.Equal(2, attempts); Assert.Equal(1, errors);
                    Assert.False(catalog.LaunchProgramWithOutcome(null, (_, _, _) => throw new Exception(), _ => throw new Exception(), () => errors++));
                }
                catch (Exception error) { failure = error; }
                finally { Directory.Delete(directory, true); }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [Fact]
        public Task MissingGroupsOverlargeRunningInventoriesAndProductionFactoryAreInert() => OnSta(async () =>
        {
            var catalog = Catalog(out _); var actions = new Actions { Windows = Enumerable.Range(0, 257).Select(i => new WindowActionReference("window." + i.ToString("x32"), new object())).ToArray() };
            using var source = Service(catalog, actions);
            foreach (var request in new[] { new MenuSourceRequest("category", "missing"), new("collection", "missing"), new("running") })
            { using var result = await source.OpenAsync(request); Assert.Empty(result.Rows); Assert.NotNull(result.Status); }
            actions.Windows = new[] { new WindowActionReference(Window, new object()) };
            using var production = new MenuSources(catalog, actions, actions, MenuSourceConfiguration.Empty, System.Windows.Threading.Dispatcher.CurrentDispatcher, null);
            using var running = await production.OpenAsync(new("running")); Assert.Equal("Application", Assert.Single(running.Rows).Label);
            using var places = await production.OpenAsync(new("places")); Assert.All(places.Rows, row => Assert.NotNull(row.Children));
            Assert.Contains("place.home", production.FolderIds);
            Assert.Equal(0, actions.Invocations);
        });

        [Theory]
        [InlineData(true, false, false, 1)]
        [InlineData(false, false, false, 0)]
        [InlineData(true, true, false, 0)]
        [InlineData(true, false, true, 0)]
        public Task ProgramsHistoryRequiresActualSuccessSafeReplayAndUnchangedConsent(bool success, bool clear, bool shortcut, int expected) => OnSta(async () =>
        {
            var catalog = Catalog(out var proxy);
            var app = await Add(proxy.Source, path: shortcut ? @"C:\Private\shortcut.lnk" : @"C:\Apps\Code.exe");
            var history = new MenuRecentApplications(); history.Enable();
            var actions = new Actions { Apps = new[] { MenuCatalogSource.ApplicationId(app) } };
            using var source = new MenuSources(new MenuCatalogSource(catalog, tryLaunch: _ => { if (clear) history.Clear(); return success; }),
                actions, actions, actions, MenuSourceConfiguration.Empty, new Folders(), (_, _) => Task.FromResult(new AppNameInput()), history);
            using var programs = await source.OpenAsync(new("programs"));
            using var rows = await source.OpenAsync(programs.Rows[0].Children);
            Assert.True(await rows.Rows[0].ActivateAsync());
            Assert.Equal(expected, history.Read().Count);
        });

        [Fact]
        public Task DuplicateLiveApplicationsHaveNeutralStableOrdinals() => OnSta(async () =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var catalog = Catalog(out var proxy); var first = await Add(proxy.Source);
            Assert.True(dispatcher.CheckAccess());
            var second = new ApplicationInfo { Path = @"C:\Other\Code.exe", Target = @"C:\Other\Code.exe", Name = "tab-CANARY" };
            proxy.Source[1].Add(second); _ = second.DisplayName; await CatalogApplicationNames.For(second).Pending;
            Assert.True(dispatcher.CheckAccess());
            var actions = new Actions { Windows = new[] { new WindowActionReference(Window, new object()), new("window." + new string('c',32), new object()) } };
            using var source = Service(catalog, actions);
            using var running = await source.OpenAsync(new("running")); Assert.Equal(new[] { "Code (1)", "Code (2)" }, running.Rows.Select(r => r.Label));
            using var category = await source.OpenAsync(new("category", MenuCatalogSource.CategoryId(proxy.Source[1])));
            Assert.Equal(new[] { "Code (1)", "Code (2)" }, category.Rows.Select(r => r.Label));
        });

        private sealed class Actions : IConfigurableActionService, IConfigurableActionTargets, IWindowActionInventory
        {
            internal string[] Apps = [];
            internal WindowActionReference[] Windows = [];
            internal int Invocations;
            internal int CatalogReads, WindowReads, WindowProbes;
            public IReadOnlyCollection<ActionDescriptor> Descriptors => [];
            public IReadOnlyCollection<string> CatalogReferences { get { CatalogReads++; return Apps; } }
            public IReadOnlyCollection<string> WindowReferences => Windows.Select(w => w.Reference).ToArray();
            public IReadOnlyList<WindowActionReference> CaptureWindowReferences() { WindowReads++; return Windows; }
            public bool CanLaunch(string id) => Apps.Contains(id);
            public bool CanActivate(string id) { WindowProbes++; return Windows.Any(w => w.Reference == id); }
            public bool Validate(ActionRequest request) => request.Id == "catalog.launch" ? CanLaunch(request.Context.Target) : CanActivate(request.Context.Target);
            public bool Invoke(ActionRequest request) { if (!Validate(request)) return false; Invocations++; return true; }
            public bool Launch(string id, Func<bool> admission) => throw new InvalidOperationException();
            public bool Activate(string id, Func<bool> admission) => throw new InvalidOperationException();
        }
        private sealed class Folders : IMenuFolderSource
        {
            internal int Reads, Opens, Active;
            internal bool Fail;
            internal string Revision = "original";
            internal Func<CancellationToken, Task> Read;
            public async Task<MenuFolderSnapshot> ReadAsync(string path, MenuFolderToken expected, CancellationToken token)
            {
                Reads++; Active++;
                try
                {
                    if (Read != null) await Read(token);
                    if (Fail) throw new IOException(@"C:\Private\Docs\Budget-private-2026.xlsx");
                    return new(new(path, Revision), new[] { new MenuFolderChild("Subfolder", new(path + "\\Subfolder", Revision)) });
                }
                finally { Active--; }
            }
            public Task<bool> OpenAsync(MenuFolderToken folder, Func<string, bool> open, CancellationToken token)
            { if (folder.Identity != Revision || token.IsCancellationRequested) return Task.FromResult(false); Opens++; return Task.FromResult(true); }
        }
    }
    public class SourceCatalog : DispatchProxy
    {
        internal CategoryList Source;
        internal int Launches;
        internal ApplicationInfo Launched;
        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == "get_CategoryList") return Source;
            if (method.Name == "LaunchProgram") { Launches++; Launched = (ApplicationInfo)args[0]; return null; }
            throw new InvalidOperationException("Unexpected catalog getter or mutation.");
        }
    }
}
