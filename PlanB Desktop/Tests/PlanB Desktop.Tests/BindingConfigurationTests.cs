// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Input;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class BindingConfigurationTests
    {
        private static BindingDocument Parse(string body, out ConfigurationDiagnostic error) =>
            BindingConfigurationCompiler.Compile(DesktopTomlReader.Parse("keybindings.toml", Encoding.UTF8.GetBytes("schema=1\n" + body)), out error);
        private static BindingDocument Parse(string body)
        {
            var value = Parse(body, out var error); Assert.Null(error); return value;
        }
        private sealed class Actions : IConfigurableActionService
        {
            public IReadOnlyCollection<ActionDescriptor> Descriptors { get; set; } = new[] {
                new ActionDescriptor("shell.about", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>()),
                new("window.activate", ActionScope.Window, false, Array.Empty<ActionParameterSchema>()),
                new("catalog.launch", ActionScope.Application, false, Array.Empty<ActionParameterSchema>()),
                new("required", ActionScope.Shell, false, new[] { new ActionParameterSchema("value", ActionValueKind.Boolean, true) }) };
            public bool Validate(ActionRequest request) => throw new Exception("Validation must not resolve live targets");
            public bool Invoke(ActionRequest request) => throw new Exception("Compilation must not execute");
        }
        [Fact]
        public void RetiredOverlayActionHasALocatedDiagnosticAndItsOldChordIsNotReserved()
        {
            var old = Parse("[keybindings]\n'Win+Shift+D'='shell.toggle-desktop-overlay'");
            var settings = new Settings();
            var error = BindingActionValidation.Validate(old, new Actions(), BindingConfigurationCompiler.LegacyChords(settings));
            Assert.Equal("unknown-action", error.Code);
            Assert.Equal("keybindings.Win+Shift+D", error.Key);
            Assert.Equal(3, error.Line);
            var replacement = Parse("[keybindings]\n'Win+Shift+D'='shell.about'");
            Assert.Null(BindingActionValidation.Validate(replacement, new Actions(), BindingConfigurationCompiler.LegacyChords(settings)));
        }

        [Theory]
        [InlineData("Control+LeftShift+A", "shift+ctrl+A")]
        [InlineData("RightShift+Windows+OemComma", "win+shift+OemComma")]
        [InlineData("Alt+Control+F12", "Ctrl+Alt+F12")]
        [InlineData("Return", "Enter")]
        [InlineData("Win+LWin", "Windows+LWin")]
        public void ChordsNormalizeNativeIdentity(string first, string second)
        {
            Assert.True(BindingChord.TryParse(first, out var left));
            Assert.True(BindingChord.TryParse(second, out var right)); Assert.Equal(left, right);
        }
        [Theory]
        [InlineData("")][InlineData("Ctrl+Ctrl+A")][InlineData("Ctrl+LeftShift+RightShift+A")]
        [InlineData("Ctrl+A+B")][InlineData("Ctrl+é")][InlineData("Ctrl+,")][InlineData("Ctrl+1")]
        [InlineData("Ctrl+None")][InlineData("Ctrl+System")][InlineData("Shift+LWin")]
        [InlineData("Ctrl+")][InlineData("Control")][InlineData("Win+LeftCtrl")]
        public void InvalidChordsAreRejected(string chord) => Assert.False(BindingChord.TryParse(chord, out _));
        [Theory]
        [InlineData("[keybindings]\n'Ctrl+Shift+A'='shell.about'\n'leftshift+control+A'='shell.about'", "duplicate-binding", 4, "keybindings.leftshift+control+A")]
        [InlineData("[taskbar.mouse]\n'group.leftshift+middle'='shell.about'\n'group.rightshift+middle'='shell.about'", "duplicate-binding", 4, "taskbar.mouse.group.rightshift+middle")]
        [InlineData("[keybindings]\n'Ctrl+A'=42", "invalid-action", 3, "keybindings.Ctrl+A")]
        [InlineData("[keybindings]\n'Ctrl+A'='cmd /c canary'", "invalid-action", 3, "keybindings.Ctrl+A")]
        [InlineData("[keybindings]\n'Ctrl+é'='shell.about'", "invalid-binding-key", 3, "$")]
        [InlineData("[taskbar.mouse]\n'task.right'='shell.about'", "invalid-binding-key", 3, "$")]
        [InlineData("[taskbar.mouse]\n'task.extra.left'='shell.about'", "invalid-binding-key", 3, "$")]
        [InlineData("[taskbar.mouse]\n'shortcut.middle'='shell.about'", "invalid-binding-key", 3, "$")]
        [InlineData("[keybindings.extra]\nA='shell.about'", "unknown-section", 2, "$")]
        [InlineData("extra=1", "unknown-key", 2, "$")]
        public void ErrorsNameTheCorrectSourceKey(string body, string code, int line, string key)
        {
            Assert.Null(Parse(body, out var error)); Assert.Equal(code, error.Code);
            Assert.Equal(line, error.Line); Assert.Equal(key, error.Key); Assert.True(error.Column > 0);
            Assert.DoesNotContain("canary", error.ToString());
        }
        [Theory]
        [InlineData("[keybindings]\n'Ctrl+A'='shell.about'", null)]
        [InlineData("[keybindings]\n'Ctrl+A'='window.activate'", "invalid-action-context")]
        [InlineData("[keybindings]\n'Ctrl+A'='required'", "invalid-action-context")]
        [InlineData("[keybindings]\n'Ctrl+A'='absent'", "unknown-action")]
        [InlineData("[taskbar.mouse]\n'task.middle'='window.activate'", null)]
        [InlineData("[taskbar.mouse]\n'group.middle'='window.activate'", "invalid-action-context")]
        [InlineData("[taskbar.mouse]\n'group.middle'='shell.about'", null)]
        [InlineData("[taskbar.mouse]\n'thumbnail.shift+middle'='window.activate'", null)]
        [InlineData("[taskbar.mouse]\n'shortcut.left'='catalog.launch'", null)]
        [InlineData("[taskbar.mouse]\n'task.left'='catalog.launch'", "invalid-action-context")]
        public void ContextValidationUsesOnlyRegisteredDescriptors(string body, string expected)
        {
            var error = BindingActionValidation.Validate(Parse(body), new Actions(), new HashSet<BindingChord>());
            Assert.Equal(expected, error?.Code);
        }
        [Theory]
        [InlineData("Win+LWin")][InlineData("Win+RWin")][InlineData("Ctrl+Escape")]
        public void ExplorerProgramsKeysRemainReserved(string chord)
        {
            var document = Parse($"[keybindings]\n'{chord}'='shell.about'");
            Assert.Equal("explorer-owned-binding", BindingActionValidation.Validate(document, new Actions(), new HashSet<BindingChord>()).Code);
        }
        [Theory]
        [InlineData("Ctrl+Alt+F10")]
        [InlineData("Win+Alt+D")]
        [InlineData("Win+S")]
        public void ExistingFeatureBindingsWinOverNewConflicts(string chord)
        {
            var settings = new Settings { PlanBMenuHotKey = new[] { "Ctrl", "Alt", "F10" }, EnableMenuExtraClock = true, EnableMenuExtraSearch = true };
            var document = Parse($"[keybindings]\n'{chord}'='shell.about'");
            var error = BindingActionValidation.Validate(document, new Actions(), BindingConfigurationCompiler.LegacyChords(settings));
            Assert.Equal("legacy-binding-conflict", error.Code); Assert.Equal("keybindings." + chord, error.Key);
            Assert.Equal(3, error.Line);
        }
        [Fact]
        public void AbsentDocumentPreservesCompanionFeatureGuards()
        {
            Assert.Same(BindingDocument.Default, BindingConfigurationCompiler.Compile(null, out _));
            Assert.Same(BindingDocument.Default, BindingConfigurationCompiler.Compile(new(Missing: true), out _));
            var settings = new Settings { TaskbarMiddleClick = 17, };
            settings.EnablePlanBMenuHotKey = settings.EnableMenuExtraClock = settings.EnableMenuExtraSearch = false;
            Assert.Empty(BindingConfigurationCompiler.LegacyChords(settings));
            Assert.Equal(17, settings.TaskbarMiddleClick);
            settings.EnablePlanBMenuHotKey = true;
            Assert.Single(BindingConfigurationCompiler.LegacyChords(settings));
        }
        [Theory]
        [InlineData("[keybindings]\n'Ctrl+A'='shell.about'\n'Ctrl+A'='shell.about'", "keybindings.Ctrl+A")]
        [InlineData("[taskbar.mouse]\n'group.middle'='shell.about'\n'group.middle'='shell.about'", "taskbar.mouse.group.middle")]
        [InlineData("[keybindings]\n'Budget-private-2026.xlsx'='shell.about'\n'Budget-private-2026.xlsx'='shell.about'", "$")]
        public void ExactDuplicatesUseOnlyValidatedSourceKeys(string body, string key)
        {
            Assert.Null(Parse(body, out var error)); Assert.Equal("invalid-toml", error.Code);
            Assert.Equal(4, error.Line); Assert.Equal(key, error.Key);
            Assert.DoesNotContain("Budget-private", error.ToString());
        }
        [Fact]
        public void FailedReadsAndAmbiguousDescriptorsFailClosed()
        {
            var failure = new ConfigurationDiagnostic("keybindings.toml", 2, 1, "$", "read-failed");
            Assert.Null(BindingConfigurationCompiler.Compile(new(Diagnostic: failure), out var error));
            Assert.Same(failure, error);
            var descriptor = new ActionDescriptor("shell.about", ActionScope.Shell, false, Array.Empty<ActionParameterSchema>());
            var actions = new Actions { Descriptors = new[] { descriptor, descriptor } };
            Assert.Equal("unknown-action", BindingActionValidation.Validate(Parse("[keybindings]\n'Ctrl+A'='shell.about'"),
                actions, new HashSet<BindingChord>()).Code);
            Assert.Null(BindingActionValidation.Validate(BindingDocument.Default, actions, new HashSet<BindingChord>()));
            Assert.Equal("taskbar.mouse.task.leftshift+left", BindingConfigurationCompiler.KnownKey(new[] { "taskbar", "mouse", "task.leftshift+left" }));
            Assert.Equal("schema", BindingConfigurationCompiler.KnownKey(new[] { "schema" }));
            Assert.Equal("$", BindingConfigurationCompiler.KnownKey(new[] { "taskbar", "mouse", "private" }));
        }
        [Fact]
        public void ExplicitFileCompilesButCannotApplyBeforeConsumerExists()
        {
            using var owner = new SettingsConfiguration(new Settings(), null, _ => throw new Exception("Unexpected save"));
            var files = new Dictionary<string, TomlReadResult> { ["keybindings.toml"] = DesktopTomlReader.Parse("keybindings.toml",
                Encoding.UTF8.GetBytes("schema=1\n[keybindings]\n'Ctrl+Alt+A'='shell.about'")) };
            var candidate = DesktopConfigurationCompiler.Compile(files, owner);
            Assert.True(candidate.Success); Assert.Single(candidate.Bindings.Entries); Assert.True(candidate.NeedsBindingConsumer);
            Assert.Equal("binding-consumer-unavailable", candidate.BindingDiagnostic.Code);
            Assert.False(candidate.Apply(owner).Applied);
            Assert.Throws<NotSupportedException>(() => ((IList<ConfiguredBinding>)candidate.Bindings.Entries).Clear());
        }
    }
}
