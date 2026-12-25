// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.MenuBar;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class MenuFolderSourceTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "PlanB-Menu-" + Guid.NewGuid().ToString("N"));
        public MenuFolderSourceTests() => Directory.CreateDirectory(root);
        public void Dispose() => Directory.Delete(root, true);
        private static bool SharingViolation(IOException error) => (error.HResult & 0xffff) is 32 or 33;
        private static async Task MoveFixtureDirectoryAsync(string current, string retained)
        {
            // Fixture replacement only: Windows background readers can briefly
            // deny rename. Never retry assertions, native opens, access denials
            // or arbitrary IO errors, and never force GC/close another handle.
            for (int attempt = 0; ; attempt++)
            {
                try { Directory.Move(current, retained); return; }
                catch (IOException error) when (SharingViolation(error) && attempt < 7)
                { await Task.Delay(TimeSpan.FromMilliseconds(25)); }
            }
        }
        [Fact]
        public async Task NativeEnumerationIsOneLevelReadOnlyAndNeverReturnsDocuments()
        {
            Directory.CreateDirectory(Path.Combine(root, "Second"));
            Directory.CreateDirectory(Path.Combine(root, "First"));
            Directory.CreateDirectory(Path.Combine(root, "First", "Nested"));
            File.WriteAllText(Path.Combine(root, "Budget-private-2026.xlsx"), "preserve");
            var source = new MenuFolderSource(null);
            var result = await source.ReadAsync(root, null, default);
            Assert.Equal(new[] { "First", "Second" }, result.Children.Select(c => c.Label));
            Assert.False(result.Limited); Assert.DoesNotContain("Private", result.Root.ToString());
            Assert.Equal("preserve", File.ReadAllText(Path.Combine(root, "Budget-private-2026.xlsx")));
            Assert.Single((await source.ReadAsync(result.Children[0].Token.Path, result.Children[0].Token, default)).Children);
            Assert.False((await source.ReadAsync(root, result.Root, default)).Limited);
        }
        [Fact]
        public async Task ReplacementOfFolderOrAncestorRevokesCapturedIdentity()
        {
            string parent = Path.Combine(root, "Parent"), child = Path.Combine(parent, "Child");
            Directory.CreateDirectory(child);
            var source = new MenuFolderSource(null);
            var captured = await source.ReadAsync(child, null, default);
            await MoveFixtureDirectoryAsync(parent, parent + "-old"); Directory.CreateDirectory(child);
            await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(child, captured.Root, default));
        }
        [Fact]
        public async Task MissingFileRemoteAndCancelledRootsFailBeforePublishing()
        {
            var source = new MenuFolderSource(null);
            string file = Path.Combine(root, "file"); File.WriteAllText(file, "safe");
            await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(file, null, default));
            await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(Path.Combine(root, "missing"), null, default));
            await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(@"\\server\Private", null, default));
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.ReadAsync(root, null, cancel.Token));
        }
        [Fact]
        public async Task NativeDirectoryWorkIsBounded()
        {
            for (int i = 0; i < 140; i++) Directory.CreateDirectory(Path.Combine(root, "folder" + i));
            var result = await new MenuFolderSource(null).ReadAsync(root, null, default);
            Assert.Equal(128, result.Children.Count); Assert.True(result.Limited);
        }
        [Fact]
        public async Task FileOnlyAndMixedInventoriesConsumeTheSameAllEntryBudget()
        {
            for (int i = 0; i < 140; i++) File.WriteAllText(Path.Combine(root, "file" + i), "preserve");
            var source = new MenuFolderSource(null);
            var files = await source.ReadAsync(root, null, default);
            Assert.Empty(files.Children); Assert.True(files.Limited);
            Directory.CreateDirectory(Path.Combine(root, "Folder"));
            var mixed = await source.ReadAsync(root, null, default);
            Assert.True(mixed.Limited); Assert.True(mixed.Children.Count <= 1);
            Assert.Equal(140, Directory.GetFiles(root).Length);
        }
        [Fact]
        public async Task JunctionCyclesAndRedirectedAncestorsAreNeverFollowed()
        {
            string link = Path.Combine(root, "Cycle");
            using (var process = Process.Start(new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "/c", "mklink", "/J", link, root }
            }))
            {
                await process.WaitForExitAsync(); Assert.Equal(0, process.ExitCode);
            }
            try
            {
                var source = new MenuFolderSource(null);
                Assert.Empty((await source.ReadAsync(root, null, default)).Children);
                await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(link, null, default));
            }
            finally { Directory.Delete(link); }
        }
        [Fact]
        public void ExplicitOpenRunsExistingBrowserCallbackOnlyWhileIdentityAndLifetimeAreCurrent()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                async Task Check()
                {
                    int opened = 0;
                    // Keep the fixture root stable. Replace only this dedicated
                    // child, whose old identity remains alive in its sibling.
                    string parent = Path.Combine(root, "Parent");
                    string current = Path.Combine(parent, "Current"), retained = Path.Combine(parent, "Retained");
                    Directory.CreateDirectory(current);
                    var source = new MenuFolderSource(dispatcher);
                    var result = await source.ReadAsync(current, null, default);
                    Assert.True(await source.OpenAsync(result.Root, path =>
                    {
                        Assert.Equal(current, path);
                        // Positive control: production pins must deny rename
                        // until this actual dispatcher callback has returned.
                        var blocked = Assert.Throws<IOException>(() => Directory.Move(current, retained));
                        Assert.True(SharingViolation(blocked));
                        var ancestorBlocked = Assert.Throws<IOException>(() => Directory.Move(parent, Path.Combine(root, "RetainedParent")));
                        Assert.True(SharingViolation(ancestorBlocked));
                        opened++; return true;
                    }, default));
                    using var cancel = new CancellationTokenSource(); cancel.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.OpenAsync(result.Root, _ => { opened++; return true; }, cancel.Token));
                    await MoveFixtureDirectoryAsync(current, retained);
                    Directory.CreateDirectory(current);
                    Assert.False(await source.OpenAsync(result.Root, _ => { opened++; return true; }, default));
                    Assert.Equal(1, opened);
                    var replacement = await source.ReadAsync(current, null, default);
                    Assert.NotEqual(result.Root.Identity, replacement.Root.Identity);
                    Assert.True(await source.OpenAsync(replacement.Root, path => { Assert.Equal(current, path); opened++; return true; }, default));
                    Assert.Equal(2, opened);
                    // Attribute reads still work without listing rights. A
                    // metadata-only handle must not silently bypass this denial.
                    var directory = new DirectoryInfo(current);
                    var originalAccess = directory.GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorBinaryForm();
                    var deniedAccess = directory.GetAccessControl(AccessControlSections.Access);
                    using var identity = WindowsIdentity.GetCurrent();
                    deniedAccess.AddAccessRule(new FileSystemAccessRule(identity.User, FileSystemRights.ListDirectory,
                        InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny));
                    try
                    {
                        directory.SetAccessControl(deniedAccess);
                        Assert.True((File.GetAttributes(current) & FileAttributes.Directory) != 0);
                        Assert.False(await source.OpenAsync(replacement.Root, _ => { opened++; return true; }, default));
                        Assert.Equal(2, opened);
                    }
                    finally
                    {
                        var restoredAccess = new DirectorySecurity();
                        restoredAccess.SetSecurityDescriptorBinaryForm(originalAccess, AccessControlSections.Access);
                        directory.SetAccessControl(restoredAccess);
                    }
                    Assert.True(await source.OpenAsync(replacement.Root, _ => { opened++; return true; }, default));
                    Assert.Equal(3, opened);
                }
                var work = Check();
                _ = work.ContinueWith(t => dispatcher.BeginInvoke(new Action(() =>
                {
                    try { t.GetAwaiter().GetResult(); } catch (Exception error) { failure = error; }
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                })), TaskScheduler.Default);
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
