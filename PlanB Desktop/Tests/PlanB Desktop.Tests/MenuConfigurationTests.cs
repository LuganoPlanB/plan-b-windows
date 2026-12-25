// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Commands;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.MenuBar;
using PlanBDesktop.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class MenuConfigurationTests
    {
        private const string App = "catalog.0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        private static readonly IReadOnlySet<string> Categories = new HashSet<string>(StringComparer.Ordinal) { "editors" };
        private static readonly IReadOnlySet<string> Folders = new HashSet<string>(StringComparer.Ordinal) { "home" };
        private static MenuDocument Parse(string body, out ConfigurationDiagnostic error) =>
            MenuConfigurationCompiler.Compile(DesktopTomlReader.Parse("menus.toml", Encoding.UTF8.GetBytes("schema=1\n" + body)), out error);
        private static MenuDocument Parse(string body)
        {
            var result = Parse(body, out var error);
            Assert.Null(error);
            return Assert.IsType<MenuDocument>(result);
        }
        private static MenuTree Bind(MenuDocument document, out ConfigurationDiagnostic error, Actions actions = null) =>
            MenuConfigurationBinding.Bind(document, actions ?? new(), new Targets(), Categories, Folders, out error);

        [Fact]
        public void DefaultIsOneExactCompatibilityTreeWithLocalizedSources()
        {
            var tree = MenuConfigurationCompiler.Compile(new(Missing: true), out var error);
            Assert.Null(error);
            Assert.Same(MenuDocument.Default, tree);
            Assert.Same(tree, MenuConfigurationCompiler.Compile(null, out _));
            Assert.Equal(new[] { "plan-b", "programs", "places" }, tree.Roots.Select(m => m.Id));
            Assert.Equal(new[] { "AboutPlanB", "CheckForUpdates", "separator", "OpenAppGrabber", "OpenPlanBSettings", "OpenControlPanel",
                "OpenWindowsSettings", "extensions", "separator", "ShowRunDialog", "StartTaskManager", "separator", "ExitPlanB", "separator",
                "Sleep", "Hibernate", "Restart", "ShutDown", "separator", "Lock", "LogOff" },
                tree.Menus[0].Items.Select(i => i.Kind switch { MenuReferenceKind.Separator => "separator", MenuReferenceKind.Extensions => "extensions", _ => i.Target }));
            Assert.Equal("Plan B Windows", tree.Menus[0].Caption.Resolve(_ => throw new Exception()));
            Assert.Equal("Programme", tree.Menus[1].Caption.Resolve(key => key == "sProgramsMenu" ? "Programme" : throw new Exception()));
            Assert.Equal("Orte", tree.Menus[2].Caption.Resolve(key => key == "sPlacesMenu" ? "Orte" : throw new Exception()));
            Assert.Equal("programs", tree.Menus[1].Source);
            Assert.Equal("places", tree.Menus[2].Source);
            Assert.Same(tree, Bind(tree, out error).Document);
            Assert.Null(error);
            Assert.Same(tree, MainMenuLayout.Default);
        }

        [Fact]
        public void DefaultExtensionSlotSurvivesMissingOrUnavailableCommandsAndKeepsRegistrationOrder()
        {
            var source = MenuDocument.Default.Menus[0].Items;
            var extras = new[] { new MenuReference(MenuReferenceKind.Extension, "second-registered"), new(MenuReferenceKind.Extension, "first-named") };
            var rows = MenuTree.VisibleItems(source, i => i.Target is not ("CheckForUpdates" or "OpenWindowsSettings"), extras);
            int position = rows.ToList().FindIndex(i => i.Target == "second-registered");
            Assert.Equal("OpenControlPanel", rows[position - 2].Target);
            Assert.Equal(MenuReferenceKind.Separator, rows[position - 1].Kind);
            Assert.Equal("first-named", rows[position + 1].Target);
            Assert.Equal("ShowRunDialog", rows[position + 3].Target);
            Assert.DoesNotContain(rows, i => i.Kind == MenuReferenceKind.Extensions);
            var empty = MenuTree.VisibleItems(source, _ => true, Array.Empty<MenuReference>());
            Assert.Equal(MainMenuLayout.Commands, empty.Select(i => i.Kind == MenuReferenceKind.Separator ? "" : i.Target));
            Assert.Empty(MenuTree.VisibleItems(source, _ => false, Array.Empty<MenuReference>()));
        }

        [Fact]
        public void RepeatedReferencesAndNestedMenusKeepOrderAndFreezeInput()
        {
            var document = Parse("""
                [[menu]]
                id="main"
                label="工具"
                items=["command:shell.about", "submenu:tools", "command:shell.about"]
                [[menu]]
                id="tools"
                label_key="sProgramsMenu"
                items=["category:editors", "folder:home"]
                """);
            var tree = Bind(document, out var error);
            Assert.Null(error);
            Assert.Equal("main", Assert.Single(document.Roots).Id);
            Assert.Equal(new[] { "shell.about", "tools", "shell.about" }, tree.Menus[0].Items.Select(i => i.Target));
            Assert.Equal("工具", tree.Menus[0].Caption.Resolve(_ => "wrong"));
            Assert.Throws<NotSupportedException>(() => ((IList<MenuReference>)tree.Menus[0].Items).Clear());
            var input = new List<MenuReference> { new(MenuReferenceKind.Command, "shell.about") };
            var frozen = new MenuDocument(new[] { new MenuDefinition("m", new(), null, input) });
            input.Clear();
            Assert.Single(frozen.Menus[0].Items);
        }

        [Theory]
        [InlineData("programs")]
        [InlineData("places")]
        [InlineData("categories")]
        [InlineData("collections")]
        [InlineData("bookmarks")]
        [InlineData("running")]
        [InlineData("recent")]
        [InlineData("folder:home")]
        public void ExplicitSourcesCompileWithoutReadingOrLaunching(string source)
        {
            var document = Parse($"[[menu]]\nid=\"main\"\nsource=\"{source}\"");
            Assert.Equal(source, Bind(document, out var error).Menus[0].Source);
            Assert.Null(error);
        }

        [Theory]
        [InlineData("", "menu-required")]
        [InlineData("other=1", "unknown-key")]
        [InlineData("[menu]\nid='x'\nitems=[]", "unknown-section")]
        [InlineData("[[Menu]]\nid='x'\nitems=[]", "unknown-section")]
        [InlineData("[[menu]]\nid='x'\nitems=[]\nextra=1", "unknown-key")]
        [InlineData("[[menu]]\nid='x'\nitems=[]\nextra.key=1", "unknown-key")]
        [InlineData("[[menu]]\nid=1\nitems=[]", "wrong-type")]
        [InlineData("[[menu]]\nid=''\nitems=[]", "invalid-or-duplicate-menu-id")]
        [InlineData("[[menu]]\nid='x'", "source-or-items-required")]
        [InlineData("[[menu]]\nid='x'\nsource='programs'\nitems=[]", "source-or-items-required")]
        [InlineData("[[menu]]\nid='x'\nsource='https://invalid'", "unknown-source")]
        [InlineData("[[menu]]\nid='x'\nsource='folder:C:\\Private\\Docs'", "unknown-source")]
        [InlineData("[[menu]]\nid='x'\nsource=1", "wrong-type")]
        [InlineData("[[menu]]\nid='x'\nitems=1", "wrong-type")]
        [InlineData("[[menu]]\nid='x'\nitems=[1]", "wrong-type")]
        [InlineData("[[menu]]\nid='x'\nitems=['']", "unknown-reference")]
        [InlineData("[[menu]]\nid='x'\nitems=['legacy:ExitPlanB']", "unknown-reference")]
        [InlineData("[[menu]]\nid='x'\nitems=['command:C:\\Private\\Docs']", "unknown-reference")]
        [InlineData("[[menu]]\nid='x'\nitems=['submenu:absent']", "unknown-submenu")]
        [InlineData("[[menu]]\nid='x'\nitems=['extensions','extensions']", "duplicate-extensions-slot")]
        [InlineData("[[menu]]\nid='x'\nitems=['submenu:x']", "menu-cycle-or-depth")]
        [InlineData("[[menu]]\nid='x'\nitems=['submenu:y']\n[[menu]]\nid='y'\nitems=['submenu:x']", "menu-cycle-or-depth")]
        [InlineData("[[menu]]\nid='x'\nitems=[]\n[[menu]]\nid='x'\nitems=[]", "invalid-or-duplicate-menu-id")]
        [InlineData("[[menu]]\nid='x'\nlabel=''\nitems=[]", "invalid-label")]
        [InlineData("[[menu]]\nid='x'\nlabel_key='Budget-private-2026.xlsx'\nitems=[]", "invalid-label")]
        [InlineData("[[menu]]\nid='x'\nlabel='Tools'\nlabel_key='sProgramsMenu'\nitems=[]", "invalid-label")]
        public void InvalidDocumentsFailBeforeBindingWithPrivateLocatedErrors(string body, string code)
        {
            Assert.Null(Parse(body, out var error));
            Assert.Equal(code, error.Code);
            Assert.Equal("menus.toml", error.File);
            Assert.True(error.Line > 0);
            Assert.True(error.Column > 0);
            Assert.DoesNotContain("Budget-private", error.ToString());
            Assert.DoesNotContain("Private", error.ToString());
        }

        [Fact]
        public void ReaderFailureIsPreserved()
        {
            var bad = DesktopTomlReader.Parse("menus.toml", Encoding.UTF8.GetBytes("schema=2"));
            Assert.Null(MenuConfigurationCompiler.Compile(bad, out var error));
            Assert.Same(bad.Diagnostic, error);
        }

        [Theory]
        [InlineData("command:shell.exit")]
        [InlineData("command:ExitPlanB")]
        [InlineData("command:missing")]
        [InlineData("command:Shell.About")]
        [InlineData("app:catalog.ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff")]
        [InlineData("app:catalog.bad")]
        [InlineData("category:absent")]
        [InlineData("folder:absent")]
        public void UnknownOrInternalReferencesNeverBecomeRenderable(string reference)
        {
            var document = Parse($"[[menu]]\nid='main'\nitems=['{reference}']");
            Assert.Null(Bind(document, out var error));
            Assert.Equal("unbound-menu-reference", error.Code);
            Assert.Equal(2, error.Line);
        }

        [Fact]
        public void FolderSourceRequiresAnExplicitTrustedLocalRootBinding()
        {
            Assert.Null(Bind(Parse("[[menu]]\nid='main'\nsource='folder:absent'"), out var error));
            Assert.Equal("unbound-menu-reference", error.Code);
        }

        [Fact]
        public void KnownCatalogReferenceBindsWithoutLaunchingOrUsingAvailability()
        {
            var document = Parse($"[[menu]]\nid='main'\nitems=['app:{App}']");
            Assert.Equal(MenuReferenceKind.Application, Bind(document, out var error).Menus[0].Items[0].Kind);
            Assert.Null(error);
        }

        [Fact]
        public void MissingLateDescriptorsRejectButUnavailableActionsRemainStructurallyValid()
        {
            var actions = new Actions();
            var document = Parse("[[menu]]\nid='main'\nitems=['command:shell.about']");
            Assert.NotNull(Bind(document, out var error, actions));
            Assert.Null(error);
            actions.Descriptors = Array.Empty<ActionDescriptor>();
            Assert.Null(Bind(document, out error, actions));
            Assert.NotNull(error);
        }

        [Fact]
        public void RequiredArgumentsCannotBeOmittedByMenuReferences()
        {
            var actions = new Actions { Descriptors = new[] { new ActionDescriptor("shell.required", ActionScope.Shell, false,
                new[] { new ActionParameterSchema("Choice", ActionValueKind.Boolean, Required: true) }) } };
            Assert.Null(Bind(Parse("[[menu]]\nid='main'\nitems=['command:shell.required']"), out var error, actions));
            Assert.NotNull(error);
        }

        [Fact]
        public void ProductionActionCompositionRejectsRegisteredInternalCommandAndRetainsConfirmation()
        {
            int confirmations = 0;
            using var host = new HostBuilder().ConfigureServices(services =>
            {
                services.AddLogging();
                services.AddSingleton<ICommandService, CommandService>();
                services.AddDesktopActions();
                services.AddSingleton<IConfigurableActionTargets>(new Targets());
                services.AddSingleton<IPlanBCommand>(_ => new ExitPlanBCommand(null));
                services.AddSingleton<IPlanBCommand>(_ => new ShutDownCommand(() => confirmations++));
            }).Build();
            var commands = host.Services.GetRequiredService<ICommandService>();
            commands.Start();
            Assert.Contains(commands.Commands, command => command.Identifier == "ExitPlanB");
            var actions = host.Services.GetRequiredService<IConfigurableActionService>();
            var document = Parse("[[menu]]\nid='main'\nitems=['command:shell.exit']");
            Assert.Null(MenuConfigurationBinding.Bind(document, actions, new Targets(), Categories, Folders, out var error));
            Assert.NotNull(error);
            var shutdown = Parse("[[menu]]\nid='main'\nitems=['command:shell.shut-down']");
            Assert.NotNull(MenuConfigurationBinding.Bind(shutdown, actions, new Targets(), Categories, Folders, out error));
            Assert.Null(error);
            Assert.Equal(0, confirmations);
            Assert.True(Assert.Single(actions.Descriptors, d => d.Id == "shell.shut-down").RequiresConfirmation);
            Assert.True(actions.Invoke(new("shell.shut-down", new(ActionScope.Shell), Array.Empty<ActionArgument>())));
            Assert.Equal(1, confirmations);
        }

        [Fact]
        public void RepeatedSubmenuCannotDuplicateTheExtensionSlot()
        {
            Assert.Null(Parse("[[menu]]\nid='main'\nitems=['submenu:child','submenu:child']\n[[menu]]\nid='child'\nitems=['extensions']", out var error));
            Assert.Equal("duplicate-extensions-slot", error.Code);
        }

        [Fact]
        public void DepthAndMenuCountAreBounded()
        {
            string Chain(int count) => string.Join("\n", Enumerable.Range(0, count).Select(i =>
                $"[[menu]]\nid='m{i}'\nitems=[" + (i + 1 == count ? "" : $"'submenu:m{i + 1}'") + "]"));
            Assert.NotNull(Parse(Chain(MenuConfigurationCompiler.MaximumDepth)));
            Assert.Null(Parse(Chain(MenuConfigurationCompiler.MaximumDepth + 1), out var error));
            Assert.Equal("menu-cycle-or-depth", error.Code);
            Assert.Null(Parse(string.Join("\n", Enumerable.Range(0, 65).Select(i => $"[[menu]]\nid='m{i}'\nitems=[]")), out error));
            Assert.Equal("menu-limit", error.Code);
        }

        [Fact]
        public void RepeatedExpansionIsBoundedBeforeBuildingControls()
        {
            var input = string.Join("\n", Enumerable.Range(0, 8).Select(i => $"[[menu]]\nid='m{i}'\nitems=[" +
                (i == 7 ? string.Join(",", Enumerable.Repeat("'command:shell.about'", 8)) : $"'submenu:m{i + 1}','submenu:m{i + 1}'") + "]"));
            Assert.Null(Parse(input, out var error));
            Assert.Equal("menu-expansion-limit", error.Code);
            Assert.Throws<InvalidOperationException>(() => MenuTree.VisibleItems(Enumerable.Repeat(
                new MenuReference(MenuReferenceKind.Command, "shell.about"), 513), _ => true, Array.Empty<MenuReference>()));
        }

        [Fact]
        public void SeparatorsAreNormalizedAfterAvailabilityAndEmptyExtensions()
        {
            var document = Parse("[[menu]]\nid='main'\nitems=['separator','separator','command:shell.about','separator','extensions','separator','command:shell.about','separator']");
            var rows = MenuTree.VisibleItems(document.Menus[0].Items, _ => true, Array.Empty<MenuReference>());
            Assert.Equal(new[] { MenuReferenceKind.Command, MenuReferenceKind.Separator, MenuReferenceKind.Command }, rows.Select(i => i.Kind));
        }

        [Fact]
        public void AllUnavailableExtensionsAreEquivalentToEmptyAndProbedOnce()
        {
            var items = Parse("[[menu]]\nid='main'\nitems=['command:shell.about','extensions','command:shell.about']").Menus[0].Items;
            int probes = 0;
            bool Available(MenuReference item)
            {
                if (item.Kind != MenuReferenceKind.Extension) return true;
                probes++;
                return false;
            }
            var empty = MenuTree.VisibleItems(items, Available, Array.Empty<MenuReference>());
            var hidden = MenuTree.VisibleItems(items, Available, new[] { new MenuReference(MenuReferenceKind.Extension, "hidden") });
            Assert.Equal(empty, hidden);
            Assert.Equal(1, probes);
        }

        [Fact]
        public void ConfiguredSourceBindingsAdmitOnlyKnownAppsAndExplicitLocalRoots()
        {
            var document = Parse($"[[menu]]\nid='main'\nsource='folder:work'\n[[folder]]\nid='work'\npath='C:\\Work'\n[[collection]]\nid='selected'\nlabel='Tools'\napps=['{App}']");
            Assert.NotNull(Bind(document, out var error)); Assert.Null(error);
            document = Parse($"[[menu]]\nid='main'\nsource='collections'\n[[collection]]\nid='selected'\nlabel='Tools'\napps=['catalog.{new string('f',64)}']");
            Assert.Null(Bind(document, out error)); Assert.Equal("unbound-collection-app", error.Code);
        }

        private sealed class Actions : IConfigurableActionService
        {
            public IReadOnlyCollection<ActionDescriptor> Descriptors { get; set; } = new[]
            {
                new ActionDescriptor("shell.about", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>())
            };
            public bool Validate(ActionRequest request) => throw new InvalidOperationException("Availability is not structural validation.");
            public bool Invoke(ActionRequest request) => throw new InvalidOperationException("Compilation cannot execute.");
        }
        private sealed class Targets : IConfigurableActionTargets
        {
            public IReadOnlyCollection<string> CatalogReferences => new[] { App };
            public IReadOnlyCollection<string> WindowReferences => Array.Empty<string>();
            public bool CanLaunch(string reference) => throw new InvalidOperationException("No availability probing.");
            public bool Launch(string reference, Func<bool> admission) => throw new InvalidOperationException("No launch.");
            public bool CanActivate(string reference) => throw new InvalidOperationException();
            public bool Activate(string reference, Func<bool> admission) => throw new InvalidOperationException();
        }
    }
}
