// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;

namespace PlanBDesktop.CliFixture;
internal static class Program
{
    // Test-only, manually launched against an owned synthetic configuration.
    // Hosts real configuration state and the production mutex, no shell resources.
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[1] == "anonymous-client") return AnonymousClient();
        if (args.Length == 2) return ReloadHost(args[0], args[1]);
        if (args.Length != 1) return 2;
        if (!ApplicationIdentity.TryAcquireInstance(ApplicationIdentity.MutexName, out var mutex))
        { mutex.Dispose(); return 3; }
        using (mutex)
        using (var owner = new SettingsConfiguration(new Settings(), Array.Empty<string>(), _ => throw new InvalidOperationException()))
        {
            var candidate = DesktopConfigurationCompiler.Read(args[0], owner);
            if (!candidate.Success || !candidate.Apply(owner).Applied) return 4;
            Console.WriteLine("ready: configuration applied");
            Console.Out.Flush();
            return Console.ReadLine() == "stop" ? 0 : 5;
        }
    }

    private static int ReloadHost(string root, string mode)
    {
        if (mode is not ("reload" or "wrong-session" or "slow" or "fail-apply")) return 2;
        if (!ApplicationIdentity.TryAcquireInstance(ApplicationIdentity.MutexName, out var mutex)) { mutex.Dispose(); return 3; }
        using (mutex)
        {
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            app.Startup += async (_, _) =>
            {
                try
                {
                    var settings = new Settings { EnableMenuBar = false, EnableTaskbar = false, EnableSysTray = false, };
                    using var owner = new SettingsConfiguration(settings, Array.Empty<string>(), _ => throw new InvalidOperationException());
                    using var shell = new ShellManagerService(settings); // Lazy tasks/tray; never started.
                    using var manager = new WindowManager(null, NullLogger<WindowManager>.Instance, shell);
                    using var coordinator = new DesktopConfigurationService(settings, manager, root);
                    await coordinator.StartAsync(CancellationToken.None);
                    using var boot = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    var initial = await coordinator.ReloadRequestedAsync(boot.Token);
                    if (initial.Status != DesktopReloadStatus.Applied) throw new InvalidOperationException("Synthetic startup failed");
                    System.ComponentModel.PropertyChangedEventHandler fail = (_, e) =>
                    { if (mode == "fail-apply" && e.PropertyName == nameof(Settings.ShowTaskbarLabels) && settings.ShowTaskbarLabels) throw new InvalidOperationException("synthetic participant failure"); };
                    settings.PropertyChanged += fail;
                    var endpoint = new DesktopReloadEndpoint(coordinator);
                    DesktopReloadServer alternate = null;
                    if (mode == "reload" || mode == "fail-apply") await endpoint.StartAsync(CancellationToken.None);
                    else alternate = new DesktopReloadServer(mode == "slow" ? async token => { await Task.Delay(Timeout.Infinite, token); return new(DesktopReloadStatus.Failed); } : coordinator.ReloadRequestedAsync,
                        session: mode == "wrong-session" ? DesktopReloadClient.Session + 1 : null,
                        requestTimeout: mode == "slow" ? TimeSpan.FromMilliseconds(200) : null);
                    Console.WriteLine("ready: reload coordinator endpoint"); Console.Out.Flush();
                    try
                    {
                        while (true)
                        {
                            string command = await Task.Run(Console.ReadLine);
                            if (command == "stop" || command == null) break;
                            if (command == "state") Console.WriteLine("labels=" + settings.ShowTaskbarLabels.ToString().ToLowerInvariant());
                            else if (command == "clear-fault") { settings.PropertyChanged -= fail; Console.WriteLine("fault-cleared"); }
                            else throw new InvalidOperationException("Unknown fixture command");
                            Console.Out.Flush();
                        }
                    }
                    finally
                    {
                        await endpoint.StopAsync(CancellationToken.None);
                        if (alternate != null) await alternate.DisposeAsync();
                        await coordinator.StopAsync(CancellationToken.None);
                    }
                    app.Shutdown(0);
                }
                catch { app.Shutdown(4); }
            };
            return app.Run();
        }
    }
    private static int AnonymousClient()
    {
        string name = @"\\.\pipe\" + DesktopReloadClient.PipeName;
        IntPtr handle = new(-1);
        int error = 0;
        if (!ImpersonateAnonymousToken(GetCurrentThread())) return 4;
        try
        {
            // Only native pipe access and its error capture run impersonated.
            // Managed stream creation, assembly loading and reporting stay out.
            handle = OpenPipe(name, 0xc0000000, 0, IntPtr.Zero, 3, 0x00100000, IntPtr.Zero);
            error = Marshal.GetLastWin32Error();
        }
        finally
        {
            // A failed revert cannot safely continue managed reporting. Exit
            // only this synthetic child with a distinct failure code.
            if (!RevertToSelf()) ExitProcess(7);
        }
        if (handle != new IntPtr(-1)) return CloseHandle(handle) ? 5 : 8;
        if (error != 5) return 6; // Missing/busy pipes are not denial evidence.
        Console.WriteLine("anonymous-principal-denied");
        return 0;
    }
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ImpersonateAnonymousToken(IntPtr thread);
    [DllImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RevertToSelf();
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenPipe(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(IntPtr handle);
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    [DllImport("kernel32.dll")] private static extern void ExitProcess(uint code);
}
