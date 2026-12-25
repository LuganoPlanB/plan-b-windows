// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.MenuBarExtensions;
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class MenuBarWidgetTests
    {
        [Fact]
        public Task ToggleOnlyClockPreservesOtherViewsAndRegistrationOrder() => MenuSourcesTests.OnSta(() =>
        {
            var app = new Facade(); var tray = new Extra("tray"); var clock = new Extra("clock"); var legacy = new Extra(null);
            app.MenuBarExtensions.AddRange(new[] { tray, clock, legacy });
            using var widgets = new MenuBarWidgetService(app); var panel = new Grid(); var bar = new Bar();
            Assert.Empty(widgets.Refresh(bar, panel, "monitor")); var original = panel.Children.Cast<UserControl>().ToArray();
            clock.Enabled = false; Assert.Empty(widgets.Refresh(bar, panel, "monitor"));
            Assert.Equal(2, panel.Children.Count); Assert.Same(original[0], panel.Children[0]); Assert.Same(original[2], panel.Children[1]);
            Assert.Equal(1, clock.Stops); Assert.Equal(1, tray.Starts); Assert.Equal(1, legacy.Starts);
            clock.Enabled = true; widgets.Refresh(bar, panel, "monitor");
            Assert.Equal(2, clock.Starts); Assert.Equal(1, tray.Starts);
            app.MenuBarExtensions.Reverse(); widgets.Refresh(bar, panel, "monitor");
            Assert.Equal(0, Grid.GetColumn(original[2])); Assert.Equal(2, Grid.GetColumn(original[0]));
            Assert.Equal(1, tray.Starts); Assert.Equal(1, legacy.Starts);
            var late = new Extra(null); app.MenuBarExtensions.Add(late); widgets.Refresh(bar, panel, "monitor");
            Assert.Equal(1, late.Starts); app.MenuBarExtensions.Remove(late); widgets.Refresh(bar, panel, "monitor"); Assert.Equal(1, late.Stops);
            widgets.Remove(bar); widgets.Remove(bar); Assert.Empty(panel.Children); Assert.Equal(1, tray.Stops); Assert.Equal(1, legacy.Stops);
            return Task.CompletedTask;
        });

        [Fact]
        public Task MonitorRemovalFactoryFaultAndCatalogResetReturnToBaseline() => MenuSourcesTests.OnSta(() =>
        {
            var app = new Facade(); var good = new Extra("clock"); var bad = new Extra("bad") { Fail = true };
            app.MenuBarExtensions.AddRange(new[] { good, bad });
            using var widgets = new MenuBarWidgetService(app); var first = new Bar(); var second = new Bar(); var left = new Grid(); var right = new Grid();
            Assert.Single(widgets.Refresh(first, left, "primary")); Assert.Single(widgets.Refresh(second, right, "secondary"));
            Assert.NotSame(left.Children[0], right.Children[0]); Assert.Equal(2, good.Starts);
            widgets.Remove(second); Assert.Empty(right.Children); Assert.Single(left.Children); Assert.Equal(1, good.Stops);
            bad.Fail = false; Assert.Empty(widgets.Refresh(first, left, "primary")); Assert.Equal(2, left.Children.Count);
            widgets.Reset(); widgets.Reset(); Assert.Empty(left.Children); Assert.Equal(2, good.Stops);
            Assert.Empty(widgets.Refresh(first, left, "primary")); Assert.Equal(3, good.Starts);
            widgets.Dispose(); widgets.Dispose(); Assert.Empty(left.Children);
            Assert.Throws<ObjectDisposedException>(() => widgets.Refresh(first, left, "primary"));
            return Task.CompletedTask;
        });

        [Fact]
        public Task ReparentAndCollidingDescriptorsAreRejectedWithoutStartingOtherControls() => MenuSourcesTests.OnSta(() =>
        {
            var app = new Facade(); var one = new Extra("clock"); var two = new Extra("clock"); app.MenuBarExtensions.AddRange(new[] { one, two });
            using var widgets = new MenuBarWidgetService(app); var bar = new Bar(); var panel = new Grid();
            Assert.Throws<ArgumentException>(() => widgets.Refresh(bar, panel, "primary")); Assert.Equal(0, one.Starts); Assert.Equal(0, two.Starts);
            app.MenuBarExtensions.Remove(two); one.Shared = new UserControl(); var external = new Grid(); external.Children.Add(one.Shared);
            Assert.Single(widgets.Refresh(bar, panel, "primary")); Assert.Single(external.Children); Assert.Empty(panel.Children); Assert.Equal(1, one.Stops);
            external.Children.Clear(); widgets.Refresh(bar, panel, "primary"); Assert.Single(panel.Children);
            return Task.CompletedTask;
        });

        [Fact]
        public Task SameIdExtensionReplacementRetiresAllOldViewsBeforeCreatingNewOnes() => MenuSourcesTests.OnSta(() =>
        {
            var app = new Facade(); var old = new Extra("clock"); app.MenuBarExtensions.Add(old);
            using var widgets = new MenuBarWidgetService(app); var first = new Bar(); var second = new Bar(); var left = new Grid(); var right = new Grid();
            widgets.Refresh(first, left, "primary"); widgets.Refresh(second, right, "secondary");
            var replacement = new Extra("clock"); app.MenuBarExtensions.Remove(old); app.MenuBarExtensions.Add(replacement);
            Assert.Empty(widgets.Refresh(first, left, "primary"));
            Assert.Equal(2, old.Stops); Assert.Single(left.Children); Assert.Empty(right.Children); Assert.Equal(1, replacement.Starts);
            Assert.Empty(widgets.Refresh(second, right, "secondary")); Assert.Equal(2, replacement.Starts);
            return Task.CompletedTask;
        });

        [Fact]
        public Task BuiltinsKeepIdsEnablementAndRepeatedShellStartStop() => MenuSourcesTests.OnSta(() =>
        {
            var settings = new Settings { EnableSysTray = false, EnableMenuExtraSearch = false };
            var app = new Facade(); using var shell = new ShellManagerService(settings); using var widgets = new MenuBarWidgetService(app);
            var extension = new MenuBarExtensionsShellExtension(app, shell, null, settings, widgets: widgets);
            extension.Start(); extension.Start();
            Assert.Equal(new[] { "tray", "volume", "action-center", "clock", "search" }, extension.MenuExtras.Cast<UserControlMenuBarExtension>().Select(e => e.WidgetDescriptor.Id));
            Assert.Equal(5, app.MenuBarExtensions.Count); Assert.Equal(IntPtr.Zero, shell.ShellManager.NotificationArea.Handle);
            Assert.False(extension.MenuExtras.Cast<UserControlMenuBarExtension>().First(e => e.WidgetDescriptor.Id == "tray").IsEnabled(new Bar()));
            extension.Stop(); extension.Stop(); Assert.Empty(app.MenuBarExtensions); Assert.Empty(extension.MenuExtras);
            extension.Start(); Assert.Equal(5, app.MenuBarExtensions.Count); extension.Stop();
            return Task.CompletedTask;
        });

        private sealed class Extra(string id) : UserControlMenuBarExtension
        {
            internal bool Enabled = true, Fail; internal int Starts, Stops; internal UserControl Shared;
            public override WidgetDescriptor WidgetDescriptor => id == null ? null : Describe(id);
            public override bool IsEnabled(IMenuBar host) => Enabled;
            public override UserControl StartControl(IMenuBar host) { Starts++; if (Fail) throw new InvalidOperationException("synthetic"); return Shared ?? new UserControl(); }
            public override void StopControl(IMenuBar host, UserControl control) => Stops++;
        }
        private sealed class Bar : IMenuBar
        {
            public IntPtr GetHandle() => IntPtr.Zero;
            public bool GetIsPrimaryDisplay() => true;
            public MenuBarDimensions GetDimensions() => new();
            public void PeekDuringAutoHide(int msToPeek = 1000) { }
        }
        private sealed class Facade : IPlanBApplication
        {
            public List<IMenuItem> PlanBMenu { get; } = new(); public List<IMenuItem> Places { get; } = new();
            public List<IShellExtension> Extensions { get; } = new(); public List<IMenuBarExtension> MenuBarExtensions { get; } = new();
            public string AppVersion => "Synthetic"; public bool IsShuttingDown => false;
            public void Dispatch(Action action) => action(); public void ExitPlanB() { } public void RestartPlanB() { } public int Run() => 0;
        }
    }
}
