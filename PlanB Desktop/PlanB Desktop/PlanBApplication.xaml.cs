// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using ManagedShell.Common.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;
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
using PlanBDesktop.Infrastructure.Services;

namespace PlanBDesktop
{
    public partial class PlanBApplication : System.Windows.Application, IPlanBApplication
    {
        private readonly ILogger<PlanBApplication> _logger;
        private readonly IInitializationService _initializationService;
        private readonly Settings _settings;
        private LifecycleShutdown _shutdown;
        private Action _flushForShutdown = () => {
            if (!Settings.Flush(TimeSpan.FromSeconds(2))) Trace.TraceWarning("Settings flush timed out.");
        };
        private Action _restoreForShutdown;
        private Action _terminateForShutdown;
        private bool _hostStopSettled = true;

        internal PlanBApplication(IHost host, LifecycleShutdown shutdown, Action flush, Action restore, Action terminate)
            : this()
        {
            Host = host;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _shutdown = shutdown;
            _flushForShutdown = flush;
            _restoreForShutdown = restore;
            _terminateForShutdown = terminate;
        }

        public new static PlanBApplication Current => System.Windows.Application.Current as PlanBApplication;

        // Parameter-less constructor required for WPF
        public PlanBApplication()
        {
        }

        public PlanBApplication(IHost host, ILogger<PlanBApplication> logger,
            IInitializationService initializationService, Settings settings)
        {
            Host = host;
            _logger = logger;
            _initializationService = initializationService;
            _settings = settings;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            Extensions = new List<IShellExtension>();

            PlanBMenu = new List<IMenuItem>();
            Places = new List<IMenuItem>();
            MenuBarExtensions = new List<IMenuBarExtension>();

            AppVersion = ProductVersion.ToString();

            InitializeComponent();
            _settings = settings;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            LifecycleRecovery.Current?.Record("host startup", "begin");
            if (LifecycleRecovery.Current?.IsRecovery == true)
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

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

        }

        protected override void OnExit(ExitEventArgs e)
        {
            IsShuttingDown = true;
            GracefullyExit(e);
        }

        private void GracefullyExit(ExitEventArgs e)
        {
            _terminateForShutdown ??= () => TerminateCurrentProcess(2u);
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
                Environment.FailFast("Unable to terminate Plan B Windows after its shutdown deadline.");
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
            panel.Children.Add(new TextBlock { Text = "Plan B Windows recovery", FontSize = 24, Margin = new Thickness(0,0,0,12) });
            panel.Children.Add(new TextBlock { Text = "Optional extensions and custom themes are bypassed on recovery startup. Your settings and files are retained. Explorer remains in control of Windows. Open diagnostics or close Plan B Windows.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,16) });
            var diagnostics = new Button { Content = "Open diagnostics", Margin = new Thickness(0,0,0,10), MinHeight = 36 };
            AutomationProperties.SetAutomationId(diagnostics, "RecoveryDiagnostics");
            diagnostics.Click += (_, _) => Process.Start(new ProcessStartInfo(PlanBApplicationDataFolder) { UseShellExecute = true });
            panel.Children.Add(diagnostics);
            var close = new Button { Content = "Close Plan B Windows", MinHeight = 36 };
            AutomationProperties.SetAutomationId(close, "RecoveryExit");
            close.Click += (_, _) => ExitPlanB();
            panel.Children.Add(close);
            _recoveryWindow = new Window { Title = "Plan B Windows recovery", Width = 480, SizeToContent = SizeToContent.Height, Content = panel,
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
                else if (e.Exception.Message.StartsWith("UCEERR_RENDERTHREADFAILURE", StringComparison.Ordinal)) RestartPlanB();
                else if (MessageBox.Show("Something went wrong. Restart Plan B Windows? Diagnostics are in " + PlanBApplicationDataFolder,
                    "Plan B Windows error", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) RestartPlanB();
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

        public void RestartPlanB()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(RestartPlanB)); return; }
            if (_restarting) return;
            if (IsShuttingDown) return;
            _restarting = true;
            bool launched = LifecycleRecovery.Current?.TryRestart(recovery =>
            {

                using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PlanBDesktop.exe")) {
                    Arguments = recovery ? "/recovery=true" : "",
                    UseShellExecute = false
                });
                return process != null;
            }) == true;
            if (launched) ExitPlanB();
            else { _restarting = false; ShowRecovery(); }
        }

        public void ExitPlanB()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(ExitPlanB));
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

        public static string PlanBApplicationDataFolder => ApplicationIdentity.Profile.LocalDirectory;

        public static string LogsFolder => ApplicationIdentity.Profile.LogsDirectory;

        public string AppVersion { get; }

        public IHost Host { get; }

        public List<IShellExtension> Extensions { get; }

        public List<IMenuItem> PlanBMenu { get; }

        public List<IMenuItem> Places { get; }

        public List<IMenuBarExtension> MenuBarExtensions { get; }
    }
}
