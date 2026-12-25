// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;

namespace PlanBDesktop.Common
{
    public readonly record struct OverrideValue<T>(T Value, int Line = 1, int Column = 1);

    // Typed compiler input for desktop.toml. No parser, file reader or watcher is
    // owned here. Null fields are absent, rather than explicit default values.
    public sealed record DesktopOverrides(
        OverrideValue<AppBarEdge>? MenuPosition = null,
        OverrideValue<bool>? MenuAutoHide = null,
        OverrideValue<AppBarEdge>? TaskbarPosition = null,
        OverrideValue<bool>? TaskbarAutoHide = null,
        OverrideValue<bool>? Labels = null,
        OverrideValue<IconSize>? IconSize = null,
        OverrideValue<TaskGroupingMode>? Grouping = null,
        OverrideValue<bool>? Thumbnails = null);

    public enum SettingsOrigin { BuiltIn, SettingsJson, TomlOverride, Derived }
    public sealed record SettingsProvenance(SettingsOrigin Origin, string Key, int? Line = null, int? Column = null);
    public enum SettingsChangeStatus { Applied, Owned, Conflict, Invalid, Busy, Disposed, Failed }
    public readonly record struct SettingsChangeResult(SettingsChangeStatus Status, string Key = null)
    {
        public bool Applied => Status == SettingsChangeStatus.Applied;
    }

    public sealed class PreferenceEditEventArgs(string property, SettingsChangeResult result, IEnumerable<string> affected = null) : EventArgs
    {
        public string Property { get; } = property;
        public SettingsChangeResult Result { get; } = result;
        public IReadOnlyList<string> Properties { get; } = Array.AsReadOnly((affected ?? Array.Empty<string>()).Append(property).Distinct(StringComparer.Ordinal).ToArray());
    }

    // One application-lifetime owner for the stable Settings object used by WPF
    // and existing services. Only detached base preferences reach the safe writer.
    public sealed class SettingsConfiguration : IDisposable
    {
        private static readonly PropertyInfo[] Properties = typeof(Settings).GetProperties()
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0).ToArray();
        private readonly Settings effective;
        private readonly Action<Settings> save;
        private readonly HashSet<string> preferenceKeys;
        private Settings preferences;
        private Dictionary<string, (object Value, SettingsProvenance Source)> overrides = new(StringComparer.Ordinal);
        private Dictionary<string, SettingsProvenance> provenance = new(StringComparer.Ordinal);
        private bool applying;
        private bool disposed;
        internal SettingsTransition Transition { get; set; }
        internal bool IsApplying => applying;
        internal DesktopOverrides CurrentOverrides { get; private set; } = new();
        internal DesktopConfigurationCandidate PendingStartupCandidate { get; set; }
        internal bool CompletingStartup { get; private set; }
        internal Action<ConfigurationDiagnostic> StartupDiagnostic { get; set; }

        public Settings Effective => effective;
        public FeatureSettings Snapshot => FeatureSettings.Capture(effective);
        public SettingsChangeResult LastEdit { get; private set; }
        public event EventHandler OwnershipChanged;
        // Presentation refresh is independent of native PropertyChanged participants.
        public event EventHandler<PreferenceEditEventArgs> PreferenceEditCompleted;

        public SettingsConfiguration(Settings settings, IEnumerable<string> loadedProperties, Action<Settings> savePreferences)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(savePreferences);
            effective = settings;
            save = savePreferences;
            preferences = Clone(settings);
            preferenceKeys = new(loadedProperties ?? Array.Empty<string>(), StringComparer.Ordinal);
            settings.AttachConfiguration(this);
            RebuildProvenance(preferences);
        }

        public SettingsProvenance GetProvenance(string propertyName) =>
            propertyName != null && provenance.TryGetValue(propertyName, out var source) ? source : null;

        public bool IsOwned(string propertyName) => GetProvenance(propertyName)?.Origin is SettingsOrigin.TomlOverride or SettingsOrigin.Derived;

        // A detached read model: callers cannot mutate the persisted preference
        // object or accidentally serialize derived effective values through it.
        public FeatureSettings PreferenceSnapshot => FeatureSettings.Capture(preferences);

        public SettingsChangeResult Apply(DesktopOverrides input)
            => Apply(input, null, null, null);

        private SettingsChangeResult Apply(DesktopOverrides input, Action stage, Action restore, IEnumerable<SettingsNotification> final)
        {
            if (disposed) return new(SettingsChangeStatus.Disposed);
            if (applying) return new(SettingsChangeStatus.Busy);
            var next = CreateValues(input);
            var result = Compile(preferences, next, out var candidate);
            if (!result.Applied) return result;
            var prior = overrides;
            overrides = next;
            if (!Publish(candidate, stage, restore, final))
            {
                overrides = prior;
                return new(Transition?.Deferred == true ? SettingsChangeStatus.Busy : SettingsChangeStatus.Failed);
            }
            CurrentOverrides = input ?? new();
            return new(SettingsChangeStatus.Applied);
        }

        internal ConfigurationDiagnostic CompleteStartupCandidate()
        {
            var candidate = PendingStartupCandidate;
            PendingStartupCandidate = null;
            if (candidate == null) return null;
            CompletingStartup = true;
            ConfigurationDiagnostic error;
            try
            {
                error = candidate.BindingDiagnostic ?? MenuConfigurationState.Validate(candidate.Menus);
                if (error == null && !ApplyCandidate(candidate).Applied)
                {
                    string code = Transition?.LastFailure?.Code ?? "configuration-apply-failed";
                    var bindingFailure = BindingConfigurationState.ApplicationFailure;
                    error = bindingFailure != null ? bindingFailure with { Code = code == "configuration-rollback-failed" ? code : bindingFailure.Code } :
                        Transition?.LastFailure?.Property == "$bars" && candidate.Bars?.Explicit == true ? candidate.BarDiagnostic(code) :
                        Transition?.LastFailure?.Property == "$menus" && candidate.Menus != null && !ReferenceEquals(candidate.Menus, MenuDocument.Default) ? new("menus.toml", 1, 1, "$", code) :
                        LocateApplyFailure(candidate.Overrides, Transition?.LastFailure ?? new(null, code));
                }
                StartupDiagnostic?.Invoke(error);
                if (error != null) RuleConfigurationState.Prepare(null);
            }
            finally { CompletingStartup = false; }
            return error;
        }

        internal SettingsChangeResult ApplyCandidate(DesktopConfigurationCandidate candidate)
        {
            if (!candidate.Success || candidate.BindingDiagnostic != null || MenuConfigurationState.Validate(candidate.Menus ?? MenuDocument.Default) != null)
                return new(SettingsChangeStatus.Invalid);
            BindingConfigurationState.BeginApply();
            var priorAliases = ApplicationAliases.Current;
            var priorMenus = MenuConfigurationState.Current;
            var priorBars = BarConfigurationState.Current;
            var priorBindings = BindingConfigurationState.Current;
            var priorRules = RuleConfigurationState.Current;
            var priorAppearance = AppearanceConfigurationState.Current;
            bool aliasesChanged = false;
            var originalTransition = Transition;
            Transition ??= new SettingsTransition();
            try
            {
                return Apply(candidate.Overrides,
                    () => { aliasesChanged = ApplicationAliases.Stage(candidate.Aliases); MenuConfigurationState.Stage(candidate.Menus); BarConfigurationState.Stage(candidate.Bars); BindingConfigurationState.Stage(candidate.Bindings); RuleConfigurationState.Stage(candidate.Rules); AppearanceConfigurationState.Stage(candidate.Appearance); },
                    () => { ApplicationAliases.Stage(priorAliases); MenuConfigurationState.Stage(priorMenus); BarConfigurationState.Stage(priorBars); BindingConfigurationState.Stage(priorBindings); RuleConfigurationState.Stage(priorRules); AppearanceConfigurationState.Stage(priorAppearance);
                        // The pending privacy fence predates native publication.
                        // Restore it even if an earlier participant failed before
                        // the normal rules notification was attempted.
                        foreach (var notice in RuleConfigurationState.Notifications()) notice.Run(Effective); },
                    new[] { new SettingsNotification("$aliases", (_, _) => { if (aliasesChanged) ApplicationAliases.Notify(); }) }
                        .Concat(MenuConfigurationState.Notifications()).Concat(BarConfigurationState.Notifications()).Concat(BindingConfigurationState.Notifications()).Concat(RuleConfigurationState.Notifications()).Concat(AppearanceConfigurationState.Notifications()));
            }
            finally { Transition = originalTransition; }
        }

        // The file compiler and application share exactly the same legacy
        // policies. Preflight cannot publish events, ownership or preferences.
        internal SettingsChangeResult Validate(DesktopOverrides input, out FeatureSettings snapshot)
        {
            snapshot = null;
            if (disposed) return new(SettingsChangeStatus.Disposed);
            if (applying) return new(SettingsChangeStatus.Busy);
            var result = Compile(preferences, CreateValues(input), out var candidate);
            if (result.Applied) snapshot = FeatureSettings.Capture(candidate);
            return result;
        }

        private static Dictionary<string, (object Value, SettingsProvenance Source)> CreateValues(DesktopOverrides input)
        {
            var next = new Dictionary<string, (object Value, SettingsProvenance Source)>(StringComparer.Ordinal);
            input ??= new();
            Add(next, nameof(Settings.MenuBarEdge), "menubar.position", input.MenuPosition);
            Add(next, nameof(Settings.TaskbarEdge), "taskbar.position", input.TaskbarPosition);
            Add(next, nameof(Settings.TaskbarMode), "taskbar.autohide", input.TaskbarAutoHide);
            Add(next, nameof(Settings.EnableMenuBarAutoHide), "menubar.autohide", input.MenuAutoHide);
            Add(next, nameof(Settings.ShowTaskbarLabels), "taskbar.labels", input.Labels);
            Add(next, nameof(Settings.TaskbarIconSize), "taskbar.icon_size", input.IconSize);
            Add(next, nameof(Settings.TaskbarGroupingStyle), "taskbar.grouping", input.Grouping);
            Add(next, nameof(Settings.EnableTaskbarThumbnails), "taskbar.thumbnails", input.Thumbnails);
            return next;
        }

        private static void Add<T>(Dictionary<string, (object, SettingsProvenance)> target,
            string property, string key, OverrideValue<T>? item) where T : struct
        {
            if (item is { } value)
                target.Add(property, (value.Value, new(SettingsOrigin.TomlOverride, key, value.Line, value.Column)));
        }

        private static SettingsChangeResult Compile(Settings basis,
            Dictionary<string, (object Value, SettingsProvenance Source)> values, out Settings candidate)
        {
            candidate = Clone(basis);
            var bars = BarSettings.Capture(basis);
            foreach (var (property, item) in values)
            {
                if (item.Source.Line < 1 || item.Source.Column < 1) return new(SettingsChangeStatus.Invalid, item.Source.Key);
                object value = item.Value;
                if (property is nameof(Settings.MenuBarEdge) or nameof(Settings.TaskbarEdge))
                {
                    if (value is not (AppBarEdge.Top or AppBarEdge.Bottom)) return new(SettingsChangeStatus.Invalid, item.Source.Key);
                }
                else if (property == nameof(Settings.TaskbarIconSize))
                {
                    if (value is not (IconSize.Small or IconSize.Medium or IconSize.Large)) return new(SettingsChangeStatus.Invalid, item.Source.Key);
                }
                else if (property == nameof(Settings.TaskbarGroupingStyle))
                {
                    if (!Enum.IsDefined((TaskGroupingMode)value)) return new(SettingsChangeStatus.Invalid, item.Source.Key);
                    value = (int)(TaskGroupingMode)value;
                }
                else if (property == nameof(Settings.TaskbarMode))
                    value = (bool)value ? 2 : (basis.TaskbarMode == 2 ? 0 : basis.TaskbarMode);
                switch (property)
                {
                    case nameof(Settings.MenuBarEdge): bars = bars with { MenuEdge = (AppBarEdge)value }; break;
                    case nameof(Settings.TaskbarEdge): bars = bars with { TaskbarEdge = (AppBarEdge)value }; break;
                    case nameof(Settings.TaskbarMode): bars = bars with { TaskbarMode = new((int)value) }; break;
                    case nameof(Settings.EnableMenuBarAutoHide): bars = bars with { MenuAutoHide = (bool)value }; break;
                    default: Property(property).SetValue(candidate, value); break;
                }
            }
            bars = BarSettingsPolicy.Resolve(bars, values.TryGetValue(nameof(Settings.EnableMenuBarAutoHide), out var menu) && (bool)menu.Value);
            candidate.SetBarPreferences(bars);
            // Legacy policy may derive a dependent value. Explicit requests must
            // all survive it; otherwise reject the whole candidate before publish.
            foreach (var (property, item) in values)
            {
                bool matches = property == nameof(Settings.TaskbarMode)
                    ? BarPlacement.TaskbarAutoHides(candidate.TaskbarMode) == (bool)item.Value
                    : Same(Property(property).GetValue(candidate), property == nameof(Settings.TaskbarGroupingStyle)
                        ? (int)(TaskGroupingMode)item.Value : item.Value);
                if (!matches) return new(SettingsChangeStatus.Conflict, item.Source.Key);
            }
            return new(SettingsChangeStatus.Applied);
        }

        internal bool RouteEdit(string propertyName, object value)
        {
            if (applying) { LastEdit = new(SettingsChangeStatus.Busy, propertyName); return true; }
            if (overrides.Count == 0 && Transition == null) return false; // original path without a live coordinator
            if (IsOwned(propertyName)) return Reject(SettingsChangeStatus.Owned, propertyName);
            if (Transition?.DeferEdit != null && !Transition.Ready())
            {
                Transition.DeferEdit(propertyName, value is Array array ? array.Clone() : value);
                LastEdit = new(SettingsChangeStatus.Busy, propertyName);
                return true;
            }
            Transition?.CancelDeferredEdit?.Invoke(propertyName);
            var property = Property(propertyName);
            // Refuse related changes that would evict an explicit or derived
            // value via a legacy setter side effect (for example an edge edit).
            var requested = Clone(effective);
            property.SetValue(requested, value);
            if (provenance.Any(p => IsOwned(p.Key) && !Same(Property(p.Key).GetValue(effective), Property(p.Key).GetValue(requested))))
                return Reject(SettingsChangeStatus.Conflict, propertyName);
            var next = Clone(preferences);
            property.SetValue(next, value);
            if (provenance.Any(p => IsOwned(p.Key) && !Same(Property(p.Key).GetValue(preferences), Property(p.Key).GetValue(next))))
                return Reject(SettingsChangeStatus.Conflict, propertyName);
            var result = Compile(next, overrides, out var candidate);
            if (!result.Applied || !Same(property.GetValue(candidate), property.GetValue(requested)))
                return Reject(SettingsChangeStatus.Conflict, propertyName);
            if (Same(property.GetValue(preferences), property.GetValue(next)))
            { CompleteEdit(SettingsChangeStatus.Applied, propertyName); return true; }
            var priorPreferences = preferences;
            var priorKeys = new HashSet<string>(preferenceKeys, StringComparer.Ordinal);
            foreach (var p in Properties.Where(p => !Same(p.GetValue(preferences), p.GetValue(next)))) preferenceKeys.Add(p.Name);
            preferences = next;
            if (!Publish(candidate))
            {
                preferences = priorPreferences;
                preferenceKeys.Clear();
                preferenceKeys.UnionWith(priorKeys);
                CompleteEdit(Transition?.Deferred == true ? SettingsChangeStatus.Busy : SettingsChangeStatus.Failed, propertyName,
                    Properties.Where(p => !Same(p.GetValue(effective), p.GetValue(candidate))).Select(p => p.Name));
                return true;
            }
            save(Clone(preferences));
            CompleteEdit(SettingsChangeStatus.Applied, propertyName);
            return true;
        }

        private bool Reject(SettingsChangeStatus status, string propertyName)
        {
            CompleteEdit(status, propertyName);
            return true;
        }

        private void CompleteEdit(SettingsChangeStatus status, string propertyName, IEnumerable<string> affected = null)
        {
            LastEdit = new(status, propertyName);
            var edit = new PreferenceEditEventArgs(propertyName, LastEdit, affected);
            // The restored preference/provenance snapshot is already visible.
            // A presentation/reporting exception cannot undo a native commit or
            // prevent another view from refreshing. No native listeners run here.
            foreach (EventHandler<PreferenceEditEventArgs> handler in PreferenceEditCompleted?.GetInvocationList() ?? Array.Empty<Delegate>())
                try { handler(this, edit); } catch { }
        }

        internal static ConfigurationDiagnostic LocateApplyFailure(DesktopOverrides input, SettingsTransitionFailure failure)
        {
            var values = CreateValues(input);
            // Only a known failed participant and a present override establish
            // a source location. Removal/preflight failures have no file to edit.
            var source = failure?.Property != null && values.TryGetValue(failure.Property, out var item) ? item.Source : null;
            return new(source == null ? null : "desktop.toml", source?.Line ?? 0, source?.Column ?? 0,
                source?.Key ?? "$", failure?.Code ?? "configuration-apply-failed");
        }

        internal void PreferenceChanged(string propertyName)
        {
            if (applying || disposed) return;
            // This path is used only without overrides, preserving the original
            // dependency-first save/notification order for ordinary profiles.
            preferences = Clone(effective);
            preferenceKeys.Add(propertyName);
            RebuildProvenance(effective);
            save(Clone(preferences));
            LastEdit = new(SettingsChangeStatus.Applied);
        }

        private bool Publish(Settings candidate, Action stage = null, Action restore = null, IEnumerable<SettingsNotification> final = null)
        {
            var previous = Clone(effective);
            var previousProvenance = provenance;
            applying = true;
            try
            {
                if (Transition != null && !Transition.Execute(effective, candidate, () => { ApplyValues(candidate); stage?.Invoke(); }, () =>
                    { ApplyValues(previous); provenance = previousProvenance; restore?.Invoke(); },
                    (OwnershipChanged?.GetInvocationList() ?? Array.Empty<Delegate>()).Select(handler =>
                        new SettingsNotification("$ownership", (_, _) => ((EventHandler)handler)(this, EventArgs.Empty)))
                        .Concat(final ?? Array.Empty<SettingsNotification>()))) return false;
                if (Transition == null) ApplyValues(candidate);
            }
            finally { applying = false; }
            if (Transition == null) OwnershipChanged?.Invoke(this, EventArgs.Empty);
            return true;

            void ApplyValues(Settings values)
            {
                // Bar fields need a canonical transition as well as a canonical
                // final state. Temporarily disable menu auto-hide before edges.
                if (effective.EnableMenuBarAutoHide && (effective.MenuBarEdge != values.MenuBarEdge || effective.TaskbarEdge != values.TaskbarEdge))
                    effective.ApplyConfigurationValue(nameof(Settings.EnableMenuBarAutoHide), false);
                foreach (var property in Properties.Where(p => p.Name != nameof(Settings.EnableMenuBarAutoHide)))
                    if (!Same(property.GetValue(effective), property.GetValue(values)))
                        effective.ApplyConfigurationValue(property.Name, property.GetValue(values));
                effective.ApplyConfigurationValue(nameof(Settings.EnableMenuBarAutoHide), values.EnableMenuBarAutoHide);
                if (ReferenceEquals(values, candidate)) RebuildProvenance(values);
            }
        }

        private void RebuildProvenance(Settings candidate)
        {
            provenance = Properties.ToDictionary(p => p.Name,
                p => new SettingsProvenance(preferenceKeys.Contains(p.Name) ? SettingsOrigin.SettingsJson : SettingsOrigin.BuiltIn, p.Name), StringComparer.Ordinal);
            foreach (var p in Properties.Where(p => !overrides.ContainsKey(p.Name) && !Same(p.GetValue(preferences), p.GetValue(candidate))))
            {
                var cause = p.Name == nameof(Settings.TaskbarEdge)
                    ? overrides[nameof(Settings.EnableMenuBarAutoHide)].Source
                    : overrides.First(item => item.Key switch
                    {
                        nameof(Settings.MenuBarEdge) => !Same(preferences.MenuBarEdge, item.Value.Value),
                        nameof(Settings.TaskbarEdge) => !Same(preferences.TaskbarEdge, item.Value.Value),
                        nameof(Settings.TaskbarMode) => BarPlacement.TaskbarAutoHides(preferences.TaskbarMode) != (bool)item.Value.Value,
                        _ => false
                    }).Value.Source;
                provenance[p.Name] = cause with { Origin = SettingsOrigin.Derived };
            }
            foreach (var (property, item) in overrides) provenance[property] = item.Source;
        }

        private static PropertyInfo Property(string name) => Properties.First(p => p.Name == name);
        private static Settings Clone(Settings settings) => settings.CopyPreferences();
        private static bool Same(object left, object right) => left is Array a && right is Array b
            ? a.Cast<object>().SequenceEqual(b.Cast<object>()) : Equals(left, right);

        public void Dispose()
        {
            if (disposed) return;
            if (applying) throw new InvalidOperationException("Configuration is publishing.");
            overrides.Clear();
            Publish(Clone(preferences));
            effective.AttachConfiguration(null);
            disposed = true;
            OwnershipChanged = null;
            PreferenceEditCompleted = null;
        }
    }
}
