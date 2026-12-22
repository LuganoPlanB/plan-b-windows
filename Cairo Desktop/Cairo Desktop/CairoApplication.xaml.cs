using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using ManagedShell.Common.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using ApplicationIdentity = CairoDesktop.Common.ApplicationIdentity;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CairoDesktop.Infrastructure.Options;
using CairoDesktop.Infrastructure.Services;
using ManagedShell.Common.SupportingClasses; // Required for StartupRunner; excluded from debug builds
using Microsoft.Extensions.Options; // Required for StartupRunner; excluded from debug builds

namespace CairoDesktop
{
    public partial class CairoApplication : System.Windows.Application, ICairoApplication
    {
        private readonly ILogger<CairoApplication> _logger;
        private readonly IOptionsMonitor<CommandLineOptions> _options;
        private readonly IInitializationService _initializationService;
        private readonly Settings _settings;
        private LifecycleShutdown _shutdown;
        private Action _flushForShutdown = () => {
            if (!Settings.Flush(TimeSpan.FromSeconds(2))) Trace.TraceWarning("Settings flush timed out.");
        };
        private Action _restoreForShutdown;
        private Action _terminateForShutdown;
        private bool _hostStopSettled = true;

        internal CairoApplication(IHost host, LifecycleShutdown shutdown, Action flush, Action restore, Action terminate)
            : this()
        {
            Host = host;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _shutdown = shutdown;
            _flushForShutdown = flush;
            _restoreForShutdown = restore;
            _terminateForShutdown = terminate;
        }

        public new static CairoApplication Current => System.Windows.Application.Current as CairoApplication;

        // Parameter-less constructor required for WPF
        public CairoApplication()
        {
        }

        public CairoApplication(IHost host, ILogger<CairoApplication> logger,
            IOptionsMonitor<CommandLineOptions> options,
            IInitializationService initializationService, Settings settings)
        {
            Host = host;
            _logger = logger;
            _options = options;
            _initializationService = initializationService;
            _settings = settings;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            Extensions = new List<IShellExtension>();

            CairoMenu = new List<IMenuItem>();
            Places = new List<IMenuItem>();
            MenuBarExtensions = new List<IMenuBarExtension>();

            AppVersion = ProductVersion.ToString();

            InitializeComponent();
            _settings = settings;
        }

#if DEBUG
        // Watch-Desktop.ps1 owns this process. Closing its private stdin pipe
        // also requests a clean shutdown if the terminal goes away.
        private bool _watched;
        private bool _restartUnderWatcher;

        private void AttachDesktopWatcher()
        {
            if (Environment.GetEnvironmentVariable("PLANB_DESKTOP_WATCH") != "1") return;
            Environment.SetEnvironmentVariable("PLANB_DESKTOP_WATCH", null);
            if (!_options.CurrentValue.NoShell || EnvironmentHelper.IsAppRunningAsShell || !Console.IsInputRedirected)
                throw new InvalidOperationException("The desktop watcher requires redirected input and Explorer mode.");

            _watched = true;
            _ = Task.Run(() =>
            {
                try { Console.OpenStandardInput().ReadByte(); }
                catch (IOException) { /* The watcher disconnected. */ }
                ExitCairo();
            });
        }
#endif

        protected override void OnStartup(StartupEventArgs e)
        {
            LifecycleRecovery.Current?.Record("host startup", "begin");
            if (LifecycleRecovery.Current?.IsRecovery == true)
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            // Initialize current shell information here, since it won't be accurate if we wait until after we create our own windows
            _initializationService.SetIsCairoRunningAsShell();
#if DEBUG
            AttachDesktopWatcher();
#endif

            Host.Start();

            _initializationService.WriteApplicationDebugInfoToConsole(productVersion: ProductVersion);

            _initializationService.LoadExtensions();
            LifecycleRecovery.Current?.Record("extensions", "complete");
            _initializationService.LoadCommands();

            _initializationService.SetTheme();
            LifecycleRecovery.Current?.Record("theme", "complete");

            if (_settings.ForceSoftwareRendering || LifecycleRecovery.Current?.IsRecovery == true)
            {
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }

            base.OnStartup(e);

            _initializationService.SetupWindowServices();
            LifecycleRecovery.Current?.Record("windows", "ready");
            if (LifecycleRecovery.Current?.IsRecovery == true) ShowRecovery();
            else
            {
                var healthy = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
                healthy.Tick += (_, _) => { healthy.Stop(); if (!IsShuttingDown) LifecycleRecovery.Current?.Healthy(TimeSpan.FromSeconds(60)); };
                healthy.Start();
            }

            ShellHelper.SetShellReadyEvent();

#if !DEBUG
            // login items only necessary if Explorer didn't start them
            bool isRestart = false;

            try
            {
                isRestart = _options.CurrentValue.Restart;
            }
            catch (Exception ex)
            {
                _logger.LogError($"Unable to read restart command line option: {ex.Message}");
            }

            if (EnvironmentHelper.IsAppRunningAsShell && !isRestart)
            {
                StartupRunner runner = new StartupRunner();
                runner.Run();
            }
#endif
        }

        protected override void OnExit(ExitEventArgs e)
        {
            IsShuttingDown = true;
            if (EnvironmentHelper.IsAppRunningAsShell)
            {
                // WinLogon will automatically launch the local machine shell if AutoRestartShell is enabled and the shell window process exits with code 0.
                // Setting the exit code to 1 indicates that we are shutting down intentionally and do not want the local machine shell to restart
                e.ApplicationExitCode = 1;
            }

            GracefullyExit(e);
#if DEBUG
            if (_restartUnderWatcher) e.ApplicationExitCode = 75;
#endif
        }

        private void GracefullyExit(ExitEventArgs e)
        {
            bool shellMode = EnvironmentHelper.IsAppRunningAsShell;
            _terminateForShutdown ??= () => TerminateCurrentProcess(shellMode ? 1u : 2u);
            _shutdown ??= new LifecycleShutdown(
                expired => new Timer(_ => expired(), null, TimeSpan.FromSeconds(8), Timeout.InfiniteTimeSpan),
                message => Trace.TraceWarning(message), _terminateForShutdown);
            _shutdown.Stop(
                ("exit callbacks", () => base.OnExit(e)),
                ("reload endpoint stop", () => Host?.Services.GetService<DesktopReloadEndpoint>()?.Dispose()),
                ("configuration stop", () => Host?.Services.GetService<DesktopConfigurationService>()?.Dispose()),
                ("settings flush", _flushForShutdown),
                ("Explorer restoration", _restoreForShutdown ?? (() => {
                    var shell = Host?.Services.GetService<ShellManagerService>();
                    if (shell != null) shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false;
                })),
                ("extensions", () => Host?.Services.GetService<IExtensionService>()?.Stop()),
                ("host stop", () => WaitForHostStop()),
                ("host disposal", () => { if (_hostStopSettled) Host?.Dispose(); }));
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateProcess(IntPtr process, uint exitCode);

        private static void TerminateCurrentProcess(uint exitCode)
        {
            // -1 is the Windows pseudo-handle for this process only. Avoid managed
            // ProcessExit handlers, which may themselves be stuck extension code.
            if (!TerminateProcess(new IntPtr(-1), exitCode))
                Environment.FailFast("Unable to terminate Plan-B Windows after its shutdown deadline.");
        }

        private void WaitForHostStop()
        {
            if (Host == null) return;
            using (var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
            {
                var stop = Host.StopAsync(cancellation.Token);
                _hostStopSettled = stop.IsCompleted;
                // Keep UI-affine continuations alive until stop settles. The process deadline
                // bounds even a service that ignores cancellation; never dispose beneath it.
                if (!stop.IsCompleted)
                {
                    var frame = new DispatcherFrame();
                    stop.ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => frame.Continue = false)),
                        CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    try { Dispatcher.PushFrame(frame); }
                    finally
                    {
                        if (!stop.IsCompleted)
                        {
                            // Never dispose services still in use, even if dispatcher shutdown
                            // interrupts the nested frame before the hard deadline.
                            _terminateForShutdown();
                        }
                    }
                }
                _hostStopSettled = stop.IsCompleted;
                if (!_hostStopSettled) return;
                stop.GetAwaiter().GetResult();
            }
        }

        private bool _errorVisible;
        private bool _restarting;
        private Window _recoveryWindow;

        private void ShowRecovery()
        {
            LifecycleRecovery.Current?.RequireRecovery("recovery controls shown");
            var shell = Host?.Services.GetService<ShellManagerService>();
            if (shell != null) shell.ShellManager.ExplorerHelper.HideExplorerTaskbar = false;
            if (_recoveryWindow != null) { _recoveryWindow.Activate(); return; }
            Host?.Services.GetService<IThemeService>()?.SetTheme("Default");
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = "Plan-B Windows recovery", FontSize = 24, Margin = new Thickness(0,0,0,12) });
            panel.Children.Add(new TextBlock { Text = "Optional extensions and custom themes are bypassed on recovery startup. Your settings and files are retained. Open diagnostics or return to Explorer.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,16) });
            var diagnostics = new Button { Content = "Open diagnostics", Margin = new Thickness(0,0,0,10), MinHeight = 36 };
            AutomationProperties.SetAutomationId(diagnostics, "RecoveryDiagnostics");
            diagnostics.Click += (_, _) => Process.Start(new ProcessStartInfo(CairoApplicationDataFolder) { UseShellExecute = true });
            panel.Children.Add(diagnostics);
            var explorer = new Button { Content = "Restore Explorer and exit Plan-B Windows", MinHeight = 36 };
            AutomationProperties.SetAutomationId(explorer, "RecoveryExplorer");
            explorer.Click += (_, _) => {
                if (!Program.RestoreExplorer())
                {
                    MessageBox.Show("Explorer could not be restored. Use Task Manager to run explorer.exe. Plan-B Windows remains open.", "Plan-B Windows recovery");
                    return;
                }
                ExitCairo();
            };
            panel.Children.Add(explorer);
            _recoveryWindow = new Window { Title = "Plan-B Windows recovery", Width = 480, SizeToContent = SizeToContent.Height, Content = panel,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize };
            AutomationProperties.SetAutomationId(_recoveryWindow, "RecoveryWindow");
            _recoveryWindow.Closed += (_, _) => _recoveryWindow = null;
            _recoveryWindow.Show();
        }

        private void Application_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            LifecycleRecovery.Current?.Record("dispatcher fault", e.Exception.ToString());
            if (_errorVisible || IsShuttingDown) return;
            _errorVisible = true;
            try
            {
                if (LifecycleRecovery.Current?.IsRecovery == true) ShowRecovery();
                else if (e.Exception.Message.StartsWith("UCEERR_RENDERTHREADFAILURE", StringComparison.Ordinal)) RestartCairo();
                else if (MessageBox.Show("Something went wrong. Restart Plan-B Windows? Diagnostics are in " + CairoApplicationDataFolder,
                    "Plan-B Windows error", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) RestartCairo();
            }
            finally { _errorVisible = false; }
        }


        /// <summary>
        /// Compatibility System.Windows.Forms.Application.DoEvents
        /// </summary>
        public static void DoEvents()
        {
            DispatcherFrame frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new DispatcherOperationCallback(ExitFrame), frame);
            Dispatcher.PushFrame(frame);
        }

        private static object ExitFrame(object f)
        {
            ((DispatcherFrame)f).Continue = false;
            return null;
        }

        public void RestartCairo()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(RestartCairo)); return; }
            if (_restarting) return;
            if (IsShuttingDown) return;
            _restarting = true;
            bool launched = LifecycleRecovery.Current?.TryRestart(recovery =>
            {
#if DEBUG
                if (_watched)
                {
                    // LifecycleRecovery has already saved the restart budget and
                    // recovery mode. Let the watcher own the next process too.
                    _restartUnderWatcher = true;
                    return true;
                }
#endif
                using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CairoDesktop.exe")) {
                    Arguments = "/restart=true" + (recovery ? " /recovery=true" : "") + (_options?.CurrentValue.NoShell == true ? " /noshell=true" : ""),
                    UseShellExecute = false
                });
                return process != null;
            }) == true;
            if (launched) ExitCairo();
            else { _restarting = false; ShowRecovery(); }
        }

        public void ExitCairo()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(ExitCairo));
                return;
            }
            if (IsShuttingDown) return;
            IsShuttingDown = true;
            try { Host?.Services.GetService<ShellManagerService>()?.ShellManager.AppBarManager.SignalGracefulShutdown(); }
            finally { Shutdown(); }
        }

        public void Dispatch(Action action)
        {
            if (!IsShuttingDown)
                Dispatcher.BeginInvoke(new Action(() => { if (!IsShuttingDown) action(); }));
        }
        
        public bool IsShuttingDown { get; private set; }

        public static string StartupPath => Path.GetDirectoryName((Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly()).Location);

        public static Version ProductVersion => (Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly()).GetName().Version;

        public static string CairoApplicationDataFolder => ApplicationIdentity.Profile.LocalDirectory;

        public static string LogsFolder => ApplicationIdentity.Profile.LogsDirectory;

        public string AppVersion { get; }

        public IHost Host { get; }

        public List<IShellExtension> Extensions { get; }

        public List<IMenuItem> CairoMenu { get; }

        public List<IMenuItem> Places { get; }

        public List<IMenuBarExtension> MenuBarExtensions { get; }
    }
}
