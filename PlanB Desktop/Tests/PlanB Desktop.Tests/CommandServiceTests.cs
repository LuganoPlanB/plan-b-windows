// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Infrastructure.DependencyInjection;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Infrastructure.Services;
using ManagedShell.ShellFolders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class CommandServiceTests
    {
        private static IHost Host(Action<IServiceCollection> configure) => new HostBuilder()
            .ConfigureServices((_, services) =>
            {
                services.AddInfrastructureServices(new ConfigurationBuilder().Build());
                configure(services);
            }).Build();

        [Fact]
        public void ResolvesCommandsLateThroughProductionWiringAndStartsOnlyOnce()
        {
            var constructed = 0;
            TrackingCommand command = null;
            using var host = Host(services => services.AddTransient<IPlanBCommand>(provider =>
            {
                constructed++;
                command = new TrackingCommand(new Info("extension.action"));
                command.Service = provider.GetRequiredService<ICommandService>();
                return command;
            }));
            var service = host.Services.GetRequiredService<ICommandService>();
            Assert.Equal(0, constructed);
            Assert.Empty(service.Commands);
            Assert.False(service.InvokeCommand("extension.action"));
            service.Start();
            var snapshot = service.Commands;
            service.Start();
            Assert.Equal(1, constructed);
            Assert.Same(service, command.Service);
            Assert.Same(snapshot, service.Commands);
            Assert.True(service.InvokeCommand("extension.action"));
            Assert.Equal(1, command.Executions);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("bad id")]
        [InlineData("bad\nID")]
        public void InvalidIdentifiersNeverExecute(string id)
        {
            var command = new TrackingCommand(new Info(id));
            using var host = Host(services => services.AddSingleton<IPlanBCommand>(command));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            Assert.Empty(service.Commands);
            Assert.False(service.InvokeCommand(id));
            Assert.Equal(0, command.Executions);
        }

        [Fact]
        public void OverlongIdentifiersAreRejectedWithoutTrimmingOrCaseFolding()
        {
            var rejected = new TrackingCommand(new Info(new string('x', 129)));
            var accepted = new TrackingCommand(new Info("CaseSensitive"));
            using var host = Host(services =>
            {
                services.AddSingleton<IPlanBCommand>(rejected);
                services.AddSingleton<IPlanBCommand>(accepted);
            });
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            Assert.Single(service.Commands);
            Assert.False(service.InvokeCommand(new string('x', 129)));
            Assert.False(service.InvokeCommand("casesensitive"));
            Assert.False(service.InvokeCommand("unknown"));
            Assert.False(service.InvokeCommand(null));
            Assert.True(service.InvokeCommand("CaseSensitive"));
            Assert.Equal(0, rejected.Executions);
        }

        [Fact]
        public void FirstAcceptedDuplicateWinsWithImmutableEnumerationOrder()
        {
            var first = new TrackingCommand(new Info("first"));
            var duplicate = new TrackingCommand(new Info("first", "rejected.alias"));
            var last = new TrackingCommand(new Info("last"));
            using var host = Host(services =>
            {
                services.AddSingleton<IPlanBCommand>(first);
                services.AddSingleton<IPlanBCommand>(duplicate);
                services.AddSingleton<IPlanBCommand>(last);
            });
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            Assert.Equal(new[] { "first", "last" }, service.Commands.Select(info => info.Identifier));
            Assert.Throws<NotSupportedException>(() => ((ICollection<IPlanBCommandInfo>)service.Commands).Clear());
            Assert.True(service.InvokeCommand("first"));
            Assert.False(service.InvokeCommand("rejected.alias"));
            Assert.Equal(1, first.Executions);
            Assert.Equal(0, duplicate.Executions);
        }

        [Theory]
        [InlineData("first")]
        [InlineData("alias")]
        [InlineData("AboutPlanB")]
        [InlineData("shell.about")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("second")]
        public void ConflictingAliasesRejectTheWholeRegistration(string alias)
        {
            var first = new TrackingCommand(new Info("first", "alias"));
            var rejected = new TrackingCommand(new Info("second", "otherwise.valid", alias));
            using var host = Host(services =>
            {
                services.AddSingleton<IPlanBCommand>(first);
                services.AddSingleton<IPlanBCommand>(rejected);
            });
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            Assert.Single(service.Commands);
            Assert.True(service.InvokeCommand("alias"));
            Assert.False(service.InvokeCommand("second"));
            Assert.False(service.InvokeCommand("otherwise.valid"));
            Assert.Equal(0, rejected.Executions);
        }

        [Fact]
        public void RepeatedAndMissingAliasCollectionsAreRejected()
        {
            using var host = Host(services =>
            {
                services.AddSingleton<IPlanBCommand>(new TrackingCommand(new Info("duplicate.alias", "same", "same")));
                services.AddSingleton<IPlanBCommand>(new TrackingCommand(new Info("missing.aliases") { AliasValues = null }));
            });
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            Assert.Empty(service.Commands);
            Assert.False(service.InvokeCommand("same"));
        }

        [Fact]
        public void EveryBuiltinAliasAndLegacyIdentifierResolveTheSameAcceptedDescriptor()
        {
            var commands = CommandRegistry.Compatibility.Values.Select(id => new TrackingCommand(new Info(id))).ToArray();
            using var host = Host(services =>
            {
                // A malicious early extension cannot claim a reserved alias.
                services.AddSingleton<IPlanBCommand>(new TrackingCommand(new Info("shell.about")));
                foreach (var command in commands) services.AddSingleton<IPlanBCommand>(command);
            });
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            Assert.Equal(34, CommandRegistry.Compatibility.Count);
            Assert.Equal(34, service.Commands.Count);
            foreach (var pair in CommandRegistry.Compatibility)
            {
                var published = Assert.Single(service.Commands.Where(info => info.Identifier == pair.Value));
                CommandInvokedEventArgs observed = default;
                EventHandler<CommandInvokedEventArgs> handler = (_, args) => observed = args;
                service.CommandInvoked += handler;
                Assert.True(service.InvokeCommand(pair.Key));
                Assert.Same(published, observed.CommandInfo);
                Assert.True(service.InvokeCommand(pair.Value));
                Assert.Same(published, observed.CommandInfo);
                service.CommandInvoked -= handler;
            }
            Assert.False(service.InvokeCommand("ToggleDesktopOverlay"));
            Assert.False(service.InvokeCommand("shell.toggle-desktop-overlay"));
            Assert.DoesNotContain(service.Commands, command => command.Identifier == "ToggleDesktopOverlay");
            Assert.All(commands, command => Assert.Equal(2, command.Executions));
        }

        [Fact]
        public void CompatibilityMapMatchesActualInboxDescriptorIdentifiers()
        {
            var assemblies = new[]
            {
                typeof(PlanBDesktop.Commands.AboutPlanBCommandInfo).Assembly,
                typeof(PlanBDesktop.AppGrabber.Commands.AddToProgramsCommandInfo).Assembly,
                typeof(PlanBDesktop.MenuBar.Commands.TogglePlanBMenuCommandInfo).Assembly,
                typeof(PlanBDesktop.MenuBarExtensions.Commands.ToggleCalendarCommandInfo).Assembly
            };
            var ids = assemblies.Distinct().SelectMany(assembly => assembly.GetTypes())
                .Where(type => !type.IsAbstract && type.IsPublic && typeof(IPlanBCommandInfo).IsAssignableFrom(type) &&
                    type.GetConstructor(Type.EmptyTypes) != null)
                .Select(type => (IPlanBCommandInfo)Activator.CreateInstance(type))
                // These constructors only retain dependencies. Read identifiers
                // without querying native state, availability or target methods.
                .Concat(new IPlanBCommandInfo[]
                {
                    new PlanBDesktop.AppGrabber.Commands.AddToProgramsCommandInfo(null),
                    new PlanBDesktop.AppGrabber.Commands.AddToQuickLaunchCommandInfo(null)
                })
                .Select(info => info.Identifier)
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            Assert.Equal(CommandRegistry.Compatibility.Values.OrderBy(id => id, StringComparer.Ordinal), ids);
        }

        [Fact]
        public void CapturesInfoAndIdentifierOnceEvenWhenPluginGettersChange()
        {
            var original = new Info("accepted", "accepted.alias");
            var command = new TrackingCommand(original);
            using var host = Host(services => services.AddSingleton<IPlanBCommand>(command));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            original.Id = "rejected";
            original.ThrowIdentifier = true;
            command.Metadata = new Info("different");
            command.ThrowInfo = true;
            Assert.Equal("accepted", Assert.Single(service.Commands).Identifier);
            Assert.True(service.InvokeCommand("accepted"));
            Assert.True(service.InvokeCommand("accepted.alias"));
            Assert.False(service.InvokeCommand("rejected"));
            Assert.False(service.InvokeCommand("different"));
            Assert.Equal(1, command.InfoReads);
            Assert.Equal(1, original.IdentifierReads);
        }

        [Fact]
        public void MetadataExceptionsAndMissingInfoDoNotStopLaterRegistrations()
        {
            using var host = Host(services =>
            {
                services.AddSingleton<IPlanBCommand>(new TrackingCommand(null));
                services.AddSingleton<IPlanBCommand>(new TrackingCommand(new Info("bad")) { ThrowInfo = true });
                services.AddSingleton<IPlanBCommand>(new TrackingCommand(new Info("bad-id") { ThrowIdentifier = true }));
                services.AddSingleton<IPlanBCommand>(new TrackingCommand(new Info("good")));
            });
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            Assert.Equal("good", Assert.Single(service.Commands).Identifier);
            Assert.False(service.InvokeCommand("bad"));
            Assert.True(service.InvokeCommand("good"));
        }

        [Fact]
        public void LabelsAvailabilityAndNotificationsRemainLiveAndDetachable()
        {
            var info = new Info("live") { Available = false };
            var command = new TrackingCommand(info);
            using var host = Host(services => services.AddSingleton<IPlanBCommand>(command));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            var published = Assert.Single(service.Commands);
            var notifications = new List<string>();
            PropertyChangedEventHandler handler = (_, args) => notifications.Add(args.PropertyName);
            var notify = Assert.IsAssignableFrom<INotifyPropertyChanged>(published);
            notify.PropertyChanged += handler;
            Assert.False(service.InvokeCommand("live"));
            info.Available = true;
            info.Text = "設定";
            info.Raise("IsAvailable");
            info.Raise("Label");
            Assert.Equal(new[] { "IsAvailable", "Label" }, notifications);
            Assert.Equal("設定", published.Label);
            Assert.Equal("description", published.Description);
            Assert.Same(info.Parameters, published.Parameters);
            Assert.True(service.InvokeCommand("live"));
            notify.PropertyChanged -= handler;
            info.Raise("Label");
            Assert.Equal(2, notifications.Count);
            Assert.Equal(1, command.Executions);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void CompletedExecutionEmitsOriginalParametersAndResultOnce(bool result)
        {
            var command = new TrackingCommand(new Info("execute")) { Result = result };
            using var host = Host(services => services.AddSingleton<IPlanBCommand>(command));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            var count = 0;
            var parameters = new[] { (name: "Target", value: (object)new object()) };
            service.CommandInvoked += (sender, args) =>
            {
                Assert.Same(service, sender);
                Assert.Same(Assert.Single(service.Commands), args.CommandInfo);
                Assert.Same(parameters, args.Parameters);
                Assert.Equal(result, args.Result);
                count++;
            };
            Assert.Equal(result, service.InvokeCommand("execute", parameters));
            Assert.Same(parameters, command.LastParameters);
            Assert.Equal(1, count);
            Assert.Equal(1, command.Executions);
        }

        [Fact]
        public void AvailabilityAndExecutionExceptionsReturnFalseWithoutInvocationEvent()
        {
            var info = new Info("fails") { ThrowAvailable = true };
            var command = new TrackingCommand(info);
            using var host = Host(services => services.AddSingleton<IPlanBCommand>(command));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            var events = 0;
            service.CommandInvoked += (_, _) => events++;
            Assert.False(service.InvokeCommand("fails"));
            Assert.Equal(0, command.Executions);
            info.ThrowAvailable = false;
            command.ThrowExecute = true;
            Assert.False(service.InvokeCommand("fails"));
            Assert.Equal(1, command.Executions);
            Assert.Equal(0, events);
        }

        [Fact]
        public void AvailabilityGetterCannotDispatchAfterReentrantDisposal()
        {
            var info = new Info("dispose-in-getter");
            var command = new TrackingCommand(info);
            using var host = Host(services => services.AddSingleton<IPlanBCommand>(command));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            info.OnAvailability = service.Dispose;
            Assert.False(service.InvokeCommand("dispose-in-getter"));
            Assert.Empty(service.Commands);
            Assert.Equal(0, command.Executions);
        }

        [Fact]
        public void EventSubscriberExceptionsPreserveLegacyFalseReturn()
        {
            var command = new TrackingCommand(new Info("event"));
            using var host = Host(services => services.AddSingleton<IPlanBCommand>(command));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            service.CommandInvoked += (_, _) => throw new InvalidOperationException("synthetic");
            Assert.False(service.InvokeCommand("event"));
            Assert.Equal(1, command.Executions);
        }

        [Fact]
        public void InvocationDiagnosticsExcludeCallerIdsArgumentsAndExceptionMessages()
        {
            var logger = new CaptureLogger();
            var info = new Info("private.command") { Available = false };
            var command = new TrackingCommand(info) { FailureMessage = "Budget-private-2026.xlsx C:\\Private\\Docs\\" };
            using var host = Host(services =>
            {
                services.AddSingleton<ILogger<CommandService>>(logger);
                services.AddSingleton<IPlanBCommand>(command);
            });
            var service = host.Services.GetRequiredService<ICommandService>();
            Assert.False(service.InvokeCommand("tab-CANARY"));
            service.Start();
            Assert.False(service.InvokeCommand("private.command"));
            info.Available = true;
            command.ThrowExecute = true;
            Assert.False(service.InvokeCommand("private.command", ("Target", command.FailureMessage)));
            Assert.Equal(3, logger.Messages.Count);
            var diagnostics = string.Join(" ", logger.Messages);
            Assert.DoesNotContain("tab-CANARY", diagnostics);
            Assert.DoesNotContain("private.command", diagnostics);
            Assert.DoesNotContain("Budget-private-2026.xlsx", diagnostics);
            Assert.DoesNotContain("C:\\Private", diagnostics);
        }

        [Fact]
        public void DisposalRevokesInvocationAndLeavesCommandDisposalToTheHost()
        {
            TrackingCommand command = null;
            var host = Host(services => services.AddTransient<IPlanBCommand>(_ => command = new TrackingCommand(new Info("owned"))));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            service.Dispose();
            service.Dispose();
            service.Start();
            Assert.Empty(service.Commands);
            Assert.False(service.InvokeCommand("owned"));
            Assert.Equal(0, command.Disposals);
            host.Dispose();
            Assert.Equal(1, command.Disposals);
            Assert.Equal(0, command.Executions);
        }

        [Fact]
        public void DisposeBeforeStartDoesNotResolveOrAdmitCommands()
        {
            using var host = Host(services => services.AddTransient<IPlanBCommand>(_ => throw new InvalidOperationException("must not resolve")));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Dispose();
            service.Start();
            Assert.Empty(service.Commands);
            Assert.False(service.InvokeCommand("owned"));
        }

        [Fact]
        public void ReentrantStartAndDisposalDuringResolutionCannotPublishCommands()
        {
            using var host = Host(services => services.AddTransient<IPlanBCommand>(provider =>
            {
                var service = provider.GetRequiredService<ICommandService>();
                service.Start();
                service.Dispose();
                return new TrackingCommand(new Info("late"));
            }));
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            Assert.Empty(service.Commands);
            Assert.False(service.InvokeCommand("late"));
        }

        [Fact]
        public void ShellMarkerMethodsSurviveTheStableIdentifierProjection()
        {
            IPlanBCommandInfo[] infos = { new ItemMetadata(), new FolderMetadata(), new BothMetadata() };
            using var host = Host(services =>
            {
                foreach (var info in infos) services.AddSingleton<IPlanBCommand>(new TrackingCommand(info));
            });
            var service = host.Services.GetRequiredService<ICommandService>();
            service.Start();
            foreach (var info in service.Commands)
            {
                if (info is IShellItemCommandInfo item)
                {
                    Assert.Equal("item", item.LabelForShellItem(null));
                    Assert.True(item.IsAvailableForShellItem(null));
                }
                if (info is IShellFolderCommandInfo folder)
                {
                    Assert.Equal("folder", folder.LabelForShellFolder(null));
                    Assert.True(folder.IsAvailableForShellFolder(null));
                }
            }
            Assert.IsAssignableFrom<IShellItemCommandInfo>(service.Commands.First());
            Assert.False(service.Commands.First() is IShellFolderCommandInfo);
            Assert.IsAssignableFrom<IShellFolderCommandInfo>(service.Commands.ElementAt(1));
            Assert.False(service.Commands.ElementAt(1) is IShellItemCommandInfo);
            Assert.IsAssignableFrom<IShellItemCommandInfo>(service.Commands.Last());
            Assert.IsAssignableFrom<IShellFolderCommandInfo>(service.Commands.Last());
            // Plain metadata has no notifications; attaching/removing still works.
            var notify = (INotifyPropertyChanged)service.Commands.First();
            PropertyChangedEventHandler handler = (_, _) => { };
            notify.PropertyChanged += handler;
            notify.PropertyChanged -= handler;
        }

        private sealed class TrackingCommand : IPlanBCommand, IDisposable
        {
            internal IPlanBCommandInfo Metadata;
            internal ICommandService Service;
            internal bool ThrowInfo, ThrowExecute, Result = true;
            internal string FailureMessage = "execute";
            internal int InfoReads, Executions, Disposals;
            internal (string name, object value)[] LastParameters;
            internal TrackingCommand(IPlanBCommandInfo info) { Metadata = info; }
            public IPlanBCommandInfo Info
            {
                get { InfoReads++; return ThrowInfo ? throw new InvalidOperationException("metadata") : Metadata; }
            }
            public bool Execute(params (string name, object value)[] parameters)
            {
                Executions++;
                LastParameters = parameters;
                return ThrowExecute ? throw new InvalidOperationException(FailureMessage) : Result;
            }
            public void Dispose() { Disposals++; }
        }

        private sealed class CaptureLogger : ILogger<CommandService>
        {
            internal readonly List<string> Messages = new List<string>();
            public bool IsEnabled(LogLevel logLevel) => true;
            public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception,
                Func<TState, Exception, string> formatter) => Messages.Add(formatter(state, exception));
        }

        private sealed class Info : IPlanBCommandInfo, IPlanBCommandAliases, INotifyPropertyChanged
        {
            internal string Id, Text = "label";
            internal bool Available = true, ThrowIdentifier, ThrowAvailable;
            internal Action OnAvailability;
            internal int IdentifierReads;
            internal IReadOnlyCollection<string> AliasValues;
            internal Info(string id, params string[] aliases) { Id = id; AliasValues = aliases; }
            public string Identifier
            {
                get { IdentifierReads++; return ThrowIdentifier ? throw new InvalidOperationException("identifier") : Id; }
            }
            public string Label => Text;
            public string Description => "description";
            public bool IsAvailable
            {
                get
                {
                    OnAvailability?.Invoke();
                    return ThrowAvailable ? throw new InvalidOperationException("availability") : Available;
                }
            }
            public IReadOnlyCollection<PlanBCommandParameter> Parameters { get; } = Array.Empty<PlanBCommandParameter>();
            public IReadOnlyCollection<string> Aliases => AliasValues;
            public event PropertyChangedEventHandler PropertyChanged;
            internal void Raise(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }

        private class ItemMetadata : IPlanBCommandInfo, IShellItemCommandInfo
        {
            public virtual string Identifier => "item";
            public string Description => "description";
            public string Label => "label";
            public bool IsAvailable => true;
            public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
            public string LabelForShellItem(ShellItem item) => "item";
            public bool IsAvailableForShellItem(ShellItem item) => true;
        }
        private sealed class BothMetadata : ItemMetadata, IShellFolderCommandInfo
        {
            public override string Identifier => "both";
            public string LabelForShellFolder(ShellFolder folder) => "folder";
            public bool IsAvailableForShellFolder(ShellFolder folder) => true;
        }
        private sealed class FolderMetadata : IPlanBCommandInfo, IShellFolderCommandInfo
        {
            public string Identifier => "folder";
            public string Description => "description";
            public string Label => "label";
            public bool IsAvailable => true;
            public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
            public string LabelForShellFolder(ShellFolder folder) => "folder";
            public bool IsAvailableForShellFolder(ShellFolder folder) => true;
        }
    }
}
