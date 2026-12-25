// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.Infrastructure.Services;
using ManagedShell.WindowsTasks;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace PlanBDesktop.MenuBar
{
    internal sealed class MenuSourcesChangedEventArgs(IReadOnlySet<string> sources) : EventArgs
    { internal IReadOnlySet<string> Sources { get; } = sources; }
    // A bar owns this service and every opened result. UI-affine inventories
    // are captured before awaiting; only metadata and local folder IO run off UI.
    // Closing a result revokes its pending read and every captured activation.
    internal sealed class MenuSources : IDisposable
    {
        private static readonly SemaphoreSlim WindowReaders = new(8);
        private readonly MenuCatalogSource catalog;
        private readonly IConfigurableActionService actions;
        private readonly IConfigurableActionTargets targets;
        private readonly IWindowActionInventory windows;
        private readonly MenuSourceConfiguration configuration;
        private readonly IMenuFolderSource folders;
        private readonly Func<MenuFolderToken, CancellationToken, Task<bool>> openFolder;
        private readonly Func<object, CancellationToken, Task<AppNameInput>> readWindow;
        private readonly MenuRecentApplications recent;
        private readonly INotifyCollectionChanged windowChanges;
        private readonly Dictionary<MenuSourceResult, string> results = new();
        private readonly object gate = new();
        private readonly Action<Action> notify;
        private long catalogRevision, windowRevision, recentRevision;
        private Dictionary<string, string> categoryCaptions;
        private bool disposed;
        internal event EventHandler<MenuSourcesChangedEventArgs> Changed;

        internal MenuSources(IAppGrabber catalog, IConfigurableActionService actions, IConfigurableActionTargets targets,
            MenuSourceConfiguration configuration, Dispatcher dispatcher, ICommandService commands,
            INotifyCollectionChanged windowChanges = null)
            : this(new MenuCatalogSource(catalog), actions, targets, targets as IWindowActionInventory, configuration,
                new MenuFolderSource(dispatcher), (identity, token) => identity is ApplicationWindow window ?
                    new WindowIdentityLookup().ReadAsync(window.Handle, token).ContinueWith(t => t.GetAwaiter().GetResult().Name, token, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default) : Task.FromResult(new AppNameInput()),
                MenuRecentApplications.Session, windowChanges,
                path => commands.InvokeCommand("OpenLocationInWindow", ("Path", path)),
                action => dispatcher.BeginInvoke(action)) { }

        internal MenuSources(MenuCatalogSource catalog, IConfigurableActionService actions, IConfigurableActionTargets targets,
            IWindowActionInventory windows, MenuSourceConfiguration configuration, IMenuFolderSource folders,
            Func<object, CancellationToken, Task<AppNameInput>> readWindow, MenuRecentApplications recent,
            INotifyCollectionChanged windowChanges = null, Func<string, bool> open = null, Action<Action> notify = null)
        {
            this.catalog = catalog; this.actions = actions; this.targets = targets; this.windows = windows;
            this.configuration = configuration; this.folders = folders; this.readWindow = readWindow; this.recent = recent;
            this.windowChanges = windowChanges;
            this.notify = notify ?? (action => action());
            openFolder = (folder, token) => folders.OpenAsync(folder, open ?? (_ => false), token);
            catalog.Changed += CatalogChanged; recent.Changed += RecentChanged;
            if (windowChanges != null) windowChanges.CollectionChanged += WindowsChanged;
        }
        private void WindowsChanged(object sender, NotifyCollectionChangedEventArgs args)
        { Interlocked.Increment(ref windowRevision); Invalidate("running"); }
        private void CatalogChanged(object sender, EventArgs args)
        {
            Interlocked.Increment(ref catalogRevision); Interlocked.Increment(ref windowRevision);
            Interlocked.Exchange(ref categoryCaptions, null);
            Invalidate("programs", "categories", "category", "application", "applications", "collection", "recent", "running");
        }
        private void RecentChanged(object sender, EventArgs args)
        { Interlocked.Increment(ref recentRevision); Invalidate("recent"); }
        private void Invalidate(params string[] affected)
        {
            if (disposed) return;
            var sources = affected.ToHashSet(StringComparer.Ordinal);
            MenuSourceResult[] active; lock (gate) active = results.Where(p => sources.Contains(p.Value)).Select(p => p.Key).ToArray();
            foreach (var result in active) result.Dispose();
            notify(() => { if (!disposed) Changed?.Invoke(this, new(sources)); });
        }
        private readonly record struct Epoch(long Catalog = 0, long Windows = 0, long Recent = 0);
        private Epoch Capture(string source) => source switch
        {
            "running" => new(Windows: Volatile.Read(ref windowRevision)),
            "recent" => new(Volatile.Read(ref catalogRevision), Recent: Volatile.Read(ref recentRevision)),
            "programs" or "categories" or "category" or "application" or "applications" or "collection" => new(Volatile.Read(ref catalogRevision)),
            _ => new()
        };
        internal IReadOnlySet<string> CategoryIds => catalog.Categories().Select(MenuCatalogSource.CategoryId).ToHashSet(StringComparer.Ordinal);
        internal IReadOnlySet<string> FolderIds => configuration.Folders.Concat(Places().Select(p => p.Folder)).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        internal static IReadOnlySet<string> PlaceIds => Places().Select(p => p.Folder.Id).ToHashSet(StringComparer.Ordinal);
        internal string Caption(MenuSourceRequest request)
        {
            if (request.Source == "category")
            {
                categoryCaptions ??= catalog.Categories().GroupBy(MenuCatalogSource.CategoryId, StringComparer.Ordinal)
                    .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single().DisplayName, StringComparer.Ordinal);
                return categoryCaptions.GetValueOrDefault(request.Id) ?? DisplayString.sMenus_Categories;
            }
            var definition = configuration.Folders.FirstOrDefault(folder => folder.Id == request.Id);
            if (definition?.Label != null) return definition.Label;
            if (definition != null)
            {
                string path = definition.Path.TrimEnd('\\');
                return path.Length > 2 ? path.Substring(path.LastIndexOf('\\') + 1) : DisplayString.sMenus_Folder;
            }
            return Places().FirstOrDefault(place => place.Folder.Id == request.Id).Label ?? DisplayString.sMenus_Folder;
        }
        private static IEnumerable<(MenuFolderDefinition Folder, string Label)> Places()
        {
            var definitions = new[]
            {
                ("place.home", Environment.SpecialFolder.UserProfile, DisplayString.sMenus_Home),
                ("place.documents", Environment.SpecialFolder.MyDocuments, DisplayString.sMenus_Documents),
                ("place.music", Environment.SpecialFolder.MyMusic, DisplayString.sMenus_Music),
                ("place.pictures", Environment.SpecialFolder.MyPictures, DisplayString.sMenus_Pictures),
                ("place.videos", Environment.SpecialFolder.MyVideos, DisplayString.sMenus_Videos)
            };
            foreach (var (id, folder, label) in definitions)
            {
                var path = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
                if (MenuSourceConfiguration.LocalPath(path)) yield return (new(id, path), label);
            }
        }
        internal async Task<MenuSourceResult> OpenAsync(MenuSourceRequest request, CancellationToken token = default)
        {
            if (disposed) throw new ObjectDisposedException(nameof(MenuSources));
            MenuSourceResult result = null;
            result = new MenuSourceResult(token, () => { lock (gate) results.Remove(result); }, request.ParentLifetime);
            lock (gate) results.Add(result, request.Source);
            var generation = Capture(request.Source);
            bool Current() => !disposed && !result.Token.IsCancellationRequested && Capture(request.Source) == generation;
            MenuSourceRow Row(string label, MenuSourceRequest children = null, Func<CancellationToken, Task<bool>> activate = null, bool available = true) =>
                new(label, children == null ? null : children with { ParentLifetime = result.Token }, async ct =>
                {
                    if (!Current() || ct.IsCancellationRequested || activate == null) return false;
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, result.Token);
                    try { return await activate(linked.Token); }
                    catch (OperationCanceledException) { return false; }
                    catch { return false; }
                }, available);
            var rows = new List<MenuSourceRow>();
            // Build bounded identity/availability indexes once for this open.
            // Native adapters may enumerate processes/catalogs, so never call
            // their complete-inventory getters or Can* once per visible row.
            Dictionary<string, ApplicationInfo> applicationIndex = null;
            HashSet<string> admittedApplications = null;
            string status = null;
            try
            {
              result.Token.ThrowIfCancellationRequested();
              if (request.Source is "application" or "applications" or "collection" || request.Source == "recent" && recent.Enabled)
              {
                applicationIndex = catalog.Applications().Where(app => string.Equals(app.Path, app.Target, StringComparison.Ordinal))
                    .GroupBy(MenuCatalogSource.ApplicationId, StringComparer.Ordinal).Where(group => group.Count() == 1)
                    .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
                admittedApplications = targets.CatalogReferences.ToHashSet(StringComparer.Ordinal);
              }
              if (request.Source == "category") admittedApplications = targets.CatalogReferences.ToHashSet(StringComparer.Ordinal);
                switch (request.Source)
                {
                    case "programs": case "categories":
                        foreach (var category in catalog.Categories()) rows.Add(Row(category.DisplayName, new("category", MenuCatalogSource.CategoryId(category))));
                        break;
                    case "category":
                        var selected = catalog.Categories().Where(c => MenuCatalogSource.CategoryId(c) == request.Id).ToArray();
                        if (selected.Length != 1) { status = "source-unavailable"; break; }
                        var visibleApps = selected[0].Take(128).ToArray();
                        var labels = Labels(visibleApps);
                        for (int appIndex = 0; appIndex < visibleApps.Length; appIndex++)
                        {
                            var app = visibleApps[appIndex];
                            var activate = catalog.Capture(app);
                            string id = MenuCatalogSource.ApplicationId(app);
                            bool eligible = string.Equals(app.Path, app.Target, StringComparison.Ordinal) && admittedApplications.Contains(id);
                            long consent = recent.Capture();
                            rows.Add(Row(labels[appIndex], activate: _ =>
                            {
                                var outcome = activate();
                                if (outcome.Succeeded && eligible) recent.Record(id, consent);
                                return Task.FromResult(outcome.Dispatched);
                            }));
                        }
                        if (selected[0].Count > 128) status = "source-limit";
                        break;
                    case "collections":
                        foreach (var collection in configuration.Collections) rows.Add(Row(collection.Label, new("collection", collection.Id)));
                        break;
                    case "collection":
                        var collectionDefinition = configuration.Collections.SingleOrDefault(c => c.Id == request.Id);
                        if (collectionDefinition == null) { status = "source-unavailable"; break; }
                        foreach (var id in collectionDefinition.Applications) AddApplication(id);
                        break;
                    case "application": AddApplication(request.Id); break;
                    case "applications":
                        if (request.Applications == null || request.Applications.Count > MenuTree.MaximumExpandedItems) { status = "source-limit"; break; }
                        foreach (var id in request.Applications) AddApplication(id);
                        break;
                    case "bookmarks":
                        foreach (var bookmark in configuration.Bookmarks) rows.Add(Row(bookmark.Label, new("folder", bookmark.Folder)));
                        break;
                    case "places":
                        foreach (var place in Places()) rows.Add(Row(place.Label, new("folder", place.Folder.Id)));
                        break;
                    case "recent":
                        if (!recent.Enabled)
                            rows.Add(Row(DisplayString.sMenus_RecentEnable, activate: _ => { recent.Enable(); return Task.FromResult(true); }));
                        else
                        {
                            foreach (var id in recent.Read()) AddApplication(id);
                            rows.Add(Row(DisplayString.sMenus_RecentClear, activate: _ => { recent.Clear(); return Task.FromResult(true); }));
                            rows.Add(Row(DisplayString.sMenus_RecentDisable, activate: _ => { recent.Disable(); return Task.FromResult(true); }));
                        }
                        break;
                    case "running":
                        if (windows == null) { status = "source-unavailable"; break; }
                        var inventory = windows.CaptureWindowReferences().Take(257).ToArray();
                        if (inventory.Length > 256) { status = "source-limit"; break; }
                        {
                            var names = await Task.WhenAll(inventory.Select(async item =>
                            {
                                await WindowReaders.WaitAsync(result.Token).ConfigureAwait(false);
                                try { return await readWindow(item.Identity, result.Token).ConfigureAwait(false); }
                                catch (OperationCanceledException) when (result.Token.IsCancellationRequested) { throw; }
                                catch { return new AppNameInput(); }
                                finally { WindowReaders.Release(); }
                            }));
                            var currentInventory = windows.CaptureWindowReferences().Take(257).ToArray();
                            if (currentInventory.Length > 256) { status = "source-limit"; break; }
                            var currentWindows = currentInventory.ToDictionary(item => item.Reference, StringComparer.Ordinal);
                            for (int i = 0; i < inventory.Length; i++)
                            {
                                var item = inventory[i];
                                if (!Current() || !currentWindows.TryGetValue(item.Reference, out var current) || !ReferenceEquals(current.Identity, item.Identity)) continue;
                                string label = Resolver().Resolve(names[i]).Label;
                                rows.Add(Row(label, activate: _ => Task.FromResult(actions.Invoke(new("window.activate", new(ActionScope.Window, item.Reference), Array.Empty<ActionArgument>())))));
                            }
                        }
                        break;
                    case "folder":
                        if (request.Depth > 8) { status = "source-limit"; break; }
                        var definition = configuration.Folders.FirstOrDefault(f => f.Id == request.Id) ?? Places().Select(p => p.Folder).FirstOrDefault(f => f.Id == request.Id);
                        if (definition == null) { status = "source-unavailable"; break; }
                        // The child token comes only from this source, never from
                        // TOML. Reject manufactured escapes before native access.
                        if (request.Folder != null && !Within(definition.Path, request.Folder.Path)) { status = "source-unavailable"; break; }
                        var folder = await folders.ReadAsync(request.Folder?.Path ?? definition.Path, request.Folder, result.Token);
                        rows.Add(Row(DisplayString.sInterface_Open, activate: ct => openFolder(folder.Root, ct)));
                        foreach (var child in folder.Children.Take(128)) rows.Add(Row(child.Label, new("folder", request.Id, child.Token, request.Depth + 1)));
                        if (folder.Limited) status = "source-limit";
                        break;
                    default: status = "source-unavailable"; break;
                }
                if (!Current()) throw new OperationCanceledException(result.Token);
                if (request.Source is "running" or "collection" or "recent")
                {
                    var captions = Ordinals(rows.Select(row => row.Label).ToArray());
                    rows = rows.Select((row, i) => row.WithLabel(captions[i])).ToList();
                }
                result.Publish(rows, status);
                return result;
            }
            catch (OperationCanceledException) { result.Dispose(); throw; }
            catch
            {
                if (!Current()) { result.Dispose(); throw new OperationCanceledException(result.Token); }
                result.Publish([], "source-unavailable"); return result;
            }

            void AddApplication(string id)
            {
                bool known = applicationIndex.TryGetValue(id, out var matching);
                bool available = known && admittedApplications.Contains(id);
                string label = available ? matching.DisplayName : Resolver().Resolve(new AppNameInput()).Label;
                long admitted = recent.Capture();
                rows.Add(Row(label, activate: _ =>
                {
                    bool launched = actions.Invoke(new("catalog.launch", new(ActionScope.Application, id), Array.Empty<ActionArgument>()));
                    if (launched) recent.Record(id, admitted);
                    return Task.FromResult(launched);
                }, available: available));
            }
        }
        private static AppNameResolver Resolver() => new(genericLabel: DisplayString.sSettings_Taskbar_GroupByApplication);
        private static string[] Labels(ApplicationInfo[] apps)
        {
            return Ordinals(apps.Select(app => app.DisplayName).ToArray());
        }
        private static string[] Ordinals(string[] labels)
        {
            var counts = labels.GroupBy(label => label, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
            var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
            return labels.Select(label => counts[label] == 1 ? label : $"{label} ({ordinals[label] = ordinals.GetValueOrDefault(label) + 1})").ToArray();
        }
        private static bool Within(string root, string child) => string.Equals(root.TrimEnd('\\'), child.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            child.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            MenuSourceResult[] active; lock (gate) active = results.Keys.ToArray();
            foreach (var result in active) result.Dispose();
            catalog.Changed -= CatalogChanged; recent.Changed -= RecentChanged;
            if (windowChanges != null) windowChanges.CollectionChanged -= WindowsChanged;
            catalog.Dispose(); Changed = null;
        }
    }
}
