// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Collections.Generic;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common.Localization;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class CatalogSaveTests
    {
        private const string Original = "<CategoryList><Category Name='Quick Launch' Type='3'/><Category Name='Uncategorized' Type='2'/><Category Name='Imported'><Application AllowRunAsAdmin='False'><Name>Editor</Name><Path>Z:\\synthetic.exe</Path><Target>Z:\\synthetic.exe --action</Target></Application></Category></CategoryList>";
        private const string LegacyPrimary = "<CategoryList><Category Name='Primary'>" +
            "<Application><Name>Legacy</Name><Path>appx:Example.Primary!Legacy</Path><Target>Example.Primary!Legacy</Target></Application>" +
            "<Application AllowRunAsAdmin='True'><Name>Explicit true</Name><Path>appx:Example.Primary!True</Path><Target>Example.Primary!True</Target></Application>" +
            "<Application AllowRunAsAdmin='False'><Name>Explicit false</Name><Path>appx:Example.Primary!False</Path><Target>Example.Primary!False</Target></Application>" +
            "<Application><Name>Win32</Name><Path>Z:\\legacy.lnk</Path><Target>Z:\\legacy.exe --action</Target></Application>" +
            "</Category></CategoryList>";
        private const string LegacyBackup = "<CategoryList><Category Name='Older backup'><Application><Name>Backup legacy</Name>" +
            "<Path>appx:Example.Backup!Legacy</Path><Target>Example.Backup!Legacy</Target></Application></Category></CategoryList>";
        private static void Run(Action<string> test)
        {
            Exception failure = null;
            var thread = new Thread(() => {
                string root = Path.Combine(Path.GetTempPath(), "CatalogSave-" + Guid.NewGuid());
                Directory.CreateDirectory(root);
                try { test(Path.Combine(root, "PlanBAppConfig.xml")); }
                catch (Exception ex) { failure = ex; }
                finally { Directory.Delete(root, true); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA timed out.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        private static CatalogPersistence Storage(AppGrabberService service) =>
            (CatalogPersistence)typeof(AppGrabberService).GetField("persistence", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(service);

        [Fact]
        public void SaveFailureRollsBackVisibleMenuAndNotifiesOnceThenRetrySurvivesRestart() => Run(path => {
            File.WriteAllText(path, Original);
            File.WriteAllText(path + ".bak", Original);
            int notices = 0;
            using var service = new AppGrabberService(path, _ => notices++);
            int outcomes = 0, changes = 0;
            service.EditCompleted += (_, result) => { outcomes++; Assert.Equal(result, service.LastSaveResult); };
            service.CategoryList.CategoryChanged += (_, __) => changes++;
            Storage(service).Phase = phase => { if (phase == "before-replace") throw new IOException("C:\\Private\\Docs\\Budget-private-2026.xlsx"); };
            var edit = CatalogEditor.For(service);
            Assert.Null(edit.AddCategory("Rejected"));
            Assert.Equal(CatalogSaveStatus.Failed, edit.Outcome.Status);
            Assert.Equal(1, notices);
            Assert.Equal(1, outcomes);
            Assert.Equal(1, changes);
            Assert.Null(service.CategoryList.GetCategory("Rejected"));
            Assert.Equal(Original, File.ReadAllText(path));
            Assert.Equal(Original, File.ReadAllText(path + ".bak"));
            Assert.DoesNotContain("Private", edit.Outcome.Message);
            Assert.DoesNotContain("Budget", edit.Outcome.Message);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp-*"));
            Storage(service).Phase = null;
            Assert.NotNull(CatalogEditor.For(service).AddCategory("Retried"));
            Assert.Equal(2, outcomes);
            Assert.Equal(2, changes);
            Assert.Equal(1, notices);
            using var restarted = new AppGrabberService(path);
            Assert.Single(restarted.CategoryList.Where(c => c.Name == "Retried"));
            Assert.Equal("Z:\\synthetic.exe --action", restarted.CategoryList.GetCategory("Imported")[0].Target);
        });

        [Theory]
        [InlineData("before-write")]
        [InlineData("before-replace")]
        public void DiskRefusalAndInterruptedReplaceKeepBothOriginals(string phase) => Run(path => {
            File.WriteAllText(path, Original);
            File.WriteAllText(path + ".bak", Original);
            var storage = new CatalogPersistence(path);
            storage.Phase = current => { if (current == phase) throw new UnauthorizedAccessException("private"); };
            Assert.Equal(CatalogSaveStatus.Failed, storage.Save(storage.Value).Status);
            Assert.Equal(Original, File.ReadAllText(path));
            Assert.Equal(Original, File.ReadAllText(path + ".bak"));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp-*"));
        });

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ChangedPrimaryOrBackupAtFinalBoundaryIsAConflict(bool backup) => Run(path => {
            File.WriteAllText(path, Original);
            File.WriteAllText(path + ".bak", Original);
            var storage = new CatalogPersistence(path);
            string external = Original.Replace("Imported", "External");
            storage.Phase = phase => { if (phase == "before-replace") File.WriteAllText(backup ? path + ".bak" : path, external); };
            Assert.Equal(CatalogSaveStatus.Conflict, storage.Save(storage.Value).Status);
            Assert.Equal(backup ? Original : external, File.ReadAllText(path));
            Assert.Equal(backup ? external : Original, File.ReadAllText(path + ".bak"));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp-*"));
        });

        [Fact]
        public void ProtectedMalformedMenuDoesNotInventSuccessfulSave() => Run(path => {
            File.WriteAllText(path, "<CategoryList>");
            using var service = new AppGrabberService(path);
            Assert.Null(CatalogEditor.For(service).AddCategory("Rejected"));
            Assert.Equal(CatalogSaveStatus.Protected, service.LastSaveResult.Status);
            Assert.Equal("<CategoryList>", File.ReadAllText(path));
            Assert.False(File.Exists(path + ".bak"));
            Assert.Null(service.CategoryList.GetCategory("Rejected"));
        });

        [Fact]
        public void InvalidEditRestoresLastValidStateAndValidBackupRecoveryPreservesEvidence() => Run(path => {
            File.WriteAllText(path, "<CategoryList>");
            File.WriteAllText(path + ".bak", Original);
            using var service = new AppGrabberService(path);
            service.CategoryList.GetCategory("Imported")[0].Path = null;
            Assert.Equal(CatalogSaveStatus.Failed, service.SaveCatalog().Status);
            Assert.Equal("Z:\\synthetic.exe", service.CategoryList.GetCategory("Imported")[0].Path);
            Assert.Equal("<CategoryList>", File.ReadAllText(path));
            Assert.NotNull(CatalogEditor.For(service).AddCategory("Recovered"));
            Assert.Equal(Original, File.ReadAllText(path + ".bak"));
            Assert.Equal("<CategoryList>", File.ReadAllText(Directory.GetFiles(Path.GetDirectoryName(path), "*.recovered-*").Single()));
        });

        [Fact]
        public void ConcurrentDraftRefusesToOverwriteNewerMenuAndCancelWritesNothing() => Run(path => {
            File.WriteAllText(path, Original);
            using var service = new AppGrabberService(path);
            var cancelled = CatalogEditor.CreateDraft(service.CategoryList);
            new CatalogEditor(cancelled).AddCategory("Cancelled");
            Assert.Equal(Original, File.ReadAllText(path));
            var stale = CatalogEditor.CreateDraft(service.CategoryList);
            new CatalogEditor(stale).AddCategory("Stale");
            Assert.NotNull(CatalogEditor.For(service).AddCategory("Newer"));
            string newer = File.ReadAllText(path);
            var editor = CatalogEditor.For(service);
            Assert.False(editor.Replace(stale));
            Assert.Equal(CatalogSaveStatus.Conflict, editor.Outcome.Status);
            Assert.Equal(newer, File.ReadAllText(path));
            Assert.NotNull(service.CategoryList.GetCategory("Newer"));
            Assert.Null(service.CategoryList.GetCategory("Stale"));
            Assert.Null(service.CategoryList.GetCategory("Cancelled"));
        });

        [Fact]
        public void ExternalEditRefusesSaveUntilExplicitReloadAndDisposalIsRepeatable() => Run(path => {
            File.WriteAllText(path, Original);
            var service = new AppGrabberService(path);
            File.WriteAllText(path, Original.Replace("Imported", "External"));
            Assert.Null(CatalogEditor.For(service).AddCategory("Rejected"));
            Assert.Equal(CatalogSaveStatus.Conflict, service.LastSaveResult.Status);
            Assert.NotNull(service.CategoryList.GetCategory("Imported"));
            service.Load();
            Assert.NotNull(CatalogEditor.For(service).AddCategory("Reloaded"));
            Assert.NotNull(CategoryList.Deserialize(path).GetCategory("External"));
            service.Dispose(); service.Dispose();
        });

        [Fact]
        public void MissingProfileCanSaveButFutureBackupAndUnreadablePrimaryRemainProtected() => Run(path => {
            var storage = new CatalogPersistence(path);
            Assert.True(storage.IsNew);
            Assert.Equal(CatalogSaveStatus.Saved, storage.Save(storage.Value).Status);
            File.WriteAllText(path + ".bak", "<CategoryList Version='99'/>");
            storage = new CatalogPersistence(path);
            Assert.Equal(CatalogSaveStatus.Protected, storage.Save(storage.Value).Status);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                storage = new CatalogPersistence(path);
                Assert.Equal(CatalogSaveStatus.Conflict, storage.Save(storage.Value).Status);
            }
        });

        [Fact]
        public void ThrowingEnumerationAndCommitAlwaysReleaseEditAndResetReusedOutcome() => Run(path => {
            File.WriteAllText(path, Original);
            var list = CategoryList.Deserialize(path);
            int saves = 0;
            var editor = new CatalogEditor(list, () => saves++);
            IEnumerable<ApplicationInfo> Broken()
            {
                yield return new ApplicationInfo { Name = "Never added", Path = "Z:\\never.exe" };
                throw new InvalidOperationException("private");
            }
            Assert.False(editor.Add(Broken(), AppCategoryType.Standard));
            Assert.Equal(CatalogSaveStatus.Failed, editor.Outcome.Status);
            Assert.False(list.IsEditing);
            Assert.Equal(0, saves);
            Assert.Equal(1, list.FlatList.Count);
            Assert.NotNull(editor.AddCategory("Works"));
            Assert.Equal(CatalogSaveStatus.Saved, editor.Outcome.Status);
            Assert.False(editor.Rename(list.GetCategory("Works"), "Works"));
            Assert.Equal(CatalogSaveStatus.Unchanged, editor.Outcome.Status);
            Assert.Equal(1, saves);
            var failing = new CatalogEditor(list, () => throw new IOException("private"));
            Assert.Null(failing.AddCategory("Nope"));
            Assert.Null(list.GetCategory("Nope"));
            Assert.False(list.IsEditing);
        });

        public static IEnumerable<object[]> Languages => DisplayString.Languages.Select(language => new object[] { language.Value });

        [Fact]
        public void BatchDiscoverySavesOnceAndConfirmationReportsOnlyCommittedChanges() => Run(path => {
            File.WriteAllText(path, Original);
            var list = CategoryList.Deserialize(path);
            int saves = 0, changes = 0;
            var editor = new CatalogEditor(list, () => saves++);
            list.CategoryChanged += (_, __) => changes++;
            var first = new ApplicationInfo { Name = "One", Path = "Z:\\one.exe" };
            var second = new ApplicationInfo { Name = "Two", Path = "Z:\\two.exe" };
            var third = new ApplicationInfo { Name = "Three", Path = "Z:\\three.exe" };
            Assert.True(editor.AddCategorized(new[] { (first, "Tools"), (second, "Tools"), (third, ""), (first, "Ignored") }));
            Assert.Equal(1, saves);
            Assert.Equal(1, changes);
            Assert.Equal(2, list.GetCategory("Tools").Count);
            Assert.Single(list.GetSpecialCategory(AppCategoryType.Uncategorized));
            Assert.False(editor.AddCategorized(new[] { (first, "Tools") }));
            Assert.False(CatalogEditor.Confirm(false, () => throw new InvalidOperationException()));
            Assert.Null(CatalogEditor.Confirm(null, () => throw new InvalidOperationException()));
            Assert.False(CatalogEditor.Confirm(true, () => false));
            Assert.True(CatalogEditor.Confirm(true, () => true));
        });

        [Theory]
        [InlineData("invalid-operation")]
        [InlineData("com")]
        [InlineData("missing")]
        [InlineData("non-full-trust")]
        public void OptionalLegacyStoreLookupCannotReplaceValidPrimaryWithOlderBackup(string outcome) => Run(path => {
            File.WriteAllText(path, LegacyPrimary);
            File.WriteAllText(path + ".bak", LegacyBackup);
            var lookedUp = new List<string>();
            string Lookup(string id)
            {
                lookedUp.Add(id);
                if (outcome == "invalid-operation") throw new InvalidOperationException("private");
                if (outcome == "com") throw new System.Runtime.InteropServices.COMException("private");
                return outcome == "missing" ? null : "Example.OtherEntryPoint";
            }
            using (var service = new AppGrabberService(path, null, Lookup))
            {
                var primary = service.CategoryList.GetCategory("Primary");
                Assert.NotNull(primary);
                Assert.Null(service.CategoryList.GetCategory("Older backup"));
                Assert.False(primary[0].AllowRunAsAdmin);
                Assert.True(primary[1].AllowRunAsAdmin);
                Assert.False(primary[2].AllowRunAsAdmin);
                Assert.True(primary[3].AllowRunAsAdmin);
                Assert.Equal(new[] { "Example.Primary!Legacy" }, lookedUp);
                Assert.Equal(new[] { "Legacy", "Explicit true", "Explicit false", "Win32" }, primary.Select(a => a.Name));
                Assert.Equal("Z:\\legacy.exe --action", primary[3].Target);
            }
            // The public XML-loading path has the same selected-data enrichment seam.
            lookedUp.Clear();
            Assert.NotNull(CategoryList.Deserialize(path, Lookup).GetCategory("Primary"));
            Assert.Equal(new[] { "Example.Primary!Legacy" }, lookedUp);
            Assert.Equal(LegacyPrimary, File.ReadAllText(path));
            Assert.Equal(LegacyBackup, File.ReadAllText(path + ".bak"));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp-*"));
        });

        [Fact]
        public void LegacyFullTrustInferencePreservesExplicitFlagsAndNeverRunsDuringSave() => Run(path => {
            File.WriteAllText(path, LegacyPrimary);
            File.WriteAllText(path + ".bak", LegacyBackup);
            int calls = 0;
            int callsDuringSave = 0;
            var targets = new List<string>();
            bool loading = true;
            using var service = new AppGrabberService(path, null, id => {
                if (!loading) callsDuringSave++;
                calls++;
                targets.Add(id);
                return "Windows.FullTrustApplication";
            });
            var primary = service.CategoryList.GetCategory("Primary");
            Assert.True(primary[0].AllowRunAsAdmin);
            Assert.True(primary[1].AllowRunAsAdmin);
            Assert.False(primary[2].AllowRunAsAdmin);
            Assert.True(primary[3].AllowRunAsAdmin);
            Assert.Equal(1, calls);
            Assert.Equal(new[] { "Example.Primary!Legacy" }, targets);
            Assert.Equal(LegacyPrimary, File.ReadAllText(path));
            Assert.Equal(LegacyBackup, File.ReadAllText(path + ".bak"));
            loading = false;
            Assert.NotNull(CatalogEditor.For(service).AddCategory("Edited"));
            Assert.Equal(CatalogSaveStatus.Saved, service.LastSaveResult.Status);
            // Both the candidate XML and existing primary/backup are parsed during
            // atomic validation; none of those reads performs Store discovery.
            service.CategoryList.Serialize(path);
            var parsed = CategoryList.ReadXml(path);
            Assert.Equal(service.CategoryList.Select(c => c.Name), parsed.Select(c => c.Name));
            Assert.Equal(1, calls);
            Assert.Equal(0, callsDuringSave);
            Assert.True(parsed.GetCategory("Primary")[0].AllowRunAsAdmin);
            Assert.False(parsed.GetCategory("Primary")[2].AllowRunAsAdmin);
        });

        [Fact]
        public void RawXmlParsingAndAtomicPersistenceLeaveLegacyStoreMetadataUnresolved() => Run(path => {
            File.WriteAllText(path, LegacyPrimary);
            File.WriteAllText(path + ".bak", LegacyBackup);
            var storage = new CatalogPersistence(path);
            Assert.NotNull(storage.Value.GetCategory("Primary"));
            Assert.Single(storage.Value.LegacyAdminCandidates);
            Assert.False(storage.Value.GetCategory("Primary")[0].AllowRunAsAdmin);
            var parsed = CategoryList.ParseXml(LegacyPrimary);
            Assert.Single(parsed.LegacyAdminCandidates);
            Assert.Equal("Example.Primary!Legacy", parsed.LegacyAdminCandidates[0].Target);
            Assert.Equal(CatalogSaveStatus.Saved, storage.Save(storage.Value).Status);
            Assert.Single(storage.Value.LegacyAdminCandidates);
            Assert.Equal(LegacyPrimary, File.ReadAllText(path + ".bak"));
            Assert.Equal("Z:\\legacy.exe --action", CategoryList.ReadXml(path).GetCategory("Primary")[3].Target);
        });

        [Theory]
        [MemberData(nameof(Languages))]
        public void EveryLanguageHasDistinctActionableSaveAndConflictMessagesWithoutPrivateData(string language)
        {
            var dictionary = (Dictionary<string, string>)typeof(DisplayString).Assembly
                .GetType("PlanBDesktop.Common.Localization.Language").GetField(language).GetValue(null);
            string failed = dictionary["sProgramsMenu_SaveFailed"], conflict = dictionary["sProgramsMenu_SaveConflict"];
            Assert.NotEqual(failed, conflict);
            Assert.InRange(failed.Length, 20, 300);
            Assert.InRange(conflict.Length, 20, 300);
            Assert.Contains("Plan B Windows", conflict);
            Assert.Empty(Fixtures.AppNamePrivacyFixtures.FindLeaks(new[] { failed, conflict }));
            Assert.DoesNotContain("C:\\", failed + conflict);
            Assert.DoesNotContain("synthetic.exe", failed + conflict);
        }
    }
}
