// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Commands;
using PlanBDesktop.Common;
using PlanBDesktop.MenuBar;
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
    public class FolderCommandTests
    {
        [Theory]
        [InlineData(@"C:\Folder with spaces")]
        [InlineData(@"\\server\share\Folder with spaces")]
        [InlineData(@"%USERPROFILE%\Documents")]
        [InlineData(@"C:\Missing folder")]
        [InlineData("::{645FF040-5081-101B-9F08-00AA002F954E}")]
        public void OpenLocationDispatchesOnceAndPreservesTheTarget(string path)
        {
            var service = DispatchProxy.Create<ICommandService, RecordingCommands>();
            var calls = (RecordingCommands)(object)service;
            var command = new OpenLocationCommand(service);
            Assert.True(command.Execute(("Path", path), ("NoOverlay", true)));
            Assert.Equal("OpenLocationInWindow", calls.Identifier);
            Assert.Equal(("Path", (object)path), Assert.Single(calls.Parameters));
            Assert.Equal(1, calls.Count);
            calls.Result = false;
            Assert.False(command.Execute(("Path", path)));
            Assert.Equal(2, calls.Count);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" ")]
        public void EmptyTargetsDoNotStartAFileManager(string path)
        {
            var service = DispatchProxy.Create<ICommandService, RecordingCommands>();
            Assert.False(new OpenLocationCommand(service).Execute(("Path", path)));
            Assert.Equal(0, ((RecordingCommands)(object)service).Count);
            Assert.False(new OpenLocationInWindowCommand(new Settings()).Execute(("Path", path)));
        }

        [Fact]
        public void MissingAndNonStringTargetsDoNotDispatch()
        {
            var service = DispatchProxy.Create<ICommandService, RecordingCommands>();
            var command = new OpenLocationCommand(service);
            Assert.False(command.Execute());
            Assert.False(command.Execute(("Path", 42)));
            Assert.Equal(0, ((RecordingCommands)(object)service).Count);
        }

        [Fact]
        public void ControlPanelUsesTheWindowCommandOnce()
        {
            var service = DispatchProxy.Create<ICommandService, RecordingCommands>();
            Assert.True(new OpenControlPanelCommand(service).Execute());
            var calls = (RecordingCommands)(object)service;
            Assert.Equal("OpenLocationInWindow", calls.Identifier);
            Assert.Equal(1, calls.Count);
            Assert.Single(calls.Parameters);
        }

        [Fact]
        public void FolderMetadataHasNoOverlayParameterAndDefaultsToExplorer()
        {
            var info = new OpenLocationCommandInfo();
            Assert.Equal("Path", Assert.Single(info.Parameters).Name);
            Assert.Equal(PlanBDesktop.Common.Localization.DisplayString.sStacks_OpenInNewWindow, info.LabelForShellItem(null));
            Assert.False(info.IsAvailableForShellItem(null));
            Assert.Equal(@"%WINDIR%\explorer.exe", new Settings().FileManager);
        }

        [Theory]
        [InlineData(@"C:\Folder with spaces", "\"C:\\Folder with spaces\"")]
        [InlineData(@"C:\", "\"C:\\\\\"")]
        [InlineData(@"\\server\share\", "\"\\\\server\\share\\\\\"")]
        [InlineData("quote\"in-target", "\"quote\\\"in-target\"")]
        public void LocationArgumentsPreserveSpacesQuotesAndTrailingSeparators(string path, string expected)
        {
            Assert.Equal(expected, OpenLocationInWindowCommand.QuoteLocation(path));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task StackOpenUsesAWindowWithEitherLegacyPreferenceAndRevocationStopsIt(bool overlay) => MenuSourcesTests.OnSta(() =>
        {
            var service = DispatchProxy.Create<ICommandService, RecordingCommands>();
            var calls = (RecordingCommands)(object)service;
            var context = new NavigationContext(DispatchProxy.Create<IAppGrabber, NavigationWidgetTests.NoCalls>(),
                service, System.Text.Json.JsonSerializer.Deserialize<Settings>("{\"EnableDynamicDesktop\":true,\"FoldersOpenDesktopOverlay\":" + overlay.ToString().ToLowerInvariant() + "}"), null,
                () => 800, () => { }, (_, _) => { });
            var container = new StacksContainer { Context = context };
            var open = typeof(StacksContainer).GetMethod("Open_Click", BindingFlags.NonPublic | BindingFlags.Instance);
            var item = new MenuItem { CommandParameter = @"C:\Folder with spaces" };
            open.Invoke(container, new object[] { item, new RoutedEventArgs() });
            Assert.Equal("OpenLocationInWindow", calls.Identifier);
            Assert.Equal(@"C:\Folder with spaces", Assert.Single(calls.Parameters).value);
            Assert.Equal(1, calls.Count);
            context.Revoke();
            open.Invoke(container, new object[] { item, new RoutedEventArgs() });
            Assert.Equal(1, calls.Count);
            return Task.CompletedTask;
        });

        public class RecordingCommands : DispatchProxy
        {
            public int Count;
            public bool Result = true;
            public string Identifier;
            public (string name, object value)[] Parameters;
            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (method.Name == "get_Commands") return Array.Empty<IPlanBCommandInfo>();
                if (method.Name != "InvokeCommand") throw new InvalidOperationException("Unexpected command service operation");
                Count++;
                Identifier = (string)args[0];
                Parameters = ((ValueTuple<string, object>[])args[1]).ToArray();
                return Result;
            }
        }
    }
}
