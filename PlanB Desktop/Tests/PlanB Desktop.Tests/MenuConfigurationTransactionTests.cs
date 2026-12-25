// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class MenuConfigurationTransactionTests
    {
        private static TomlReadResult Parse(string name, string text) => DesktopTomlReader.Parse(name, Encoding.UTF8.GetBytes(text));
        private static Dictionary<string, TomlReadResult> Files(string id = "tools") => new()
        {
            ["desktop.toml"] = Parse("desktop.toml", "schema=1\ntaskbar.labels=false"),
            ["aliases.toml"] = Parse("aliases.toml", "schema=1\n[aliases.exe]\n'Code.exe'='Editor'"),
            ["menus.toml"] = Parse("menus.toml", $"schema=1\n[[menu]]\nid='{id}'\nitems=['command:shell.about']")
        };
        [Fact]
        public void CompleteCandidatePublishesOneCoherentSettingsAliasesAndMenuGeneration()
        {
            var oldAliases = ApplicationAliases.Current; var oldMenus = MenuConfigurationState.Current;
            int saves = 0, events = 0;
            using var owner = new SettingsConfiguration(new Settings(), null, _ => saves++);
            using var binding = MenuConfigurationState.Bind(_ => null);
            EventHandler observe = (_, _) =>
            {
                events++; Assert.False(owner.Effective.ShowTaskbarLabels);
                Assert.Equal("Editor", ApplicationAliases.Current.Executables["Code.exe"]);
                Assert.Equal("tools", MenuConfigurationState.Current.Roots[0].Id);
            };
            MenuConfigurationState.Changed += observe;
            try
            {
                var candidate = DesktopConfigurationCompiler.Compile(Files(), owner);
                Assert.True(candidate.Success); Assert.False(candidate.NeedsMenuBinding);
                Assert.True(owner.Effective.ShowTaskbarLabels);
                Assert.True(candidate.Apply(owner).Applied); Assert.Equal(1, events); Assert.Equal(0, saves);
            }
            finally { MenuConfigurationState.Changed -= observe; MenuConfigurationState.Stage(oldMenus); ApplicationAliases.Publish(oldAliases); }
        }
        [Fact]
        public void BadMenuBindingAndBadLastFileRejectBeforeAnyPreferenceOrAliasMutation()
        {
            var oldAliases = ApplicationAliases.Current; var oldMenus = MenuConfigurationState.Current;
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception());
            using var binding = MenuConfigurationState.Bind(_ => new("menus.toml", 2, 1, "$", "unbound-menu-reference"));
            var candidate = DesktopConfigurationCompiler.Compile(Files(), owner);
            Assert.False(candidate.Success); Assert.Equal("menus.toml", candidate.Diagnostic.File);
            Assert.False(candidate.Apply(owner).Applied);
            Assert.True(owner.Effective.ShowTaskbarLabels); Assert.Same(oldAliases, ApplicationAliases.Current); Assert.Same(oldMenus, MenuConfigurationState.Current);
            var files = Files(); files["rules.toml"] = Parse("rules.toml", "schema=1\nrules=[");
            Assert.False(DesktopConfigurationCompiler.Compile(files, owner).Success);
        }
        [Fact]
        public void FailingMenuParticipantCompensatesSettingsAliasesAndAttemptedViews()
        {
            var oldAliases = ApplicationAliases.Current; var oldMenus = MenuConfigurationState.Current;
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception());
            using var binding = MenuConfigurationState.Bind(_ => null);
            var observed = new List<MenuDocument>();
            EventHandler first = (_, _) => observed.Add(MenuConfigurationState.Current);
            EventHandler fail = (_, _) => { if (!ReferenceEquals(MenuConfigurationState.Current, oldMenus)) throw new InvalidOperationException("synthetic menu participant"); };
            MenuConfigurationState.Changed += first; MenuConfigurationState.Changed += fail;
            try
            {
                var candidate = DesktopConfigurationCompiler.Compile(Files(), owner);
                Assert.Equal(SettingsChangeStatus.Failed, candidate.Apply(owner).Status);
                Assert.True(owner.Effective.ShowTaskbarLabels);
                Assert.Same(oldAliases, ApplicationAliases.Current); Assert.Same(oldMenus, MenuConfigurationState.Current);
                Assert.Equal(2, observed.Count); Assert.Same(candidate.Menus, observed[0]); Assert.Same(oldMenus, observed[1]);
                Assert.False(owner.IsApplying);
            }
            finally { MenuConfigurationState.Changed -= first; MenuConfigurationState.Changed -= fail; MenuConfigurationState.Stage(oldMenus); ApplicationAliases.Publish(oldAliases); }
        }
        [Fact]
        public void BindingRegistrationRestoresPreviousLifetimeAndDefaultNeedsNoRegistry()
        {
            using var outer = MenuConfigurationState.Bind(_ => new("menus.toml", 1, 1, "$", "outer"));
            using var owner = new SettingsConfiguration(new Settings(), null, _ => { });
            var menu = MenuConfigurationCompiler.Compile(Parse("menus.toml", "schema=1\n[[menu]]\nid='x'\nitems=[]"), out _);
            using (MenuConfigurationState.Bind(_ => null)) Assert.Null(MenuConfigurationState.Validate(menu));
            Assert.Equal("outer", MenuConfigurationState.Validate(menu).Code);
            Assert.Null(MenuConfigurationState.Validate(MenuDocument.Default));
        }

        [Fact]
        public void OutOfOrderBindingDisposalCannotResurrectAnExpiredHost()
        {
            var menu = new MenuDocument([new MenuDefinition("x", new(), null, [])]);
            bool original = MenuConfigurationState.BindingReady;
            var first = MenuConfigurationState.Bind(_ => new("menus.toml", 1, 1, "$", "expired"));
            var second = MenuConfigurationState.Bind(_ => null);
            first.Dispose(); Assert.Null(MenuConfigurationState.Validate(menu));
            second.Dispose(); first.Dispose(); second.Dispose();
            Assert.Equal(original, MenuConfigurationState.BindingReady);
            Assert.Throws<ArgumentNullException>(() => MenuConfigurationState.Bind(null));
        }
    }
}
