// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common.Logging;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.DependencyInjection;
using PlanBDesktop.Infrastructure.Options;
using DesktopConfigurationService = PlanBDesktop.Infrastructure.Services.DesktopConfigurationService;
using PlanBDesktop.MenuBarExtensions;
using PlanBDesktop.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;
using System.IO;
using System.Linq;
using PlanBDesktop.Commands;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.MenuBar.Services;
using PlanBDesktop.Taskbar.Services;
using PlanBDesktop.AppGrabber.Commands;
using PlanBDesktop.MenuBar.Commands;
using PlanBDesktop.MenuBarExtensions.Commands;
using PlanBDesktop.MenuBarExtensions.Services;

namespace PlanBDesktop
{
    internal sealed class Program
    {
        private const string MutexName = ApplicationIdentity.MutexName;
        private const int MutexAttempts = 10;
        private const int MutexWaitMs = 1000;

        private static IHost _host;
        private static System.Threading.Mutex _planBMutex;

        /// <summary>
        /// The main entry point for the application
        /// </summary>
        [STAThread]
        public static int Main(string[] args)
        {
            try { return Run(args); }
            catch (Exception ex)
            {
                LifecycleRecovery.Current?.RequireRecovery("startup failed: " + ex.GetType().Name);
                System.Windows.MessageBox.Show("Plan B Windows could not start. Explorer remains responsible for the Windows desktop. Start Plan B Windows with /recovery=true to bypass optional extensions and themes. Diagnostics: " + ApplicationIdentity.Profile.LocalDirectory,
                    "Plan B Windows recovery", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return 2;
            }
        }

        internal const int ExplorerWaitAttempts = 50;

        internal static bool WaitForExplorer(Func<bool> available, Action pause)
        {
            for (int attempt = 0; attempt < ExplorerWaitAttempts; attempt++)
            {
                if (available()) return true;
                if (attempt + 1 < ExplorerWaitAttempts) pause();
            }
            return false;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        private static bool ExplorerAvailable()
        {
            IntPtr shell = ManagedShell.Interop.NativeMethods.GetShellWindow();
            if (shell == IntPtr.Zero || GetWindowThreadProcessId(shell, out uint pid) == 0) return false;
            try
            {
                using var owner = System.Diagnostics.Process.GetProcessById((int)pid);
                using var current = System.Diagnostics.Process.GetCurrentProcess();
                return owner.SessionId == current.SessionId && string.Equals(owner.MainModule?.FileName,
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is ArgumentException)
            {
                LifecycleRecovery.Current?.Record("Explorer observation", ex.GetType().Name);
                return false;
            }
        }

        private static int Run(string[] args)
        {
            if (!SingleInstanceCheck())
            {
                return 1;
            }

            ApplicationIdentity.Profile.EnsureDirectories();
            LifecycleRecovery.Current = new LifecycleRecovery(ApplicationIdentity.Profile.LocalDirectory,
                () => DateTime.UtcNow, Array.Exists(args, arg => string.Equals(arg, "/recovery=true", StringComparison.OrdinalIgnoreCase)));

            // Observe the existing Windows shell before constructing native services.
            // Absence never grants Plan-B ownership of login or the desktop.
            if (!WaitForExplorer(ExplorerAvailable, () => System.Threading.Thread.Sleep(100)))
            {
                string message = "Explorer is unavailable in this session after waiting five seconds. Plan B Windows did not start. Start Explorer from Task Manager, then try again. Diagnostics: " + ApplicationIdentity.Profile.LocalDirectory;
                LifecycleRecovery.Current.Record("startup blocked", message);
                System.Diagnostics.Trace.TraceError(message);
                Console.Error.WriteLine(message);
                return 2;
            }

            // Finish optional configuration before logging, extensions or any
            // hosted consumer can resolve the stable Settings object.
            var settings = Settings.Instance;
            if (Settings.StartupConfigurationDiagnostic is { } diagnostic)
                LifecycleRecovery.Current.Record("configuration rejected", diagnostic.ToString());

            _host = new HostBuilder()
                .ConfigureAppConfiguration((context, builder) =>
                {
                    builder.AddCommandLine(args);
                })
                .ConfigureServices((context, services) =>
                {
                    services.Configure<CommandLineOptions>(context.Configuration);

                    services.AddSingleton(settings);
                    services.AddSingleton<SettingsConfiguration>(s => s.GetRequiredService<Settings>().Configuration);
                    services.AddSingleton<DesktopConfigurationService>();
                    services.AddSingleton<MenuConfigurationIntegration>();
                    services.AddHostedService(s => s.GetRequiredService<DesktopConfigurationService>());
                    services.AddSingleton<PlanBDesktop.Infrastructure.Services.DesktopReloadEndpoint>();
                    services.AddHostedService(s => s.GetRequiredService<PlanBDesktop.Infrastructure.Services.DesktopReloadEndpoint>());

                    services.AddSingleton<IInitializationService, PlanBApplicationInitializationService>();

                    services.AddSingleton<PlanBApplication>();
                    services.AddSingleton<IPlanBApplication>(provider => provider.GetRequiredService<PlanBApplication>());

                    services.AddSingleton<IAppGrabber, AppGrabberService>();
                    services.AddSingleton(new AliasEditorStore(Path.Combine(ApplicationIdentity.Profile.RoamingDirectory,"config")));
                    services.AddSingleton(provider => ApplicationDiscoveryService.ForDesktop(
                        provider.GetRequiredService<IAppGrabber>(), provider.GetRequiredService<PlanBDesktop.Infrastructure.Services.ShellManagerService>(),
                        provider.GetRequiredService<PlanBDesktop.Infrastructure.Services.FileMetadataLookup>(), provider.GetRequiredService<PlanBDesktop.Infrastructure.Services.WindowIdentityLookup>(),
                        System.Windows.Threading.Dispatcher.CurrentDispatcher));

                    services.AddSingleton<ISettingsUIService, SettingsUIService>();

                    services.AddSingleton<PlanBDesktop.Infrastructure.Services.DesktopBindingService>();
                    services.AddHostedService(s => s.GetRequiredService<PlanBDesktop.Infrastructure.Services.DesktopBindingService>());

                    services.AddSingleton<IThemeService, PlanBApplicationThemeService>();

                    services.AddSingleton<MenuBarWindowService>();
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<MenuBarWindowService>());
                    services.AddSingleton<PlanBDesktop.Infrastructure.Services.MenuBarWidgetService>();
                    services.AddSingleton<PlanBDesktop.Taskbar.TaskWidgetRuntime>();
                    services.AddSingleton<TaskbarWindowService>();
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<TaskbarWindowService>());
                    services.AddSingleton<HorizontalBarWindowService>();
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<HorizontalBarWindowService>());

#if ENABLEFIRSTRUN
                    services.AddHostedService<FirstRunService>();
#endif

                    services.AddInfrastructureServices(context.Configuration);

                    var updatePublicKey = System.Reflection.CustomAttributeExtensions
                        .GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>(typeof(Program).Assembly)
                        .FirstOrDefault(attribute => attribute.Key == "PlanBUpdatePublicKey")?.Value;
                    if (!LifecycleRecovery.Current.IsRecovery && !string.IsNullOrEmpty(updatePublicKey))
                    {
                        services.AddSingleton<IApplicationUpdateService>(provider =>
                            new PlanBDesktop.Infrastructure.Services.WinSparkleApplicationUpdateService(
                                provider.GetRequiredService<ILogger<PlanBDesktop.Infrastructure.Services.WinSparkleApplicationUpdateService>>(),
                                provider.GetRequiredService<IPlanBApplication>(), updatePublicKey));
                    }

                    var extensionPaths = new[]
                    {
                        Path.Combine(PlanBApplication.StartupPath, "Extensions"),
                        ApplicationIdentity.Profile.ExtensionsDirectory
                    };

                    LifecycleRecovery.Current.Record("extension discovery", "begin");
                    services.AddSingleton(provider =>
                    {
                        var registry = PlanBDesktop.Infrastructure.Services.TrustedWidgetDiscovery.Discover(
                            PlanBDesktop.Infrastructure.Services.TrustedWidgetDiscovery.IsOptedIn(args),
                            LifecycleRecovery.Current.IsRecovery,
                            Array.ConvertAll(extensionPaths, path => Path.Combine(path, "TrustedWidgets")),
                            diagnostic => LifecycleRecovery.Current.Record("trusted widgets", diagnostic));
                        if (PlanBDesktop.Infrastructure.Services.TrustedWidgetDiscovery.IsOptedIn(args) && !LifecycleRecovery.Current.IsRecovery)
                            PlanBDesktop.Infrastructure.Services.TrustedWidgetSettings.ReadAndApply(registry,
                                Path.Combine(ApplicationIdentity.Profile.ExtensionsDirectory, "TrustedWidgets", "config"));
                        return registry;
                    });
                    if (!LifecycleRecovery.Current.IsRecovery)
                        services.AddDependencyLoadingServices(context.Configuration, extensionPaths);

                    // Inbox extensions below
                    services.AddSingleton<IShellExtension, MenuBarExtensionsShellExtension>();

                    // Inbox commands below
                    services.AddSingleton<IPlanBCommand, AboutPlanBCommand>();
                    services.AddSingleton<IPlanBCommand, CheckForUpdatesCommand>();
                    services.AddSingleton<IPlanBCommand, ExitPlanBCommand>();
                    services.AddSingleton<IPlanBCommand, HibernateCommand>();
                    services.AddSingleton<IPlanBCommand, LockCommand>();
                    services.AddSingleton<IPlanBCommand, LogOffCommand>();
                    services.AddSingleton<IPlanBCommand, OpenAppGrabberCommand>();
                    services.AddSingleton<IPlanBCommand, OpenPlanBSettingsCommand>();
                    services.AddSingleton<IPlanBCommand, OpenControlPanelCommand>();
                    services.AddSingleton<IPlanBCommand, OpenWindowsSettingsCommand>();
                    services.AddSingleton<IPlanBCommand, RestartCommand>();
                    services.AddSingleton<IPlanBCommand, ShowFilePropertiesCommand>();
                    services.AddSingleton<IPlanBCommand, ShowRunDialogCommand>();
                    services.AddSingleton<IPlanBCommand, ShutDownCommand>();
                    services.AddSingleton<IPlanBCommand, SleepCommand>();
                    services.AddSingleton<IPlanBCommand, StartTaskManagerCommand>();
                    services.AddSingleton<IPlanBCommand, OpenLocationCommand>();
                    services.AddSingleton<IPlanBCommand, OpenLocationInWindowCommand>();
                    services.AddSingleton<IPlanBCommand, AddStackCommand>();
                    services.AddSingleton<IPlanBCommand, RemoveStackCommand>();
                    services.AddSingleton<IPlanBCommand, CopyFileCommand>();
                    services.AddSingleton<IPlanBCommand, DeleteFileCommand>();
                    services.AddSingleton<IPlanBCommand, OpenFileCommand>();
                    services.AddSingleton<IPlanBCommand, OpenDateTimeControlPanelCommand>();
                    services.AddSingleton<IPlanBCommand, OpenDisplayControlPanelCommand>();
                    services.AddSingleton<IPlanBCommand, OpenPersonalizeControlPanelCommand>();
                    services.AddSingleton<IPlanBCommand, OpenProgramsControlPanelCommand>();
                    services.AddSingleton<IPlanBCommand, TaskViewCommand>();
                    services.AddSingleton<IPlanBCommand, AddToProgramsCommand>();
                    services.AddSingleton<IPlanBCommand, AddToQuickLaunchCommand>();
                    services.AddSingleton<IPlanBCommand, TogglePlanBMenuCommand>();
                    services.AddSingleton<IPlanBCommand, ToggleProgramsMenuCommand>();
                    services.AddSingleton<IPlanBCommand, ToggleCalendarCommand>();
                    services.AddSingleton<IPlanBCommand, ToggleSearchCommand>();
                    services.AddDesktopActions();
                })
                .ConfigureLogging((context, logging) =>
                {
                    logging.SetMinimumLevel(LogLevel.Debug);

                    logging.AddManagedShellLogging(options =>
                    {
                        var severity = settings.LogSeverity;
                        options.LogLevel = severity.ToLogLevel();
                        options.LogsFolderPath = PlanBApplication.LogsFolder;
                    });
                })
                .ConfigureHostOptions(options =>
                {
                    options.ShutdownTimeout = TimeSpan.FromSeconds(10);
                })
                .Build();

            var app = _host.Services.GetRequiredService<IPlanBApplication>();
            return app.Run();
        }

        private static bool GetMutex()
        {
            return ApplicationIdentity.TryAcquireInstance(MutexName, out _planBMutex);
        }

        private static bool SingleInstanceCheck()
        {
            for (int i = 0; i < MutexAttempts; i++)
            {
                if (!GetMutex())
                {
                    // Dispose the mutex, otherwise it will never create new
                    _planBMutex.Dispose();
                    System.Threading.Thread.Sleep(MutexWaitMs);
                }
                else
                {
                    return true;
                }
            }

            return false;
        }
    }
}
