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

        protected override void OnStartup(StartupEventArgs e)
        {
            // Initialize current shell information here, since it won't be accurate if we wait until after we create our own windows
            _initializationService.SetIsCairoRunningAsShell();

            Host.Start();

            _initializationService.WriteApplicationDebugInfoToConsole(productVersion: ProductVersion);

            _initializationService.LoadExtensions();
            _initializationService.LoadCommands();

            _initializationService.SetTheme();

            if (_settings.ForceSoftwareRendering)
            {
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }

            base.OnStartup(e);

            _initializationService.SetupWindowServices();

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
                Environment.FailFast("Unable to terminate Cairo after its shutdown deadline.");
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

        private void Application_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(assembly.Location);
            string version = fvi.FileVersion;

            string inner = "";
            if (e.Exception.InnerException != null)
                inner = "\r\n\r\nInner exception:\r\nMessage: " + e.Exception.InnerException.Message + "\r\nTarget Site: " + e.Exception.InnerException.TargetSite + "\r\n\r\n" + e.Exception.InnerException.StackTrace;

            string msg = "Would you like to restart Cairo?\r\n\r\nPlease submit a bug report with a screenshot of this error. Thanks! \r\nMessage: " + e.Exception.Message + "\r\nTarget Site: " + e.Exception.TargetSite + "\r\nVersion: " + version + "\r\n\r\n" + e.Exception.StackTrace + inner;

            _logger.LogError(msg, e.Exception);

            string dMsg;

            if (msg.Length > 1000)
                dMsg = msg.Substring(0, 999) + "...";
            else
                dMsg = msg;

            try
            {
                if (!_errorVisible)
                {
                    _errorVisible = true;

                    // Automatically restart for known render thread failure messages.
                    if (e.Exception.Message.StartsWith("UCEERR_RENDERTHREADFAILURE"))
                    {
                        RestartCairo();
                        Environment.FailFast("Automatically restarted Cairo due to a render thread failure.");
                    }
                    else
                    {
                        if (MessageBox.Show(dMsg, "Cairo Desktop Error", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                        {
                            // it's like getting a morning coffee.
                            RestartCairo();
                            Environment.FailFast("User restarted Cairo due to an exception.");
                        }
                    }

                    _errorVisible = false;
                }
            }
            catch
            {
                // If this fails we're probably up the creek. Abandon ship!
                ExitCairo();
            }

            e.Handled = true;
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
            try
            {
                // run the program again
                Process current = new Process();
                current.StartInfo.FileName = AppDomain.CurrentDomain.BaseDirectory + "CairoDesktop.exe";
                current.StartInfo.Arguments = "/restart=true";
                current.Start();

                // close this instance
                ExitCairo();
            }
            catch
            { }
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
