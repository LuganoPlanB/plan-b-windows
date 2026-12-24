using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common.Logging;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.DependencyInjection;
using CairoDesktop.Infrastructure.Options;
using DesktopConfigurationService = CairoDesktop.Infrastructure.Services.DesktopConfigurationService;
using CairoDesktop.MenuBarExtensions;
using CairoDesktop.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using ApplicationIdentity = CairoDesktop.Common.ApplicationIdentity;
using System.IO;
using CairoDesktop.Commands;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.DynamicDesktop.Commands;
using CairoDesktop.DynamicDesktop.Services;
using CairoDesktop.MenuBar.Services;
using CairoDesktop.Taskbar.Services;
using CairoDesktop.AppGrabber.Commands;
using CairoDesktop.MenuBar.Commands;
using CairoDesktop.MenuBarExtensions.Commands;
using CairoDesktop.MenuBarExtensions.Services;

namespace CairoDesktop
{
    internal sealed class Program
    {
        private const string MutexName = ApplicationIdentity.MutexName;
        private const int MutexAttempts = 10;
        private const int MutexWaitMs = 1000;

        private static IHost _host;
        private static System.Threading.Mutex _cairoMutex;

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
                System.Windows.MessageBox.Show("Plan-B Windows could not start. Explorer remains responsible for the Windows desktop. Start Plan-B Windows with /recovery=true to bypass optional extensions and themes. Diagnostics: " + ApplicationIdentity.Profile.LocalDirectory,
                    "Plan-B Windows recovery", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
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

            bool upstream = Array.Exists(args, arg => arg == "--import-upstream-profile");
            bool preview = Array.Exists(args, arg => arg == "--import-preview-profile");
            if (upstream && preview)
            {
                System.Windows.MessageBox.Show("Choose just one profile to import.", ApplicationIdentity.DisplayName);
                return 2;
            }
            if (upstream || preview)
            {
                try
                {
                    if (preview) ApplicationIdentity.Profile.ImportPreview();
                    else ApplicationIdentity.Profile.ImportUpstream();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    System.Windows.MessageBox.Show(ex.Message, ApplicationIdentity.DisplayName);
                    return 2;
                }
                return 0;
            }
            ApplicationIdentity.Profile.EnsureDirectories();
            LifecycleRecovery.Current = new LifecycleRecovery(ApplicationIdentity.Profile.LocalDirectory,
                () => DateTime.UtcNow, Array.Exists(args, arg => string.Equals(arg, "/recovery=true", StringComparison.OrdinalIgnoreCase)));

            // Observe the existing Windows shell before constructing native services.
            // Absence never grants Plan-B ownership of login or the desktop.
            if (!WaitForExplorer(ExplorerAvailable, () => System.Threading.Thread.Sleep(100)))
            {
                string message = "Explorer is unavailable in this session after waiting five seconds. Plan-B Windows did not start. Start Explorer from Task Manager, then try again. Diagnostics: " + ApplicationIdentity.Profile.LocalDirectory;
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
                    services.AddSingleton<CairoDesktop.Infrastructure.Services.DesktopReloadEndpoint>();
                    services.AddHostedService(s => s.GetRequiredService<CairoDesktop.Infrastructure.Services.DesktopReloadEndpoint>());

                    services.AddSingleton<IInitializationService, CairoApplicationInitializationService>();

                    services.AddSingleton<CairoApplication>();
                    services.AddSingleton<ICairoApplication>(provider => provider.GetRequiredService<CairoApplication>());

                    services.AddSingleton<IAppGrabber, AppGrabberService>();
                    services.AddSingleton(new AliasEditorStore(Path.Combine(ApplicationIdentity.Profile.RoamingDirectory,"config")));
                    services.AddSingleton(provider => ApplicationDiscoveryService.ForDesktop(
                        provider.GetRequiredService<IAppGrabber>(), provider.GetRequiredService<CairoDesktop.Infrastructure.Services.ShellManagerService>(),
                        provider.GetRequiredService<CairoDesktop.Infrastructure.Services.FileMetadataLookup>(), provider.GetRequiredService<CairoDesktop.Infrastructure.Services.WindowIdentityLookup>(),
                        System.Windows.Threading.Dispatcher.CurrentDispatcher));

                    services.AddSingleton<ISettingsUIService, SettingsUIService>();

                    services.AddSingleton<CairoDesktop.Infrastructure.Services.DesktopBindingService>();
                    services.AddHostedService(s => s.GetRequiredService<CairoDesktop.Infrastructure.Services.DesktopBindingService>());

                    services.AddSingleton<IThemeService, CairoApplicationThemeService>();

                    services.AddSingleton<IDesktopManager, DesktopManager>();
                    services.AddSingleton<MenuBarWindowService>();
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<MenuBarWindowService>());
                    services.AddSingleton<CairoDesktop.Infrastructure.Services.MenuBarWidgetService>();
                    services.AddSingleton<CairoDesktop.Taskbar.TaskWidgetRuntime>();
                    services.AddSingleton<TaskbarWindowService>();
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<TaskbarWindowService>());
                    services.AddSingleton<HorizontalBarWindowService>();
                    services.AddSingleton<IWindowService>(s => s.GetRequiredService<HorizontalBarWindowService>());

#if ENABLEFIRSTRUN
                    services.AddHostedService<FirstRunService>();
#endif

                    services.AddInfrastructureServices(context.Configuration);

                    var extensionPaths = new[]
                    {
                        Path.Combine(CairoApplication.StartupPath, "Extensions"),
                        ApplicationIdentity.Profile.ExtensionsDirectory
                    };

                    LifecycleRecovery.Current.Record("extension discovery", "begin");
                    services.AddSingleton(provider =>
                    {
                        var registry = CairoDesktop.Infrastructure.Services.TrustedWidgetDiscovery.Discover(
                            CairoDesktop.Infrastructure.Services.TrustedWidgetDiscovery.IsOptedIn(args),
                            LifecycleRecovery.Current.IsRecovery,
                            Array.ConvertAll(extensionPaths, path => Path.Combine(path, "TrustedWidgets")),
                            diagnostic => LifecycleRecovery.Current.Record("trusted widgets", diagnostic));
                        if (CairoDesktop.Infrastructure.Services.TrustedWidgetDiscovery.IsOptedIn(args) && !LifecycleRecovery.Current.IsRecovery)
                            CairoDesktop.Infrastructure.Services.TrustedWidgetSettings.ReadAndApply(registry,
                                Path.Combine(ApplicationIdentity.Profile.ExtensionsDirectory, "TrustedWidgets", "config"));
                        return registry;
                    });
                    if (!LifecycleRecovery.Current.IsRecovery)
                        services.AddDependencyLoadingServices(context.Configuration, extensionPaths);

                    // Inbox extensions below
                    services.AddSingleton<IShellExtension, MenuBarExtensionsShellExtension>();

                    // Inbox commands below
                    services.AddSingleton<ICairoCommand, AboutCairoCommand>();
                    services.AddSingleton<ICairoCommand, CheckForUpdatesCommand>();
                    services.AddSingleton<ICairoCommand, ExitCairoCommand>();
                    services.AddSingleton<ICairoCommand, HibernateCommand>();
                    services.AddSingleton<ICairoCommand, LockCommand>();
                    services.AddSingleton<ICairoCommand, LogOffCommand>();
                    services.AddSingleton<ICairoCommand, OpenAppGrabberCommand>();
                    services.AddSingleton<ICairoCommand, OpenCairoSettingsCommand>();
                    services.AddSingleton<ICairoCommand, OpenControlPanelCommand>();
                    services.AddSingleton<ICairoCommand, OpenWindowsSettingsCommand>();
                    services.AddSingleton<ICairoCommand, RestartCommand>();
                    services.AddSingleton<ICairoCommand, ShowFilePropertiesCommand>();
                    services.AddSingleton<ICairoCommand, ShowRunDialogCommand>();
                    services.AddSingleton<ICairoCommand, ShutDownCommand>();
                    services.AddSingleton<ICairoCommand, SleepCommand>();
                    services.AddSingleton<ICairoCommand, StartTaskManagerCommand>();
                    services.AddSingleton<ICairoCommand, ToggleDesktopOverlayCommand>();
                    services.AddSingleton<ICairoCommand, OpenLocationCommand>();
                    services.AddSingleton<ICairoCommand, OpenLocationInWindowCommand>();
                    services.AddSingleton<ICairoCommand, AddStackCommand>();
                    services.AddSingleton<ICairoCommand, RemoveStackCommand>();
                    services.AddSingleton<ICairoCommand, CopyFileCommand>();
                    services.AddSingleton<ICairoCommand, DeleteFileCommand>();
                    services.AddSingleton<ICairoCommand, OpenFileCommand>();
                    services.AddSingleton<ICairoCommand, OpenDateTimeControlPanelCommand>();
                    services.AddSingleton<ICairoCommand, OpenDisplayControlPanelCommand>();
                    services.AddSingleton<ICairoCommand, OpenPersonalizeControlPanelCommand>();
                    services.AddSingleton<ICairoCommand, OpenProgramsControlPanelCommand>();
                    services.AddSingleton<ICairoCommand, TaskViewCommand>();
                    services.AddSingleton<ICairoCommand, AddToProgramsCommand>();
                    services.AddSingleton<ICairoCommand, AddToQuickLaunchCommand>();
                    services.AddSingleton<ICairoCommand, ToggleCairoMenuCommand>();
                    services.AddSingleton<ICairoCommand, ToggleProgramsMenuCommand>();
                    services.AddSingleton<ICairoCommand, ToggleCalendarCommand>();
                    services.AddSingleton<ICairoCommand, ToggleSearchCommand>();
                    services.AddDesktopActions();
                })
                .ConfigureLogging((context, logging) =>
                {
                    logging.SetMinimumLevel(LogLevel.Debug);

                    logging.AddManagedShellLogging(options =>
                    {
                        var severity = settings.LogSeverity;
                        options.LogLevel = severity.ToLogLevel();
                        options.LogsFolderPath = CairoApplication.LogsFolder;
                    });
                })
                .ConfigureHostOptions(options =>
                {
                    options.ShutdownTimeout = TimeSpan.FromSeconds(10);
                })
                .Build();

            var app = _host.Services.GetRequiredService<ICairoApplication>();
            return app.Run();
        }

        private static bool GetMutex()
        {
            return ApplicationIdentity.TryAcquireInstance(MutexName, out _cairoMutex);
        }

        private static bool SingleInstanceCheck()
        {
            for (int i = 0; i < MutexAttempts; i++)
            {
                if (!GetMutex())
                {
                    // Dispose the mutex, otherwise it will never create new
                    _cairoMutex.Dispose();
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
