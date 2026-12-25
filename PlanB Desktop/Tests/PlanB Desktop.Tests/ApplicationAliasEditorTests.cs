// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class ApplicationAliasEditorTests
    {
        private sealed class Fixture : IDisposable
        {
            private readonly AppNameAliases previous = ApplicationAliases.Current;
            private readonly SettingsConfiguration settings = new(new Settings(), Array.Empty<string>(), _ =>
            {
            });
            internal AliasEditorSnapshot Snapshot;
            internal int Reads, Saves;
            internal AliasEditPlan Saved;
            internal bool Export;
            internal Func<AliasEditorSnapshot> ReadOverride;
            internal Func<AliasEditPlan, bool, AliasStoreResult> SaveOverride;
            internal Func<Task> Reload;
            internal ApplicationAliasEditor Editor;
            internal Fixture(string text = null, ApplicationDiscoveryInputs inputs = null, Func<string, CancellationToken, Task<ImageMetadata>> image = null, Func<IntPtr, CancellationToken, Task<WindowIdentitySnapshot>> window = null)
            {
                ApplicationAliases.Publish(AppNameAliases.Empty);
                Snapshot = Document(text);
                var service = new ApplicationDiscoveryService(inputs ?? new(catalog: _ => Task.FromResult<IReadOnlyList<ApplicationDiscoveryTarget>>(new[] { new ApplicationDiscoveryTarget(false, @"C:\First\Code.exe"), new ApplicationDiscoveryTarget(false, @"C:\Second\Other.exe") })), image ?? ((path, _) => Task.FromResult(new ImageMetadata(path.Substring(path.LastIndexOf('\\') + 1), "Studio", null, new(1, 2, 3, 4)))), (_, _) => Task.FromResult<AppNameInput>(null), window ?? ((_, _) => Task.FromResult<WindowIdentitySnapshot>(null)));
                Editor = new(service, _ =>
                {
                    Reads++;
                    return Task.FromResult(ReadOverride?.Invoke() ?? Snapshot);
                }, (_, plan, export, _) =>
                {
                    Saves++;
                    Saved = plan;
                    Export = export;
                    if (SaveOverride != null)
                        return Task.FromResult(SaveOverride(plan, export));
                    if (export)
                        return Task.FromResult(new AliasStoreResult(AliasEditStatus.Exported));
                    Snapshot = Document(plan.Bytes);
                    return Task.FromResult(new AliasStoreResult(plan.Status == AliasEditStatus.Unchanged ? AliasEditStatus.Unchanged : AliasEditStatus.Saved, Revision: Snapshot.Revision));
                }, settings, () => Reload?.Invoke() ?? Task.CompletedTask);
            }

            internal static AliasEditorSnapshot Document(string text) => Document(text == null ? null : Encoding.UTF8.GetBytes(text));
            internal static AliasEditorSnapshot Document(byte[] bytes)
            {
                var files = DesktopTomlReader.FileNames.ToDictionary(name => name, name => new TomlReadResult(Missing: true), StringComparer.Ordinal);
                if (bytes != null)
                    files["aliases.toml"] = DesktopTomlReader.Parse("aliases.toml", bytes);
                var aliases = AliasConfigurationCompiler.Compile(files["aliases.toml"], out var diagnostic);
                return new(bytes, "missing", aliases, new DesktopConfigurationSet(files), diagnostic);
            }

            internal async Task<AliasEditorRow> Discover()
            {
                await Editor.DiscoverAsync();
                return Editor.Rows.First(row => row.Key == "Code.exe");
            }

            internal void Select(AliasEditorRow row, string label = "Editor")
            {
                row.IsSelected = true;
                row.ProposedAlias = label;
                Editor.ConfirmChanges = true;
                Editor.ConfirmSharedNames = true;
            }

            public void Dispose()
            {
                Editor.Dispose();
                settings.Dispose();
                ApplicationAliases.Publish(previous);
            }
        }

        [Fact]
        public async Task DiscoveryIsExplicitReadOnlyRepeatableAndIncludesEditableShippedAliases()
        {
            using var f = new Fixture();
            Assert.Empty(f.Editor.Rows);
            Assert.Equal(0, f.Reads + f.Saves);
            var row = await f.Discover();
            Assert.Equal("Code", row.CurrentLabel);
            Assert.Equal(AppNameSource.ShippedExecutableAlias, row.CurrentSource);
            Assert.Equal("Code", row.ProposedAlias);
            Assert.False(row.IsSelected);
            Assert.False(f.Editor.CanApply);
            await f.Editor.DiscoverAsync();
            Assert.Equal(2, f.Reads);
            Assert.Equal(0, f.Saves);
            Assert.Equal(2, f.Editor.Rows.Count);
        }

        [Fact]
        public async Task OnlySelectedAndFreshlyConfirmedChangesPersist()
        {
            using var f = new Fixture();
            var row = await f.Discover();
            row.IsSelected = true;
            row.ProposedAlias = "Editor";
            f.Editor.Rows.Single(r => r.Key == "Other.exe").ProposedAlias = "Unselected";
            Assert.Equal("Editor", row.PreviewLabel);
            Assert.False(f.Editor.CanApply);
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(AliasEditorMessage.Confirm, f.Editor.Message);
            Assert.Equal(0, f.Saves);
            f.Editor.ConfirmChanges = true;
            Assert.True(f.Editor.CanApply);
            f.Reload = () =>
            {
                ApplicationAliases.Publish(f.Snapshot.Aliases);
                return Task.CompletedTask;
            };
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(AliasEditorMessage.Applied, f.Editor.Message);
            Assert.Equal("Editor", f.Saved.Aliases.Executables["Code.exe"]);
            Assert.False(f.Saved.Aliases.Executables.ContainsKey("Other.exe"));
            Assert.Equal("Unselected", f.Editor.Rows.Single(r => r.Key == "Other.exe").ProposedAlias);
            Assert.False(f.Editor.ConfirmChanges);
            Assert.False(row.IsSelected);
            Assert.Equal("Editor", row.CurrentLabel);
            Assert.Equal(AppNameSource.UserExecutableAlias, row.CurrentSource);
        }

        [Fact]
        public async Task ActualEditsSelectionAndResetInvalidateBothConfirmationsButNoOpSettersDoNot()
        {
            using var f = new Fixture();
            var row = await f.Discover();
            f.Select(row);
            row.ProposedAlias = "Editor";
            row.IsSelected = true;
            Assert.True(f.Editor.ConfirmChanges && f.Editor.ConfirmSharedNames);
            row.ProposedAlias = "Writer";
            Assert.False(f.Editor.ConfirmChanges || f.Editor.ConfirmSharedNames);
            f.Editor.ConfirmChanges = f.Editor.ConfirmSharedNames = true;
            row.IsSelected = false;
            Assert.False(f.Editor.ConfirmChanges || f.Editor.ConfirmSharedNames);
            row.IsSelected = true;
            f.Editor.ConfirmChanges = f.Editor.ConfirmSharedNames = true;
            f.Editor.ResetSelected();
            Assert.False(f.Editor.ConfirmChanges || f.Editor.ConfirmSharedNames);
            Assert.True(row.IsReset);
            Assert.Equal("Code", row.PreviewLabel);
            f.Editor.ConfirmChanges = f.Editor.ConfirmSharedNames = true;
            f.Editor.ResetSelected();
            Assert.True(f.Editor.ConfirmChanges && f.Editor.ConfirmSharedNames);
        }

        [Fact]
        public async Task UndoRestoresManualOverrideAndResetReturnsToShippedNameAfterSave()
        {
            using var f = new Fixture("# manual\nschema=1\n[aliases.exe]\n'Code.exe'='Manual'\n'Gone.exe'='Keep'");
            ApplicationAliases.Publish(f.Snapshot.Aliases);
            var row = await f.Discover();
            Assert.Equal("Manual", row.ProposedAlias);
            f.Select(row);
            await f.Editor.DiscoverAsync();
            Assert.Equal(AliasEditorMessage.Unsaved, f.Editor.Message);
            f.Editor.Undo();
            Assert.Equal("Manual", row.ProposedAlias);
            Assert.False(row.IsSelected);
            Assert.Equal(0, f.Saves);
            row.IsSelected = true;
            f.Editor.ResetSelected();
            Assert.Equal("Code", row.PreviewLabel);
            f.Editor.ConfirmChanges = true;
            f.Reload = () =>
            {
                ApplicationAliases.Publish(f.Snapshot.Aliases);
                return Task.CompletedTask;
            };
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(AliasEditorMessage.Applied, f.Editor.Message);
            Assert.False(f.Saved.Aliases.Executables.ContainsKey("Code.exe"));
            Assert.Equal("Keep", f.Saved.Aliases.Executables["Gone.exe"]);
            Assert.Equal("Code", row.CurrentLabel);
            Assert.Equal(AppNameSource.ShippedExecutableAlias, row.CurrentSource);
        }

        [Fact]
        public async Task NoOpAcceptKeepsConfirmationThroughValidationAndReportsUnchanged()
        {
            using var f = new Fixture("schema=1\n[aliases.exe]\n'Code.exe'='Editor'");
            var row = await f.Discover();
            row.IsSelected = true;
            f.Editor.ConfirmChanges = true;
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(1, f.Saves);
            Assert.Equal(AliasEditStatus.Unchanged, f.Saved.Status);
            Assert.Equal(AliasEditorMessage.Unchanged, f.Editor.Message);
        }

        [Fact]
        public async Task DuplicateLabelsAreVisibleAndSharedKeysNeedSeparateAcknowledgement()
        {
            var inputs = new ApplicationDiscoveryInputs(catalog: _ => Task.FromResult<IReadOnlyList<ApplicationDiscoveryTarget>>(new[] { new ApplicationDiscoveryTarget(false, @"C:\First\Code.exe"), new ApplicationDiscoveryTarget(false, @"C:\Second\Code.exe") }));
            using var f = new Fixture(inputs: inputs);
            var row = await f.Discover();
            Assert.All(f.Editor.Rows, r =>
            {
                Assert.True(r.RequiresSelection);
                Assert.Equal(2, r.AffectedTargets);
                Assert.Contains("(", r.Caption);
            });
            Assert.Equal(2, f.Editor.Rows.Select(r => r.Caption).Distinct().Count());
            row.IsSelected = true;
            row.ProposedAlias = "Editor";
            f.Editor.ConfirmChanges = true;
            Assert.False(f.Editor.CanApply);
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(AliasEditorMessage.SharedConfirm, f.Editor.Message);
            f.Editor.ConfirmSharedNames = true;
            Assert.True(f.Editor.CanApply);
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(1, f.Saves);
        }

        [Fact]
        public async Task OrphanBasenameOverrideWarnsWhenItAffectsSeveralDistinctAumids()
        {
            var inputs = new ApplicationDiscoveryInputs(active: _ => Task.FromResult<IReadOnlyList<IntPtr>>(new[] { (IntPtr)1, (IntPtr)2 }));
            // Pure policy captures cross-kind scope even where each child has its own key.
            var report = ApplicationDiscovery.Compile(new[] { new ApplicationDiscoveryObservation(new string ('1', 64), new("Example_abc!Draw", "Code.exe", "Draw"), ApplicationInventorySources.ActiveWindow), new ApplicationDiscoveryObservation(new string ('2', 64), new("Example_abc!Write", "Code.exe", "Write"), ApplicationInventorySources.ActiveWindow) }, includeKnown: true);
            Assert.Equal(2, report.ExecutableTargetCounts["Code.exe"]);
            using var f = new Fixture("schema=1\n[aliases.exe]\n'Code.exe'='Manual'", inputs, window: (handle, _) => Task.FromResult(new WindowIdentitySnapshot(1, 2, @"C:\Apps\Code.exe", new(handle == (IntPtr)1 ? "Example_abc!Draw" : "Example_abc!Write", "Code.exe", handle == (IntPtr)1 ? "Draw" : "Write"))));
            await f.Editor.DiscoverAsync();
            var row = f.Editor.Rows.Single(r => r.Key == "Code.exe");
            Assert.True(row.RequiresSelection);
            Assert.Equal(2, row.AffectedTargets);
        }

        [Theory]
        [InlineData(AliasEditStatus.Conflict, AliasEditorMessage.Conflict)]
        [InlineData(AliasEditStatus.Refused, AliasEditorMessage.Refused)]
        [InlineData(AliasEditStatus.ExportRequired, AliasEditorMessage.ExportRequired)]
        public async Task FailedSaveRetainsDraftAndClearOutcome(AliasEditStatus status, AliasEditorMessage message)
        {
            using var f = new Fixture();
            var row = await f.Discover();
            f.Select(row);
            f.SaveOverride = (_, _) => new(status, new("aliases.toml", 2, 3, "$", "alias-save-refused"));
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(message, f.Editor.Message);
            Assert.Equal("Editor", row.ProposedAlias);
            Assert.True(row.IsSelected);
            Assert.False(f.Editor.IsBusy);
            Assert.Equal(2, f.Editor.Diagnostic.Line);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ExternalSecondSaveCannotBeReportedAppliedBeforeOrDuringReload(bool duringReload)
        {
            using var f = new Fixture();
            var row = await f.Discover();
            f.Select(row);
            if (duringReload)
                f.Reload = () =>
                {
                    ApplicationAliases.Publish(f.Snapshot.Aliases);
                    f.Snapshot = Fixture.Document(Encoding.UTF8.GetString(f.Snapshot.Bytes) + "\n# external revision");
                    return Task.CompletedTask;
                };
            else
                f.SaveOverride = (plan, _) =>
                {
                    var attempted = Fixture.Document(plan.Bytes);
                    f.Snapshot = Fixture.Document("schema=1\n[aliases.exe]\n'Code.exe'='External'");
                    return new(AliasEditStatus.Saved, Revision: attempted.Revision);
                };
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(AliasEditorMessage.SavedChanged, f.Editor.Message);
            Assert.False(f.Editor.ConfirmChanges);
        }

        [Fact]
        public async Task ExportHasSeparateOutcomeAndNeverAppliesAliases()
        {
            using var f = new Fixture("schema=1\naliases={exe={'Code.exe'='Manual'}}");
            var row = await f.Discover();
            f.Select(row);
            Assert.False(f.Editor.CanApply);
            Assert.True(f.Editor.CanExport);
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(AliasEditorMessage.ExportRequired, f.Editor.Message);
            Assert.Equal(0, f.Saves);
            await f.Editor.SaveSelectedAsync(true);
            Assert.Equal(AliasEditorMessage.Exported, f.Editor.Message);
            Assert.True(f.Export);
            Assert.Equal("Manual", f.Snapshot.Aliases.Executables["Code.exe"]);
            Assert.Empty(ApplicationAliases.Current.Executables);
        }

        [Fact]
        public async Task InvalidInputAndMalformedOriginalNeverReachSave()
        {
            using (var f = new Fixture())
            {
                var row = await f.Discover();
                f.Select(row, @"C:\Private\Docs\Budget-private-2026.xlsx");
                Assert.False(f.Editor.CanApply);
                Assert.Equal(AliasEditorMessage.Invalid, f.Editor.Message);
                await f.Editor.SaveSelectedAsync();
                Assert.Equal(0, f.Saves);
                Assert.DoesNotContain("Private", f.Editor.Diagnostic.ToString());
            }

            using (var f = new Fixture("schema=2"))
            {
                await f.Editor.DiscoverAsync();
                Assert.Empty(f.Editor.Rows);
                Assert.Equal(AliasEditorMessage.Protected, f.Editor.Message);
            }
        }

        [Fact]
        public async Task OtherMalformedConfigurationPreventsEvenAValidAliasSave()
        {
            using var f = new Fixture();
            var files = f.Snapshot.Files.Files.ToDictionary(p => p.Key, p => p.Value);
            files["desktop.toml"] = DesktopTomlReader.Parse("desktop.toml", Encoding.UTF8.GetBytes("schema=2"));
            f.Snapshot = new(null, "missing", AppNameAliases.Empty, new DesktopConfigurationSet(files));
            var row = await f.Discover();
            f.Select(row);
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(AliasEditorMessage.Invalid, f.Editor.Message);
            Assert.Equal(0, f.Saves);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task MenuLateBindingUsesTheSameWholeSetGateBeforeAliasPersistence(bool ready, bool accepted)
        {
            using var f = new Fixture();
            var files = f.Snapshot.Files.Files.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
            files["menus.toml"] = DesktopTomlReader.Parse("menus.toml", Encoding.UTF8.GetBytes("schema=1\n[[menu]]\nid='tools'\nitems=['command:shell.about']"));
            f.Snapshot = new(f.Snapshot.Bytes, f.Snapshot.BackupRevision, f.Snapshot.Aliases, new DesktopConfigurationSet(files));
            using var binding = ready ? MenuConfigurationState.Bind(_ => accepted ? null : new("menus.toml", 4, 1, "$", "unbound-menu-reference")) : null;
            var row = await f.Discover(); f.Select(row);
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(ready && accepted ? 1 : 0, f.Saves);
            if (!ready || !accepted)
            {
                Assert.Equal(AliasEditorMessage.Invalid, f.Editor.Message);
                Assert.DoesNotContain("Editor", ApplicationAliases.Current.Executables.Values);
            }
        }

        [Fact]
        public async Task ReloadRejectionAndLateDiscoveryAfterDisposalAreBounded()
        {
            using var f = new Fixture();
            var row = await f.Discover();
            f.Select(row);
            f.Reload = () => throw new InvalidOperationException("private error");
            await f.Editor.SaveSelectedAsync();
            Assert.Equal(AliasEditorMessage.ReloadRejected, f.Editor.Message);
            Assert.Equal("Editor", f.Snapshot.Aliases.Executables["Code.exe"]);
            f.Editor.Dispose();
            await f.Editor.DiscoverAsync();
            await f.Editor.SaveSelectedAsync();
            ApplicationAliases.Publish(AppNameAliases.Empty);
            Assert.Equal(1, f.Saves);
        }

        [Fact]
        public async Task DisposedPendingDiscoveryCannotPublishRowsAndReadFailureIsOpaque()
        {
            var pending = new TaskCompletionSource<IReadOnlyList<ApplicationDiscoveryTarget>>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var f = new Fixture(inputs: new(catalog: _ => pending.Task)))
            {
                var operation = f.Editor.DiscoverAsync();
                Assert.True(f.Editor.IsBusy);
                f.Editor.Dispose();
                pending.SetResult(Array.Empty<ApplicationDiscoveryTarget>());
                await operation;
                Assert.Empty(f.Editor.Rows);
                Assert.Equal(0, f.Saves);
            }

            using (var f = new Fixture())
            {
                f.ReadOverride = () => throw new InvalidOperationException("private error");
                await f.Editor.DiscoverAsync();
                Assert.Equal(AliasEditorMessage.Refused, f.Editor.Message);
                Assert.Null(f.Editor.Diagnostic);
            }
        }

        [Fact]
        public async Task PartialInventoryCountsAreReportedWithoutDiagnosticsOrAutomaticSelection()
        {
            using var f = new Fixture(inputs: new(catalog: _ => throw new UnauthorizedAccessException("private"), registered: _ => Task.FromResult<IReadOnlyList<string>>(Enumerable.Range(0, 2049).Select(i => "Example_abc!App" + i).ToArray())));
            await f.Editor.DiscoverAsync();
            Assert.Equal(1, f.Editor.FailedSources);
            Assert.Equal(1, f.Editor.TruncatedSources);
            Assert.True(f.Editor.UnresolvedCount > 0);
            Assert.False(f.Editor.HasSelection);
            Assert.Null(f.Editor.Diagnostic);
        }

        [Fact]
        public async Task RowsAndStatusHaveOpaqueRepresentationsAndNoPublicKeyProperties()
        {
            using var f = new Fixture();
            var row = await f.Discover();
            Assert.Equal(nameof(AliasEditorRow), row.ToString());
            Assert.DoesNotContain("Code.exe", JsonSerializer.Serialize(row));
            Assert.DoesNotContain("C:\\", JsonSerializer.Serialize(row));
            Assert.DoesNotContain("Key", typeof(AliasEditorRow).GetProperties().Select(p => p.Name));
        }
    }
}
