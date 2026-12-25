// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using ManagedShell.Common;
using Microsoft.Extensions.Logging;
using System;

namespace PlanBDesktop.Infrastructure.Services
{
    public class WinSparkleApplicationUpdateService : DisposableObject, IApplicationUpdateService
    {
        public const string AppcastUrl = "https://plan-b.foundation/windows/updates/appcast.xml";

        private readonly IWinSparkleClient client;

        public WinSparkleApplicationUpdateService(ILogger<WinSparkleApplicationUpdateService> logger, IPlanBApplication app)
            : this(logger, app, null) { }

        public WinSparkleApplicationUpdateService(ILogger<WinSparkleApplicationUpdateService> logger, IPlanBApplication app, string publicKey)
            : this(logger, app, publicKey, new WinSparkleClient()) { }

        internal WinSparkleApplicationUpdateService(ILogger<WinSparkleApplicationUpdateService> logger, IPlanBApplication app,
            string publicKey, IWinSparkleClient client)
        {
            this.client = client;
            if (string.IsNullOrEmpty(publicKey) || app == null ||
                !Version.TryParse(app.AppVersion, out var version) || version.Build < 0)
                return;
            if (!client.IsPresent)
            {
                logger?.LogWarning("WinSparkle's x64 DLL is unavailable.");
                return;
            }

            try
            {
                IsAvailable = client.Initialize(AppcastUrl, version.ToString(3), publicKey,
                    () => !app.IsShuttingDown, () => app.Dispatch(app.ExitPlanB));
                if (!IsAvailable)
                    logger?.LogWarning("WinSparkle rejected the release update public key.");
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                logger?.LogWarning(ex, "WinSparkle could not be initialized.");
            }
        }

        public bool IsAvailable { get; private set; }

        public bool AutomaticUpdatesEnabled
        {
            get => IsAvailable && client.AutomaticUpdatesEnabled;
            set
            {
                if (IsAvailable)
                    client.AutomaticUpdatesEnabled = value;
            }
        }

        public void CheckForUpdates()
        {
            if (IsAvailable)
                client.CheckForUpdates();
        }

        protected override void DisposeOfManagedResources()
        {
            if (IsAvailable)
            {
                IsAvailable = false;
                client.Cleanup();
            }
            base.DisposeOfManagedResources();
        }
    }
}
