// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using PlanBDesktop.AppGrabber;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class CatalogEditorTests
    {
        private const string Win32 = "<Application AskAlwaysAdmin='True' AlwaysAdmin='True' AllowRunAsAdmin='True'><Name>Editor</Name><Path>Z:\\Editor.lnk</Path><Target>Z:\\Editor.exe --synthetic</Target></Application>";
        private const string Store = "<Application AllowRunAsAdmin='False'><Name>Draw</Name><Path>appx:Example.Draw!App</Path><Target>Example.Draw!App</Target></Application>";
        private const string Imported = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'>" + Win32 + Win32 + Store +
            "</Category><Category Name='Uncategorized' Type='2'/><Category Name='Hidden' ShowInMenu='False'>" + Win32 + Store +
            "</Category><Category Name='Other'/></CategoryList>";

        private static void Run(Action<string, CategoryList> test)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                string root = Path.Combine(Path.GetTempPath(), "CatalogEditor-" + Guid.NewGuid());
                Directory.CreateDirectory(root);
                string path = Path.Combine(root, "PlanBAppConfig.xml");
                try
                {
                    File.WriteAllText(path, Imported);
                    test(path, CategoryList.Deserialize(path));
                }
                catch (Exception ex) { failure = ex; }
                finally { Directory.Delete(root, true); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA timed out.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [Fact]
        public void ImportedMoveRenameDeleteAndCategoryOrderCommitOnceEach() => Run((path, list) =>
        {
            int saves = 0;
            var editor = new CatalogEditor(list, () => { saves++; list.Serialize(path); });
            var hidden = list.GetCategory("Hidden");
            var other = list.GetCategory("Other");
            var app = hidden[0];
            Assert.True(editor.Move(app, other));
            Assert.Equal(1, saves);
            Assert.Same(other, app.Category);
            Assert.Equal(2, list.GetSpecialCategory(AppCategoryType.All).Count);
            Assert.True(editor.Rename(app, "Chosen action"));
            Assert.True(editor.Rename(other, "Tools"));
            Assert.True(editor.Reorder(other, 3));
            Assert.True(editor.Delete(hidden));
            Assert.Equal(5, saves);
            var again = CategoryList.Deserialize(path);
            Assert.Equal(list.Select(c => c.Name), again.Select(c => c.Name));
            Assert.Equal("Chosen action", again.GetCategory("Tools")[0].Name);
            Assert.Equal("Z:\\Editor.exe --synthetic", again.GetCategory("Tools")[0].Target);
            Assert.True(again.GetCategory("Tools")[0].AlwaysAdmin);
            Assert.Single(again.GetSpecialCategory(AppCategoryType.Uncategorized));
        });

        [Fact]
        public void PinsPreserveImportedDuplicatesAndReorderUnpinWithoutChangingPrograms() => Run((path, list) =>
        {
            int saves = 0;
            var editor = new CatalogEditor(list, () => { saves++; list.Serialize(path); });
            var pins = list.GetSpecialCategory(AppCategoryType.QuickLaunch);
            Assert.Equal(3, pins.Count);
            Assert.False(editor.Pin(list.GetCategory("Hidden")[0]));
            Assert.True(editor.ReorderPin(pins[2], 0));
            Assert.True(editor.Unpin(pins[0]));
            Assert.True(editor.Pin(list.GetCategory("Hidden")[1], 0));
            Assert.Equal(3, saves);
            Assert.Equal(2, list.FlatList.Count);
            var again = CategoryList.Deserialize(path).GetSpecialCategory(AppCategoryType.QuickLaunch);
            Assert.Equal(pins.Select(a => a.Target), again.Select(a => a.Target));
            Assert.True(again[1].AskAlwaysAdmin);
            Assert.True(again[1].AlwaysAdmin);
        });

        [Fact]
        public void PinningPackagedDesktopWindowRetainsItsActivationId() => Run((path, _) =>
        {
            const string id = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";
            using var catalog = new AppGrabberService(path);
            using var quickLaunch = new QuickLaunchManager(catalog, new PlanBDesktop.Common.Settings());
            var processAppId = QuickLaunchManager.GetWindowApplicationId(null, () => id);
            quickLaunch.AddWindowToQuickLaunch(processAppId, @"C:\Program Files\WindowsApps\WindowsTerminal\WindowsTerminal.exe",
                false, registeredId =>
                {
                    Assert.Equal(id, registeredId);
                    return new ApplicationInfo { Name = "Terminal", Path = "appx:" + id, Target = id, AllowRunAsAdmin = true };
                });

            var pin = Assert.Single(CategoryList.Deserialize(path).GetSpecialCategory(AppCategoryType.QuickLaunch)
                .Where(app => app.Target == id));
            Assert.True(pin.IsStoreApp);
            Assert.True(catalog.LaunchProgramWithOutcome(pin, (_, _, _) => throw new InvalidOperationException("Tried a file launch"),
                aumid => { Assert.Equal(id, aumid); return true; }, () => throw new InvalidOperationException("Activation failed")));
        });

        [Fact]
        public void BatchAddsUseLegacyDuplicateRulesAndOneSave() => Run((path, list) =>
        {
            int saves = 0;
            var editor = new CatalogEditor(list, () => saves++);
            var one = new ApplicationInfo { Name = "One", Path = "Z:\\one.exe", Target = "Z:\\one.exe" };
            var two = new ApplicationInfo { Name = "Two", Path = "appx:Example.Two!App", Target = "Example.Two!App" };
            Assert.True(editor.Add(new[] { one, one, two, null }, AppCategoryType.Standard, 0));
            Assert.Equal(1, saves);
            Assert.Equal(new[] { "One", "Two" }, list.GetSpecialCategory(AppCategoryType.Uncategorized).Select(a => a.Name));
            Assert.False(editor.Add(new[] { one, two }, AppCategoryType.Uncategorized));
            Assert.True(editor.Pin(one));
            Assert.True(editor.Delete(list.GetSpecialCategory(AppCategoryType.Uncategorized)[0]));
            Assert.Equal(3, saves);
        });

        [Fact]
        public void RejectedAndNoopOperationsNeverSaveOrChangeOriginalBytes() => Run((path, list) =>
        {
            int saves = 0;
            var editor = new CatalogEditor(list, () => saves++);
            var all = list.GetSpecialCategory(AppCategoryType.All);
            var hidden = list.GetCategory("Hidden");
            var app = hidden[0];
            Assert.False(editor.Delete(all));
            Assert.False(editor.Rename(all, "Oops"));
            Assert.False(editor.Rename(hidden, hidden.Name));
            Assert.False(editor.Rename(hidden, null));
            Assert.False(editor.Rename(app, app.Name));
            Assert.False(editor.Rename((ApplicationInfo)null, "x"));
            Assert.False(editor.Delete((ApplicationInfo)null));
            Assert.False(editor.Move(app, all));
            Assert.False(editor.Move(app, hidden));
            Assert.False(editor.Move(app, new Category("foreign")));
            Assert.False(editor.Reorder(hidden, 0));
            Assert.False(editor.Reorder(hidden, 99));
            Assert.False(editor.Reorder(hidden, list.IndexOf(hidden)));
            Assert.False(editor.ReorderPin(app, -1));
            Assert.False(editor.Unpin(app));
            Assert.False(editor.Add(null, AppCategoryType.Standard));
            Assert.False(editor.Add(new[] { app }, AppCategoryType.All));
            Assert.False(editor.Add(new[] { app }, AppCategoryType.QuickLaunch, 99));
            Assert.False(editor.Add(new[] { app }, AppCategoryType.QuickLaunch, -2));
            Assert.False(editor.Add(new[] { app }, (AppCategoryType)99));
            Assert.False(editor.Rename(app, null));
            Assert.False(editor.Move(null, hidden));
            Assert.Null(editor.AddCategory(null));
            Assert.Null(editor.AddCategory("No", new ApplicationInfo()));
            Assert.Equal(0, saves);
            Assert.Equal(Imported, File.ReadAllText(path));
        });

        [Fact]
        public void DraftCancelIsIsolatedAndCommitPreservesPinsAndHiddenGroups() => Run((path, list) =>
        {
            var pins = list.GetSpecialCategory(AppCategoryType.QuickLaunch);
            var draft = CatalogEditor.CreateDraft(list);
            var edit = new CatalogEditor(draft);
            var hidden = draft.GetCategory("Hidden");
            Assert.False(hidden.ShowInMenu);
            Assert.True(edit.Rename(hidden[0], "Draft"));
            Assert.Equal("Editor", list.GetCategory("Hidden")[0].Name);
            Assert.Equal(Imported, File.ReadAllText(path));
            Assert.False(edit.Move(hidden[0], draft.GetSpecialCategory(AppCategoryType.QuickLaunch)));
            var added = edit.AddCategory("New", hidden[0]);
            Assert.NotNull(added);
            var fresh = new ApplicationInfo { Name = "Fresh", Path = "Z:\\fresh.exe" };
            Assert.True(edit.AddToCategory(fresh, added));
            Assert.False(edit.AddToCategory(fresh, added));
            Assert.False(edit.AddToCategory(null, added));
            int saves = 0;
            new CatalogEditor(list, () => { saves++; list.Serialize(path); }).Replace(draft);
            Assert.Equal(1, saves);
            Assert.Same(pins, list.GetSpecialCategory(AppCategoryType.QuickLaunch));
            Assert.Equal(3, pins.Count);
            var again = CategoryList.Deserialize(path);
            Assert.False(again.GetCategory("Hidden").ShowInMenu);
            Assert.Equal("Draft", again.GetCategory("New")[0].Name);
            Assert.Equal(again.FlatList.Count, again.GetSpecialCategory(AppCategoryType.All).Count);
        });

        [Fact]
        public void DroppingPinOnProgramsOnlyUnpinsAndSpecialCategoriesCannotMove() => Run((path, list) =>
        {
            int saves = 0;
            var editor = new CatalogEditor(list, () => saves++);
            var pins = list.GetSpecialCategory(AppCategoryType.QuickLaunch);
            Assert.True(editor.Move(pins[0], list.GetCategory("Other")));
            Assert.Empty(list.GetCategory("Other"));
            Assert.Equal(2, list.FlatList.Count);
            Assert.False(editor.Reorder(pins, 3));
            Assert.Null(editor.AddCategory("No", pins[0]));
            Assert.Equal(1, saves);
        });

        [Fact]
        public void DuplicateGroupNamesAndSelectedPinIdentitySurviveDraftAndReload() => Run((path, list) =>
        {
            var edit = new CatalogEditor(list);
            var first = edit.AddCategory("Untitled");
            var second = edit.AddCategory("Untitled");
            Assert.True(edit.AddToCategory(new ApplicationInfo { Name = "First", Path = "Z:\\first.exe" }, first));
            Assert.True(edit.AddToCategory(new ApplicationInfo { Name = "Second", Path = "Z:\\second.exe" }, second));
            edit.Replace(CatalogEditor.CreateDraft(list));
            Assert.NotSame(list[list.Count - 1], list[list.Count - 2]);
            Assert.Equal("First", list[list.Count - 2][0].Name);
            Assert.Equal("Second", list[list.Count - 1][0].Name);
            var pins = list.GetSpecialCategory(AppCategoryType.QuickLaunch);
            var selected = pins[1];
            selected.Target = "Z:\\different.exe --action";
            selected.AlwaysAdmin = false;
            Assert.True(edit.ReorderPin(selected, 0));
            Assert.Same(selected, pins[0]);
            Assert.True(edit.Unpin(selected));
            Assert.Equal("Z:\\Editor.exe --synthetic", pins[0].Target);
            Assert.True(pins[0].AlwaysAdmin);
            list.Serialize(path);
            var again = CategoryList.Deserialize(path);
            Assert.Equal("First", again[again.Count - 2][0].Name);
            Assert.Equal("Second", again[again.Count - 1][0].Name);
            Assert.Equal(pins.Select(p => p.Target), again.GetSpecialCategory(AppCategoryType.QuickLaunch).Select(p => p.Target));
            edit.Replace(CatalogEditor.CreateDraft(list));
            int events = 0;
            list.CategoryChanged += (_, __) => events++;
            Assert.True(edit.Pin(new ApplicationInfo { Name = "One event", Path = "Z:\\event.exe" }));
            Assert.Equal(1, events);
        });
    }
}
