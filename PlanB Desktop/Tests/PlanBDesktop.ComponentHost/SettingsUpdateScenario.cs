// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Commands;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Services;

namespace PlanBDesktop.Testing
{
    public static class SettingsUpdateScenario
    {
        // Called only after Program.Guard has verified the disposable trusted job.
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            var report = new Dictionary<string, object> { ["status"] = "failed" };
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Window window = null;
            ShellManagerService shell = null;
            string profile = PlanBDesktop.Common.ApplicationIdentity.Profile.SettingsFile;
            try
            {
                // No Settings.Instance load or persistence: use defaults in memory.
                var settings = new Settings();
                SyntheticSettings.Publish(settings);
                settings.EnableSysTray = false;
                var updater = new CountingUpdater();
                shell = new ShellManagerService(settings); // both service AutoStart flags are false
                var service = new SettingsUIService(null, DispatchProxy.Create<IAppGrabber, CategoriesOnly>(), updater, shell, new Theme(), null, settings);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                service.Show();
                window = app.Windows.Cast<Window>().Single();
                var check = (CheckBox)window.FindName("chkEnableAutoUpdates");
                var manualCheck = (Button)window.FindName("btnCheckUpdates");
                var explanation = (TextBlock)window.FindName("txtUpdatesUnavailable");
                app.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await ComponentScenario.Present(window);
                        window.UpdateLayout();
                        var command = new CheckForUpdatesCommand(updater);
                        bool manualRejected = !command.Execute();
                        // Even a synthetic event sent directly to the disabled control must be harmless.
                        check.IsChecked = true;
                        check.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        manualCheck.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        bool valid = check.IsVisible && !check.IsEnabled && check.IsChecked == false && explanation.IsVisible &&
                            manualCheck.IsVisible && !manualCheck.IsEnabled && !command.Info.IsAvailable && manualRejected && updater.Requests == 0;
                        var mode = HostedDesktopNative.Current();
                        int dpi = (int)HostedDesktopNative.GetDpiForWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle);
                        if (dpi != int.Parse(options["expected-dpi"])) throw new InvalidOperationException("Settings DPI");
                        var bounds = window.PointToScreen(new Point(0, 0));
                        bool fits = bounds.X >= 0 && bounds.Y >= 0 && bounds.X + window.ActualWidth * dpi / 96 <= mode.w && bounds.Y + window.ActualHeight * dpi / 96 <= mode.h;
                        string png = "SettingsUpdates-unavailable-" + options["resolution"] + ".png";
                        await ComponentScenario.Present(window);
                        ComponentScenario.Capture(window, check, output, png, dpi, options["resolution"]);
                        report["images"] = ComponentScenario.Captures;
                        report["checkboxVisible"] = check.IsVisible;
                        report["checkboxEnabled"] = check.IsEnabled;
                        report["unavailableExplanationVisible"] = explanation.IsVisible;
                        report["menuCommandAvailable"] = command.Info.IsAvailable;
                        report["manualRejected"] = manualRejected;
                        report["updaterRequests"] = updater.Requests;
                        report["fitsScreen"] = fits;
                        report["png"] = png;
                        report["status"] = valid && fits ? "passed" : "failed";
                    }
                    catch (Exception e) { report["failure"] = new { type = e.GetType().FullName, hresult = e.HResult }; }
                    finally { window.Close(); window = null; app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle);
                app.Run();
            }
            catch (Exception e) { report["failure"] = new { type = e.GetType().FullName, hresult = e.HResult }; }
            finally
            {
                window?.Close();
                shell?.Dispose();
                report["profileUnchanged"] = !File.Exists(profile);
                if (File.Exists(profile)) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "SettingsUpdates-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }

        internal sealed class CountingUpdater : IApplicationUpdateService
        {
            public int Requests { get; private set; }
            public bool IsAvailable => false;
            public bool AutomaticUpdatesEnabled { get { Requests++; return true; } set { Requests++; } }
            public void CheckForUpdates() => Requests++;
        }

        public class CategoriesOnly : DispatchProxy
        {
            protected override object Invoke(MethodInfo method, object[] args) => method.Name == "get_CategoryList" ? new CategoryList() : throw new InvalidOperationException("AppGrabber operation refused");
        }

        internal sealed class Theme : IThemeService
        {
            public List<string> GetThemes() => new List<string> { "Default" };
            public void SetTheme(string theme) => throw new InvalidOperationException("Theme mutation refused");
            public void SetThemeFromSettings() => throw new InvalidOperationException("Theme mutation refused");
        }
    }
}
