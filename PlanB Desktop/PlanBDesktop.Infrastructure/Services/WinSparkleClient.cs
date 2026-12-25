// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Runtime.InteropServices;
using PlanBDesktop.Interop;

namespace PlanBDesktop.Infrastructure.Services
{
    internal interface IWinSparkleClient
    {
        bool IsPresent { get; }
        bool Initialize(string url, string version, string publicKey, Func<bool> canShutdown, Action requestShutdown);
        bool AutomaticUpdatesEnabled { get; set; }
        void CheckForUpdates();
        void Cleanup();
    }

    internal sealed class WinSparkleClient : IWinSparkleClient
    {
        private WinSparkle.win_sparkle_can_shutdown_callback_t canShutdownCallback;
        private WinSparkle.win_sparkle_shutdown_request_callback_t shutdownCallback;

        public bool IsPresent => RuntimeInformation.ProcessArchitecture == Architecture.X64 &&
            File.Exists(Path.Combine(AppContext.BaseDirectory, "WinSparkle.dll"));

        public bool Initialize(string url, string version, string publicKey, Func<bool> canShutdown, Action requestShutdown)
        {
            if (WinSparkle.win_sparkle_set_eddsa_public_key(publicKey) != 1)
                return false;

            canShutdownCallback = () => canShutdown() ? 1 : 0;
            shutdownCallback = () => requestShutdown();
            WinSparkle.win_sparkle_set_app_details("Plan-B foundation", "Plan B Windows", version);
            WinSparkle.win_sparkle_set_appcast_url(url);
            WinSparkle.win_sparkle_set_can_shutdown_callback(canShutdownCallback);
            WinSparkle.win_sparkle_set_shutdown_request_callback(shutdownCallback);
            WinSparkle.win_sparkle_init();
            return true;
        }

        public bool AutomaticUpdatesEnabled
        {
            get => WinSparkle.win_sparkle_get_automatic_check_for_updates() != 0;
            set => WinSparkle.win_sparkle_set_automatic_check_for_updates(value ? 1 : 0);
        }

        public void CheckForUpdates() => WinSparkle.win_sparkle_check_update_with_ui();

        public void Cleanup()
        {
            WinSparkle.win_sparkle_cleanup();
            GC.KeepAlive(canShutdownCallback);
            GC.KeepAlive(shutdownCallback);
        }
    }
}
