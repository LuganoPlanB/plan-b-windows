// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using CairoDesktop.Infrastructure.Services;

namespace CairoDesktop.AppGrabber
{
    /// <summary>Presentation only. Stored shortcut text and launch actions never enter the resolver.</summary>
    public static class CatalogApplicationNames
    {
        private static readonly ConditionalWeakTable<ApplicationInfo, CatalogApplicationLabel> labels = new();
        private static AppNameResolver resolver = new(genericLabel: DisplayString.sSettings_Taskbar_GroupByApplication);
        public static event EventHandler Changed;
        internal static void MetadataChanged() => Changed?.Invoke(null, EventArgs.Empty);
        internal static CatalogApplicationLabel For(ApplicationInfo app) => labels.GetValue(app,
            value => new CatalogApplicationLabel(value, () => resolver, ApplicationInfo.ReadDisplayMetadata));

        public static void ReloadAliases(AppNameAliases aliases)
        {
            resolver = new AppNameResolver(aliases, DisplayString.sSettings_Taskbar_GroupByApplication);
            foreach (var pair in labels) pair.Key.NotifyDisplayChanged();
            Changed?.Invoke(null, EventArgs.Empty);
        }

        internal static bool IsApplication(ApplicationInfo app) => app.IsStoreApp ||
            new[] { ".exe", ".com", ".appref-ms", ".url", ".msc" }.Any(ext => Ends(app.Target, ext) || Ends(app.Path, ext)) ||
            (Ends(app.Path, ".lnk") && !IsKnownNonApplication(app.Target));
        private static bool IsKnownNonApplication(string target) =>
            Ends(target, ".cmd") || Ends(target, ".bat") || Ends(target, ".ps1");
        private static bool Ends(string value, string suffix) => value?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) == true;
        internal static AppNameInput Identity(ApplicationInfo app)
        {
            if (app.IsStoreApp) return new AppNameInput(ExactAumid: app.Target);
            string target = app.Target;
            // Accept an exact image path or executable leaf; never parse a command line,
            // use the shortcut's filename, or perform shell target resolution here.
            if (!Ends(target, ".exe")) return new AppNameInput();
            for (int end = target.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); end >= 0;
                end = target.IndexOf(".exe", end + 4, StringComparison.OrdinalIgnoreCase))
                if (end + 4 < target.Length && char.IsWhiteSpace(target[end + 4])) return new AppNameInput();
            // Validate the entire target first. A second drive/path in arguments
            // must never become an apparently valid executable leaf.
            string path = target.Contains('\\') ? target : @"C:\" + target;
            return FileMetadataLookup.TryImagePath(path, out string leaf)
                ? new AppNameInput(ExecutableLeaf: leaf) : new AppNameInput();
        }
        internal static string AccessibleName(ApplicationInfo app)
        {
            // Pinned actions keep their live category scope even while the same
            // objects appear in a transient search result or discovery list.
            if (app.Category?.Type == AppCategoryType.QuickLaunch) return ForPins(app.Category).Get(app);
            if (app.NamePeers != null) return app.NamePeers.Get(app);
            string name = app.DisplayName;
            var peers = app.Category?.Where(value => value.DisplayName == name).ToArray();
            int ordinal = peers == null ? -1 : Array.FindIndex(peers, value => ReferenceEquals(value, app));
            return peers?.Length > 1 && ordinal >= 0 ? $"{name} ({ordinal + 1})" : name;
        }
        private static readonly ConditionalWeakTable<Category, CatalogNamePeers> pins = new();
        private static CatalogNamePeers ForPins(Category category) => pins.GetValue(category, source =>
        {
            var previous = source.ToArray();
            var context = new CatalogNamePeers(previous);
            source.CollectionChanged += (_, __) => {
                var current = source.ToArray();
                context.Replace(current);
                foreach (var app in previous.Concat(current).Distinct(ReferenceEqualityComparer.Instance).Cast<ApplicationInfo>())
                {
                    app.NamePeers?.Invalidate();
                    app.NotifyPeerChanged();
                }
                previous = current;
            };
            return context;
        });
        internal static void InvalidatePins(ApplicationInfo app)
        {
            if (app.Category?.Type == AppCategoryType.QuickLaunch && pins.TryGetValue(app.Category, out var context)) context.Invalidate();
        }
        public static void Prepare(IEnumerable<ApplicationInfo> source)
        {
            var peers = source.Distinct(ReferenceEqualityComparer.Instance).Cast<ApplicationInfo>().ToArray();
            var context = new CatalogNamePeers(peers);
            foreach (var app in peers) app.NamePeers = context;
            foreach (var app in peers) app.NotifyDisplayChanged();
        }
        public static IReadOnlyList<ApplicationInfo> Search(IEnumerable<ApplicationInfo> apps, string query, int limit)
        {
            // Path identifies the shortcut action, including its private arguments and
            // custom icon. Name/Target equality can collapse different launch profiles.
            var source = apps.ToArray();
            var pinOrder = source.Select(app => app.Category).Where(category => category?.Type == AppCategoryType.QuickLaunch)
                .Distinct(ReferenceEqualityComparer.Instance).Cast<Category>().SelectMany(category => category)
                .Distinct(ReferenceEqualityComparer.Instance).Cast<ApplicationInfo>().Select((app, index) => (app, index))
                .ToDictionary(value => value.app, value => value.index, ReferenceEqualityComparer.Instance);
            var actions = source.OrderByDescending(app => pinOrder.ContainsKey(app))
                .ThenBy(app => pinOrder.TryGetValue(app, out int index) ? index : 0)
                .DistinctBy(app => app.Path, StringComparer.OrdinalIgnoreCase).ToArray();
            // Establish ordinals before filtering/limiting; the caption used to
            // find a profile must remain its caption in the result and on clear.
            Prepare(actions);
            return actions
                .Where(app => app.AccessibleName.IndexOf(query ?? "", StringComparison.CurrentCultureIgnoreCase) >= 0)
                .OrderByDescending(app => app.Category != null).ThenBy(app => app.AccessibleName, StringComparer.CurrentCultureIgnoreCase)
                .Take(limit).ToArray();
        }
    }

    internal sealed class CatalogNamePeers
    {
        private ApplicationInfo[] peers;
        private Dictionary<ApplicationInfo, string> names;
        private readonly System.Windows.Threading.Dispatcher dispatcher = System.Windows.Threading.Dispatcher.FromThread(System.Threading.Thread.CurrentThread);
        private bool queued;
        internal CatalogNamePeers(ApplicationInfo[] peers) => this.peers = peers;
        internal void Replace(ApplicationInfo[] source) { lock (this) { peers = source; names = null; } Invalidate(); }
        internal void Invalidate()
        {
            lock (this)
            {
                names = null;
                if (dispatcher == null || queued || dispatcher.HasShutdownStarted) return;
                queued = true;
            }
            dispatcher.BeginInvoke(new Action(() => {
                lock (this) queued = false;
                foreach (var peer in peers) peer.NotifyPeerChanged();
            }));
        }
        internal string Get(ApplicationInfo app)
        {
            lock (this)
            {
                if (names == null)
                {
                    names = new Dictionary<ApplicationInfo, string>(ReferenceEqualityComparer.Instance);
                    // Reserve the live pin order even when ordinary Programs or
                    // discovery entries were enumerated first. A path-only copy
                    // of a pin remains the same action, never a new ordinal.
                    var parents = peers.Select(value => value.Category?.ParentCategoryList).Where(value => value != null)
                        .Distinct(ReferenceEqualityComparer.Instance).Cast<CategoryList>();
                    var pinActions = peers.Select(value => value.Category).Where(value => value?.Type == AppCategoryType.QuickLaunch)
                        .Concat(parents.SelectMany(parent => parent.Where(category => category.Type == AppCategoryType.QuickLaunch)))
                        .Distinct(ReferenceEqualityComparer.Instance).Cast<Category>()
                        .SelectMany(value => value).GroupBy(value => value.DisplayName, StringComparer.Ordinal)
                        .ToDictionary(group => group.Key, group => group.Select(value => value.Path).ToArray(), StringComparer.Ordinal);
                    foreach (var group in peers.GroupBy(value => value.DisplayName, StringComparer.Ordinal))
                    {
                        var actions = (pinActions.TryGetValue(group.Key, out var pinned) ? pinned : Array.Empty<string>())
                            .Concat(group.Select(value => value.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        foreach (var item in group)
                            names[item] = actions.Length > 1 ? $"{group.Key} ({Array.FindIndex(actions, path => string.Equals(path, item.Path, StringComparison.OrdinalIgnoreCase)) + 1})" : group.Key;
                    }
                }
                return names.TryGetValue(app, out string name) ? name : app.DisplayName;
            }
        }
    }

    internal sealed class CatalogApplicationLabel
    {
        private readonly ApplicationInfo app;
        private readonly Func<AppNameResolver> resolver;
        private readonly Func<ApplicationInfo, AppNameInput, Task<AppNameInput>> read;
        private string path, target;
        private AppNameInput metadata;
        private long generation;
        internal Task Pending { get; private set; } = Task.CompletedTask;
        internal void Invalidate() { lock (this) { metadata = null; generation++; } }
        internal CatalogApplicationLabel(ApplicationInfo app, Func<AppNameResolver> resolver,
            Func<ApplicationInfo, AppNameInput, Task<AppNameInput>> read)
        { this.app = app; this.resolver = resolver; this.read = read; }
        internal string Name
        {
            get
            {
                lock (this)
                {
                    if (!CatalogApplicationNames.IsApplication(app)) return app.Name ?? "";
                    if (metadata == null || path != app.Path || target != app.Target)
                    {
                        path = app.Path; target = app.Target;
                        metadata = CatalogApplicationNames.Identity(app);
                        long current = ++generation;
                        Pending = Refresh(current, metadata);
                    }
                    return resolver().Resolve(metadata).Label;
                }
            }
        }
        private async Task Refresh(long current, AppNameInput identity)
        {
            // Always leave the getter before publication, including synchronous test adapters.
            await Task.Yield();
            if (identity.ExactAumid == null && identity.ExecutableLeaf == null) return;
            AppNameInput result;
            try { result = await read(app, identity).ConfigureAwait(false); }
            catch { return; } // Optional metadata failure cannot change data, show errors or leak exception text.
            lock (this)
            {
                if (current != generation || path != app.Path || target != app.Target || result == null) return;
                metadata = result;
            }
            app.NotifyDisplayChanged();
            CatalogApplicationNames.MetadataChanged();
        }
    }
}
