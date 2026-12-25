// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using System;
using System.IO;
using Xunit;

namespace PlanBDesktop.Tests
{
    [CollectionDefinition("Configuration startup", DisableParallelization = true)]
    public sealed class ConfigurationStartupCollection { }

    [Collection("Configuration startup")]
    public sealed class MenuStartupConfigurationTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "PlanB-Menu-Startup-" + Guid.NewGuid().ToString("N"));
        public MenuStartupConfigurationTests() => Directory.CreateDirectory(root);
        public void Dispose() => Directory.Delete(root, true);
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void StartupHoldsWholeCandidateUntilLateBindingAndKeepsDefaultsOnRejection(bool accept)
        {
            var aliases = ApplicationAliases.Current; var menus = MenuConfigurationState.Current;
            File.WriteAllText(Path.Combine(root, "desktop.toml"), "schema=1\ntaskbar.labels=false");
            File.WriteAllText(Path.Combine(root, "aliases.toml"), "schema=1\n[aliases.exe]\n'Code.exe'='Editor'");
            File.WriteAllText(Path.Combine(root, "menus.toml"), "schema=1\n[[menu]]\nid='tools'\nitems=['command:shell.about']");
            var startup = new SettingsStartup(() => new(new Settings(), null, _ => throw new Exception("Unexpected save")), root);
            try
            {
                var settings = startup.Value; using var owner = settings.Configuration;
                Assert.True(settings.ShowTaskbarLabels); Assert.NotNull(owner.PendingStartupCandidate);
                Assert.Same(aliases, ApplicationAliases.Current); Assert.Same(menus, MenuConfigurationState.Current);
                using var binding = MenuConfigurationState.Bind(_ => accept ? null : new("menus.toml", 4, 1, "$", "unbound-menu-reference"));
                var error = owner.CompleteStartupCandidate();
                Assert.Null(owner.PendingStartupCandidate); Assert.False(owner.CompletingStartup);
                Assert.Equal(!accept, settings.ShowTaskbarLabels);
                if (accept)
                {
                    Assert.Null(error); Assert.Null(startup.Diagnostic);
                    Assert.Equal("Editor", ApplicationAliases.Current.Executables["Code.exe"]);
                    Assert.Equal("tools", MenuConfigurationState.Current.Roots[0].Id);
                }
                else
                {
                    Assert.Same(error, startup.Diagnostic); Assert.Equal("menus.toml", error.File);
                    Assert.Same(aliases, ApplicationAliases.Current); Assert.Same(menus, MenuConfigurationState.Current);
                }
                Assert.Equal(3, Directory.GetFiles(root).Length);
            }
            finally { MenuConfigurationState.Stage(menus); ApplicationAliases.Publish(aliases); }
        }
    }
}
