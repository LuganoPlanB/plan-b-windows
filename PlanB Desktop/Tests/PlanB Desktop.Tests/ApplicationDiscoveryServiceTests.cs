// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Tests.Fixtures;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class ApplicationDiscoveryServiceTests
    {
        private static Task<IReadOnlyList<T>> List<T>(params T[] items) => Task.FromResult<IReadOnlyList<T>>(items);
        private static ImageMetadata Image(string path, string name = "Studio") => new(path.Substring(path.LastIndexOf('\\') + 1), name, null, new(1, 2, 3, 4));
        private static ApplicationDiscoveryService Service(ApplicationDiscoveryInputs inputs, Func<string, CancellationToken, Task<ImageMetadata>> image = null, Func<string, CancellationToken, Task<AppNameInput>> package = null, Func<IntPtr, CancellationToken, Task<WindowIdentitySnapshot>> window = null) => new(inputs, image ?? ((path, _) => Task.FromResult(Image(path))), package ?? ((id, _) => Task.FromResult(new AppNameInput(id, PackagedName: "Draw"))), window ?? ((_, _) => Task.FromResult<WindowIdentitySnapshot>(null)));
        [Fact]
        public async Task ConstructionIsInertAndExplicitEmptyOperationNeedsNoDesktop()
        {
            int calls = 0;
            var service = Service(new(catalog: _ =>
            {
                calls++;
                return List<ApplicationDiscoveryTarget>();
            }));
            Assert.Equal(0, calls);
            Assert.Empty((await service.DiscoverAsync()).Suggestions);
            Assert.Equal(1, calls);
            Assert.Empty((await new ApplicationDiscoveryService(new ApplicationDiscoveryInputs()).DiscoverAsync()).Suggestions);
            Assert.Throws<ArgumentNullException>(() => new ApplicationDiscoveryService(null));
            Assert.Throws<ArgumentNullException>(() => ApplicationDiscoveryService.ForDesktop(null, null, null, null, null));
        }

        [Fact]
        public async Task CallerCanProvideKnownAliasSnapshotWithoutUsingTheLiveLayer()
        {
            var previous = ApplicationAliases.Current;
            var aliases = new AppNameAliases(executables: new Dictionary<string, string> { ["Studio.exe"] = "Manual" });
            try
            {
                ApplicationAliases.Publish(aliases);
                var inputs = new ApplicationDiscoveryInputs(catalog: _ => List(new ApplicationDiscoveryTarget(false, @"C:\Apps\Studio.exe")));
                var service = Service(inputs);
                Assert.Equal("Studio", Assert.Single((await service.DiscoverAsync(knownAliases: AppNameAliases.Empty)).Suggestions).Label);
                Assert.Equal(1, (await service.DiscoverAsync(knownAliases: aliases)).KnownAliasCount);
                Assert.Equal(1, (await service.DiscoverAsync()).KnownAliasCount);
            }
            finally
            {
                ApplicationAliases.Publish(previous);
            }
        }

        [Fact]
        public async Task SyntheticCatalogPackagesAndActiveWindowsCombineWithoutExposingPathsOrTitles()
        {
            const string id = "Example_abc!Draw";
            var inputs = new ApplicationDiscoveryInputs(_ => List(new ApplicationDiscoveryTarget(false, @"C:\Private\Docs\Studio.exe"), new ApplicationDiscoveryTarget(true, id), new ApplicationDiscoveryTarget(false, @"C:\Program Files\Space App\Space App.exe")), _ => List(id, id), _ => List((IntPtr)1));
            var service = Service(inputs, window: (_, _) => Task.FromResult(new WindowIdentitySnapshot(1, 2, @"C:\Private\Docs\host.exe", new(id, "host.exe", "Draw"))));
            var first = await service.DiscoverAsync();
            var second = await service.DiscoverAsync();
            Assert.Equal(3, first.Suggestions.Count);
            Assert.Equal((ApplicationInventorySources)7, first.Suggestions.Single(s => s.Kind == ApplicationAliasKind.Aumid).InventorySources);
            Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second));
            Assert.Empty(AppNamePrivacyFixtures.FindLeaks(first.Suggestions.Select(s => s.Label)));
            Assert.DoesNotContain("Private", JsonSerializer.Serialize(first));
            Assert.Equal(nameof(ApplicationDiscoveryTarget), new ApplicationDiscoveryTarget(false, @"C:\Private\Docs\Budget-private-2026.xlsx").ToString());
        }

        [Fact]
        public async Task DistinctImagesWithOneBasenameStaySeparateAndSameImageCasingDeduplicates()
        {
            var inputs = new ApplicationDiscoveryInputs(catalog: _ => List(new ApplicationDiscoveryTarget(false, @"C:\First\Studio.exe"), new ApplicationDiscoveryTarget(false, @"C:\Second\Studio.exe"), new ApplicationDiscoveryTarget(false, @"c:\first\STUDIO.EXE")));
            var report = await Service(inputs).DiscoverAsync();
            Assert.Equal(2, report.Suggestions.Count);
            Assert.Equal(2, report.CollisionCount);
            Assert.All(report.Suggestions, row => Assert.Equal(2, row.AliasTargetCount));
        }

        [Fact]
        public async Task OneHostExecutableWithSeveralAumidsDoesNotMergeItsApplications()
        {
            var inputs = new ApplicationDiscoveryInputs(active: _ => List((IntPtr)1, (IntPtr)2));
            var report = await Service(inputs, window: (handle, _) => Task.FromResult(new WindowIdentitySnapshot(1, 2, @"C:\Windows\ApplicationFrameHost.exe", new(handle == (IntPtr)1 ? "Example_abc!Draw" : "Example_abc!Write", "ApplicationFrameHost.exe", handle == (IntPtr)1 ? "Draw" : "Write")))).DiscoverAsync();
            Assert.Equal(2, report.Suggestions.Count);
            Assert.Equal(0, report.CollisionCount);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CrossSourceKnownExecutableSuppressesRegisteredAumidDuplicate(bool user)
        {
            var previous = ApplicationAliases.Current;
            try
            {
                string leaf = user ? "Unlisted.exe" : "Code.exe";
                ApplicationAliases.Publish(user ? new(executables: new Dictionary<string, string> { { leaf, "Manual" } }) : AppNameAliases.Empty);
                var inputs = new ApplicationDiscoveryInputs(registered: _ => List("Example_abc!Draw"), active: _ => List((IntPtr)1));
                var report = await Service(inputs, window: (_, _) => Task.FromResult(new WindowIdentitySnapshot(1, 2, @"C:\Apps\" + leaf, new("Example_abc!Draw", leaf, "Draw")))).DiscoverAsync();
                Assert.Empty(report.Suggestions);
                Assert.Equal(1, report.KnownAliasCount);
            }
            finally
            {
                ApplicationAliases.Publish(previous);
            }
        }

        [Fact]
        public async Task StaleInaccessibleAndMissingMetadataAreIsolatedFromHealthyTargets()
        {
            var targets = new[]
            {
                "Stale.exe",
                "Denied.exe",
                "Bare.exe",
                "Good.exe"
            }.Select(leaf => new ApplicationDiscoveryTarget(false, @"C:\Apps\" + leaf)).ToArray();
            int reads = 0;
            var report = await Service(new(catalog: _ => List(targets)), image: (path, _) =>
            {
                reads++;
                if (path.EndsWith("Stale.exe", StringComparison.Ordinal))
                    return Task.FromResult<ImageMetadata>(null);
                if (path.EndsWith("Denied.exe", StringComparison.Ordinal))
                    throw new IOException("Budget-private-2026.xlsx C:\\Private\\Docs\\");
                return Task.FromResult(Image(path, path.EndsWith("Bare.exe", StringComparison.Ordinal) ? null : "Good Studio"));
            }).DiscoverAsync();
            Assert.Equal(4, reads);
            Assert.Equal(2, report.UnresolvedCount);
            Assert.Equal(2, report.Suggestions.Count);
            Assert.Contains(report.Suggestions, row => row.Label == "Bare" && row.NameSource == AppNameSource.ExecutableStem);
            Assert.DoesNotContain("Private", JsonSerializer.Serialize(report));
        }

        [Theory]
        [InlineData(@"\\must-not-connect\Private\Editor.exe")]
        [InlineData(@"C:\Apps\..\Editor.exe")]
        [InlineData(@"C:\Apps\Editor.exe --open C:\Private\Docs\Payroll.exe")]
        [InlineData(@"C:\Apps\Tool.exe Other.exe")]
        [InlineData(@"C:\Apps\Tool.exe --open private\Other.exe")]
        [InlineData("C:\\Apps\\Tool.exe\u00a0Other.exe")]
        [InlineData("Editor.exe")]
        [InlineData("https://must-not-connect/Editor.exe")]
        public async Task InvalidOrAmbiguousCatalogTargetNeverReachesMetadataAdapter(string target)
        {
            int reads = 0;
            var report = await Service(new(catalog: _ => List(new ApplicationDiscoveryTarget(false, target))), image: (_, _) =>
            {
                reads++;
                throw new Exception();
            }).DiscoverAsync();
            Assert.Equal(0, reads);
            Assert.Empty(report.Suggestions);
            Assert.Equal(1, report.UnresolvedCount);
        }

        [Fact]
        public async Task RepeatedUnreadableKnownIdentityIsCountedOnce()
        {
            var targets = new[]
            {
                new ApplicationDiscoveryTarget(false, @"C:\Apps\Denied.exe"),
                new ApplicationDiscoveryTarget(false, @"c:\apps\DENIED.EXE")
            };
            var inputs = new ApplicationDiscoveryInputs(catalog: _ => List(targets), registered: _ => List("Example_abc!Draw", "Example_abc!Draw"));
            var report = await Service(inputs, image: (_, _) => throw new IOException("private path"), package: (_, _) => throw new IOException("private metadata")).DiscoverAsync();
            Assert.Empty(report.Suggestions);
            Assert.Equal(2, report.UnresolvedCount);
        }

        [Fact]
        public async Task FailedSourcesLeaveOtherInventoriesUsableAndNeverEchoExceptions()
        {
            var inputs = new ApplicationDiscoveryInputs(catalog: _ => throw new IOException("tab-CANARY"), registered: _ => List("Example_abc!Draw"), active: _ => throw new IOException(@"C:\Private\Docs\"));
            var report = await Service(inputs).DiscoverAsync();
            Assert.Equal(2, report.FailedSources);
            Assert.Equal("Draw", Assert.Single(report.Suggestions).Label);
            Assert.DoesNotContain("CANARY", JsonSerializer.Serialize(report));
            var nullReport = await Service(new(registered: _ => Task.FromResult<IReadOnlyList<string>>(null))).DiscoverAsync();
            Assert.Equal(1, nullReport.FailedSources);
        }

        [Fact]
        public async Task MissingAndMismatchedNativeIdentitiesFailClosed()
        {
            var inputs = new ApplicationDiscoveryInputs(catalog: _ => List(new ApplicationDiscoveryTarget(false, @"C:\Apps\Studio.exe")), registered: _ => List("Example_abc!Draw", "C:\\Private\\Docs\\"), active: _ => List(IntPtr.Zero, (IntPtr)1, (IntPtr)2, (IntPtr)3, (IntPtr)4));
            var report = await Service(inputs, image: (_, _) => Task.FromResult(Image(@"C:\Apps\Other.exe")), package: (_, _) => Task.FromResult(new AppNameInput("Other_abc!Wrong", PackagedName: "Wrong")), window: (handle, _) => Task.FromResult(handle.ToInt64() switch
            {
                1 => null,
                2 => new WindowIdentitySnapshot(0, 0, null, new()),
                3 => new WindowIdentitySnapshot(1, 2, null, new("Bad*Identity", PackagedName: "Wrong")),
                _ => new WindowIdentitySnapshot(1, 2, @"C:\Apps\Studio.exe", new(ExecutableLeaf: "Other.exe"))})).DiscoverAsync();
            Assert.Empty(report.Suggestions);
            Assert.Equal(8, report.UnresolvedCount);
        }

        [Fact]
        public async Task EverySourceIsBoundedAndTruncationIsExplicit()
        {
            int count = ApplicationDiscovery.MaximumSourceItems + 20;
            var inputs = new ApplicationDiscoveryInputs(catalog: _ => List(Enumerable.Repeat<ApplicationDiscoveryTarget>(null, count).ToArray()), registered: _ => List(Enumerable.Repeat<string>(null, count).ToArray()), active: _ => List(new IntPtr[count]));
            var report = await Service(inputs).DiscoverAsync();
            Assert.Equal(3, report.TruncatedSources);
            Assert.Equal(3 * ApplicationDiscovery.MaximumSourceItems, report.UnresolvedCount);
        }

        [Fact]
        public async Task CancellationWaitsForAdmittedReadsToSettleAndRejectsLateResults()
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancel = new CancellationTokenSource();
            int active = 0, maximum = 0, reads = 0;
            var inputs = new ApplicationDiscoveryInputs(catalog: _ => List(Enumerable.Range(0, 100).Select(i => new ApplicationDiscoveryTarget(false, @"C:\Apps\Studio" + i + ".exe")).ToArray()));
            var service = Service(inputs, image: async (path, _) =>
            {
                int current = Interlocked.Increment(ref active);
                Interlocked.Increment(ref reads);
                maximum = Math.Max(maximum, current);
                if (current == 8)
                    entered.TrySetResult();
                try
                {
                    await release.Task;
                    return Image(path);
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            });
            var work = service.DiscoverAsync(cancel.Token);
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                cancel.Cancel();
                Assert.False(work.IsCompleted);
                Assert.Equal(8, reads);
                Assert.Equal(8, maximum);
            }
            finally
            {
                release.TrySetResult();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.Equal(0, active);
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.DiscoverAsync(cancel.Token));
        }

        [Fact]
        public void SnapshotNeverRequestsOrCreatesMissingSpecialCategories()
        {
            var source = new CategoryList();
            var catalog = DispatchProxy.Create<IAppGrabber, DiscoverySnapshotCatalog>();
            ((DiscoverySnapshotCatalog)(object)catalog).Source = source;
            int before = source.Count;
            Assert.Empty(ApplicationDiscoveryService.CatalogTargets(catalog));
            Assert.Equal(before, source.Count);
            Assert.DoesNotContain(source, category => category.Type == AppCategoryType.QuickLaunch);
        }

        [Fact]
        public void RealImportedCatalogSnapshotDoesNotReadNamesScanOrWriteAnyFile()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                string root = Path.Combine(Path.GetTempPath(), "Discovery-" + Guid.NewGuid());
                Directory.CreateDirectory(root);
                try
                {
                    string path = Path.Combine(root, "catalog.xml");
                    const string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'><Application AllowRunAsAdmin='False'><Name>Budget-private-2026.xlsx</Name><Path>misleading.lnk</Path><Target>C:\\Apps\\Studio.exe</Target></Application></Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'><Application AllowRunAsAdmin='False'><Name>title-CANARY-L1 unrelated window</Name><Path>appx:Example_abc!Draw</Path><Target>Example_abc!Draw</Target></Application></Category></CategoryList>";
                    File.WriteAllText(path, xml);
                    File.WriteAllText(path + ".bak", xml);
                    string aliases = Path.Combine(root, "aliases.toml");
                    File.WriteAllText(aliases, "# manual file\nschema=1");
                    using var catalog = new AppGrabberService(path);
                    var inputs = ApplicationDiscoveryService.DesktopInputs(catalog, () => new[] { "Example_abc!Draw" }, () => Array.Empty<IntPtr>(), System.Windows.Threading.Dispatcher.CurrentDispatcher);
                    var service = Service(inputs);
                    var report = service.DiscoverAsync().GetAwaiter().GetResult();
                    Assert.Equal(2, report.Suggestions.Count);
                    Assert.Empty(AppNamePrivacyFixtures.FindLeaks(report.Suggestions.Select(row => row.Label)));
                    Assert.Equal(xml, File.ReadAllText(path));
                    Assert.Equal(xml, File.ReadAllText(path + ".bak"));
                    Assert.Equal("# manual file\nschema=1", File.ReadAllText(aliases));
                    Assert.Equal(3, Directory.GetFiles(root).Length);
                    Assert.Equal(JsonSerializer.Serialize(report), JsonSerializer.Serialize(service.DiscoverAsync().GetAwaiter().GetResult()));
                }
                catch (Exception error)
                {
                    failure = error;
                }
                finally
                {
                    Directory.Delete(root, true);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
            if (failure != null)
                ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    public class DiscoverySnapshotCatalog : DispatchProxy
    {
        internal CategoryList Source;
        protected override object Invoke(MethodInfo method, object[] args) => method.Name == "get_CategoryList" ? Source : throw new InvalidOperationException("Unexpected catalog getter or mutation.");
    }
}
