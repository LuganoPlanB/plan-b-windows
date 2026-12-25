// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.MenuBar;
using PlanBDesktop.Tests.Fixtures;

namespace PlanBDesktop.Testing
{
    // Program.Guard verifies hosted AMD64, draft PR, pinned checkout/source tree
    // and fresh output before this method can create a synthetic profile or UI.
    internal static class ProgramsRecoveryScenario
    {
        private static int assertions;
        private static readonly List<string> checks = new List<string>();
        private static string failedCheck;
        private static string stage = "setup";
        private static void Require(bool value, string id)
        { assertions++; checks.Add(id); if (!value) { failedCheck = id; throw new InvalidOperationException(id); } }
        private static void Click(object owner, string method) => owner.GetType().GetMethod(method,
            BindingFlags.NonPublic | BindingFlags.Instance).Invoke(owner, new object[] { owner, new RoutedEventArgs() });
        private static CategoryList Draft(AppGrabberUI window) => (CategoryList)typeof(AppGrabberUI)
            .GetField("draft", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(window);

        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            string root = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "ProgramsRecovery-" + Guid.NewGuid().ToString("N"));
            var report = new Dictionary<string, object> { ["status"] = "failed" };
            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Window host = null;
            AppGrabberUI editorWindow = null;
            AppGrabberService service = null;
            try
            {
                var settings = new Settings { Language = "en_US", DefaultProgramsCategory = "Imported", EnableTaskbarThumbnails = false };
                SyntheticSettings.Publish(settings);
                Directory.CreateDirectory(root);
                string roaming = Path.Combine(root, "roaming");
                Directory.CreateDirectory(roaming);
                string upstream = Path.Combine(roaming, "selected-programs.xml");
                string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'/><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='Imported'><Application AllowRunAsAdmin='False'><Name>Editor</Name><Path>Z:\\synthetic.exe</Path><Target>Z:\\synthetic.exe --action</Target></Application></Category><Category Name='制作'/></CategoryList>";
                File.WriteAllText(upstream, xml);
                var profile = new ApplicationProfile(Path.Combine(root, "local"), roaming);
                profile.EnsureDirectories();
                Require(PlanBDesktop.Tests.SelectedProfileImport.Import(profile, programs: upstream) == 1, "actual-profile-import");
                string path = profile.AppGrabberFile;
                File.WriteAllText(path + ".bak", xml);
                service = new AppGrabberService(path);
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                var area = SystemParameters.WorkArea;
                var programs = new ProgramsMenu { AppGrabber = service, ViewSettings = settings, Width = 540 };
                var surface = new Border { Background = (Brush)application.Resources["MenuBackgroundGradient"], Padding = new Thickness(12), Child = programs };
                host = new Window { Title = "Programs menu recovery", ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize, Left = area.Left + 20, Top = area.Top + 20,
                    Width = 570, Height = Math.Min(610, area.Height - 40), Content = surface };
                host.Loaded += async (_, _) => {
                    try
                    {
                        stage = "imported-programs";
                        await ComponentScenario.Present(host);
                        var tabs = (TabControl)programs.FindName("categorizedProgramsList");
                        Require(ReferenceEquals(tabs.ItemsSource, service.CategoryList), "production-programs-source");
                        Require(service.CategoryList.GetCategory("Imported").Count == 1, "imported-application");
                        tabs.ApplyTemplate();
                        var uninstall = (Button)tabs.Template.FindName("btnUninstallApps", tabs);
                        var appGrabber = (Button)tabs.Template.FindName("btnAppGrabber", tabs);
                        AutomationProperties.SetAutomationId(uninstall, "programs-disabled-uninstall");
                        AutomationProperties.SetAutomationId(appGrabber, "programs-open-appgrabber");
                        uninstall.IsEnabled = false;
                        stage = "cancel";
                        editorWindow = new AppGrabberUI(service, () => new List<ApplicationInfo>()) { Owner = host };
                        editorWindow.Show(); await ComponentScenario.Present(editorWindow);
                        Click(editorWindow, "btnContinue_Click");
                        Click(editorWindow, "btnAdd_Click");
                        var draft = Draft(editorWindow);
                        new CatalogEditor(draft).Rename(draft.Last(), "Cancelled");
                        Click(editorWindow, "SkipWizard"); editorWindow = null;
                        Require(File.ReadAllText(path) == xml && service.CategoryList.GetCategory("Cancelled") == null, "cancel-no-write-or-live-change");
                        stage = "native-sharing-refusal";
                        editorWindow = new AppGrabberUI(service, () => new List<ApplicationInfo>()) { Owner = host };
                        editorWindow.Show(); await ComponentScenario.Present(editorWindow);
                        Click(editorWindow, "btnContinue_Click"); Click(editorWindow, "btnAdd_Click");
                        draft = Draft(editorWindow);
                        new CatalogEditor(draft).Rename(draft.Last(), "Retried");
                        int outcomes = 0;
                        service.EditCompleted += (_, __) => outcomes++;
                        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            Click(editorWindow, "btnSave_Click");
                            Require(editorWindow.IsVisible && !service.LastSaveResult.Succeeded, "failed-save-editor-remains-open");
                            Require(((TextBlock)editorWindow.FindName("txtSaveError")).IsVisible, "editor-actionable-error");
                            Require(File.ReadAllText(path) == xml && File.ReadAllText(path + ".bak") == xml, "failure-keeps-original-and-backup");
                            Require(service.CategoryList.GetCategory("Retried") == null && outcomes == 1, "rollback-and-one-outcome");
                        }
                        editorWindow.Close(); editorWindow = null;
                        await ComponentScenario.Present(host);
                        var error = (TextBlock)programs.FindName("txtCatalogError");
                        Require(error.IsVisible && error.Text.Length > 0, "programs-actionable-error");
                        stage = "negative-privacy-control";
                        string safe = error.Text;
                        error.Text = AppNamePrivacyFixtures.Canaries[0].UnsafeProjection;
                        await ComponentScenario.Present(host);
                        Require(AppNamePrivacyFixtures.FindLeaks((await Uia(host)).Select(v => v.Name)).Count > 0, "uia-negative-control-detected");
                        Require(AppNamePrivacyFixtures.FindLeaks(new[] { error.Text }).Count > 0, "wpf-negative-control-detected");
                        error.Text = safe;
                        stage = "recovery-capture";
                        host.Activate();
                        var search = (TextBox)programs.FindName("txtProgramsSearch");
                        AutomationProperties.SetAutomationId(search, "programs-search-edit");
                        Require(search.Focus() && ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, search), "actual-keyboard-focus");
                        await ComponentScenario.Present(host);
                        var focused = await Uia(host);
                        report["focusedSearchProbe"] = Summarize(focused);
                        Require(focused.Any(v => v.Id == "programs-search-edit" && v.Type == "ControlType.Edit" && v.Focused && !v.Offscreen), "focused-search-real-uia");
                        var previousFocus = System.Windows.Input.Keyboard.FocusedElement;
                        bool traversed = search.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
                        report["traversal"] = new {
                            moved = !ReferenceEquals(previousFocus, System.Windows.Input.Keyboard.FocusedElement),
                            withinHost = host.IsKeyboardFocusWithin,
                            targetType = System.Windows.Input.Keyboard.FocusedElement?.GetType().Name
                        };
                        Require(traversed && host.IsKeyboardFocusWithin && !ReferenceEquals(previousFocus, System.Windows.Input.Keyboard.FocusedElement), "keyboard-traversal-changes-element-within-host");
                        Require(search.Focus() && search.IsKeyboardFocused, "restore-search-focus-for-capture");
                        await ComponentScenario.Present(host);
                        var recovery = await Uia(host);
                        report["recoveryProbe"] = Summarize(recovery);
                        Require(uninstall.IsVisible && !uninstall.IsEnabled, "disabled-action-remains-visible-and-disabled-after-rollback");
                        Require(appGrabber.IsVisible && appGrabber.IsEnabled, "appgrabber-action-remains-visible-and-enabled");
                        Require(recovery.Any(v => v.Id == "programs-save-error" && v.Name == safe && !v.Offscreen), "real-error-uia");
                        Require(recovery.Any(v => v.Id == "programs-search-edit" && v.Type == "ControlType.Edit" && v.Focused && !v.Offscreen), "actual-focus-uia");
                        Require(recovery.Any(v => v.Name == "制作" && !v.Offscreen), "localized-category-uia");
                        Require(recovery.Any(v => v.Id == "programs-disabled-uninstall" && v.Type == "ControlType.Button" && !v.Enabled && !v.Offscreen), "disabled-action-uia");
                        Require(recovery.Count(v => v.Id == "programs-disabled-uninstall" && v.Type == "ControlType.Button") == 1, "uninstall-real-peer-once");
                        Require(recovery.Count(v => v.Id == "programs-open-appgrabber" && v.Type == "ControlType.Button" && v.Enabled && !v.Offscreen) == 1, "appgrabber-real-peer-once");
                        Require(AppNamePrivacyFixtures.FindLeaks(recovery.Select(v => v.Name + " " + v.Help)).Count == 0, "safe-uia-after-refusal");
                        string scale = options["resolution"] == "1366x768" ? "Low" : "High";
                        File.WriteAllText(Path.Combine(output, "programs-save-recovery-" + scale + ".uia.json"), JsonSerializer.Serialize(recovery));
                        report["capture"] = Capture(host, surface, output, "programs-save-recovery-" + scale + ".png", options);
                        stage = "retry";
                        editorWindow = new AppGrabberUI(service, () => new List<ApplicationInfo>()) { Owner = host };
                        editorWindow.Show(); await ComponentScenario.Present(editorWindow);
                        Click(editorWindow, "btnContinue_Click"); Click(editorWindow, "btnAdd_Click");
                        draft = Draft(editorWindow);
                        new CatalogEditor(draft).Rename(draft.Last(), "Retried");
                        Click(editorWindow, "btnSave_Click");
                        Require(!editorWindow.IsVisible && service.LastSaveResult.Succeeded && outcomes == 2, "retry-saved-once");
                        editorWindow = null;
                        Require(File.ReadAllText(path + ".bak") == xml && File.ReadAllText(upstream) == xml, "retry-preserves-backup-and-upstream");
                        stage = "restart-catalog";
                        service.Dispose();
                        service = new AppGrabberService(path);
                        Require(service.CategoryList.Count(c => c.Name == "Retried") == 1, "restart-exactly-one-new-category");
                        Require(service.CategoryList.GetCategory("Imported")[0].Target == "Z:\\synthetic.exe --action", "restart-preserves-target-and-arguments");
                        surface.Child = new ProgramsMenu { AppGrabber = service, ViewSettings = settings, Width = 540 };
                        await ComponentScenario.Present(host);
                        var restarted = await Uia(host);
                        Require(restarted.Any(v => v.Name == "Retried"), "restarted-programs-real-uia");
                        File.WriteAllText(Path.Combine(output, "programs-save-restarted-" + scale + ".uia.json"), JsonSerializer.Serialize(restarted));
                        report["restartCapture"] = Capture(host, surface, output, "programs-save-restarted-" + scale + ".png", options);
                        report["status"] = "passed";
                        report["cases"] = new[] { "profile-import", "cancel", "native-sharing-refusal", "rollback", "single-outcome", "privacy-negative-control", "recovery-uia", "retry", "restart-catalog" };
                    }
                    catch (Exception ex) { report["failure"] = new { stage, check = failedCheck, type = ex.GetType().FullName, hresult = ex.HResult }; }
                    finally { editorWindow?.Close(); editorWindow = null; host.Close(); application.Shutdown(); }
                };
                host.Show(); application.Run();
            }
            catch (Exception ex) { report["failure"] = new { stage, check = failedCheck, type = ex.GetType().FullName, hresult = ex.HResult }; }
            finally
            {
                editorWindow?.Close(); host?.Close(); service?.Dispose();
                try { if (Directory.Exists(root)) Directory.Delete(root, true); }
                catch { report["status"] = "failed"; report["cleanupFailed"] = true; }
                report["assertions"] = assertions;
                report["checks"] = checks;
                report["component"] = "ProgramsRecovery";
                report["profileUnchanged"] = !File.Exists(Program.ProfileSettingsPath());
                if (File.Exists(Program.ProfileSettingsPath())) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "ProgramsRecovery-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }

        internal sealed record UiaValue(string Name, string Help, string Id, string Type, bool Enabled, bool Offscreen, bool Focused);
        private static object Summarize(List<UiaValue> values) => new {
            count = values.Count,
            focused = values.Count(v => v.Focused),
            disabled = values.Count(v => !v.Enabled),
            visibleDisabled = values.Count(v => !v.Enabled && !v.Offscreen),
            localizedMatches = values.Count(v => v.Name == "制作" && !v.Offscreen),
            searchEdits = values.Count(v => v.Id == "programs-search-edit" && v.Type == "ControlType.Edit"),
            uninstallButtons = values.Count(v => v.Id == "programs-disabled-uninstall" && v.Type == "ControlType.Button"),
            appGrabberButtons = values.Count(v => v.Id == "programs-open-appgrabber" && v.Type == "ControlType.Button"),
            roles = values.GroupBy(v => v.Type).Select(group => new {
                type = group.Key, count = group.Count(), focused = group.Count(v => v.Focused),
                disabled = group.Count(v => !v.Enabled), visible = group.Count(v => !v.Offscreen)
            }).ToArray()
        };
        internal static async Task<List<UiaValue>> Uia(Window host, string automationId = null, bool missingScopeIsEmpty = false)
        {
            IntPtr handle = new WindowInteropHelper(host).Handle;
            return await Task.Run(() => {
                var result = new List<UiaValue>();
                var root = AutomationElement.FromHandle(handle);
                if (automationId != null)
                {
                    root = root.FindFirst(TreeScope.Subtree, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
                    if (root == null)
                    {
                        if (missingScopeIsEmpty) return result;
                        throw new InvalidOperationException("Missing scoped production UIA element");
                    }
                }
                foreach (AutomationElement element in root.FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition))
                {
                    var value = element.Current;
                    if (value.ProcessId != Environment.ProcessId) throw new InvalidOperationException("foreign-uia");
                    result.Add(new UiaValue(value.Name, value.HelpText, value.AutomationId, value.ControlType.ProgrammaticName, value.IsEnabled, value.IsOffscreen, value.HasKeyboardFocus));
                }
                return result;
            }).WaitAsync(TimeSpan.FromSeconds(15));
        }

        internal static object Capture(Window host, FrameworkElement surface, string output, string name, Dictionary<string, string> options)
        {
            IntPtr handle = new WindowInteropHelper(host).Handle;
            int dpi = (int)HostedDesktopNative.GetDpiForWindow(handle);
            var mode = HostedDesktopNative.Current();
            var bounds = HostedDesktopNative.WindowBounds(handle);
            var work = HostedDesktopNative.WorkArea();
            bool windowClear = HostedDesktopNative.WindowUnoccluded(handle), taskbarClear = HostedDesktopNative.TaskbarUnoccluded();
            var metrics = new Dictionary<string, object> { ["dpi"] = dpi, ["expectedDpi"] = int.Parse(options["expected-dpi"]),
                ["screenWidth"] = mode.w, ["screenHeight"] = mode.h, ["windowBounds"] = bounds, ["workArea"] = work,
                ["windowUnoccluded"] = windowClear, ["taskbarUnoccluded"] = taskbarClear };
            Check(dpi == int.Parse(options["expected-dpi"]) && mode.w + "x" + mode.h == options["resolution"], "actual-resolution-and-dpi");
            Check(windowClear && taskbarClear, "unobstructed-synthetic-window");
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            Check(awareness != IntPtr.Zero, "capture-awareness");
            try
            {
                Point a = surface.PointToScreen(new Point());
                Point b = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
                var region = System.Drawing.Rectangle.FromLTRB((int)Math.Ceiling(a.X), (int)Math.Ceiling(a.Y), (int)Math.Floor(b.X), (int)Math.Floor(b.Y));
                metrics["cropBounds"] = new[] { region.Left, region.Top, region.Right, region.Bottom };
                Check(region.Width > 0 && region.Height > 0 && region.Left >= 0 && region.Top >= 0 && region.Right <= mode.w && region.Bottom <= mode.h, "contained-synthetic-crop");
                IntPtr surfaceHandle = (PresentationSource.FromVisual(surface) as HwndSource)?.Handle ?? IntPtr.Zero;
                using var backdrop = new SyntheticCaptureBackdrop(surfaceHandle, region);
                var backgroundBefore = backdrop.Verify();
                using var bitmap = new System.Drawing.Bitmap(region.Width, region.Height);
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen(region.Left, region.Top, 0, 0, region.Size);
                var backgroundAfter = backdrop.Verify();
                backdrop.Dispose();
                bitmap.Save(Path.Combine(output, name), System.Drawing.Imaging.ImageFormat.Png);
                return new { path = name, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, name)))), dpi, region.X, region.Y, region.Width, region.Height,
                    backgroundBefore = SyntheticCaptureBackdrop.PublicObservation(backgroundBefore), backgroundAfter = SyntheticCaptureBackdrop.PublicObservation(backgroundAfter), backgroundDestroyed = true, source = "Direct physical crop of real controls over verified opaque owned synthetic background" };
            }
            catch (CaptureFailure) { throw; }
            catch (Exception error)
            {
                metrics["causeType"] = error.GetType().FullName; metrics["causeHresult"] = error.HResult;
                if (error.Data[nameof(CaptureBackdropState)] is CaptureBackdropState state) metrics["backgroundState"] = SyntheticCaptureBackdrop.PublicObservation(state);
                throw new CaptureFailure("physical-capture", metrics);
            }
            finally { HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); }
            void Check(bool value, string id)
            {
                try { Require(value, id); }
                catch (InvalidOperationException) { throw new CaptureFailure(id, metrics); }
            }
        }
        internal sealed class CaptureFailure : InvalidOperationException
        {
            internal static object PublicEvidence(Exception error) => error is CaptureFailure capture
                ? new { checkId = capture.CheckId, metrics = CapturePrivacyPolicy.SanitizeMetrics(capture.Metrics) } : null;
            internal string CheckId { get; }
            internal Dictionary<string, object> Metrics { get; }
            internal CaptureFailure(string checkId, Dictionary<string, object> metrics) { CheckId = checkId; Metrics = metrics; }
        }
    }
}
