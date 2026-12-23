// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.AppGrabber;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Taskbar;
using CairoDesktop.Taskbar.Services;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Tests.Fixtures;
using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using Bar = CairoDesktop.Taskbar.Taskbar;
using Identity = CairoDesktop.Common.ApplicationIdentity;

namespace CairoDesktop.Testing
{
    // Physical guard precedes every process. No native inventory ingestion,
    // installed catalog discovery or external launch is enabled.
    internal static class ApplicationRulesScenario
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr handle, StringBuilder value, int capacity);
        private static string Rules(bool restricted) => "schema=1\n[[rules]]\nmatch.aumid=['PlanB.Rules.First']\ngroup='Editors'\npreviews=" + (!restricted).ToString().ToLowerInvariant() +
            "\n[[rules]]\nmatch.aumid=['PlanB.Rules.Hidden']\ngroup='Editors'\ntaskbar=false\npreviews=false\n";
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"], scale = options["resolution"] == "1366x768" ? "Low" : "High";
            bool restarted = Path.GetFileName(output) == "restart";
            string archive = Path.Combine(restarted ? Path.GetDirectoryName(output) : output, "restart-state");
            Directory.CreateDirectory(output);
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "ApplicationRules", ["restarted"] = restarted };
            var checks = new List<string>(); var cleanup = new List<string>(); var input = new List<object>();
            var pointerStates = new List<object>(); report["pointerStates"] = pointerStates;
            string stage = "setup"; void Require(bool value, string id) { stage = id; checks.Add(id); if (!value) throw new InvalidOperationException(id); }
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var profile = Identity.Profile;
            ShellManagerService shell = null; WindowManager manager = null; DesktopConfigurationService coordinator = null;
            TaskbarWindowService service = null; WindowMetadataService metadata = null; AppGrabberService catalog = null;
            Bar bar = null; TaskbarWidgets view = null; bool profileOwned = false;
            var targets = new List<Window>(); var members = new List<ApplicationWindow>(); var previews = new PreviewAudit();
            NativePoint cursor = default; bool cursorOwned = false;
            byte[] menuBytes = null, backupBytes = null;
            try
            {
                Require(PhysicalDesktopAuthorization.IsPhysical, "physical-only-application-rules");
                Require(GetCursorPos(out cursor), "owned-hover-cursor-saved"); cursorOwned = true;
                Require(!Directory.Exists(profile.LocalDirectory) && !Directory.Exists(profile.RoamingDirectory), "fresh-profile-before-restore");
                profile.EnsureDirectories(); profileOwned = true;
                string config = Path.Combine(profile.RoamingDirectory, "config"); Directory.CreateDirectory(config);
                string rulesFile = Path.Combine(config, "rules.toml"), aliasesFile = Path.Combine(config, "aliases.toml");
                const string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'><Application><Name>Editor</Name><Path>appx:PlanB.Rules.First</Path><Target>PlanB.Rules.First</Target></Application></Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'><Application><Name>tab-CANARY</Name><Path>appx:PlanB.Rules.Other</Path><Target>PlanB.Rules.Other</Target></Application></Category></CategoryList>";
                if (restarted)
                {
                    foreach (var pair in new[] { ("menu.xml", profile.AppGrabberFile), ("backup.xml", profile.AppGrabberFile + ".bak"), ("rules.toml", rulesFile), ("aliases.toml", aliasesFile) })
                    { Physical.PhysicalDesktopPolicy.RejectLinks(Path.Combine(archive, pair.Item1)); File.Copy(Path.Combine(archive, pair.Item1), pair.Item2); }
                }
                else
                {
                    File.WriteAllText(profile.AppGrabberFile, xml); File.WriteAllText(profile.AppGrabberFile + ".bak", xml);
                    File.WriteAllText(rulesFile, Rules(false));
                    File.WriteAllText(aliasesFile, "schema=1\n[aliases.aumid]\n'PlanB.Rules.First'='Editor'\n'PlanB.Rules.Hidden'='Editor'\n'PlanB.Rules.Other'='Editor'\n");
                }
                File.WriteAllText(profile.StacksFile, "<ArrayOfString />");
                menuBytes = File.ReadAllBytes(profile.AppGrabberFile); backupBytes = File.ReadAllBytes(profile.AppGrabberFile + ".bak");
                if (restarted) report["restoredInputHashes"] = new Dictionary<string, string> {
                    ["menu.xml"] = Hash(profile.AppGrabberFile), ["backup.xml"] = Hash(profile.AppGrabberFile + ".bak"), ["rules.toml"] = Hash(rulesFile), ["aliases.toml"] = Hash(aliasesFile) };
                report["menuSha256"] = Convert.ToHexString(SHA256.HashData(menuBytes));
                report["rulesSha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(rulesFile)));
                var settings = new Settings { Language = "en_US", EnableMenuBar = false, EnableTaskbar = true, EnableDesktop = false,
                    EnableSysTray = false, EnableTaskbarMultiMon = false, TaskbarMode = 0, TaskbarEdge = AppBarEdge.Top,
                    EnableMenuBarBlur = false, EnableTaskbarThumbnails = true, ShowTaskbarLabels = true, TaskbarGroupingStyle = 0 };
                SyntheticSettings.Publish(settings);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/CairoDesktop;component/Themes/Cairo.xaml") });
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher);
                catalog = new AppGrabberService(profile.AppGrabberFile);
                shell = new(settings); manager = new(facade, NullLogger<WindowManager>.Instance, shell);
                metadata = new(new WindowIdentityLookup(), null);
                service = new(facade, new AppBarEventService(), shell, manager, new Desktop(), catalog, new ScenarioCommands(), settings, metadata, initializeTaskInventory: false);
                coordinator = new(settings, manager, config); coordinator.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                var inventory = (IList)((ICollectionView)shell.ShellManager.Tasks.GroupedWindows).SourceCollection;
                Require(inventory.Count == 0 && !inventory.IsReadOnly, "isolated-synthetic-inventory");
                foreach (var id in new[] { "First", "Hidden", "Other" })
                {
                    var target = new Window { Title = "Budget-private-2026.xlsx tab-CANARY " + id, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
                        Left = 700, Top = 450, Width = 180, Height = 100, Content = new TextBlock { Text = "Owned synthetic pixels", Background = Brushes.White } };
                    target.Show(); var handle = new WindowInteropHelper(target).Handle; TaskbarNamesScenario.SetId(handle, "PlanB.Rules." + id);
                    var member = TaskbarNamesScenario.ManagedWindow(handle, target.Title, "制作"); targets.Add(target); members.Add(member); inventory.Add(member);
                }
                service.Register(); manager.InitialSetup(); bar = (Bar)service.Windows.Single(); view = (TaskbarWidgets)bar.FindName("TaskWidgets");
                shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false;
                app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await coordinator.ReloadAsync();
                        await Until(() => coordinator.Diagnostic == null && members.All(member => bar.TaskNames.GetName(member)?.Name.Label == (restarted ? "IDEA" : "Editor")), "verified-identities-and-rule-file");
                        await PhysicalInputFixture.Acquire(bar, checks, input);
                        await Until(() => view.Windows.Items.Count == 2 && view.PopupList.Items.Count == 3, "hidden-task-only-removed-from-running-source");
                        Require(members[0].Category == "Editors" && members[1].Category == "Editors" && members[2].Category == "制作", "rules-and-explicit-catalog-provenance");
                        Require(!ReferenceEquals(view.Windows.ItemsSource, view.PopupList.ItemsSource), "independent-popup-source");
                        var visible = Descendants<TaskButton>(view.Windows).First(button => button.WindowGroup?.Contains(members[0]) == true);
                        Require(!visible.WindowGroup.Contains(members[1]), "hidden-peer-excluded-from-thumbnail-membership");
                        int ruleRevisionNotices = 0; EventHandler<TaskDisplayNames.RuleChanges> observer = (_, _) => ruleRevisionNotices++;
                        bar.TaskNames.RulePresentationChanged += observer;
                        foreach (var member in members) { typeof(ApplicationWindow).GetField("_title", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(member, "title-CANARY-L1 Editor"); member.OnPropertyChanged("Title"); }
                        Require(ruleRevisionNotices == 0 && members[2].Category == "制作", "title-churn-and-shared-alias-do-not-regroup");
                        bar.TaskNames.RulePresentationChanged -= observer;
                        await OpenList();
                        var hidden = Descendants<TaskButton>(view.PopupList).Single(button => button.WindowGroup?.Contains(members[1]) == true && button.WindowGroup.Count == 1);
                        ((Button)hidden.FindName("btn")).Focus(); await Present();
                        Require(Keyboard.FocusedElement is Button, "hidden-task-has-keyboard-focus");
                        Pulse(0x0D); await Until(() => GetForegroundWindow() == members[1].Handle, "native-enter-selects-hidden-task-through-independent-list");
                        view.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                        await PhysicalInputFixture.Acquire(bar, checks, input);
                        // Pending metadata must deny before any DWM/Peek call.
                        await bar.TaskNames.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10));
                        ((System.Windows.Threading.DispatcherTimer)typeof(TaskbarWindowService).GetField("_identityTimer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(service)).Stop();
                        bar.TaskNames.GetName(members[0]).Invalidate();
                        visible = await Hover();
                        Require(previews.Registers == 0 && previews.PeekStarts == 0, "pending-identity-zero-pixel-acquisition");
                        visible.ThumbWindow.Close(); visible.ThumbWindow = null;
                        bar.TaskNames.RefreshIdentities(); await Until(() => bar.TaskNames.GetName(members[0]).HasIdentity, "metadata-revalidated");
                        if (!restarted)
                        {
                            visible = await Hover();
                            await Until(() => previews.Active.Count == 1, "positive-native-preview-control");
                            var thumb = visible.ThumbWindow; bool aggregate = thumb.ShowThumbnails;
                            var image = Descendants<DwmThumbnail>(thumb).Single(); image.Peek(true, bar.Handle);
                            Require(previews.PeekStarts > 0, "positive-native-peek-control");
                            // Keep the real popup open throughout. Only the pixel
                            // restriction can take effect before normal publication.
                            int previousStops = previews.PeekStops;
                            settings.EnableTaskbarThumbnails = false;
                            Require(settings.EnableTaskbarThumbnails && thumb.IsVisible && previews.Active.Count == 0 &&
                                previews.PeekStops > previousStops, "deferred-preference-off-revokes-image-and-peek");
                            int beforeDenied = previews.Registers, beforePeek = previews.PeekStarts;
                            image.Refresh(); image.Peek(true, bar.Handle); await Present();
                            Require(previews.Registers == beforeDenied && previews.PeekStarts == beforePeek,
                                "deferred-preference-off-denies-reacquisition");
                            bool prematureGrant = false;
                            void ObserveGrant(object sender, EventArgs args) =>
                                prematureGrant |= settings.EnableTaskbarThumbnails && bar.TaskNames.ResolveRules(members[0]).Previews.Value;
                            RuleConfigurationState.Changed += ObserveGrant;
                            try
                            {
                                thumb.Close(); visible.ThumbWindow = null;
                                await Until(() => !settings.EnableTaskbarThumbnails && !RuleConfigurationState.PreviewOffPending,
                                    "deferred-preference-off-commits-after-popup-close");
                                Require(!prematureGrant && previews.Registers == beforeDenied, "preference-replay-never-grants-before-commit");
                            }
                            finally { RuleConfigurationState.Changed -= ObserveGrant; }
                            settings.EnableTaskbarThumbnails = true;
                            visible = await Hover(); thumb = visible.ThumbWindow;
                            image = Descendants<DwmThumbnail>(thumb).Single();
                            await Until(() => previews.Active.Count == 1, "reenabled-preference-restores-image");
                            previousStops = previews.PeekStops;
                            image.Peek(true, bar.Handle);
                            Require(previews.PeekStarts > beforePeek, "positive-peek-before-file-disable");
                            string desktopFile = Path.Combine(config, "desktop.toml");
                            File.WriteAllText(desktopFile, "schema=1\ntaskbar.thumbnails=false\ntaskbar.labels=false\n");
                            var disable = coordinator.ReloadAsync();
                            await Until(() => previews.Active.Count == 0 && previews.PeekStops > previousStops,
                                "deferred-file-off-revokes-image-and-peek");
                            Require(thumb.IsVisible && settings.EnableTaskbarThumbnails && settings.ShowTaskbarLabels,
                                "deferred-file-off-leaves-other-settings-staged");
                            beforeDenied = previews.Registers; beforePeek = previews.PeekStarts;
                            image.Refresh(); image.Peek(true, bar.Handle); await Present();
                            Require(previews.Registers == beforeDenied && previews.PeekStarts == beforePeek,
                                "deferred-file-off-denies-reacquisition");
                            File.Delete(desktopFile);
                            var withdraw = coordinator.ReloadAsync();
                            await Until(() => thumb.IsVisible && previews.Active.Count == 1, "withdrawn-file-off-restores-image");
                            previousStops = previews.PeekStops;
                            image.Peek(true, bar.Handle);
                            Require(previews.PeekStarts > beforePeek, "positive-peek-before-rule-disable");
                            File.WriteAllText(rulesFile, Rules(true)); var pending = coordinator.ReloadAsync();
                            await Until(() => RuleConfigurationState.Pending != null && previews.Active.Count == 0, "restrictive-reload-revokes-active-preview-before-popup-close");
                            Require(aggregate && thumb.ShowThumbnails && previews.PeekStops > previousStops, "per-member-teardown-with-unchanged-showthumbnails");
                            int registers = previews.Registers, peeks = previews.PeekStarts;
                            image.Refresh(); image.Peek(true, bar.Handle); await Task.Delay(100);
                            Require(registers == previews.Registers && peeks == previews.PeekStarts, "pending-restriction-denies-register-and-peek");
                            thumb.Close(); visible.ThumbWindow = null;
                            await Task.WhenAll(disable, withdraw, pending).WaitAsync(TimeSpan.FromSeconds(15));
                            await Until(() => RuleConfigurationState.Pending == null && !bar.TaskNames.ResolveRules(members[0]).Previews.Value, "coherent-restrictive-generation-applied");
                        }
                        settings.EnableTaskbarThumbnails = false;
                        await Until(() => !settings.EnableTaskbarThumbnails, "global-preview-off");
                        int beforeGlobal = previews.Registers;
                        await OpenList(); Require(view.PopupList.Items.Count == 3 && beforeGlobal == previews.Registers, "global-off-preserves-alternate-access-without-pixels");
                        view.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty, false); await Present();
                        settings.EnableTaskbarThumbnails = true;
                        visible = await Hover(); await Present();
                        Require(visible.ThumbWindow?.IsVisible == true, "restricted-caption-popup-remains-usable");
                        Require(previews.Active.Count == 0, "committed-restriction-has-no-native-image");
                        visible.ThumbWindow?.Close(); visible.ThumbWindow = null;
                        // A temporary in-memory rename tests the catalog notification
                        // path, then restores it without an edit/save operation.
                        var category = catalog.CategoryList.GetCategory("制作"); category.Name = "制作 renamed";
                        await Until(() => members[2].Category == "制作 renamed", "explicit-category-rename-refreshes-affected-task");
                        Require(members[0].Category == "Editors", "category-rename-preserves-rule-group"); category.Name = "制作";
                        File.WriteAllText(aliasesFile, File.ReadAllText(aliasesFile).Replace("='Editor'", "='IDEA'"));
                        await coordinator.ReloadAsync(); await Until(() => members.All(member => bar.TaskNames.GetName(member).Name.Label == "IDEA"), "alias-reload-only-changes-labels");
                        Require(view.Windows.Items.Count == 2 && members[0].Category == "Editors" && members[2].Category == "制作", "alias-collision-keeps-identity-and-membership");
                        Require(menuBytes.SequenceEqual(File.ReadAllBytes(profile.AppGrabberFile)) && backupBytes.SequenceEqual(File.ReadAllBytes(profile.AppGrabberFile + ".bak")), "imported-menu-and-backup-byte-proof");
                        var canary = new TextBlock { Text = "Budget-private-2026.xlsx tab-CANARY" };
                        var panel = (StackPanel)bar.FindName("grdTaskbar"); panel.Children.Add(canary); await Present();
                        Require(AppNamePrivacyFixtures.FindLeaks((await Uia(bar, view.Popup)).Select(row => row.Name + " " + row.Help)).Count > 0, "uia-canary-positive-control");
                        panel.Children.Remove(canary); await Present();
                        await Capture();
                        Require(previews.Violations == 0 && previews.Active.Count == 0, "no-prohibited-pixels-or-retained-native-registration");
                        if (!restarted)
                        {
                            Directory.CreateDirectory(archive);
                            foreach (var pair in new[] { ("menu.xml", profile.AppGrabberFile), ("backup.xml", profile.AppGrabberFile + ".bak"), ("rules.toml", rulesFile), ("aliases.toml", aliasesFile) }) File.Copy(pair.Item2, Path.Combine(archive, pair.Item1));
                            report["restartInputHashes"] = Directory.GetFiles(archive).ToDictionary(Path.GetFileName, Hash);
                            File.WriteAllText(Path.Combine(archive, "identity.txt"), options["physical-review-sha256"] + "\n" + options["resolution"]);
                        }
                        report["status"] = "passed";
                    }
                    catch (Exception error) { report["failedCheck"] = stage; report["failure"] = ComponentFailure.Describe(error); }
                    finally { CloseBars(); app.Shutdown(); }
                });
                app.Run();
                bool Permitted(IntPtr source)
                {
                    var member = members.FirstOrDefault(value => value.Handle == source);
                    return member != null && settings.EnableTaskbarThumbnails && bar.TaskNames.ResolveRules(member).Previews.Value && bar.TaskNames.GetName(member)?.HasIdentity == true;
                }
                async Task Until(Func<bool> ready, string id)
                { stage = id; var end = DateTime.UtcNow.AddSeconds(15); while (!ready()) { if (DateTime.UtcNow >= end) throw new TimeoutException(id); await Present(); await Task.Delay(30); } checks.Add(id); }
                async Task Present() { await Task.Delay(90); await ComponentScenario.Present(bar); }
                async Task<TaskButton> Hover()
                {
                    await Move(() => view.ListButton); ClosePreviews();
                    await Present();
                    TaskButton Current()
                    {
                        var button = Descendants<TaskButton>(view.Windows).FirstOrDefault(value => value.WindowGroup?.Contains(members[0]) == true && value.IsLoaded && value.IsVisible);
                        if (button != null) button.PreviewNativeDecorator = native => new GuardedPreview(native, previews, Permitted);
                        return button;
                    }
                    Button Inner() => Current()?.FindName("btn") as Button;
                    await Until(() => Inner() is { IsMouseOver: false }, "leave-owned-task-before-hover");
                    await Move(() => Inner());
                    await Until(() => Inner()?.IsMouseOver == true && Current()?.ThumbWindow?.IsLoaded == true, "native-hover-opens-task-caption");
                    return Current();
                }
                void ClosePreviews()
                {
                    foreach (var button in Descendants<TaskButton>(view.Windows).Concat(Descendants<TaskButton>(view.PopupList)).ToArray())
                        if (button.ThumbWindow is { } thumb) { thumb.Close(); button.ThumbWindow = null; }
                }
                async Task Move(Func<FrameworkElement> acquire)
                {
                    var clock = Stopwatch.StartNew(); int attempt = 0, stable = 0;
                    FrameworkElement previous = null; int[] previousBounds = null; object last = null;
                    // Grouping replaces containers and changes the width of the
                    // centered surface. Reacquire after every compositor barrier;
                    // dimensions alone never authorize pointer movement.
                    while (clock.Elapsed < TimeSpan.FromSeconds(15))
                    {
                        await Present(); ++attempt;
                        var element = acquire();
                        if (element == null || !element.IsLoaded || !element.IsVisible || !element.IsEnabled ||
                            !element.IsHitTestVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0 ||
                            PresentationSource.FromVisual(element) is not HwndSource source || source.Handle != bar.Handle)
                        { previous = null; previousBounds = null; stable = 0; continue; }
                        var center = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                        var top = element.PointToScreen(new Point());
                        var bottom = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
                        var bounds = new[] { (int)Math.Floor(top.X), (int)Math.Floor(top.Y), (int)Math.Ceiling(bottom.X), (int)Math.Ceiling(bottom.Y), (int)center.X, (int)center.Y };
                        stable = ReferenceEquals(previous, element) && previousBounds?.SequenceEqual(bounds) == true ? stable + 1 : 1;
                        previous = element; previousBounds = bounds;
                        var point = new NativePoint { X = (int)center.X, Y = (int)center.Y };
                        IntPtr hit = WindowFromPoint(point);
                        var logicalHit = element.InputHitTest(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                        bool owned = hit == bar.Handle;
                        bool admitted = stable >= 2 && owned && logicalHit != null && element.IsArrangeValid && element.IsMeasureValid;
                        bool moved = admitted && SetCursorPos(point.X, point.Y);
                        int error = moved || !admitted ? 0 : Marshal.GetLastWin32Error();
                        GetCursorPos(out var actual); var name = new StringBuilder(128); GetClassName(hit, name, name.Capacity);
                        last = new { stage, attempt, stableGeometryFrames = stable, elapsedMs = clock.ElapsedMilliseconds,
                            element = element.Name, element.IsLoaded, element.IsVisible, element.IsHitTestVisible,
                            element.IsEnabled, element.ActualWidth, element.ActualHeight, element.Opacity, element.IsMeasureValid, element.IsArrangeValid,
                            logicalHit = logicalHit?.GetType().Name, targetBounds = bounds.Take(4).ToArray(),
                            compositorSettled = true, center = new[] { point.X, point.Y },
                            actualCursor = new[] { actual.X, actual.Y }, target = bar.Handle.ToInt64(), hit = hit.ToInt64(),
                            hitRoot = GetAncestor(hit, 2).ToInt64(), hitProcess = hit == IntPtr.Zero ? 0 : HostedDesktopNative.WindowProcessId(hit),
                            hitClass = name.ToString(), barBounds = HostedDesktopNative.WindowBounds(bar.Handle),
                            view.Popup.IsOpen, foreground = GetForegroundWindow().ToInt64(), owned, admitted, moved, error };
                        if (attempt == 1 && pointerStates.Count < 64) pointerStates.Add(last);
                        if (!admitted) continue;
                        if (pointerStates.Count < 64) pointerStates.Add(last);
                        Require(owned && moved, "owned-task-hover-hit-test");
                        await bar.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Input);
                        await Present();
                        // A replacement during input delivery invalidates this
                        // observation. The next attempt must independently qualify.
                        if (ReferenceEquals(acquire(), element) && element.IsLoaded && element.IsVisible && element.IsHitTestVisible)
                        {
                            var afterTop = element.PointToScreen(new Point());
                            var afterBottom = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
                            var afterCenter = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                            var afterBounds = new[] { (int)Math.Floor(afterTop.X), (int)Math.Floor(afterTop.Y), (int)Math.Ceiling(afterBottom.X), (int)Math.Ceiling(afterBottom.Y), (int)afterCenter.X, (int)afterCenter.Y };
                            if (bounds.SequenceEqual(afterBounds) && WindowFromPoint(point) == bar.Handle) return;
                        }
                        previous = null; previousBounds = null; stable = 0;
                    }
                    if (last != null && pointerStates.Count < 64) pointerStates.Add(last);
                    Require(false, "owned-task-hover-hit-test");
                }
                async Task OpenList()
                {
                    await Move(() => view.ListButton); ClosePreviews();
                    await PhysicalInputFixture.Acquire(bar, checks, input); view.ListButton.Focus(); Pulse(0x20);
                    await Until(() => view.Popup.IsOpen && view.PopupList.IsLoaded, "native-space-opens-alternate-task-list"); await Present();
                }
                async Task Capture()
                {
                    string prefix = "application-rules-" + scale;
                    await Move(() => view.ListButton); ClosePreviews();
                    view.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty, false); await Present();
                    await PhysicalInputFixture.Acquire(bar, checks, input); view.ListButton.Focus(); await Present();
                    report[prefix] = await TaskSurfaceCapture.Capture(bar, view, false, output, prefix + ".png", options);
                    await OpenList();
                    var button = Descendants<TaskButton>(view.PopupList).First(value => value.IsVisible); ((Button)button.FindName("btn")).Focus(); await Present();
                    var rows = await Uia(bar, view.Popup);
                    Require(AppNamePrivacyFixtures.FindLeaks(rows.Select(row => row.Name + " " + row.Help)).Count == 0 && rows.Any(row => row.Focused && !row.Offscreen), "safe-uia-visible-focus");
                    File.WriteAllText(Path.Combine(output, prefix + ".uia.json"), JsonSerializer.Serialize(rows));
                    report[prefix + "-popup"] = await TaskSurfaceCapture.Capture(bar, (FrameworkElement)view.Popup.Child, true, output, prefix + "-popup.png", options);
                    view.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                }
            }
            catch (Exception error) { report["failedCheck"] = stage; report["failure"] = ComponentFailure.Describe(error); }
            finally
            {
                Clean("coordinator", () => coordinator?.Dispose()); CloseBars(); Clean("task-service", () => service?.Dispose());
                Clean("manager", () => manager?.Dispose());
                Clean("metadata", () => metadata?.Dispose()); Clean("catalog", () => catalog?.Dispose());
                foreach (var target in targets) Clean("synthetic-window", () => {
                    var handle = new WindowInteropHelper(target).Handle;
                    if (handle != IntPtr.Zero && HostedDesktopNative.IsWindowVisible(handle)) TaskbarNamesScenario.SetId(handle, null);
                    target.Close(); });
                Clean("shell", () => shell?.Dispose());
                if (cursorOwned) Clean("owned-hover-cursor", () => { if (!SetCursorPos(cursor.X, cursor.Y)) throw new InvalidOperationException(); });
                if (profileOwned) Clean("owned-profile", () => { Directory.Delete(profile.LocalDirectory, true); Directory.Delete(profile.RoamingDirectory, true); });
                RuleConfigurationState.Stage(RuleDocument.Default); ApplicationAliases.Publish(AppNameAliases.Empty);
            }
            if (!restarted && (string)report["status"] == "passed" && cleanup.Count == 0)
            {
                try
                {
                    var start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
                    if (Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
                    foreach (var option in options) { start.ArgumentList.Add("--" + option.Key); start.ArgumentList.Add(option.Key == "output-directory" ? Path.Combine(output, "restart") : option.Value); }
                    using var child = Process.Start(start);
                    if (!child.WaitForExit(60000)) { child.Kill(true); child.WaitForExit(); throw new TimeoutException(); }
                    Require(child.ExitCode == 0, "real-fresh-process-restores-exact-owned-profile-bytes");
                    using var receipt = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "restart", "ApplicationRules-after-cold-" + options["resolution"] + ".json")));
                    Require(receipt.RootElement.GetProperty("status").GetString() == "passed" && receipt.RootElement.GetProperty("restarted").GetBoolean() &&
                        receipt.RootElement.GetProperty("menuSha256").GetString() == (string)report["menuSha256"], "restart-receipt-and-imported-menu-hash");
                    var archived = (Dictionary<string, string>)report["restartInputHashes"];
                    Require(archived.All(pair => receipt.RootElement.GetProperty("restoredInputHashes").GetProperty(pair.Key).GetString() == pair.Value), "all-four-restart-input-hashes-match");
                    report["restart"] = true;
                }
                catch (Exception error) { report["status"] = "failed"; report["failedCheck"] = "fresh-process-restart"; report["failure"] = ComponentFailure.Describe(error); }
            }
            if (!restarted && Directory.Exists(archive)) Clean("owned-restart-archive", () => Directory.Delete(archive, true));
            if (!restarted && profileOwned)
                Clean("restart-owned-profile-cleanup", () => { if (Directory.Exists(profile.LocalDirectory)) Directory.Delete(profile.LocalDirectory, true); if (Directory.Exists(profile.RoamingDirectory)) Directory.Delete(profile.RoamingDirectory, true); });
            report["checks"] = checks; report["inputStates"] = input;
            report["previewAudit"] = new { previews.Registers, previews.PeekStarts, previews.PeekStops, previews.Violations, active = previews.Active.Count }; report["cleanupFailures"] = cleanup;
            if (cleanup.Count > 0) report["status"] = "failed";
            File.WriteAllText(Path.Combine(output, "ApplicationRules-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report));
            return (string)report["status"] == "passed" ? 0 : 1;
            void Clean(string id, Action action) { try { action(); } catch { cleanup.Add(id); } }
            void CloseBars() { if (service != null) foreach (var window in service.Windows.ToArray()) Clean("owned-bar", () => { window.AllowClose = true; window.Close(); }); }
        }
        private static void Pulse(byte key) { try { keybd_event(key, 0, 0, UIntPtr.Zero); } finally { keybd_event(key, 0, 2, UIntPtr.Zero); } }
        private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        private sealed class PreviewAudit
        {
            public int Registers { get; set; } public int PeekStarts { get; set; } public int PeekStops { get; set; } public int Violations { get; set; }
            public HashSet<IntPtr> Active { get; } = new();
        }
        private sealed class GuardedPreview(ITaskPreviewNative native, PreviewAudit audit, Func<IntPtr, bool> permitted) : ITaskPreviewNative
        {
            private void Check(IntPtr source) { if (!permitted(source)) { audit.Violations++; throw new InvalidOperationException("prohibited-native-pixel-call"); } }
            public IntPtr Register(IntPtr destination, IntPtr source) { Check(source); audit.Registers++; var value = native.Register(destination, source); if (value != IntPtr.Zero) audit.Active.Add(value); return value; }
            public void Unregister(IntPtr thumbnail) { native.Unregister(thumbnail); audit.Active.Remove(thumbnail); }
            public void Refresh(IntPtr thumbnail) => native.Refresh(thumbnail);
            public void Peek(bool enabled, IntPtr source, IntPtr taskbar) { if (enabled) { Check(source); audit.PeekStarts++; } else audit.PeekStops++; native.Peek(enabled, source, taskbar); }
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        { if (root is T value) yield return value; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child; }
        private static async Task<List<ProgramsRecoveryScenario.UiaValue>> Uia(Window bar, Popup popup)
        {
            var handles = new[] { new WindowInteropHelper(bar).Handle, (PresentationSource.FromVisual(popup.Child) as HwndSource)?.Handle ?? IntPtr.Zero };
            return await Task.Run(() => handles.Where(handle => handle != IntPtr.Zero).SelectMany(handle => AutomationElement.FromHandle(handle).FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition).Cast<AutomationElement>())
                .Select(element => { var value = element.Current; if (value.ProcessId != Environment.ProcessId) throw new InvalidOperationException("foreign-uia"); return new ProgramsRecoveryScenario.UiaValue(value.Name, value.HelpText, value.AutomationId, value.ControlType.ProgrammaticName, value.IsEnabled, value.IsOffscreen, value.HasKeyboardFocus); }).ToList()).WaitAsync(TimeSpan.FromSeconds(15));
        }
        private sealed class Desktop : IDesktopManager
        { public bool IsOverlayOpen { get; set; } public bool IsEnabled => false; public void Initialize() { } public void SetPath(string path) => throw new InvalidOperationException(); public void ResetPosition(bool changed) { } public void ToggleOverlay() { } }
        private sealed class ScenarioCommands : ICommandService
        { public IReadOnlyCollection<ICairoCommandInfo> Commands => Array.Empty<ICairoCommandInfo>(); public event EventHandler<CommandInvokedEventArgs> CommandInvoked { add { } remove { } } public void Start() { } public void Dispose() { } public bool InvokeCommand(string identifier, params (string name, object value)[] args) => false; }
    }
}
