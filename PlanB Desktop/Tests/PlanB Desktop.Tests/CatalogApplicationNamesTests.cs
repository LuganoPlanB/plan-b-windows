// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Tests.Fixtures;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class CatalogApplicationNamesTests
    {
        [Theory]
        [InlineData("Code.exe", "Code")]
        [InlineData(@"C:\Private\Docs\WINWORD.EXE", "Word")]
        [InlineData(@"C:\Apps\7-Zip.exe", "7-Zip")]
        [InlineData(@"C:\Apps\1Password.exe", "1Password")]
        [InlineData(@"C:\Program Files\Studio Editor\Studio Editor.exe", "Studio Editor")]
        [InlineData("Studio Editor.exe", "Studio Editor")]
        [InlineData(@"C:\Program Files\Code.exe", "Code")]
        [InlineData("", "Application")]
        [InlineData("missing.lnk", "Application")]
        [InlineData("Code.exe --tab-CANARY", "Application")]
        public async Task ShortcutTextNeverNamesAnApplication(string target, string expected)
        {
            var app = new ApplicationInfo { Path = @"C:\Private\Docs\misleading.lnk", Target = target, Name = "Budget-private-2026.xlsx" };
            var label = Label(app);
            Assert.Equal(expected, label.Name);
            await label.Pending;
            Assert.Equal(expected, label.Name);
            if (expected != "Application") Assert.Equal(target.Substring(target.LastIndexOf('\\') + 1), CatalogApplicationNames.Identity(app).ExecutableLeaf);
            Assert.Empty(AppNamePrivacyFixtures.FindLeaks(new[] { label.Name, app.ToString() }));
            Assert.Equal("Budget-private-2026.xlsx", app.Name);
        }

        [Theory]
        [InlineData(@"Code.exe --open C:\Private\Docs\Payroll.exe")]
        [InlineData(@"C:\Apps\Code.exe --open C:\Private\Docs\Payroll.exe")]
        [InlineData("Code.exe Payroll.exe")]
        [InlineData(@"C:\Apps\Code.exe Payroll.exe")]
        [InlineData(@"C:\Apps\Code.exe --profile Private\Payroll.exe")]
        [InlineData("C:\\Apps\\Code.exe\u00a0--profile Private\\Payroll.exe")]
        [InlineData("\"C:\\Apps\\Code.exe\" C:\\Private\\Docs\\Payroll.exe")]
        [InlineData(@"relative\Payroll.exe")]
        [InlineData(@"C:Payroll.exe")]
        [InlineData(@"\\server\Private\Payroll.exe")]
        [InlineData(@"C:\Apps\..\Payroll.exe")]
        public async Task AmbiguousTargetsAreRejectedBeforeLeafExtractionAndMetadataRead(string target)
        {
            var app = new ApplicationInfo { Path = "private-action.lnk", Target = target, Name = "title-CANARY-L1" };
            int reads = 0;
            var label = new CatalogApplicationLabel(app, () => new AppNameResolver(), (_, input) => {
                reads++; return Task.FromResult(input with { ProductName = "Payroll" });
            });
            var identity = CatalogApplicationNames.Identity(app);
            Assert.Null(identity.ExecutableLeaf);
            Assert.Null(identity.ExactAumid);
            Assert.Equal("Application", label.Name);
            await label.Pending;
            Assert.Equal(0, reads);
            Assert.Equal("Application", label.Name);
            Assert.Same(identity, await ApplicationInfo.ReadDisplayMetadata(app, identity));
            Assert.Equal(target, app.Target);
        }

        [Fact]
        public async Task MetadataFallbackInvalidInputsAndPackagedExactIdentity()
        {
            var app = new ApplicationInfo { Path = "appx:Example.Suite_abc!Draw", Target = "Example.Suite_abc!Draw", Name = "tab-CANARY" };
            var label = Label(app, identity => identity with { PackagedName = "制作" });
            Assert.Equal("Application", label.Name);
            await label.Pending;
            Assert.Equal("制作", label.Name);
            Assert.Equal("Example.Suite_abc!Draw", CatalogApplicationNames.Identity(app).ExactAumid);
            var invalid = Label(app, identity => identity with { PackagedName = "Budget-private-2026.xlsx" });
            _ = invalid.Name; await invalid.Pending;
            Assert.Equal("Application", invalid.Name);
        }

        [Fact]
        public async Task AliasRefreshUsesCachedMetadataWithoutChangingActionsOrStoredBytes()
        {
            var app = new ApplicationInfo { Path = "action.lnk", Target = "Code.exe", Name = "Editor version 17.4.2", AlwaysAdmin = true, IconColor = "Red" };
            AppNameResolver resolver = new(); int reads = 0;
            var label = new CatalogApplicationLabel(app, () => resolver, (_, input) => { reads++; return Task.FromResult(input); });
            string before = Snapshot(app);
            Assert.Equal("Code", label.Name); await label.Pending;
            resolver = new AppNameResolver(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
            Assert.Equal("Editor", label.Name);
            resolver = new AppNameResolver();
            Assert.Equal("Code", label.Name);
            Assert.Equal(1, reads); Assert.Equal(before, Snapshot(app));
            var restored = new ApplicationInfo { Path = app.Path, Target = app.Target, Name = app.Name, AlwaysAdmin = app.AlwaysAdmin, IconColor = app.IconColor };
            Assert.Equal(before, Snapshot(restored));
        }

        [Fact]
        public async Task StaleAndFailedMetadataNeverReplaceTheCurrentIdentity()
        {
            var app = new ApplicationInfo { Path = "one.lnk", Target = "Code.exe" };
            var gate = new TaskCompletionSource<AppNameInput>(TaskCreationOptions.RunContinuationsAsynchronously);
            var label = new CatalogApplicationLabel(app, () => new AppNameResolver(), (_, __) => gate.Task);
            Assert.Equal("Code", label.Name); Task old = label.Pending;
            app.Target = "firefox.exe"; label.Invalidate();
            gate.SetResult(new AppNameInput(ProductName: "Wrong")); await old;
            Assert.Equal("Firefox", label.Name); await label.Pending;
            var failure = new CatalogApplicationLabel(app, () => new AppNameResolver(), (_, __) => Task.FromException<AppNameInput>(new IOException("tab-CANARY")));
            Assert.Equal("Firefox", failure.Name); await failure.Pending; Assert.Equal("Firefox", failure.Name);
            var missing = Label(app, _ => null); _ = missing.Name; await missing.Pending; Assert.Equal("Firefox", missing.Name);
        }

        [Theory]
        [InlineData(@"C:\Documents", "Folder")]
        [InlineData(@"C:\Scripts\action.cmd", "Custom action")]
        public void NonApplicationsKeepAuthoredLabels(string path, string name)
        {
            var app = new ApplicationInfo { Path = path, Target = path, Name = name };
            Assert.False(CatalogApplicationNames.IsApplication(app)); Assert.Equal(name, app.DisplayName);
        }

        [Fact]
        public void SearchKeepsDifferentShortcutActionsAndUsesOnlyDisplayedName()
        {
            var first = new ApplicationInfo { Path = "one.lnk", Target = "Code.exe", Name = "secret" };
            var second = new ApplicationInfo { Path = "two.lnk", Target = "Code.exe", Name = "secret" };
            var copy = new ApplicationInfo { Path = "ONE.lnk", Target = "Code.exe", Name = "secret" };
            Assert.Equal(new[] { first, second }, CatalogApplicationNames.Search(new[] { first, second, copy }, "code", 50));
            Assert.Empty(CatalogApplicationNames.Search(new[] { first, second }, "secret", 50));
            Assert.Single(CatalogApplicationNames.Search(new[] { first, second }, null, 1));
            Assert.Equal("Code (1)", first.AccessibleName);
        }

        [Fact]
        public void SearchMatchesStableVisibleOrdinalsBeforeFilteringLimitsAndClearing()
        {
            var apps = Enumerable.Range(1, 3).Select(i => new ApplicationInfo { Path = $"action{i}.lnk", Target = "Code.exe", Name = "private" }).ToArray();
            var before = apps.Select(Snapshot).ToArray();
            Assert.Equal(apps, CatalogApplicationNames.Search(apps, "Code", 50));
            Assert.Equal(new[] { apps[1] }, CatalogApplicationNames.Search(apps, "Code (2)", 1));
            Assert.Equal("Code (2)", apps[1].AccessibleName);
            Assert.Equal(new[] { apps[0] }, CatalogApplicationNames.Search(apps, "Code", 1));
            Assert.Equal("Code (2)", apps[1].AccessibleName);
            Assert.Empty(CatalogApplicationNames.Search(apps, "absent", 50));
            Assert.Equal(new[] { apps[1] }, CatalogApplicationNames.Search(apps, "Code (2)", 50));
            Assert.Equal(apps, CatalogApplicationNames.Search(apps, null, 50));
            Assert.Equal(new[] { "Code (1)", "Code (2)", "Code (3)" }, apps.Select(v => v.AccessibleName));
            Assert.Equal(before, apps.Select(Snapshot));
        }

        [Fact]
        public void AliasRefreshReplacesSearchCaptionsWithoutChangingProfileOrdinalsOrActions()
        {
            var apps = new[] {
                new ApplicationInfo { Path = "one.lnk", Target = "Code.exe", Name = "private one" },
                new ApplicationInfo { Path = "two.lnk", Target = "Code.exe", Name = "private two" }
            };
            var before = apps.Select(Snapshot).ToArray();
            try
            {
                CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
                Assert.Equal(new[] { apps[1] }, CatalogApplicationNames.Search(apps, "Editor (2)", 1));
                Assert.Equal("Editor (2)", apps[1].AccessibleName);
                CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Writer" }));
                Assert.Empty(CatalogApplicationNames.Search(apps, "Editor (2)", 50));
                Assert.Equal(new[] { apps[1] }, CatalogApplicationNames.Search(apps, "Writer (2)", 50));
                Assert.Equal(apps, CatalogApplicationNames.Search(apps, "", 50));
                Assert.Equal("Writer (2)", apps[1].AccessibleName);
                Assert.Equal(before, apps.Select(Snapshot));
            }
            finally { CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty); }
        }

        [Theory]
        [InlineData("opaque.com")]
        [InlineData("opaque.url")]
        [InlineData("opaque.appref-ms")]
        [InlineData("opaque.msc")]
        [InlineData("unknown.lnk")]
        [InlineData("APPX:Example.Suite_abc!Draw")]
        public void OpaqueApplicationActionsNeverUseImportedShortcutText(string path)
        {
            var app = new ApplicationInfo { Path = path, Target = path, Name = "Budget-private-2026.xlsx" };
            Assert.True(CatalogApplicationNames.IsApplication(app));
            Assert.Equal("Application", app.DisplayName);
        }

        [Fact]
        public void PeerContextDisambiguatesDetachedProfilesAndRecomputesAfterIdentityOrMembershipChange()
        {
            var first = new ApplicationInfo { Path = "one.lnk", Target = "Code.exe" };
            var second = new ApplicationInfo { Path = "two.lnk", Target = "Code.exe" };
            CatalogApplicationNames.Prepare(new[] { first, second, first });
            Assert.Equal("Code (1)", first.AccessibleName); Assert.Equal("Code (2)", second.AccessibleName);
            Assert.Equal("Code (2)", second.SecondaryText);
            second.Target = "firefox.exe";
            Assert.Equal("Code", first.AccessibleName); Assert.Equal("Firefox", second.AccessibleName);
            second.Target = "Code.exe";
            Assert.Equal("Code (1)", first.AccessibleName);
            CatalogApplicationNames.Prepare(new[] { first });
            Assert.Equal("Code", first.AccessibleName); Assert.Equal("", first.SecondaryText);
            Assert.Equal("Code", new CatalogNamePeers(Array.Empty<ApplicationInfo>()).Get(first));
        }

        [Fact]
        public void PublicAliasReloadNotifiesWithoutChangingStoredValues()
        {
            var app = new ApplicationInfo { Path = "editor.lnk", Target = "Code.exe", Name = "title-CANARY-L1" };
            _ = app.DisplayName; string before = Snapshot(app); int notifications = 0;
            EventHandler handler = (_, __) => notifications++;
            CatalogApplicationNames.Changed += handler;
            try
            {
                CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
                Assert.Equal("Editor", app.DisplayName); Assert.Equal(before, Snapshot(app));
                Assert.True(notifications > 0);
            }
            finally { CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty); CatalogApplicationNames.Changed -= handler; }
            Assert.Equal("Code", app.DisplayName);
        }

        private static string Snapshot(ApplicationInfo app) => string.Join("|", app.Name, app.Path, app.Target, app.IconColor, app.AlwaysAdmin);
        [Fact]
        public void DisplayAndSearchDoNotCreateMissingPinCategories()
        {
            Exception failure = null;
            var thread = new System.Threading.Thread(() => {
                try
                {
                    var catalog = new CategoryList();
                    var category = new Category("制作"); catalog.Add(category);
                    var app = new ApplicationInfo { Path = "one.lnk", Target = "Code.exe", Name = "private" };
                    category.Add(app);
                    var before = catalog.ToArray(); string action = Snapshot(app);
                    CatalogApplicationNames.Prepare(new[] { app });
                    Assert.Equal("Code", app.AccessibleName);
                    Assert.Same(app, Assert.Single(CatalogApplicationNames.Search(new[] { app }, "Code", 50)));
                    Assert.Equal(before, catalog.ToArray());
                    Assert.DoesNotContain(catalog, item => item.Type == AppCategoryType.QuickLaunch);
                    Assert.Equal(action, Snapshot(app));
                }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "Missing pin category test timed out.");
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        [Fact]
        public void MixedProgramsAndPinsReserveTruePinOrderAndDeduplicatePathCopies()
        {
            Exception failure = null;
            var thread = new System.Threading.Thread(() => {
                try
                {
                    var catalog = new CategoryList(true);
                    var pins = catalog.GetSpecialCategory(AppCategoryType.QuickLaunch);
                    var category = new Category("制作") { ParentCategoryList = catalog };
                    catalog.Add(category);
                    var ordinary = new ApplicationInfo { Path = "ordinary.lnk", Target = "Code.exe", Name = "private" };
                    var firstPin = new ApplicationInfo { Path = "pin-one.lnk", Target = "Code.exe", Name = "private" };
                    var secondPin = new ApplicationInfo { Path = "pin-two.lnk", Target = "Code.exe", Name = "private" };
                    var pathCopy = new ApplicationInfo { Path = "PIN-ONE.lnk", Target = "Code.exe", Name = "private copy" };
                    category.Add(ordinary); pins.Add(firstPin); pins.Add(secondPin);
                    var source = new[] { ordinary, secondPin, pathCopy, firstPin };
                    var before = source.Select(Snapshot).ToArray();
                    CatalogApplicationNames.Prepare(new[] { ordinary });
                    Assert.Equal("Code (3)", ordinary.AccessibleName);
                    Assert.Equal(new[] { firstPin, secondPin, ordinary }, CatalogApplicationNames.Search(source, "Code", 50));
                    Assert.Same(secondPin, Assert.Single(CatalogApplicationNames.Search(source, "Code (2)", 1)));
                    Assert.Equal(new[] { "Code (3)", "Code (2)", "Code (1)" }, new[] { ordinary, secondPin, firstPin }.Select(app => app.AccessibleName));
                    CatalogApplicationNames.Search(source, "", 1);
                    Assert.Equal("Code (3)", ordinary.AccessibleName);
                    CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
                    Assert.Same(secondPin, Assert.Single(CatalogApplicationNames.Search(source, "Editor (2)", 50)));
                    pins.Move(1, 0);
                    Assert.Equal("Editor (3)", ordinary.AccessibleName);
                    Assert.Same(firstPin, Assert.Single(CatalogApplicationNames.Search(source, "Editor (2)", 50)));
                    Assert.Equal(before, source.Select(Snapshot));
                }
                catch (Exception ex) { failure = ex; }
                finally { CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty); }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "Mixed scope test timed out.");
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        [Fact]
        public void PinsKeepLiveOrdinalsAcrossSearchScopesRemovalInsertionAndReorder()
        {
            Exception failure = null;
            var thread = new System.Threading.Thread(() => {
                try
                {
                    var catalog = new CategoryList(true);
                    var pins = catalog.GetSpecialCategory(AppCategoryType.QuickLaunch);
                    var first = new ApplicationInfo { Path = "one.lnk", Target = "Code.exe" };
                    var second = new ApplicationInfo { Path = "two.lnk", Target = "Code.exe" };
                    pins.Add(first); pins.Add(second);
                    Assert.Equal("Code (1)", first.AccessibleName); Assert.Equal("Code (2)", second.AccessibleName);
                    CatalogApplicationNames.Prepare(new[] { second });
                    Assert.Equal("Code (1)", first.AccessibleName); Assert.Equal("Code (2)", second.AccessibleName);
                    Assert.Same(second, Assert.Single(CatalogApplicationNames.Search(new[] { first, second }, "Code (2)", 1)));
                    Assert.Equal("Code (2)", second.AccessibleName);
                    pins.RemoveAt(1);
                    Assert.Equal("Code", first.AccessibleName);
                    pins.Insert(0, second);
                    Assert.Equal("Code (2)", first.AccessibleName); Assert.Equal("Code (1)", second.AccessibleName);
                    pins.Move(0, 1);
                    Assert.Equal("Code (1)", first.AccessibleName); Assert.Equal("Code (2)", second.AccessibleName);
                    first.Target = "WINWORD.EXE";
                    Assert.Equal("Word", first.AccessibleName); Assert.Equal("Code", second.AccessibleName);
                }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "Pin context test timed out.");
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        private static CatalogApplicationLabel Label(ApplicationInfo app, Func<AppNameInput, AppNameInput> fields = null) =>
            new(app, () => new AppNameResolver(), (_, input) => Task.FromResult(fields == null ? input : fields(input)));
    }
}
