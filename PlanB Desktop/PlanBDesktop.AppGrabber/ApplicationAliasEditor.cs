// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;

namespace PlanBDesktop.AppGrabber
{
    public enum AliasEditorMessage
    {
        Ready,
        Loading,
        Review,
        Invalid,
        Confirm,
        SharedConfirm,
        Unsaved,
        Protected,
        Conflict,
        Refused,
        ExportRequired,
        Exported,
        Unchanged,
        Saved,
        SavedChanged,
        Applied,
        ReloadRejected
    }

    public sealed class AliasEditorRow : INotifyPropertyChanged
    {
        private readonly ApplicationAliasEditor owner;
        internal readonly ApplicationAliasKind Kind;
        internal readonly string Key;
        internal readonly AppNameInput Input;
        internal readonly string Identity;
        internal int Ordinal;
        private string proposed;
        private bool selected, reset;
        private long currentRevision = -1, previewRevision = -1;
        private AppNameResult currentName;
        private string previewName;
        public event PropertyChangedEventHandler PropertyChanged;
        private AppNameResult CurrentName
        {
            get
            {
                if (currentName == null || currentRevision != ApplicationAliases.Revision)
                {
                    currentRevision = ApplicationAliases.Revision;
                    currentName = new AppNameResolver(genericLabel: owner.GenericLabel).Resolve(Input);
                }

                return currentName;
            }
        }

        public string CurrentLabel => CurrentName.Label;
        public AppNameSource CurrentSource => CurrentName.Source;
        public string Caption => owner.IsDuplicate(CurrentLabel) ? $"{CurrentLabel} ({Ordinal})" : CurrentLabel;
        public bool RequiresSelection { get; }
        public int AffectedTargets { get; }

        public string ProposedAlias
        {
            get => reset ? "" : proposed;
            set
            {
                if (proposed == value && !reset)
                    return;
                proposed = value;
                reset = false;
                Changed();
                owner.Edited();
            }
        }

        public bool IsSelected
        {
            get => selected;
            set
            {
                if (selected == value)
                    return;
                selected = value;
                Changed();
                owner.Edited();
            }
        }

        public bool IsReset => reset;

        public string PreviewLabel
        {
            get
            {
                if (previewName == null || previewRevision != owner.ViewRevision)
                {
                    previewRevision = owner.ViewRevision;
                    previewName = new AppNameResolver(owner.PreviewAliases, owner.GenericLabel).Resolve(Input).Label;
                }

                return previewName;
            }
        }

        internal AliasEditorRow(ApplicationAliasEditor owner, ApplicationAliasKind kind, string key, string identity, AppNameInput input, string proposed, bool ambiguous = false, int affected = 1)
        {
            this.owner = owner;
            Kind = kind;
            Key = key;
            Identity = identity;
            Input = input;
            this.proposed = proposed;
            RequiresSelection = ambiguous;
            AffectedTargets = affected;
        }

        internal AliasEdit Edit => new(Kind, Key, reset ? null : proposed);

        internal void MarkReset()
        {
            if (reset)
                return;
            reset = true;
            Changed(nameof(IsReset));
            owner.Edited();
        }

        internal void Restore(string value)
        {
            proposed = value;
            selected = reset = false;
            Refresh();
        }

        internal void Refresh()
        {
            foreach (string property in new[]
            {
                nameof(CurrentLabel),
                nameof(CurrentSource),
                nameof(Caption),
                nameof(ProposedAlias),
                nameof(IsSelected),
                nameof(IsReset),
                nameof(PreviewLabel)
            }

            )
                Changed(property);
        }

        private void Changed([CallerMemberName] string property = null) => PropertyChanged?.Invoke(this, new(property));
        public override string ToString() => nameof(AliasEditorRow);
    }

    // Transport-neutral editor operation. Settings and later CLI/export callers
    // share selection, grammar, preview, revision protection and save outcomes.
    public sealed class ApplicationAliasEditor : INotifyPropertyChanged, IDisposable
    {
        private readonly ApplicationDiscoveryService discovery;
        private readonly Func<CancellationToken, Task<AliasEditorSnapshot>> read;
        private readonly Func<AliasEditorSnapshot, AliasEditPlan, bool, CancellationToken, Task<AliasStoreResult>> save;
        private readonly SettingsConfiguration settings;
        private readonly Func<Task> reload;
        private readonly CancellationTokenSource stop = new();
        private long generation;
        private bool disposed, busy, confirmed, sharedConfirmed, suppress;
        private AliasEditorSnapshot snapshot;
        private AliasEditPlan plan;
        private Dictionary<string, int> duplicateNames = new(StringComparer.Ordinal);
        internal long ViewRevision { get; private set; }
        public ObservableCollection<AliasEditorRow> Rows { get; } = new();

        public event PropertyChangedEventHandler PropertyChanged;
        public AliasEditorMessage Message { get; private set; } = AliasEditorMessage.Ready;
        public ConfigurationDiagnostic Diagnostic { get; private set; }
        public bool IsBusy => busy;

        public bool ConfirmChanges
        {
            get => confirmed;
            set
            {
                confirmed = value;
                Notify();
                Notify(nameof(CanApply));
                Notify(nameof(CanExport));
            }
        }

        public bool ConfirmSharedNames
        {
            get => sharedConfirmed;
            set
            {
                sharedConfirmed = value;
                Notify();
                Notify(nameof(CanApply));
                Notify(nameof(CanExport));
            }
        }

        public bool HasSharedSelection => Rows.Any(row => row.IsSelected && row.RequiresSelection);
        public bool HasSelection => Rows.Any(row => row.IsSelected);
        public bool CanApply => !busy && HasSelection && confirmed && (!HasSharedSelection || sharedConfirmed) && plan?.Status is AliasEditStatus.Ready or AliasEditStatus.Unchanged;
        public bool CanExport => !busy && HasSelection && confirmed && (!HasSharedSelection || sharedConfirmed) && plan?.Aliases != null;
        public bool CanReset => !busy && HasSelection;
        public int UnresolvedCount { get; private set; }
        public int FailedSources { get; private set; }
        public int TruncatedSources { get; private set; }
        internal string GenericLabel { get; }
        internal AppNameAliases PreviewAliases => plan?.Aliases ?? ApplicationAliases.Current;

        internal bool IsDuplicate(string label) => duplicateNames.TryGetValue(label, out int count) && count > 1;
        public ApplicationAliasEditor(ApplicationDiscoveryService discovery, AliasEditorStore store, SettingsConfiguration settings, Func<Task> reload = null, string genericLabel = "Application") : this(discovery, (store ?? throw new ArgumentNullException(nameof(store))).ReadAsync, store.SaveAsync, settings, reload, genericLabel)
        {
        }

        internal ApplicationAliasEditor(ApplicationDiscoveryService discovery, Func<CancellationToken, Task<AliasEditorSnapshot>> read, Func<AliasEditorSnapshot, AliasEditPlan, bool, CancellationToken, Task<AliasStoreResult>> save, SettingsConfiguration settings, Func<Task> reload = null, string genericLabel = "Application")
        {
            this.discovery = discovery ?? throw new ArgumentNullException(nameof(discovery));
            this.read = read ?? throw new ArgumentNullException(nameof(read));
            this.save = save ?? throw new ArgumentNullException(nameof(save));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this.reload = reload;
            GenericLabel = genericLabel;
            ApplicationAliases.Changed += AliasesChanged;
        }

        public async Task DiscoverAsync()
        {
            if (disposed || busy)
                return;
            if (HasDraft())
            {
                Set(AliasEditorMessage.Unsaved);
                return;
            }

            long current = ++generation;
            SetBusy(true);
            Set(AliasEditorMessage.Loading);
            try
            {
                var next = await read(stop.Token);
                var found = await discovery.DiscoverAsync(stop.Token, AppNameAliases.Empty, includeKnown: true);
                if (disposed || current != generation)
                    return;
                snapshot = next;
                plan = null;
                confirmed = sharedConfirmed = false;
                Rows.Clear();
                if (snapshot.Diagnostic != null || snapshot.Aliases == null)
                {
                    Set(AliasEditorMessage.Protected, snapshot.Diagnostic);
                    return;
                }

                var identities = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in found.Suggestions)
                {
                    string key = AliasDocumentEditor.Identity(item.Kind, item.AliasKey);
                    identities.Add(key);
                    string proposed = new AppNameResolver(snapshot.Aliases, GenericLabel).Resolve(item.NamingInput ?? Input(item.Kind, item.AliasKey)).Label;
                    Rows.Add(new(this, item.Kind, item.AliasKey, item.Identity, item.NamingInput ?? Input(item.Kind, item.AliasKey), proposed, item.RequiresSelection, item.AliasTargetCount));
                }

                foreach (var item in snapshot.Aliases.Executables.Select(p => new AliasEdit(ApplicationAliasKind.Executable, p.Key, p.Value)).Concat(snapshot.Aliases.Aumids.Select(p => new AliasEdit(ApplicationAliasKind.Aumid, p.Key, p.Value))))
                    if (identities.Add(AliasDocumentEditor.Identity(item.Kind, item.Key)))
                    {
                        int affected = item.Kind == ApplicationAliasKind.Executable && found.ExecutableTargetCounts.TryGetValue(item.Key, out int count) ? count : 1;
                        Rows.Add(new(this, item.Kind, item.Key, AliasDocumentEditor.Identity(item.Kind, item.Key), Input(item.Kind, item.Key), item.Label, affected > 1, affected));
                    }

                int ordinal = 0;
                foreach (var row in Rows)
                    row.Ordinal = ++ordinal;
                UnresolvedCount = found.UnresolvedCount;
                FailedSources = found.FailedSources;
                TruncatedSources = found.TruncatedSources;
                Set(AliasEditorMessage.Review);
                Edited(false);
            }
            catch (OperationCanceledException)when (stop.IsCancellationRequested)
            {
            }
            catch
            {
                if (!disposed)
                    Set(AliasEditorMessage.Refused);
            }
            finally
            {
                if (!disposed && current == generation)
                    SetBusy(false);
            }
        }

        internal void Edited(bool invalidateConfirmation = true)
        {
            if (suppress || snapshot?.Aliases == null || disposed)
                return;
            if (invalidateConfirmation)
            {
                confirmed = sharedConfirmed = false;
                Notify(nameof(ConfirmChanges));
                Notify(nameof(ConfirmSharedNames));
            }

            plan = AliasDocumentEditor.Prepare(snapshot.Bytes, Rows.Where(row => row.IsSelected).Select(row => row.Edit));
            if (plan.Status == AliasEditStatus.Invalid)
                Set(AliasEditorMessage.Invalid, plan.Diagnostic);
            else if (plan.Status == AliasEditStatus.ExportRequired)
                Set(AliasEditorMessage.ExportRequired);
            else
                Set(AliasEditorMessage.Review);
            RefreshRows();
            Notify(nameof(HasSelection));
            Notify(nameof(HasSharedSelection));
            Notify(nameof(CanApply));
            Notify(nameof(CanExport));
            Notify(nameof(CanReset));
        }

        public void Undo()
        {
            if (busy || snapshot == null)
                return;
            suppress = true;
            foreach (var row in Rows)
                row.Restore(InitialProposal(row));
            suppress = false;
            confirmed = sharedConfirmed = false;
            Notify(nameof(ConfirmChanges));
            Notify(nameof(ConfirmSharedNames));
            Edited(false);
        }

        public void ResetSelected()
        {
            if (busy)
                return;
            bool changed = false;
            suppress = true;
            foreach (var row in Rows.Where(row => row.IsSelected && !row.IsReset))
            {
                row.MarkReset();
                changed = true;
            }

            suppress = false;
            if (changed)
                Edited();
        }

        public async Task SaveSelectedAsync(bool export = false)
        {
            if (disposed || busy || !HasSelection)
                return;
            Edited(false);
            if (!confirmed)
            {
                Set(AliasEditorMessage.Confirm);
                return;
            }

            if (HasSharedSelection && !sharedConfirmed)
            {
                Set(AliasEditorMessage.SharedConfirm);
                return;
            }

            if (plan?.Aliases == null)
                return;
            if (!export && plan.Status == AliasEditStatus.ExportRequired)
            {
                Set(AliasEditorMessage.ExportRequired);
                return;
            }

            if (!export)
            {
                var files = snapshot.Files.Files.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                if (plan.Bytes?.Length > 0)
                    files["aliases.toml"] = DesktopTomlReader.Parse("aliases.toml", plan.Bytes);
                var candidate = DesktopConfigurationCompiler.Compile(files, settings);
                if (!candidate.Success || candidate.NeedsMenuBinding)
                {
                    Set(AliasEditorMessage.Invalid, candidate.Diagnostic ?? new("menus.toml", 1, 1, "$", "menus-not-ready"));
                    return;
                }
            }

            long current = ++generation;
            var selectedRows = Rows.Where(row => row.IsSelected).ToArray();
            var untouchedRows = Rows.Where(row => !row.IsSelected && !row.IsReset && row.ProposedAlias == InitialProposal(row)).ToArray();
            var requested = plan;
            SetBusy(true);
            try
            {
                var result = await save(snapshot, requested, export, stop.Token);
                if (disposed || current != generation)
                    return;
                if (!result.Success)
                {
                    Set(result.Status == AliasEditStatus.Conflict ? AliasEditorMessage.Conflict : result.Status == AliasEditStatus.ExportRequired ? AliasEditorMessage.ExportRequired : AliasEditorMessage.Refused, result.Diagnostic);
                    return;
                }

                if (export)
                {
                    Set(AliasEditorMessage.Exported);
                    return;
                }

                Set(result.Status == AliasEditStatus.Unchanged ? AliasEditorMessage.Unchanged : AliasEditorMessage.Saved);
                var after = await read(stop.Token);
                if (disposed || current != generation)
                    return;
                if (after.Diagnostic != null || after.Aliases == null || after.Revision != result.Revision || !AliasDocumentEditor.Same(after.Aliases, requested.Aliases))
                {
                    confirmed = sharedConfirmed = false;
                    Set(AliasEditorMessage.SavedChanged, after.Diagnostic);
                    NotifyAll();
                    return;
                }

                snapshot = after;
                suppress = true;
                foreach (var row in selectedRows.Concat(untouchedRows))
                    row.Restore(InitialProposal(row));
                suppress = false;
                confirmed = sharedConfirmed = false;
                if (result.Status != AliasEditStatus.Unchanged && reload != null)
                {
                    try
                    {
                        await reload().WaitAsync(stop.Token);
                    }
                    catch (OperationCanceledException)when (stop.IsCancellationRequested)
                    {
                        return;
                    }
                    catch
                    {
                        if (!disposed)
                            Set(AliasEditorMessage.ReloadRejected);
                    }
                }

                if (disposed || current != generation)
                    return;
                if (result.Status != AliasEditStatus.Unchanged && Message != AliasEditorMessage.ReloadRejected)
                {
                    // A watcher can supersede the requested reload. Saved is an
                    // honest pending state until both application and file agree.
                    var deadline = System.Diagnostics.Stopwatch.StartNew();
                    while (reload != null && !AliasDocumentEditor.Same(requested.Aliases, ApplicationAliases.Current) && deadline.Elapsed < TimeSpan.FromSeconds(2))
                        await Task.Delay(25, stop.Token);
                    var latest = await read(stop.Token);
                    if (disposed || current != generation)
                        return;
                    if (latest.Diagnostic != null || latest.Revision != result.Revision)
                    {
                        Set(AliasEditorMessage.SavedChanged, latest.Diagnostic);
                        NotifyAll();
                        return;
                    }

                    if (AliasDocumentEditor.Same(requested.Aliases, ApplicationAliases.Current))
                        Set(AliasEditorMessage.Applied);
                }

                NotifyAll();
            }
            catch (OperationCanceledException)when (stop.IsCancellationRequested)
            {
            }
            catch
            {
                if (!disposed)
                    Set(AliasEditorMessage.Refused);
            }
            finally
            {
                if (!disposed && current == generation)
                    SetBusy(false);
            }
        }

        private void AliasesChanged(object sender, EventArgs args)
        {
            if (disposed)
                return;
            RefreshRows();
        }

        private string InitialProposal(AliasEditorRow row) => new AppNameResolver(snapshot?.Aliases ?? AppNameAliases.Empty, GenericLabel).Resolve(row.Input).Label;
        private void RefreshRows()
        {
            ViewRevision++;
            duplicateNames = Rows.GroupBy(row => row.CurrentLabel, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
            foreach (var row in Rows)
                row.Refresh();
        }

        private bool HasDraft() => Rows.Any(row => row.IsSelected || row.IsReset || row.ProposedAlias != InitialProposal(row));
        private static AppNameInput Input(ApplicationAliasKind kind, string key) => kind == ApplicationAliasKind.Executable ? new(ExecutableLeaf: key) : new(ExactAumid: key);
        private void Set(AliasEditorMessage message, ConfigurationDiagnostic diagnostic = null)
        {
            Message = message;
            Diagnostic = diagnostic;
            Notify(nameof(Message));
            Notify(nameof(Diagnostic));
        }

        private void SetBusy(bool value)
        {
            busy = value;
            NotifyAll();
        }

        private void NotifyAll()
        {
            foreach (string name in new[]
            {
                nameof(IsBusy),
                nameof(CanApply),
                nameof(CanExport),
                nameof(CanReset),
                nameof(HasSelection),
                nameof(HasSharedSelection),
                nameof(ConfirmChanges),
                nameof(ConfirmSharedNames),
                nameof(UnresolvedCount),
                nameof(FailedSources),
                nameof(TruncatedSources)
            }

            )
                Notify(name);
        }

        private void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new(name));
        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            ++generation;
            stop.Cancel();
            ApplicationAliases.Changed -= AliasesChanged;
        }
    }
}
