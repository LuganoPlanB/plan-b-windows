// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Common
{
    [Flags]
    public enum ApplicationInventorySources { Catalog = 1, RegisteredPackage = 2, ActiveWindow = 4 }
    public enum ApplicationAliasKind { Executable, Aumid }

    // Transport identity is deliberately separate from the only display value,
    // Label. Tokens identify exact targets without retaining private image paths.
    public sealed class ApplicationAliasSuggestion
    {
        public string Identity { get; }
        public ApplicationAliasKind Kind { get; }
        public string AliasKey { get; }
        public string Label { get; }
        public AppNameSource NameSource { get; }
        public ApplicationInventorySources InventorySources { get; }
        public int AliasTargetCount { get; }
        public int LabelTargetCount { get; }
        public bool ConflictingMetadata { get; }
        internal AppNameInput NamingInput { get; }
        public bool RequiresSelection => AliasTargetCount > 1 || LabelTargetCount > 1 || ConflictingMetadata;
        internal ApplicationAliasSuggestion(string identity, ApplicationAliasKind kind, string key, AppNameResult name,
            ApplicationInventorySources sources, int aliasTargets, int labelTargets, bool conflict, AppNameInput input = null)
        {
            Identity = identity; Kind = kind; AliasKey = key; Label = name.Label; NameSource = name.Source;
            InventorySources = sources; AliasTargetCount = aliasTargets; LabelTargetCount = labelTargets; ConflictingMetadata = conflict;
            NamingInput = input;
        }
        public override string ToString() => nameof(ApplicationAliasSuggestion);
    }

    public sealed class ApplicationDiscoveryReport
    {
        public IReadOnlyList<ApplicationAliasSuggestion> Suggestions { get; }
        public int UnresolvedCount { get; }
        public int KnownAliasCount { get; }
        public int CollisionCount => Suggestions.Count(s => s.RequiresSelection);
        public int FailedSources { get; }
        public int TruncatedSources { get; }
        internal IReadOnlyDictionary<string,int> ExecutableTargetCounts { get; }
        internal ApplicationDiscoveryReport(IEnumerable<ApplicationAliasSuggestion> suggestions, int unresolved, int known, int failed, int truncated, IReadOnlyDictionary<string,int> executableTargets = null)
        {
            Suggestions = Array.AsReadOnly(suggestions.ToArray()); UnresolvedCount = unresolved;
            KnownAliasCount = known; FailedSources = failed; TruncatedSources = truncated;
            ExecutableTargetCounts = executableTargets ?? new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        }
        public override string ToString() => nameof(ApplicationDiscoveryReport);
    }

    // Only adapters create observations. Raw targets, shortcut text, HWNDs, PIDs
    // and window text are excluded from this policy and from every output record.
    internal sealed record ApplicationDiscoveryObservation(string Identity, AppNameInput Metadata,
        ApplicationInventorySources Source, bool Available = true)
    {
        public override string ToString() => nameof(ApplicationDiscoveryObservation);
    }

    internal static class ApplicationDiscovery
    {
        internal const int MaximumSourceItems = 2048;
        private sealed record Choice(string Identity, ApplicationAliasKind Kind, string Key, AppNameResult Name,
            ApplicationInventorySources Sources, bool Conflict, AppNameInput Input);

        internal static ApplicationDiscoveryReport Compile(IEnumerable<ApplicationDiscoveryObservation> observations,
            AppNameAliases knownAliases = null, int failedSources = 0, int truncatedSources = 0, bool includeKnown = false)
        {
            ArgumentNullException.ThrowIfNull(observations);
            knownAliases ??= AppNameAliases.Empty;
            // Explicit empty aliases bypass the live application snapshot. This
            // pass discovers automatic metadata names, never user-authored names.
            var resolver = new AppNameResolver(AppNameAliases.Empty);
            var valid = new List<(ApplicationDiscoveryObservation Item, string Key, ApplicationAliasKind Kind)>();
            int unresolved = 0, known = 0;
            foreach (var item in observations)
            {
                if (item?.Metadata == null || item.Identity?.Length != 64 || item.Identity.Any(c => !char.IsAsciiHexDigit(c)) ||
                    item.Source == 0 || (item.Source & ~(ApplicationInventorySources.Catalog | ApplicationInventorySources.RegisteredPackage | ApplicationInventorySources.ActiveWindow)) != 0)
                { unresolved++; continue; }
                var input = item.Metadata;
                bool hasAumid = !string.IsNullOrEmpty(input.ExactAumid);
                if (!AppNameText.TryKey(hasAumid ? input.ExactAumid : input.ExecutableLeaf, !hasAumid, out var key))
                { unresolved++; continue; }
                valid.Add((item, key, hasAumid ? ApplicationAliasKind.Aumid : ApplicationAliasKind.Executable));
            }
            var choices = new List<Choice>();
            foreach (var group in valid.GroupBy(v => v.Item.Identity, StringComparer.Ordinal))
            {
                // One token may never describe two identities, even if an adapter
                // is faulty. Labels do not participate in this integrity check.
                var kinds = group.Select(v => (v.Kind, Key: Key(v.Kind, v.Key))).Distinct().ToArray();
                if (kinds.Length != 1) { unresolved++; continue; }
                var first = group.OrderBy(v => v.Key, StringComparer.Ordinal).First();
                bool IsKnown(AppNameInput input) =>
                    AppNameText.TryKey(input.ExactAumid, false, out var aumid) && knownAliases.Aumids.ContainsKey(aumid) ||
                    AppNameText.TryKey(input.ExecutableLeaf, true, out var exe) && !AppNameResolver.IsSharedHost(exe) && knownAliases.Executables.ContainsKey(exe);
                if (group.Any(v => IsKnown(v.Item.Metadata)) || group.Any(v => resolver.Resolve(v.Item.Metadata).Source is AppNameSource.ShippedAumidAlias or AppNameSource.ShippedExecutableAlias))
                { known++; if (!includeKnown) continue; }
                var names = group.Where(v => v.Item.Available).Select(v => resolver.Resolve(v.Item.Metadata))
                    .Where(n => n.Source != AppNameSource.Generic).ToArray();
                if (names.Length == 0) { unresolved++; continue; }
                var selected = names.OrderBy(n => (int)n.Source).ThenBy(n => n.Label, StringComparer.Ordinal).First();
                var input = group.Where(v => v.Item.Available && resolver.Resolve(v.Item.Metadata) == selected)
                    .OrderBy(v => v.Item.Metadata.ExecutableLeaf, StringComparer.Ordinal).First().Item.Metadata;
                var leaves = group.Select(v => v.Item.Metadata.ExecutableLeaf).Where(leaf => AppNameText.TryKey(leaf, true, out _))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(leaf => leaf, StringComparer.Ordinal).ToArray();
                if (!AppNameText.TryKey(input.ExecutableLeaf,true,out _))
                {
                    var nonHosts = leaves.Where(leaf => !AppNameResolver.IsSharedHost(leaf)).ToArray();
                    if (nonHosts.Length == 1) input = input with { ExecutableLeaf = nonHosts[0] };
                    else if (leaves.Length == 1) input = input with { ExecutableLeaf = leaves[0] };
                }
                bool conflict = leaves.Length > 1 || names.Where(n => n.Source == selected.Source).Select(n => n.Label).Distinct(StringComparer.Ordinal).Skip(1).Any();
                var sources = group.Aggregate((ApplicationInventorySources)0, (value, v) => value | v.Item.Source);
                choices.Add(new(group.Key, first.Kind, first.Key, selected, sources, conflict, input));
            }
            var keyCounts = choices.GroupBy(c => Key(c.Kind, c.Key), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var executableTargets = valid.Where(v => AppNameText.TryKey(v.Item.Metadata.ExecutableLeaf,true,out _) && !AppNameResolver.IsSharedHost(v.Item.Metadata.ExecutableLeaf))
                .GroupBy(v => v.Item.Metadata.ExecutableLeaf,StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key,g => g.Select(v => v.Item.Identity).Distinct(StringComparer.Ordinal).Count(),StringComparer.OrdinalIgnoreCase);
            var labelCounts = choices.GroupBy(c => c.Name.Label, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var result = choices.OrderBy(c => c.Kind).ThenBy(c => Key(c.Kind, c.Key), StringComparer.Ordinal).ThenBy(c => c.Identity, StringComparer.Ordinal)
                .Select(c => new ApplicationAliasSuggestion(c.Identity, c.Kind, c.Key, c.Name, c.Sources,
                    c.Kind == ApplicationAliasKind.Executable && executableTargets.TryGetValue(c.Key,out int affected) ? affected : keyCounts[Key(c.Kind, c.Key)], labelCounts[c.Name.Label], c.Conflict, c.Input));
            return new(result, unresolved, known, failedSources, truncatedSources, executableTargets);
        }

        private static string Key(ApplicationAliasKind kind, string key) =>
            kind == ApplicationAliasKind.Aumid ? "aumid\0" + key : "exe\0" + key.ToUpperInvariant();
    }
}
