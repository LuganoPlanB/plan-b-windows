// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Services;
using PlanBDesktop.Tests.Fixtures;
using Microsoft.Extensions.Logging.Abstractions;

namespace PlanBDesktop.Testing
{
    // Both processes pass Program's exact hosted guest, PR and source guards.
    // All profile, catalog and image inputs are owned synthetic files. Discovery
    // uses production metadata readers without installed-app/task enumeration.
    internal static class AliasEditorScenario
    {
        internal static void GuardRestart(Dictionary<string, string> options)
        {
            if (!options.TryGetValue("alias-editor-restart-root", out var value))
                return;
            string root = Path.GetFullPath(value);
            if (options["component"] != "AliasEditor" || !Regex.IsMatch(Path.GetFileName(root), "^AliasEditor-[a-f0-9]{32}$") || !string.Equals(Path.GetDirectoryName(root), Path.GetFullPath(Environment.GetEnvironmentVariable("RUNNER_TEMP")), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Synthetic restart root guard");
            for (string path = root; path != null; path = Path.GetDirectoryName(path))
                if ((Directory.Exists(path) || File.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Synthetic restart redirect guard");
            string marker = Path.Combine(root, "restart.marker");
            if (!File.Exists(marker) || (File.GetAttributes(marker) & FileAttributes.ReparsePoint) != 0 || File.ReadAllText(marker) != options["reviewed-head"] + "\n" + options["resolution"])
                throw new InvalidOperationException("Synthetic restart identity guard");
        }

        internal static int Run(Dictionary<string, string> options)
        {
            bool restarted = options.TryGetValue("alias-editor-restart-root", out string root);
            root ??= Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "AliasEditor-" + Guid.NewGuid().ToString("N"));
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            string scale = options["resolution"] == "1366x768" ? "Low" : "High";
            var report = new Dictionary<string, object>
            {
                {
                    "status",
                    "failed"
                },
                {
                    "component",
                    "AliasEditor"
                },
                {
                    "restarted",
                    restarted
                }
            };
            var checks = new List<string>();
            string stage = "setup";
            void Require(bool condition, string id)
            {
                checks.Add(id);
                if (!condition)
                    throw new InvalidOperationException(id);
            }

            var app = new System.Windows.Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };
            SettingsUI window = null;
            ShellManagerService shell = null;
            WindowManager manager = null;
            AppGrabberService catalog = null;
            DesktopConfigurationService coordinator = null;
            ApplicationAliasEditor editor = null;
            bool ran = false;
            try
            {
                Directory.CreateDirectory(root);
                var profile = new ApplicationProfile(Path.Combine(root, "local"), Path.Combine(root, "roaming"));
                if (!restarted)
                {
                    Require(!File.Exists(profile.SettingsFile) && !File.Exists(profile.AppGrabberFile), "fresh-synthetic-profile-empty");
                    profile.EnsureDirectories();
                    Directory.CreateDirectory(Path.Combine(root, "local", "selected"));
                    File.WriteAllText(Path.Combine(root, "local", "selected", "settings.json"), "{\"Language\":\"en_US\",\"Theme\":\"Default\"}");
                    string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'/><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='Editors'>";
                    foreach (string part in new[]
                    {
                        "First",
                        "Second"
                    }

                    )
                    {
                        string directory = Path.Combine(root, "Budget-private-2026", part);
                        Directory.CreateDirectory(directory);
                        string image = Path.Combine(directory, "Code.exe");
                        File.Copy(Environment.ProcessPath, image);
                        xml += "<Application><Name>title-CANARY-L1 tab-CANARY</Name><Path>" + System.Security.SecurityElement.Escape(image) + "</Path><Target>" + System.Security.SecurityElement.Escape(image) + "</Target></Application>";
                    }

                    xml += "</Category></CategoryList>";
                    File.WriteAllText(Path.Combine(root, "roaming", "selected-programs.xml"), xml);
                    Require(PlanBDesktop.Tests.SelectedProfileImport.Import(profile, Path.Combine(root, "local", "selected", "settings.json"), programs: Path.Combine(root, "roaming", "selected-programs.xml")) == 2, "real-upstream-import-known-settings-and-menu");
                    Require(PlanBDesktop.Tests.SelectedProfileImport.Import(profile, Path.Combine(root, "local", "selected", "settings.json"), programs: Path.Combine(root, "roaming", "selected-programs.xml")) == 0, "repeated-import-is-nonmutating");
                }

                string[] preserved =
                {
                    profile.SettingsFile,
                    profile.SettingsFile + ".migration-backup",
                    profile.AppGrabberFile,
                    profile.AppGrabberFile + ".migration-backup"
                };
                var hashes = preserved.Select(p => SHA256.HashData(File.ReadAllBytes(p))).ToArray();
                string config = Path.Combine(profile.RoamingDirectory, "config"), aliases = Path.Combine(config, "aliases.toml");
                var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(profile.SettingsFile));
                settings.Language = "en_US";
                settings.EnableSysTray = false;
                SyntheticSettings.Publish(settings);
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                catalog = new AppGrabberService(profile.AppGrabberFile);
                var proxyCatalog = DispatchProxy.Create<IAppGrabber, LauncherCatalogProxy>();
                var proxy = (LauncherCatalogProxy)(object)proxyCatalog;
                proxy.Service = catalog;
                proxy.Apps = catalog.CategoryList.FlatList.ToList();
                var targets = proxy.Apps.Select(item => new ApplicationDiscoveryTarget(false, item.Target)).ToArray();
                Require(targets.Length == 2, "imported-exact-application-actions");
                var discovery = new ApplicationDiscoveryService(new ApplicationDiscoveryInputs(catalog: _ => Task.FromResult<IReadOnlyList<ApplicationDiscoveryTarget>>(targets)));
                var store = new AliasEditorStore(config);
                shell = new ShellManagerService(settings);
                manager = new WindowManager(new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher), NullLogger<WindowManager>.Instance, shell);
                coordinator = new DesktopConfigurationService(settings, manager, config);
                var ui = new SettingsUIService(null, proxyCatalog, new SettingsUpdateScenario.CountingUpdater(), shell, new SettingsUpdateScenario.Theme(), null, settings, null, coordinator, discovery, store);
                ui.Show();
                window = app.Windows.OfType<SettingsUI>().Single();
                ((TabItem)window.FindName("TabApplications")).IsSelected = true;
                var panel = (ApplicationAliasesPanel)window.FindName("ApplicationsAliases");
                editor = panel.Editor;
                AutomationProperties.SetAutomationId(panel, "alias-editor-panel");
                var discover = (Button)panel.FindName("DiscoverAliases");
                var apply = (Button)panel.FindName("ApplyAliases");
                var undo = (Button)panel.FindName("UndoAliases");
                var reset = (Button)panel.FindName("ResetAliases");
                var export = (Button)panel.FindName("ExportAliases");
                var confirm = (CheckBox)panel.FindName("ConfirmAliasChanges");
                var shared = (CheckBox)panel.FindName("ConfirmSharedAliases");
                var list = (ListBox)panel.FindName("AliasEditorRows");
                async Task Until(Func<bool> ready, string id)
                {
                    var clock = Stopwatch.StartNew();
                    while (!ready())
                    {
                        if (clock.Elapsed > TimeSpan.FromSeconds(15))
                            Require(false, id);
                        await ComponentScenario.Present(window);
                    }

                    Require(true, id);
                }

                async Task Click(Button button, Func<bool> ready, string id)
                {
                    Require(button.IsEnabled, id + "-enabled");
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
                    await Until(() => !editor.IsBusy && ready(), id);
                }

                async Task<AliasEditorRow> Discover()
                {
                    await Click(discover, () => editor.Message == AliasEditorMessage.Review, "explicit-discovery-complete");
                    Require(editor.Rows.Count(r => r.AffectedTargets == 2 && r.RequiresSelection) == 2, "production-discovery-shared-basename-scope");
                    return editor.Rows.First(r => r.AffectedTargets == 2);
                }

                void Select(AliasEditorRow row, string label)
                {
                    list.SelectedItem = row;
                    list.ScrollIntoView(row);
                    window.UpdateLayout();
                    var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(list.Items.IndexOf(row));
                    var input = Descendants<TextBox>(container).Single();
                    var selected = Descendants<CheckBox>(container).Single();
                    selected.IsChecked = true;
                    input.Text = label;
                    input.Focus();
                    Require(row.IsSelected && row.ProposedAlias == label, "real-row-selection-and-editor-binding");
                    Require(!confirm.IsChecked.GetValueOrDefault() && !shared.IsChecked.GetValueOrDefault() && !apply.IsEnabled, "real-edit-clears-confirmations");
                }

                void Confirm()
                {
                    confirm.IsChecked = true;
                    Require(!apply.IsEnabled, "shared-acknowledgement-still-required");
                    shared.IsChecked = true;
                }

                window.ContentRendered += async (_, _) =>
                {
                    if (ran)
                        return;
                    ran = true;
                    try
                    {
                        stage = "geometry";
                        await ComponentScenario.Present(window);
                        stage = "independent-fresh-profile";
                        var fresh = new ApplicationProfile(Path.Combine(root, "fresh", "local"), Path.Combine(root, "fresh", "roaming"));
                        fresh.EnsureDirectories();
                        string freshConfig = Path.Combine(fresh.RoamingDirectory, "config");
                        var freshStore = new AliasEditorStore(freshConfig);
                        var freshSettings = new Settings();
                        using (var freshOwner = new SettingsConfiguration(freshSettings, Array.Empty<string>(), _ =>
                        {
                        }))
                        using (var freshCoordinator = new DesktopConfigurationService(freshSettings, manager, freshConfig))
                        using (var freshEditor = new ApplicationAliasEditor(discovery, freshStore, freshOwner, () => freshCoordinator.ReloadAsync()))
                        {
                            await freshCoordinator.StartAsync(CancellationToken.None);
                            var before = await freshStore.ReadAsync();
                            Require(before.Diagnostic == null && (restarted ? before.Aliases.Executables.TryGetValue("Code.exe", out var saved) && saved == "Fresh Editor" : before.Revision == "missing"), "independent-fresh-profile-original-revision");
                            await Until(() => freshCoordinator.Diagnostic == null && new AppNameResolver().Resolve(new(ExecutableLeaf: "Code.exe")).Label == (restarted ? "Fresh Editor" : "Code"), "fresh-profile-positive-current-source");
                            await freshEditor.DiscoverAsync();
                            Require(freshEditor.Rows.Count == 2 && freshEditor.Rows.All(r => r.CurrentLabel == (restarted ? "Fresh Editor" : "Code")), "fresh-profile-current-labels-before-and-after-process-restart");
                            if (!restarted)
                            {
                                await freshEditor.DiscoverAsync();
                                Require((await freshStore.ReadAsync()).Revision == "missing" && !Directory.Exists(freshConfig), "fresh-profile-repeated-discovery-is-read-only");
                                var chosen = freshEditor.Rows[0];
                                chosen.IsSelected = true;
                                chosen.ProposedAlias = "Fresh Editor";
                                freshEditor.ConfirmChanges = freshEditor.ConfirmSharedNames = true;
                                await freshEditor.SaveSelectedAsync();
                                Require(freshEditor.Message == AliasEditorMessage.Applied, "fresh-profile-confirmed-editor-adoption");
                            }

                            var persisted = await freshStore.ReadAsync();
                            Require(persisted.Diagnostic == null && persisted.Aliases.Executables["Code.exe"] == "Fresh Editor" && freshEditor.Rows.All(r => r.CurrentLabel == "Fresh Editor" && r.CurrentSource == AppNameSource.UserExecutableAlias), "fresh-profile-persisted-revision-and-current-source");
                            Require(!File.Exists(fresh.SettingsFile) && !File.Exists(fresh.AppGrabberFile), "fresh-profile-remains-unimported-and-preferences-unwritten");
                            report["freshProfile"] = new
                            {
                                revision = persisted.Revision,
                                noMenu = true,
                                imported = false,
                                restarted
                            };
                        }

                        await coordinator.StartAsync(CancellationToken.None);
                        await coordinator.ReloadAsync();
                        var importedRevision = await store.ReadAsync();
                        string importedName = restarted ? "Editor" : "Code";
                        await Until(() => coordinator.Diagnostic == null && new AppNameResolver().Resolve(new(ExecutableLeaf: "Code.exe")).Label == importedName, "imported-profile-positive-current-alias-generation");
                        Require(importedRevision.Revision == (await store.ReadAsync()).Revision, "imported-revision-still-current-after-reload");
                        stage = "discovery";
                        var row = await Discover();
                        var collisionRows = editor.Rows.Where(r => r.AffectedTargets == 2).ToArray();
                        Require(collisionRows.Select(r => r.Caption).Distinct().Count() == 2, "duplicate-current-names-visibly-disambiguated");
                        string expected = restarted ? "Editor" : "Code";
                        Require(collisionRows.All(r => r.CurrentLabel == expected), "current-labels-before-any-edit");
                        Require(collisionRows.All(r => r.CurrentSource == (restarted ? AppNameSource.UserExecutableAlias : AppNameSource.ShippedExecutableAlias)), "current-source-is-correct-layer");
                        if (restarted)
                            Require(editor.Rows.Count(r => r.AffectedTargets == 1 && r.CurrentLabel == "制作" && r.ProposedAlias == "制作") == 1, "restart-retains-independent-localized-manual-key");
                        if (!restarted)
                        {
                            Require(!Directory.Exists(config), "fresh-discovery-does-not-create-configuration");
                            await Discover();
                            Require(!Directory.Exists(config), "repeat-discovery-does-not-write");
                            row = editor.Rows[0];
                            stage = "negative-control";
                            var status = (TextBlock)panel.FindName("AliasEditorStatus");
                            var binding = System.Windows.Data.BindingOperations.GetBindingBase(status, TextBlock.TextProperty);
                            status.Text = "Budget-private-2026.xlsx";
                            await ComponentScenario.Present(window);
                            Require(AppNamePrivacyFixtures.FindLeaks(Text(panel)).Count > 0, "negative-wpf-control");
                            Require(AppNamePrivacyFixtures.FindLeaks((await ProgramsRecoveryScenario.Uia(window, "alias-editor-panel", true)).Select(v => v.Name)).Count > 0, "negative-uia-control");
                            System.Windows.Data.BindingOperations.SetBinding(status, TextBlock.TextProperty, binding);
                            stage = "edit-undo";
                            Select(row, "Draft");
                            Require(row.PreviewLabel == "Draft" && row.CurrentLabel == "Code", "preview-precedes-current-name");
                            await Click(undo, () => !row.IsSelected && row.ProposedAlias == "Code", "undo-in-memory-only");
                            Require(!File.Exists(aliases), "undo-did-not-create-alias-file");
                            stage = "apply";
                            Select(row, "Editor");
                            Confirm();
                            await Click(apply, () => editor.Message == AliasEditorMessage.Applied, "confirmed-selected-alias-applied");
                            Require(editor.Rows.All(r => r.CurrentLabel == "Editor"), "shared-basename-updates-both-current-names");
                            string firstRevision = (await store.ReadAsync()).Revision;
                            DateTime firstStamp = File.GetLastWriteTimeUtc(aliases);
                            row.IsSelected = true;
                            Confirm();
                            await Click(apply, () => editor.Message == AliasEditorMessage.Unchanged, "no-op-accept-explicitly-unchanged");
                            Require(firstRevision == (await store.ReadAsync()).Revision && firstStamp == File.GetLastWriteTimeUtc(aliases), "no-op-keeps-bytes-and-timestamp");
                            stage = "conflict";
                            Select(row, "Writer");
                            Confirm();
                            string external = "# manual\r\nschema=1\r\n[aliases.exe]\r\n'Code.exe'='Manual' # original\r\n'Keep.exe'='制作'\r\n";
                            File.WriteAllBytes(aliases, new byte[] { 239, 187, 191 }.Concat(Encoding.UTF8.GetBytes(external)).ToArray());
                            await Click(apply, () => editor.Message == AliasEditorMessage.Conflict, "conflicting-manual-save-protected");
                            Require(File.ReadAllText(aliases).Contains("# original") && row.ProposedAlias == "Writer", "manual-file-and-draft-retained");
                            await Click(undo, () => !row.IsSelected, "undo-conflicting-draft");
                            row = await Discover();
                            Require(row.ProposedAlias == "Manual", "discovery-preserves-manual-override");
                            stage = "readonly";
                            Select(row, "Editor");
                            Confirm();
                            File.SetAttributes(aliases, FileAttributes.ReadOnly);
                            await Click(apply, () => editor.Message == AliasEditorMessage.Refused, "read-only-save-refused");
                            Require(File.ReadAllText(aliases).Contains("Manual"), "read-only-file-kept");
                            File.SetAttributes(aliases, FileAttributes.Normal);
                            await Click(apply, () => editor.Message == AliasEditorMessage.Applied, "explicit-retry-applied");
                            Require(File.ReadAllBytes(aliases).Take(3).SequenceEqual(new byte[] { 239, 187, 191 }) && File.ReadAllText(aliases).Contains("# original\r\n") && File.ReadAllText(aliases).Contains("'Keep.exe'='制作'"), "lossless-bom-crlf-comments-and-unselected-manual-key");
                            Require(File.ReadAllText(aliases + ".bak").Contains("'Code.exe'='Manual'"), "backup-retains-exact-prior-alias");
                            stage = "reset";
                            row.IsSelected = true;
                            await Click(reset, () => row.IsReset && row.PreviewLabel == "Code", "reset-preview-returns-to-shipped-layer");
                            Confirm();
                            await Click(apply, () => editor.Message == AliasEditorMessage.Applied, "reset-removes-only-selected-key");
                            Require(row.CurrentLabel == "Code" && row.CurrentSource == AppNameSource.ShippedExecutableAlias, "reset-current-source-is-shipped");
                            stage = "export";
                            File.WriteAllText(aliases, "schema=1\naliases={exe={'Code.exe'='Manual','Keep.exe'='制作'}}");
                            row = await Discover();
                            Select(row, "Editor");
                            Confirm();
                            Require(!apply.IsEnabled && export.IsEnabled, "unsafe-lossless-shape-offers-export");
                            byte[] beforeExport = File.ReadAllBytes(aliases);
                            await Click(export, () => editor.Message == AliasEditorMessage.Exported, "explicit-export-has-separate-outcome");
                            Require(beforeExport.SequenceEqual(File.ReadAllBytes(aliases)), "export-preserves-original-file");
                            byte[] exported = File.ReadAllBytes(Path.Combine(config, "aliases.export.toml"));
                            await Click(export, () => editor.Message == AliasEditorMessage.Conflict, "pre-existing-export-protected");
                            Require(exported.SequenceEqual(File.ReadAllBytes(Path.Combine(config, "aliases.export.toml"))), "export-bytes-never-clobbered");
                            // Explicit external restoration is synthetic input for the
                            // final editor adoption, never an editor background write.
                            File.WriteAllText(aliases, external);
                            await Click(undo, () => !row.IsSelected, "undo-export-draft");
                            row = await Discover();
                            Select(row, "Editor");
                            Confirm();
                            await Click(apply, () => editor.Message == AliasEditorMessage.Applied, "final-confirmed-adoption");
                        }

                        stage = "presentation";
                        report["geometry"] = await TraySettingsNamesScenario.FitSettingsWindow(window);
                        var mainRows = editor.Rows.Where(r => r.CurrentLabel == "Editor").ToArray();
                        Require(mainRows.Length == 2, "same-current-collision-rows-before-capture");
                        list.ScrollIntoView(mainRows[0]);
                        window.UpdateLayout();
                        var first = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
                        var focus = Descendants<TextBox>(first).Single();
                        ((TextBlock)panel.FindName("AliasEditorStatus")).BringIntoView();
                        focus.BringIntoView();
                        Require(focus.Focus() && focus.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)), "real-keyboard-traversal-to-row-selection");
                        Require(Keyboard.FocusedElement is CheckBox selected && ReferenceEquals(selected.DataContext, mainRows[0]) && selected.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) && focus.IsKeyboardFocused, "real-keyboard-traversal-to-proposed-name");
                        await ComponentScenario.Present(window);
                        var viewport = Descendants<ScrollContentPresenter>(window).First(v => v.IsAncestorOf(panel));
                        Require(Inside(first, viewport) && Inside(focus, viewport), "editor-row-and-input-within-real-viewport");
                        Require(Inside(apply, viewport) && Inside(undo, viewport) && Inside(export, viewport), "editor-actions-within-real-viewport");
                        Require(Descendants<TextBlock>(list).Any(text => text.Text == "制作" && Inside(text, viewport)), "localized-manual-name-visibly-present");
                        var currentText = Descendants<TextBlock>(first).Single(text => text.Text == mainRows[0].Caption);
                        var sourceText = Descendants<TextBlock>(first).Single(text => text.Text == PlanBDesktop.Common.Localization.DisplayString.sSettings_Aliases_SourceUser);
                        var rowBackground = Descendants<Border>(first).Select(border => border.Background).OfType<SolidColorBrush>().FirstOrDefault(brush => brush.Color.A == 255) ?? (SolidColorBrush)list.Background;
                        Require(Contrast(((SolidColorBrush)currentText.Foreground).Color, rowBackground.Color) >= 4.5 && Contrast(((SolidColorBrush)sourceText.Foreground).Color, rowBackground.Color) >= 4.5, "actual-theme-current-and-source-text-contrast");
                        Require(Contrast(((SolidColorBrush)focus.Foreground).Color, ((SolidColorBrush)focus.Background).Color) >= 4.5, "actual-theme-proposed-name-contrast");
                        Require(focus.IsKeyboardFocused, "real-editor-keyboard-focus");
                        var uia = await ProgramsRecoveryScenario.Uia(window);
                        var scoped = await ProgramsRecoveryScenario.Uia(window, "alias-editor-panel", true);
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(panel)).Count == 0 && AppNamePrivacyFixtures.FindLeaks(scoped.Select(v => v.Name + " " + v.Help)).Count == 0, "editor-wpf-uia-canary-safe");
                        Require(!Text(panel).Any(v => v?.Contains(".exe", StringComparison.OrdinalIgnoreCase) == true || v?.Contains(root, StringComparison.OrdinalIgnoreCase) == true) && !scoped.Any(v => (v.Name + v.Help).Contains(".exe", StringComparison.OrdinalIgnoreCase) || (v.Name + v.Help).Contains(root, StringComparison.OrdinalIgnoreCase)), "no-key-or-private-target-caption");
                        Require(scoped.Any(v => v.Focused && !v.Offscreen) && scoped.Count(v => v.Name.StartsWith("Editor (", StringComparison.Ordinal) && !v.Offscreen) >= 2, "visible-disambiguated-peers-and-focus");
                        Require(!apply.IsEnabled && editor.Rows.All(r => !r.IsSelected), "capture-has-no-implicit-confirmation");
                        string prefix = "application-alias-editor-" + (restarted ? "restarted-" : "") + scale;
                        File.WriteAllText(Path.Combine(output, prefix + ".uia.json"), JsonSerializer.Serialize(uia));
                        report["capture"] = ProgramsRecoveryScenario.Capture(window, (FrameworkElement)window.Content, output, prefix + ".png", options);
                        Require(preserved.Select((p, i) => SHA256.HashData(File.ReadAllBytes(p)).SequenceEqual(hashes[i])).All(value => value), "imported-settings-menu-and-backups-byte-identical");
                        report["importedRevision"] = (await store.ReadAsync()).Revision;
                        report["status"] = "passed";
                    }
                    catch (Exception error)
                    {
                        var capture = error as ProgramsRecoveryScenario.CaptureFailure;
                        report["failure"] = new
                        {
                            stage,
                            check = capture?.CheckId ?? checks.LastOrDefault(),
                            type = error.GetType().FullName,
                            error.HResult,
                            captureMetrics = capture?.Metrics
                        };
                        report["safeState"] = new
                        {
                            message = editor.Message.ToString(),
                            editor.IsBusy,
                            rows = editor.Rows.Count,
                            selected = editor.Rows.Count(r => r.IsSelected),
                            editor.UnresolvedCount,
                            editor.FailedSources,
                            editor.TruncatedSources
                        };
                    }
                    finally
                    {
                        coordinator.Dispose();
                        window.Close();
                        app.Shutdown();
                    }
                };
                app.Run();
                if (!restarted && (string)report["status"] == "passed")
                {
                    stage = "fresh-process-restart";
                    File.WriteAllText(Path.Combine(root, "restart.marker"), options["reviewed-head"] + "\n" + options["resolution"]);
                    var start = new ProcessStartInfo(Environment.ProcessPath)
                    {
                        UseShellExecute = false
                    };
                    if (Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
                    foreach (var option in options)
                    {
                        start.ArgumentList.Add("--" + option.Key);
                        if (option.Key != "reviewed")
                            start.ArgumentList.Add(option.Key == "output-directory" ? Path.Combine(output, "restart") : option.Value);
                    }

                    start.ArgumentList.Add("--alias-editor-restart-root");
                    start.ArgumentList.Add(root);
                    using var child = Process.Start(start);
                    if (!child.WaitForExit(60000))
                    {
                        child.Kill(true);
                        child.WaitForExit();
                        Require(false, "restart-process-completed");
                    }

                    Require(child.ExitCode == 0, "real-new-process-reloads-confirmed-alias-and-imported-menu");
                    using var receipt = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "restart", "AliasEditor-after-cold-" + options["resolution"] + ".json")));
                    Require(receipt.RootElement.GetProperty("status").GetString() == "passed" && receipt.RootElement.GetProperty("restarted").GetBoolean(), "restart-receipt-positive");
                    Require(receipt.RootElement.GetProperty("importedRevision").GetString() == (string)report["importedRevision"] && receipt.RootElement.GetProperty("freshProfile").GetProperty("revision").GetString() == JsonSerializer.SerializeToElement(report["freshProfile"]).GetProperty("revision").GetString(), "both-profile-revisions-identical-after-real-process-restart");
                }
            }
            catch (Exception error)
            {
                report["status"] = "failed";
                report["failure"] = new
                {
                    stage,
                    type = error.GetType().FullName,
                    error.HResult
                };
            }
            finally
            {
                coordinator?.Dispose();
                editor?.Dispose();
                window?.Close();
                manager?.Dispose();
                shell?.Dispose();
                catalog?.Dispose();
                if (!restarted)
                    try
                    {
                        if (Directory.Exists(root))
                            Directory.Delete(root, true);
                    }
                    catch
                    {
                        report["status"] = "failed";
                        report["cleanupFailed"] = true;
                    }

                report["checks"] = checks;
                report["assertions"] = checks.Count;
                report["profileUnchanged"] = !File.Exists(Program.ProfileSettingsPath());
                if (File.Exists(Program.ProfileSettingsPath()))
                    report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "AliasEditor-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }

            return (string)report["status"] == "passed" ? 0 : 1;
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject root)
            where T : DependencyObject
        {
            if (root is T result)
                yield return result;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i)))
                    yield return child;
        }

        private static double Contrast(Color first, Color second)
        {
            double Light(Color color)
            {
                double Linear(byte value)
                {
                    double channel = value / 255.0;
                    return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
                }

                return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
            }

            double a = Light(first), b = Light(second);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }

        private static bool Inside(FrameworkElement element, FrameworkElement viewport)
        {
            var box = element.TransformToAncestor(viewport).TransformBounds(new Rect(new Point(), element.RenderSize));
            return element.IsVisible && box.Width > 0 && box.Height > 0 && box.Left >= -0.5 && box.Top >= -0.5 && box.Right <= viewport.ActualWidth + 0.5 && box.Bottom <= viewport.ActualHeight + 0.5;
        }

        private static IEnumerable<string> Text(DependencyObject root)
        {
            if (root is TextBlock block)
                yield return block.Text;
            if (root is TextBox input)
                yield return input.Text;
            if (root is FrameworkElement element)
            {
                yield return element.ToolTip as string;
                yield return AutomationProperties.GetName(element);
                yield return AutomationProperties.GetHelpText(element);
            }

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var value in Text(VisualTreeHelper.GetChild(root, i)))
                    yield return value;
        }
    }
}
