// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Commands;
using PlanBDesktop.Infrastructure.DependencyInjection;
using PlanBDesktop.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class UpdateChannelTests
    {
        [Fact]
        public void UnavailableCommandRejectsDirectExecution()
        {
            var updater = new CountingUpdater();
            var command = new CheckForUpdatesCommand(updater);
            Assert.False(command.Info.IsAvailable);
            Assert.False(command.Execute());
            Assert.Equal(0, updater.Requests);
        }

        [Fact]
        public void StartupRegistrationCannotEnableUpdates()
        {
            var services = new ServiceCollection();
            services.AddInfrastructureServices(null);
            Assert.Equal(typeof(DisabledApplicationUpdateService), services.Single(s => s.ServiceType == typeof(IApplicationUpdateService)).ImplementationType);
            using var provider = services.BuildServiceProvider();
            var updater = provider.GetRequiredService<IApplicationUpdateService>();
            Assert.False(updater.IsAvailable);
            updater.AutomaticUpdatesEnabled = true;
            Assert.False(updater.AutomaticUpdatesEnabled);
            updater.CheckForUpdates();
            Assert.False(updater.IsAvailable);
        }

        private sealed class CountingUpdater : IApplicationUpdateService
        {
            public CountingUpdater(bool available = false) { IsAvailable = available; }
            public int Requests { get; private set; }
            public bool IsAvailable { get; }
            public bool AutomaticUpdatesEnabled { get => false; set => Requests++; }
            public void CheckForUpdates() => Requests++;
        }

        [Fact]
        public void AvailableExtensionUpdaterRetainsManualCommandContract()
        {
            var updater = new CountingUpdater(true);
            var command = new CheckForUpdatesCommand(updater);
            Assert.True(command.Info.IsAvailable);
            Assert.Equal("CheckForUpdates", command.Info.Identifier);
            Assert.False(string.IsNullOrEmpty(command.Info.Description));
            Assert.Null(command.Info.Parameters);
            Assert.True(command.Execute());
            Assert.Equal(1, updater.Requests);
        }

        [Fact]
        public void LegacyUpdaterTypeCannotContactUpstream()
        {
            using var updater = new WinSparkleApplicationUpdateService(null, null);
            Assert.False(updater.IsAvailable);
            updater.AutomaticUpdatesEnabled = true;
            Assert.False(updater.AutomaticUpdatesEnabled);
            updater.CheckForUpdates();
        }

        [Fact]
        public void ReleaseUpdaterUsesStableFeedAndDispatchesShutdown()
        {
            var app = DispatchProxy.Create<IPlanBApplication, UpdateApp>();
            var fixture = (UpdateApp)(object)app;
            var client = new UpdateClient();
            using var updater = new WinSparkleApplicationUpdateService(null, app, "public key", client);

            Assert.True(updater.IsAvailable);
            Assert.Equal(("https://plan-b.foundation/windows/updates/appcast.xml", "0.1.2", "public key"), client.Configuration);
            Assert.False(updater.AutomaticUpdatesEnabled);
            updater.AutomaticUpdatesEnabled = true;
            Assert.True(updater.AutomaticUpdatesEnabled);
            updater.CheckForUpdates();
            Assert.Equal(1, client.Requests);
            Assert.True(client.CanShutdown());
            client.RequestShutdown();
            Assert.False(fixture.ShuttingDown);
            fixture.PendingExit();
            Assert.False(client.CanShutdown());

            updater.Dispose();
            updater.Dispose();
            updater.CheckForUpdates();
            Assert.Equal(1, client.Requests);
            Assert.Equal(1, client.Cleanups);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void UnusableNativeUpdaterStaysDisabled(bool present, bool incompatible)
        {
            var client = new UpdateClient { IsPresent = present, AcceptKey = false, Incompatible = incompatible };
            using var updater = new WinSparkleApplicationUpdateService(NullLogger<WinSparkleApplicationUpdateService>.Instance,
                DispatchProxy.Create<IPlanBApplication, UpdateApp>(), "public key", client);
            updater.AutomaticUpdatesEnabled = true;
            updater.CheckForUpdates();
            Assert.False(updater.IsAvailable);
            Assert.False(updater.AutomaticUpdatesEnabled);
            Assert.Equal(0, client.Requests);
            Assert.Equal(0, client.Cleanups);
            Assert.Equal(present, client.Configuration != default);
        }

        public class UpdateApp : DispatchProxy
        {
            public bool ShuttingDown { get; private set; }
            public Action PendingExit { get; private set; }

            protected override object Invoke(MethodInfo method, object[] args)
            {
                switch (method.Name)
                {
                    case "get_AppVersion": return "0.1.2.0";
                    case "get_IsShuttingDown": return ShuttingDown;
                    case nameof(IPlanBApplication.Dispatch): PendingExit = (Action)args[0]; return null;
                    case nameof(IPlanBApplication.ExitPlanB): ShuttingDown = true; return null;
                    default: throw new InvalidOperationException(method.Name);
                }
            }
        }

        private sealed class UpdateClient : IWinSparkleClient
        {
            public bool IsPresent { get; set; } = true;
            public bool AcceptKey { get; set; } = true;
            public bool Incompatible { get; set; }
            public (string Url, string Version, string PublicKey) Configuration { get; private set; }
            public Func<bool> CanShutdown { get; private set; }
            public Action RequestShutdown { get; private set; }
            public bool AutomaticUpdatesEnabled { get; set; }
            public int Requests { get; private set; }
            public int Cleanups { get; private set; }

            public bool Initialize(string url, string version, string publicKey, Func<bool> canShutdown, Action requestShutdown)
            {
                Configuration = (url, version, publicKey);
                if (Incompatible) throw new EntryPointNotFoundException();
                CanShutdown = canShutdown;
                RequestShutdown = requestShutdown;
                return AcceptKey;
            }

            public void CheckForUpdates() => Requests++;
            public void Cleanup() => Cleanups++;
        }

        [Fact]
        public void MissingUpdaterRejectsManualExecution()
        {
            var command = new CheckForUpdatesCommand(null);
            Assert.False(command.Info.IsAvailable);
            Assert.False(command.Execute());
        }
    }
}
