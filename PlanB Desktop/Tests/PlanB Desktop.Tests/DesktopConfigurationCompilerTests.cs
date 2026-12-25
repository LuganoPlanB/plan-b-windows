// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Text;
using PlanBDesktop.Common;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using Tomlyn;
using Tomlyn.Parsing;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class DesktopConfigurationCompilerTests
    {
        private static TomlReadResult Parse(string text, string name = "desktop.toml") => DesktopTomlReader.Parse(name, Encoding.UTF8.GetBytes(text));
        private static DesktopConfigurationCandidate Compile(string text, SettingsConfiguration owner) =>
            DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult> { ["desktop.toml"] = Parse(text) }, owner);
        private static SettingsConfiguration Owner() => new(new Settings(), null, _ => throw new Exception("Unexpected save"));

        [Fact]
        public void MinimalCandidateKeepsLegacyUnknownModesAndDoesNotMutateOrNotify()
        {
            var settings = new Settings { TaskbarMode = 234, TaskbarGroupingStyle = 235, Theme = "Synthetic" };
            int saves = 0, events = 0, ownership = 0;
            using var owner = new SettingsConfiguration(settings, new[] { nameof(Settings.Theme) }, _ => saves++);
            settings.PropertyChanged += (_, _) => events++;
            owner.OwnershipChanged += (_, _) => ownership++;
            var candidate = Compile("schema=1", owner);
            Assert.True(candidate.Success);
            Assert.Equal(new DesktopOverrides(), candidate.Overrides);
            Assert.Equal(234, candidate.Snapshot.Bars.TaskbarMode.Raw);
            Assert.Equal(235, candidate.Snapshot.Tasks.Grouping.Raw);
            Assert.Equal("Synthetic", candidate.Snapshot.Appearance.Theme);
            Assert.Equal(0, saves + events + ownership);
            Assert.Equal(SettingsOrigin.SettingsJson, owner.GetProvenance(nameof(Settings.Theme)).Origin);
        }

        [Fact]
        public void FullCandidateUsesEveryTypedFieldAndPublishesOnlyWhenExplicitlyApplied()
        {
            using var owner = Owner();
            const string text = "schema=1\n[menubar]\nposition='bottom'\nautohide=true\n[taskbar]\nposition='top'\nautohide=true\nlabels=false\nicon_size=32\ngrouping='collapsed-application'\nthumbnails=false";
            var candidate = Compile(text, owner);
            Assert.True(candidate.Success);
            Assert.False(owner.Snapshot.Bars.MenuAutoHide);
            Assert.True(owner.Snapshot.Tasks.Labels);
            Assert.Equal(AppBarEdge.Bottom, candidate.Snapshot.Bars.MenuEdge);
            Assert.Equal(AppBarEdge.Top, candidate.Snapshot.Bars.TaskbarEdge);
            Assert.True(candidate.Snapshot.Bars.MenuAutoHide);
            Assert.Equal(TaskbarDisplayMode.AutoHide, candidate.Snapshot.Bars.TaskbarMode.Known);
            Assert.False(candidate.Snapshot.Tasks.Labels);
            Assert.Equal(IconSize.Large, candidate.Snapshot.Tasks.IconSize);
            Assert.Equal(TaskGroupingMode.CollapsedApplication, candidate.Snapshot.Tasks.Grouping.Known);
            Assert.False(candidate.Snapshot.Privacy.TaskPreviews);
            Assert.True(owner.Apply(candidate.Overrides).Applied);
            Assert.Equal(new SettingsProvenance(SettingsOrigin.TomlOverride, "taskbar.labels", 8, 1), owner.GetProvenance(nameof(Settings.ShowTaskbarLabels)));
            Assert.False(owner.Effective.EnableTaskbarThumbnails);
        }

        [Theory]
        [InlineData("taskbar.labels=false\nmenubar.position='bottom'")]
        [InlineData("menubar.position='bottom'\ntaskbar.labels=false")]
        [InlineData("taskbar={labels=false}\nmenubar={position='bottom'}")]
        [InlineData("[taskbar]\nlabels=false\n[menubar]\nposition='bottom'")]
        public void TableDottedInlineAndOrderingFormsHaveOneMeaning(string body)
        {
            using var owner = Owner();
            var candidate = Compile("schema=1\n" + body, owner);
            Assert.True(candidate.Success);
            Assert.False(candidate.Snapshot.Tasks.Labels);
            Assert.Equal(AppBarEdge.Bottom, candidate.Snapshot.Bars.MenuEdge);
        }

        [Theory]
        [InlineData(16, IconSize.Small)]
        [InlineData(24, IconSize.Medium)]
        [InlineData(32, IconSize.Large)]
        public void IconUnitsMatchActualRenderedManagedShellSize(int size, IconSize expected)
        {
            using var owner = Owner();
            var candidate = Compile("schema=1\ntaskbar.icon_size=" + size, owner);
            Assert.True(candidate.Success);
            Assert.Equal(expected, candidate.Snapshot.Tasks.IconSize);
            Assert.Equal(size, IconHelper.GetSize(candidate.Snapshot.Tasks.IconSize));
        }

        [Theory]
        [InlineData("category", TaskGroupingMode.Programs)]
        [InlineData("application", TaskGroupingMode.Application)]
        [InlineData("collapsed-application", TaskGroupingMode.CollapsedApplication)]
        public void GroupingMatchesExistingSavedModes(string text, TaskGroupingMode expected)
        {
            using var owner = Owner();
            Assert.Equal(expected, Compile("schema=1\ntaskbar.grouping='" + text + "'", owner).Snapshot.Tasks.Grouping.Known);
        }

        [Theory]
        [InlineData("menubar.position='left'", "menubar.position")]
        [InlineData("taskbar.position='Bottom'", "taskbar.position")]
        [InlineData("menubar.autohide=1", "menubar.autohide")]
        [InlineData("taskbar.autohide='true'", "taskbar.autohide")]
        [InlineData("taskbar.labels=[]", "taskbar.labels")]
        [InlineData("taskbar.thumbnails={}", "$")]
        [InlineData("taskbar.thumbnails='false'", "taskbar.thumbnails")]
        [InlineData("taskbar.icon_size=15", "taskbar.icon_size")]
        [InlineData("taskbar.icon_size=17", "taskbar.icon_size")]
        [InlineData("taskbar.icon_size=23", "taskbar.icon_size")]
        [InlineData("taskbar.icon_size=25", "taskbar.icon_size")]
        [InlineData("taskbar.icon_size=31", "taskbar.icon_size")]
        [InlineData("taskbar.icon_size=33", "taskbar.icon_size")]
        [InlineData("taskbar.icon_size=16.0", "taskbar.icon_size")]
        [InlineData("taskbar.icon_size='16'", "taskbar.icon_size")]
        [InlineData("taskbar.grouping='Programs'", "taskbar.grouping")]
        [InlineData("taskbar.grouping=0", "taskbar.grouping")]
        public void WrongTypesAndUnitsRejectTheEntireCandidate(string body, string key)
        {
            using var owner = Owner();
            var result = Compile("schema=1\n" + body, owner);
            Assert.False(result.Success);
            Assert.Null(result.Overrides);
            Assert.Null(result.Snapshot);
            Assert.Equal(key, result.Diagnostic.Key);
            Assert.Equal(2, result.Diagnostic.Line);
            Assert.True(owner.Snapshot.Tasks.Labels);
        }

        [Theory]
        [InlineData("[Taskbar]", "unknown-section")]
        [InlineData("[clock]\nunknown=true", "unknown-key")]
        [InlineData("[menus]", "inactive-section")]
        [InlineData("[themes]", "inactive-section")]
        [InlineData("[Budget-private-2026.xlsx]", "unknown-section")]
        [InlineData("taskbar.lables=false", "unknown-key")]
        [InlineData("'taskbar.labels'=false", "unknown-key")]
        [InlineData("taskbar=false", "wrong-type")]
        [InlineData("[[taskbar]]", "wrong-type")]
        [InlineData("menubar.lefft=[]", "unknown-key")]
        public void UnknownAndInactiveDataNeverBecomesAnIgnoredSetting(string body, string code)
        {
            using var owner = Owner();
            var result = Compile("schema=1\n" + body, owner);
            Assert.Equal(code, result.Diagnostic.Code);
            Assert.DoesNotContain("Budget-private", result.Diagnostic.ToString());
        }

        [Theory]
        [InlineData("schema=1\ntaskbar.labels=false\n[taskbar]\nlabels=true", "taskbar")]
        [InlineData("schema=1\ntaskbar={labels=false,labels=true}", "taskbar.labels")]
        public void DuplicatesAcrossTomlFormsCannotPartiallyApply(string text, string key)
        {
            using var owner = Owner();
            var candidate = Compile(text, owner);
            Assert.False(candidate.Success);
            Assert.True(owner.Effective.ShowTaskbarLabels);
            Assert.Equal(key, candidate.Diagnostic.Key);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ImpossibleExplicitEdgesFailRegardlessOfOrder(bool reverse)
        {
            using var owner = Owner();
            const string menu = "menubar.position='top'\nmenubar.autohide=true\n";
            const string task = "taskbar.position='top'\ntaskbar.autohide=true\n";
            var result = Compile("schema=1\n" + (reverse ? task + menu : menu + task), owner);
            Assert.Equal("settings-conflict", result.Diagnostic.Code);
            Assert.True(result.Diagnostic.Line > 1);
            Assert.False(owner.Effective.EnableMenuBarAutoHide);
        }

        [Fact]
        public void DeclaredEmptySectionsAndAllMissingFilesPreserveDefaults()
        {
            using var owner = Owner();
            Assert.True(Compile("schema=1\n[menubar]\n[taskbar]", owner).Success);
            Assert.True(DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult>(), owner).Success);
        }

        [Fact]
        public void DisposedOwnerAndUnapprovedInputCannotPublish()
        {
            var owner = Owner();
            owner.Dispose();
            Assert.Equal("settings-disposed", Compile("schema=1", owner).Diagnostic.Code);
            var files = new Dictionary<string, TomlReadResult> { ["../desktop.toml"] = Parse("schema=1") };
            Assert.Equal("file-not-approved", DesktopConfigurationCompiler.Compile(files, owner).Diagnostic.Code);
        }

        [Fact]
        public void DuplicateBindingIsRejectedEvenIfAnUpstreamSyntaxTreePermitsIt()
        {
            using var owner = Owner();
            var read = new TomlReadResult(SyntaxParser.Parse("schema=1\ntaskbar.labels=true\ntaskbar.labels=false",
                new TomlSerializerOptions { MaxDepth = DesktopTomlReader.MaximumDepth + 1 }, "desktop.toml", validate: false));
            var result = DesktopConfigurationCompiler.Compile(new Dictionary<string, TomlReadResult> { ["desktop.toml"] = read }, owner);
            Assert.Equal("duplicate-key", result.Diagnostic.Code);
            Assert.Equal("taskbar.labels", result.Diagnostic.Key);
            Assert.Equal(3, result.Diagnostic.Line);
            Assert.True(owner.Effective.ShowTaskbarLabels);
        }
    }
}
