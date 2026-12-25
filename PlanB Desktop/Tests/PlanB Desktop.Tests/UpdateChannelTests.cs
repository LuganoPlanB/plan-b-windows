// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Commands;
using PlanBDesktop.Infrastructure.DependencyInjection;
using PlanBDesktop.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;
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
        public void MissingUpdaterRejectsManualExecution()
        {
            var command = new CheckForUpdatesCommand(null);
            Assert.False(command.Info.IsAvailable);
            Assert.False(command.Execute());
        }
    }
}
