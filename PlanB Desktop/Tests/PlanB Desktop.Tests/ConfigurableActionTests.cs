// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Commands;
using PlanBDesktop.Infrastructure.DependencyInjection;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class ConfigurableActionTests
    {
        private static IHost Build(List<string> effects = null, IConfigurableActionTargets targets = null,
            Action<IServiceCollection> configure = null)
        {
            effects ??= new List<string>();
            return new HostBuilder().ConfigureServices((_, services) =>
            {
                services.AddInfrastructureServices(new ConfigurationBuilder().Build());
                services.AddDesktopActions();
                services.AddSingleton<ISettingsUIService>(new SettingsStub(effects));
                services.AddSingleton<IPlanBCommand, AboutPlanBCommand>();
                services.AddSingleton<IPlanBCommand, OpenPlanBSettingsCommand>();
                services.AddSingleton<IPlanBCommand>(_ => new ShutDownCommand(() => effects.Add("shutdown-confirmation")));
                services.AddSingleton<IPlanBCommand>(_ => new RestartCommand(() => effects.Add("restart-confirmation")));
                services.AddSingleton<IPlanBCommand>(_ => new LogOffCommand(() => effects.Add("logoff-confirmation")));
                if (targets != null) services.AddSingleton(targets);
                configure?.Invoke(services);
            }).Build();
        }

        internal static ActionRequest Request(string id = "shell.open-settings", ActionContext context = null,
            params ActionArgument[] arguments) => new ActionRequest(id, context ?? new ActionContext(ActionScope.Shell), arguments);
        internal static ActionArgument Arg(string name, object value) => new ActionArgument(name, JsonSerializer.SerializeToElement(value));
        private static IConfigurableActionService Start(IHost host)
        {
            host.Services.GetRequiredService<ICommandService>().Start();
            return host.Services.GetRequiredService<IConfigurableActionService>();
        }

        [Fact]
        public void ProductionCompositionResolvesWithoutEagerNativeActions()
        {
            using var host = Build();
            var actions = host.Services.GetRequiredService<IConfigurableActionService>();
            Assert.IsType<ConfigurableActionService>(actions);
            Assert.IsType<NativeActionTargets>(host.Services.GetRequiredService<IConfigurableActionTargets>());
            Assert.Empty(actions.Descriptors);
            Assert.False(actions.Validate(Request()));
            Assert.False(actions.Invoke(Request()));
            host.Services.GetRequiredService<ICommandService>().Start();
            Assert.Equal(7, actions.Descriptors.Count);
        }

        [Fact]
        public void EveryExposedDescriptorAndRequestRoundTripsWithoutExecution()
        {
            var effects = new List<string>();
            var targets = new TargetStub();
            using var host = Build(effects, targets);
            var actions = Start(host);
            foreach (var descriptor in actions.Descriptors)
            {
                var json = ActionValidation.Serialize(descriptor);
                Assert.True(ActionValidation.TryReadDescriptor(json, out var copy));
                Assert.Equal(json, ActionValidation.Serialize(copy));
                var context = new ActionContext(descriptor.Scope, descriptor.Scope switch
                {
                    ActionScope.Application => TargetStub.App,
                    ActionScope.Window => TargetStub.Window,
                    _ => null
                });
                var request = Request(descriptor.Id, context);
                Assert.True(ActionValidation.TryReadRequest(ActionValidation.Serialize(request), out var roundTrip));
                Assert.True(actions.Validate(roundTrip));
            }
            Assert.Empty(effects);
            Assert.Equal(0, targets.Launches);
            Assert.Equal(0, targets.Activations);
        }

        [Fact]
        public void SettingsCommandOpensTheRetainedSettingsOnceAndRejectsRetiredTabs()
        {
            var effects = new List<string>();
            using var host = Build(effects);
            var actions = Start(host);
            var retired = Request(arguments: new[] { Arg("TabIdentifier", "desktop") });
            Assert.False(actions.Validate(retired));
            Assert.False(actions.Invoke(retired));
            Assert.False(host.Services.GetRequiredService<ICommandService>().InvokeCommand("OpenPlanBSettings", ("TabIdentifier", "desktop")));
            Assert.Empty(effects);
            Assert.True(actions.Invoke(Request()));
            Assert.Equal(new[] { "settings.default" }, effects);
        }

        private static IHost ChoiceHost(TypedCommand command = null) => Build(configure: services =>
        {
            services.AddSingleton<IPlanBCommand>(command ?? new TypedCommand("choice"));
            services.AddSingleton(new ConfigurableCommandBinding(typeof(TypedCommand), new ActionDescriptor("choice", ActionScope.Shell, false,
                new[] { new ActionParameterSchema("Mode", ActionValueKind.Choice, true, Choices: new[] { "compact", "expanded" }) })));
        });

        [Fact]
        public void RetainedChoiceSchemaDispatchesAnExactAllowedValueOnce()
        {
            var command = new TypedCommand("choice");
            using var host = ChoiceHost(command);
            var actions = Start(host);
            var request = Request("choice", arguments: new[] { Arg("Mode", "compact") });
            Assert.True(actions.Validate(request)); Assert.Equal(0, command.Executions);
            Assert.True(actions.Invoke(request)); Assert.Equal(1, command.Executions);
            Assert.Equal(new[] { ("Mode", (object)"compact") }, command.Parameters);
            Assert.False(actions.Invoke(Request("choice", arguments: new[] { Arg("Mode", "Compact") })));
            Assert.Equal(1, command.Executions);
        }

        [Theory]
        [InlineData("general")]
        [InlineData("Desktop")]
        [InlineData("desktop;Start-Process secret.exe")]
        [InlineData("C:\\Private\\Docs\\run.exe")]
        [InlineData("$(calc)")]
        [InlineData("runas")]
        [InlineData("")]
        public void UnknownAndInjectionLikeChoicesHaveNoEffects(string value)
        {
            var command = new TypedCommand("choice");
            using var host = ChoiceHost(command);
            var actions = Start(host);
            var request = Request("choice", arguments: new[] { Arg("Mode", value) });
            Assert.False(actions.Validate(request));
            Assert.False(actions.Invoke(request));
            Assert.Equal(0, command.Executions);
        }

        [Theory]
        [InlineData("true")]
        [InlineData("42")]
        [InlineData("null")]
        [InlineData("[]")]
        [InlineData("{}")]
        public void WrongChoiceTypesAreRejected(string json)
        {
            var command = new TypedCommand("choice");
            using var host = ChoiceHost(command);
            var actions = Start(host);
            using var document = JsonDocument.Parse(json);
            var request = Request("choice", arguments: new[] { new ActionArgument("Mode", document.RootElement) });
            Assert.False(actions.Validate(request));
            Assert.False(actions.Invoke(request));
        }

        [Fact]
        public void MissingUnknownDuplicateOversizedAndDisposedArgumentsFailClosed()
        {
            var command = new TypedCommand();
            var schema = new[]
            {
                new ActionParameterSchema("Enabled", ActionValueKind.Boolean, true),
                new ActionParameterSchema("Count", ActionValueKind.Integer, true, -2, 2)
            };
            using var host = Build(configure: services =>
            {
                services.AddSingleton<IPlanBCommand>(command);
                services.AddSingleton(new ConfigurableCommandBinding(typeof(TypedCommand), new ActionDescriptor("typed", ActionScope.Shell, false, schema)));
            });
            var actions = Start(host);
            var invalid = new[]
            {
                Request("typed"),
                Request("typed", arguments: new[] { Arg("Unknown", true) }),
                Request("typed", arguments: new[] { Arg("Enabled", true), Arg("Enabled", false), Arg("Count", 0) }),
                Request("typed", arguments: Enumerable.Repeat(Arg("Enabled", true), 9).ToArray()),
                new ActionRequest("typed", new ActionContext(ActionScope.Shell), null)
            };
            foreach (var request in invalid) { Assert.False(actions.Validate(request)); Assert.False(actions.Invoke(request)); }
            using (var document = JsonDocument.Parse("true"))
            {
                var disposed = document.RootElement;
                document.Dispose();
                Assert.False(actions.Invoke(Request("typed", arguments: new[] { new ActionArgument("Enabled", disposed), Arg("Count", 0) })));
            }
            Assert.Equal(0, command.Executions);
            Assert.True(actions.Invoke(Request("typed", arguments: new[] { Arg("Enabled", false), Arg("Count", -2) })));
            Assert.Equal(1, command.Executions);
            Assert.Equal(new[] { ("Enabled", (object)false), ("Count", (object)(-2)) }, command.Parameters);
        }

        [Theory]
        [InlineData("\"true\"", "0")]
        [InlineData("1", "0")]
        [InlineData("null", "0")]
        [InlineData("true", "3")]
        [InlineData("true", "-3")]
        [InlineData("true", "1.5")]
        [InlineData("true", "2147483648")]
        [InlineData("true", "\"1\"")]
        [InlineData("true", "null")]
        public void BooleanAndBoundedIntegerSchemasRejectCoercionAndOverflow(string boolean, string integer)
        {
            var descriptor = ActionValidation.Freeze(new ActionDescriptor("typed", ActionScope.Shell, false, new[]
            {
                new ActionParameterSchema("Enabled", ActionValueKind.Boolean, true),
                new ActionParameterSchema("Count", ActionValueKind.Integer, true, -2, 2)
            }));
            using var left = JsonDocument.Parse(boolean);
            using var right = JsonDocument.Parse(integer);
            Assert.False(ActionValidation.TryParameters(descriptor, Request("typed", arguments: new[]
            {
                new ActionArgument("Enabled", left.RootElement), new ActionArgument("Count", right.RootElement)
            }), out _));
        }

        [Theory]
        [InlineData("shell.shut-down", "shutdown-confirmation")]
        [InlineData("shell.restart", "restart-confirmation")]
        [InlineData("shell.log-off", "logoff-confirmation")]
        public void DestructiveActionsKeepTheirOriginalConfirmationHandler(string id, string confirmation)
        {
            var effects = new List<string>();
            using var host = Build(effects);
            var actions = Start(host);
            Assert.True(actions.Descriptors.Single(item => item.Id == id).RequiresConfirmation);
            Assert.True(actions.Validate(Request(id)));
            Assert.Empty(effects);
            Assert.False(actions.Invoke(Request(id, arguments: new[] { Arg("Confirmed", true) })));
            Assert.Empty(effects);
            Assert.True(actions.Invoke(Request(id)));
            Assert.Equal(new[] { confirmation }, effects);
        }

        [Fact]
        public void DefaultDestructiveConstructorsAndMetadataKeepLegacyContracts()
        {
            IPlanBCommand[] commands = { new ShutDownCommand(), new RestartCommand(), new LogOffCommand() };
            Assert.Equal(new[] { "ShutDown", "Restart", "LogOff" }, commands.Select(command => command.Info.Identifier));
            foreach (var command in commands)
            {
                Assert.True(command.Info.IsAvailable);
                Assert.False(string.IsNullOrEmpty(command.Info.Label));
                Assert.False(string.IsNullOrEmpty(command.Info.Description));
                Assert.Null(command.Info.Parameters);
            }
        }

        [Fact]
        public void PluginClaimingBuiltinIdOrAliasCannotGainConfiguredExposure()
        {
            var plugin = new TypedCommand("OpenPlanBSettings");
            // Register before the real built-in using a separate HostBuilder.
            using var host = new HostBuilder().ConfigureServices((_, services) =>
            {
                services.AddInfrastructureServices(new ConfigurationBuilder().Build());
                services.AddDesktopActions();
                services.AddSingleton<IPlanBCommand>(plugin);
                services.AddSingleton<ISettingsUIService>(new SettingsStub(new List<string>()));
                services.AddSingleton<IPlanBCommand, OpenPlanBSettingsCommand>();
            }).Build();
            var actions = Start(host);
            Assert.DoesNotContain(actions.Descriptors, item => item.Id == "shell.open-settings");
            Assert.False(actions.Invoke(Request()));
            Assert.False(actions.Invoke(Request("OpenPlanBSettings")));
            Assert.Equal(0, plugin.Executions);
            Assert.True(host.Services.GetRequiredService<ICommandService>().InvokeCommand("OpenPlanBSettings"));
            Assert.Equal(1, plugin.Executions);
        }

        [Fact]
        public void DuplicateExposureBindingsAndInternalOnlyIdsFailClosed()
        {
            using var host = Build(configure: services => services.AddSingleton(new ConfigurableCommandBinding(
                typeof(OpenPlanBSettingsCommand), new ActionDescriptor("shell.open-settings", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>()))));
            var actions = Start(host);
            Assert.DoesNotContain(actions.Descriptors, item => item.Id == "shell.open-settings");
            Assert.False(actions.Invoke(Request()));
            Assert.False(actions.Invoke(Request("shell.delete-file")));
            Assert.False(actions.Invoke(Request("shell.exit")));
            Assert.False(actions.Invoke(null));
            Assert.False(actions.Invoke(Request(null)));
        }

        [Fact]
        public void AvailabilityChangesExceptionsAndDisposalRevokeTypedDispatch()
        {
            var command = new TypedCommand();
            using var host = Build(configure: services =>
            {
                services.AddSingleton<IPlanBCommand>(command);
                services.AddSingleton(new ConfigurableCommandBinding(typeof(TypedCommand), new ActionDescriptor("typed", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>())));
            });
            var actions = Start(host);
            command.Metadata.Available = false;
            Assert.False(actions.Invoke(Request("typed")));
            command.Metadata.Available = true;
            command.Metadata.OnAvailable = () => throw new InvalidOperationException("synthetic");
            Assert.False(actions.Validate(Request("typed")));
            command.Metadata.OnAvailable = host.Services.GetRequiredService<ICommandService>().Dispose;
            Assert.False(actions.Invoke(Request("typed")));
            Assert.Empty(actions.Descriptors);
            Assert.Equal(0, command.Executions);
        }

        [Fact]
        public void ExplicitTargetsValidateWithoutDispatchAndExecuteOnce()
        {
            var targets = new TargetStub();
            using var host = Build(targets: targets);
            var actions = Start(host);
            var app = Request("catalog.launch", new ActionContext(ActionScope.Application, TargetStub.App));
            var window = Request("window.activate", new ActionContext(ActionScope.Window, TargetStub.Window));
            Assert.True(actions.Validate(app));
            Assert.True(actions.Validate(window));
            Assert.Equal(0, targets.Launches);
            Assert.Equal(0, targets.Activations);
            Assert.True(actions.Invoke(app));
            Assert.True(actions.Invoke(window));
            Assert.Equal(1, targets.Launches);
            Assert.Equal(1, targets.Activations);
            targets.Current = false;
            Assert.False(actions.Invoke(app));
            Assert.False(actions.Invoke(window));
        }

        [Theory]
        [InlineData(ActionScope.Application, "C:\\Private\\tool.exe")]
        [InlineData(ActionScope.Application, "catalog.1234")]
        [InlineData(ActionScope.Application, "window.11111111111111111111111111111111")]
        [InlineData(ActionScope.Window, "123456")]
        [InlineData(ActionScope.Window, null)]
        [InlineData(ActionScope.Shell, "catalog.target")]
        public void MalformedOrMismatchedContextsFailClosed(ActionScope scope, string target)
        {
            using var host = Build(targets: new TargetStub());
            var actions = Start(host);
            foreach (var id in new[] { "catalog.launch", "window.activate", "shell.open-settings" })
                Assert.False(actions.Invoke(Request(id, new ActionContext(scope, target))));
        }

        [Fact]
        public void TargetExceptionsAndReentrantDisposalFailClosed()
        {
            var targets = new TargetStub();
            using var host = Build(targets: targets);
            var actions = Start(host);
            var app = Request("catalog.launch", new ActionContext(ActionScope.Application, TargetStub.App));
            targets.Check = () => throw new InvalidOperationException("private");
            Assert.False(actions.Invoke(app));
            targets.Check = host.Services.GetRequiredService<ICommandService>().Dispose;
            Assert.False(actions.Invoke(app));
            Assert.Equal(0, targets.Launches);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("null")]
        [InlineData("[]")]
        [InlineData("{\"Id\":\"shell.about\",\"Id\":\"shell.open-settings\",\"Context\":{\"Scope\":\"Shell\"},\"Arguments\":[]}")]
        [InlineData("{\"Id\":\"shell.about\",\"Context\":{},\"Arguments\":[]}")]
        [InlineData("{\"Id\":\"shell.about\",\"Context\":{\"Scope\":0},\"Arguments\":[]}")]
        [InlineData("{\"Id\":\"shell.about\",\"Context\":{\"Scope\":\"Shell, Window\"},\"Arguments\":[]}")]
        [InlineData("{\"Id\":\"shell.about\",\"Context\":{\"Scope\":\"shell\"},\"Arguments\":[]}")]
        [InlineData("{\"Id\":\"shell.about\",\"Context\":{\"Scope\":\"Shell\"},\"Arguments\":[],\"Force\":true}")]
        public void CodecRejectsMissingDuplicateUnknownAndMalformedFields(string json) =>
            Assert.False(ActionValidation.TryReadRequest(json, out _));

        [Fact]
        public void CodecRejectsOversizeDepthAndInvalidDescriptors()
        {
            Assert.False(ActionValidation.TryReadRequest(null, out _));
            Assert.False(ActionValidation.TryReadRequest(new string(' ', 4097), out _));
            Assert.False(ActionValidation.TryReadRequest(new string('設', 2000), out _));
            Assert.False(ActionValidation.TryReadRequest("[[[[[[[[[0]]]]]]]]]", out _));
            Assert.False(ActionValidation.TryReadDescriptor("{}", out _));
            Assert.False(ActionValidation.TryReadDescriptor("null", out _));
            Assert.Throws<ArgumentException>(() => ActionValidation.Freeze(null));
            Assert.Throws<ArgumentException>(() => ActionValidation.Freeze(new ActionDescriptor("bad id", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>())));
            Assert.Throws<ArgumentException>(() => ActionValidation.Freeze(new ActionDescriptor("valid", (ActionScope)99, false, Array.Empty<ActionParameterSchema>())));
            Assert.Throws<ArgumentException>(() => ActionValidation.Freeze(new ActionDescriptor("valid", ActionScope.Shell, false, null)));
            Assert.Throws<ArgumentException>(() => ActionValidation.Freeze(new ActionDescriptor("valid", ActionScope.Shell, false, Enumerable.Repeat(new ActionParameterSchema("same", ActionValueKind.Boolean), 9).ToArray())));
        }

        [Fact]
        public void SchemaBoundsFreezeCollectionsAndRejectAmbiguousDeclarations()
        {
            var invalid = new[]
            {
                new ActionParameterSchema("bad name", ActionValueKind.Boolean),
                new ActionParameterSchema("value", (ActionValueKind)99),
                new ActionParameterSchema("value", ActionValueKind.Integer, Minimum: -1000001),
                new ActionParameterSchema("value", ActionValueKind.Integer, Maximum: 1000001),
                new ActionParameterSchema("value", ActionValueKind.Integer, Minimum: 2, Maximum: 1),
                new ActionParameterSchema("value", ActionValueKind.Boolean, Maximum: 1),
                new ActionParameterSchema("value", ActionValueKind.Choice),
                new ActionParameterSchema("value", ActionValueKind.Choice, Choices: new[] { "same", "same" }),
                new ActionParameterSchema("value", ActionValueKind.Boolean, Choices: new[] { "unexpected" }),
                new ActionParameterSchema("value", ActionValueKind.Choice, Choices: new[] { "injection;run" }),
                new ActionParameterSchema("value", ActionValueKind.Choice, Choices: new[] { new string('a', 65) }),
                null
            };
            foreach (var schema in invalid)
                Assert.Throws<ArgumentException>(() => ActionValidation.Freeze(new ActionDescriptor("schema", ActionScope.Shell, false, new[] { schema })));
            var choices = new[] { "desktop" };
            var frozen = ActionValidation.Freeze(new ActionDescriptor("schema", ActionScope.Shell, false,
                new[] { new ActionParameterSchema("tab", ActionValueKind.Choice, Choices: choices) }));
            choices[0] = "changed";
            Assert.Equal("desktop", frozen.Parameters[0].Choices[0]);
            Assert.Throws<ArgumentException>(() => ActionValidation.Freeze(new ActionDescriptor("schema", ActionScope.Shell, false,
                new[] { frozen.Parameters[0], frozen.Parameters[0] })));
            var bigChoices = Enumerable.Range(0, 32).Select(value => new string('x', 60) + value).ToArray();
            Assert.Throws<ArgumentException>(() => ActionValidation.Freeze(new ActionDescriptor("schema", ActionScope.Shell, false,
                Enumerable.Range(0, 3).Select(index => new ActionParameterSchema("item" + index, ActionValueKind.Choice, Choices: bigChoices)).ToArray())));
            Assert.Throws<ArgumentException>(() => new ConfigurableCommandBinding(typeof(string), frozen));
            Assert.Throws<ArgumentException>(() => new ConfigurableCommandBinding(typeof(IPlanBCommand), frozen));
            Assert.Throws<ArgumentException>(() => new ConfigurableCommandBinding(typeof(TypedCommand), frozen with { Scope = ActionScope.Window }));
        }

        private sealed class SettingsStub : ISettingsUIService
        {
            private readonly List<string> effects;
            internal SettingsStub(List<string> effects) => this.effects = effects;
            public void Show() => effects.Add("settings.default");
        }

        private sealed class TypedCommand : IPlanBCommand
        {
            internal readonly Metadata Metadata;
            internal int Executions;
            internal (string name, object value)[] Parameters;
            internal TypedCommand(string id = "typed") => Metadata = new Metadata(id);
            public IPlanBCommandInfo Info => Metadata;
            public bool Execute(params (string name, object value)[] parameters) { Executions++; Parameters = parameters; return true; }
        }
        private sealed class Metadata : IPlanBCommandInfo
        {
            internal Metadata(string id) => Identifier = id;
            public string Identifier { get; }
            public string Description => "description";
            public string Label => "label";
            internal bool Available = true;
            internal Action OnAvailable;
            public bool IsAvailable { get { OnAvailable?.Invoke(); return Available; } }
            public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
        }
        private sealed class TargetStub : IConfigurableActionTargets
        {
            internal const string App = "catalog.aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            internal const string Window = "window.11111111111111111111111111111111";
            internal bool Current = true;
            internal int Launches, Activations;
            internal Action Check;
            public IReadOnlyCollection<string> CatalogReferences => new[] { App };
            public IReadOnlyCollection<string> WindowReferences => new[] { Window };
            public bool CanLaunch(string reference) { Check?.Invoke(); return Current && reference == App; }
            public bool CanActivate(string reference) { Check?.Invoke(); return Current && reference == Window; }
            public bool Launch(string reference, Func<bool> admission) { if (!CanLaunch(reference) || !admission()) return false; Launches++; return true; }
            public bool Activate(string reference, Func<bool> admission) { if (!CanActivate(reference) || !admission()) return false; Activations++; return true; }
        }
    }
}
