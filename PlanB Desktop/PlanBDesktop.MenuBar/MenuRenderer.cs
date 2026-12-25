// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PlanBDesktop.Infrastructure.ObjectModel;

namespace PlanBDesktop.MenuBar
{
    // One window owns the renderer. Definitions are already validated; controls
    // and subscriptions are private per occurrence. Runtime source results have
    // separate popup/selection lifetimes, including WPF close-before-Click.
    internal sealed class MenuRenderer : IDisposable
    {
        private readonly Menu menu;
        private readonly ICommandService commands;
        private readonly IConfigurableActionService actions;
        private readonly Func<MenuDocument, MenuSources> createSources;
        private readonly Func<MenuDefinition, bool, MenuItem> special;
        private readonly Func<IReadOnlyList<(string Label, RoutedEventHandler Click)>> extensions;
        private readonly Action<MenuItem> releaseSpecial;
        private readonly Dictionary<INotifyPropertyChanged, Subscription> subscriptions = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<MenuItem, string> sourceItems = new(ReferenceEqualityComparer.Instance);
        private readonly List<Root> roots = new();
        private bool disposed;
        private readonly NavigationWidgetHost widgets;
        private readonly HorizontalRegionHost surface;
        private static string WidgetId(MenuDefinition definition) => definition.Source is "programs" or "places" ? definition.Source : definition.Id == "plan-b" ? "plan-b" : "menu";
        private int sequence;
        private sealed record Root(MenuDefinition Definition, string Signature, MenuItem Item, Ownership Owner, string Token);
        private sealed class Ownership : IDisposable
        {
            internal readonly List<Action> Releases = new();
            internal bool Disposed;
            public void Dispose() { if (Disposed) return; Disposed = true; foreach (var release in Releases.AsEnumerable().Reverse()) release(); Releases.Clear(); }
        }
        private sealed class Subscription
        {
            internal PropertyChangedEventHandler Handler;
            internal readonly List<Action> Refresh = new();
        }
        internal int CommandSubscriptionCount => subscriptions.Count;
        internal int RootCount => roots.Count;
        internal MenuItem FindRoot(string id) => roots.FirstOrDefault(root => root.Definition.Id == id)?.Item;
        internal MenuItem FindSource(string source) => roots.FirstOrDefault(root => root.Definition.Source == source)?.Item;
        internal MenuItem MainRoot => roots.FirstOrDefault(root => root.Definition.Id == "plan-b" && root.Item.Visibility == Visibility.Visible)?.Item ??
            roots.FirstOrDefault(root => root.Item.Visibility == Visibility.Visible)?.Item;
        internal MenuRenderer(Menu menu, ICommandService commands, IConfigurableActionService actions,
            Func<MenuDocument, MenuSources> sources, Func<MenuDefinition, bool, MenuItem> special,
            Func<IReadOnlyList<(string Label, RoutedEventHandler Click)>> extensions, Action<MenuItem> releaseSpecial = null, string monitorId = "navigation", HorizontalRegionHost surface = null)
        {
            this.menu = menu; this.commands = commands; this.actions = actions; createSources = sources;
            this.special = special; this.extensions = extensions;
            this.releaseSpecial = releaseSpecial;
            this.surface = surface;
            // XAML supplies prototypes; the widget host owns their presentation thereafter.
            menu.Items.Clear();
            widgets = new NavigationWidgetHost(menu, null, monitorId, surface);
        }
        internal void Render(MenuDocument document)
        {
            menu.Dispatcher.VerifyAccess();
            if (disposed) return;
            var next = new List<Root>(); var created = new List<Root>();
            var byId = document.Menus.ToDictionary(item => item.Id, StringComparer.Ordinal);
            try
            {
                foreach (var definition in document.Roots)
                {
                    if (surface != null && !surface.Includes(WidgetId(definition))) continue;
                    string signature = Signature(definition, byId, document.Sources);
                    var existing = roots.FirstOrDefault(root => root.Definition.Id == definition.Id && root.Signature == signature);
                    if (existing != null) { next.Add(existing); continue; }
                    var owner = new Ownership();
                    try
                    {
                        var legacyRoot = special(definition, ReferenceEquals(document, MenuDocument.Default));
                        var root = legacyRoot ?? new MenuItem { Header = new TextBlock { Text = Caption(definition.Caption, definition.Source) } };
                        if (legacyRoot != null) owner.Releases.Add(() => releaseSpecial?.Invoke(root));
                        if (legacyRoot == null || definition.Source is not ("programs" or "places"))
                        {
                            root.Items.Clear();
                            var sources = new Lazy<MenuSources>(() => createSources(document));
                            owner.Releases.Add(() => { if (sources.IsValueCreated) sources.Value.Dispose(); });
                            FillDefinition(root, definition, byId, sources, owner);
                        }
                        if (root.Header is TextBlock heading) AutomationProperties.SetName(root, heading.Text);
                        else if (root.Header is Image) AutomationProperties.SetName(root, Caption(definition.Caption, definition.Source));
                        TrackSource(root, definition.Source, owner);
                        var entry = new Root(definition, signature, root, owner, "root-" + ++sequence);
                        next.Add(entry); created.Add(entry);
                    }
                    catch { owner.Dispose(); throw; }
                }
            }
            catch { foreach (var entry in created) entry.Owner.Dispose(); throw; }
            var focused = Keyboard.FocusedElement as UIElement;
            var previousItems = menu.Items.Cast<object>().ToArray();
            // Replace only changed slots. Existing control instances and their
            // focus/selection survive unrelated menu and alias changes.
            try
            {
                widgets.Reconcile(next.Select(root => (root.Token,
                    WidgetId(root.Definition),
                    (object)root.Item, (Action)null)).ToArray());
            }
            catch
            {
                try { menu.Items.Clear(); foreach (var item in previousItems) menu.Items.Add(item); }
                finally { foreach (var entry in created) entry.Owner.Dispose(); }
                throw;
            }
            foreach (var previous in roots.Where(root => !next.Contains(root))) previous.Owner.Dispose();
            roots.Clear(); roots.AddRange(next);
            if (focused != null && focused.IsVisible && focused.IsEnabled) Keyboard.Focus(focused);
        }
        internal static string Caption(MenuCaption caption, string source = null) => caption.ResourceKey switch
        {
            "sProgramsMenu" => DisplayString.sProgramsMenu,
            "sPlacesMenu" => DisplayString.sPlacesMenu,
            _ => caption.Text ?? (source?.Split(':')[0] switch
            {
                "programs" => DisplayString.sProgramsMenu, "places" => DisplayString.sPlacesMenu,
                "categories" => DisplayString.sMenus_Categories, "running" => DisplayString.sMenus_Running,
                "recent" => DisplayString.sMenus_Recent, "collections" => DisplayString.sMenus_Collections,
                "bookmarks" => DisplayString.sMenus_Bookmarks, "folder" => DisplayString.sMenus_Folder,
                _ => DisplayString.sMenus_Menu
            })
        };
        private static string Signature(MenuDefinition menu, IReadOnlyDictionary<string, MenuDefinition> byId, MenuSourceConfiguration sources)
        {
            string value = menu.Id + "\0" + menu.Caption.Text + "\0" + menu.Caption.ResourceKey + "\0" + menu.Source;
            foreach (var reference in menu.Items)
            {
                value += "\0" + reference.Kind + ":" + reference.Target;
                if (reference.Kind == MenuReferenceKind.Submenu) value += "\0" + Signature(byId[reference.Target], byId, sources);
                if (reference.Kind == MenuReferenceKind.Folder) value += "\0" + sources.Folders.FirstOrDefault(f => f.Id == reference.Target)?.Path + "\0" + sources.Folders.FirstOrDefault(f => f.Id == reference.Target)?.Label;
            }
            if (menu.Source?.StartsWith("folder:", StringComparison.Ordinal) == true)
                value += "\0" + sources.Folders.FirstOrDefault(f => f.Id == menu.Source.Substring(7))?.Path + "\0" + sources.Folders.FirstOrDefault(f => f.Id == menu.Source.Substring(7))?.Label;
            if (menu.Source == "collections") foreach (var collection in sources.Collections)
                value += "\0" + collection.Id + "\0" + collection.Label + "\0" + string.Join("\0", collection.Applications);
            if (menu.Source == "bookmarks") foreach (var bookmark in sources.Bookmarks)
                value += "\0" + bookmark.Id + "\0" + bookmark.Label + "\0" + bookmark.Folder + "\0" + sources.Folders.First(f => f.Id == bookmark.Folder).Path;
            return value;
        }
        private void FillDefinition(MenuItem parent, MenuDefinition definition, IReadOnlyDictionary<string, MenuDefinition> byId, Lazy<MenuSources> sources, Ownership owner)
        {
            if (definition.Source != null)
            {
                var request = definition.Source.StartsWith("folder:", StringComparison.Ordinal) ? new MenuSourceRequest("folder", definition.Source.Substring(7)) : new(definition.Source);
                if (definition.Caption.Text == null && definition.Caption.ResourceKey == null && request.Source == "folder")
                    parent.Header = new TextBlock { Text = sources.Value.Caption(request) };
                if (parent.Header is TextBlock heading) AutomationProperties.SetName(parent, heading.Text);
                AddSource(parent, request, sources.Value, owner); return;
            }
            var applications = new List<(MenuItem Item, string Id)>();
            foreach (var reference in definition.Items)
            {
                switch (reference.Kind)
                {
                    case MenuReferenceKind.Separator: parent.Items.Add(new Separator()); break;
                    case MenuReferenceKind.Extensions:
                        var entries = extensions();
                        if (entries.Count > 0) parent.Items.Add(new Separator());
                        foreach (var extension in entries)
                        {
                            var item = new MenuItem { Header = extension.Label };
                            item.Click += extension.Click;
                            owner.Releases.Add(() => item.Click -= extension.Click);
                            parent.Items.Add(item);
                        }
                        break;
                    case MenuReferenceKind.LegacyCommand: case MenuReferenceKind.Command:
                        AddCommand(parent, reference, owner); break;
                    case MenuReferenceKind.Submenu:
                        var child = byId[reference.Target];
                        var legacySubmenu = child.Source is "programs" or "places" ? special(child, false) : null;
                        var submenu = legacySubmenu ?? new MenuItem { Header = new TextBlock { Text = Caption(child.Caption, child.Source) } }; parent.Items.Add(submenu);
                        if (submenu.Header is TextBlock heading) AutomationProperties.SetName(submenu, heading.Text);
                        if (legacySubmenu != null) owner.Releases.Add(() => releaseSpecial?.Invoke(submenu));
                        else FillDefinition(submenu, child, byId, sources, owner);
                        TrackSource(submenu, child.Source, owner);
                        break;
                    case MenuReferenceKind.Application:
                        var app = new MenuItem { Header = new TextBlock { Text = DisplayString.sSettings_Taskbar_GroupByApplication }, IsEnabled = false };
                        parent.Items.Add(app); applications.Add((app, reference.Target)); break;
                    default:
                        string source = reference.Kind == MenuReferenceKind.Category ? "category" : "folder";
                        var request = new MenuSourceRequest(source, reference.Target);
                        var dynamic = new MenuItem { Header = new TextBlock { Text = sources.Value.Caption(request) } };
                        AutomationProperties.SetName(dynamic, ((TextBlock)dynamic.Header).Text);
                        parent.Items.Add(dynamic); AddSource(dynamic, request, sources.Value, owner); break;
                }
            }
            if (applications.Count > 0)
            {
                var binding = new ApplicationRows(parent, applications, sources.Value, owner); owner.Releases.Add(binding.Dispose);
            }
            Normalize(parent);
        }
        private void AddCommand(MenuItem parent, MenuReference reference, Ownership owner)
        {
            bool legacy = reference.Kind == MenuReferenceKind.LegacyCommand;
            var info = legacy ? commands.Commands.FirstOrDefault(command => command.Identifier == reference.Target) :
                (actions as IConfigurableActionPresentation)?.GetCommandInfo(reference.Target);
            if (info == null) return;
            var item = new MenuItem();
            void Refresh()
            {
                if (owner.Disposed || disposed) return;
                item.Header = info.Label;
                AutomationProperties.SetName(item, info.Label.Replace("_", ""));
                item.IsEnabled = info.IsAvailable;
                item.Visibility = legacy && !info.IsAvailable ? Visibility.Collapsed : Visibility.Visible;
                Normalize(parent);
            }
            RoutedEventHandler click = (_, e) =>
            {
                if (!ReferenceEquals(e.Source, item) || owner.Disposed || disposed) return;
                e.Handled = true;
                if (legacy) commands.InvokeCommand(reference.Target);
                else actions.Invoke(new(reference.Target, new(ActionScope.Shell), Array.Empty<ActionArgument>()));
            };
            item.Click += click; owner.Releases.Add(() => item.Click -= click);
            parent.Items.Add(item); Refresh();
            if (info is not INotifyPropertyChanged changes) return;
            if (!subscriptions.TryGetValue(changes, out var subscription))
            {
                subscription = new();
                subscription.Handler = (_, e) =>
                {
                    if (e.PropertyName is not (null or "" or nameof(info.Label) or nameof(info.IsAvailable))) return;
                    void Apply() { if (!disposed) foreach (var refresh in subscription.Refresh.ToArray()) refresh(); }
                    if (menu.Dispatcher.CheckAccess()) Apply(); else menu.Dispatcher.BeginInvoke((Action)Apply);
                };
                subscriptions.Add(changes, subscription); changes.PropertyChanged += subscription.Handler;
            }
            subscription.Refresh.Add(Refresh);
            owner.Releases.Add(() =>
            {
                subscription.Refresh.Remove(Refresh);
                if (subscription.Refresh.Count != 0) return;
                changes.PropertyChanged -= subscription.Handler; subscriptions.Remove(changes);
            });
        }
        private void AddSource(MenuItem parent, MenuSourceRequest request, MenuSources sources, Ownership owner)
        {
            var branch = new Branch(parent, request, sources, owner);
            owner.Releases.Add(branch.Dispose);
        }
        private sealed class ApplicationRows : IDisposable
        {
            private readonly MenuItem parent;
            private readonly List<(MenuItem Item, string Id)> items;
            private readonly MenuSources sources;
            private readonly Ownership owner;
            private readonly HashSet<Lease> leases = new();
            private Lease current;
            private bool disposed;
            private sealed class Lease : IDisposable
            {
                private readonly ApplicationRows binding;
                internal readonly CancellationTokenSource Stop = new();
                internal readonly List<Action> Releases = new();
                internal MenuSourceResult Result;
                internal bool Closed, Disposed, Retired;
                internal int Active;
                internal Lease(ApplicationRows binding) => this.binding = binding;
                public void Dispose() { if (Active == 0) ForceDispose(); }
                internal void ForceDispose()
                {
                    if (Disposed) return; Disposed = true;
                    Stop.Cancel(); Result?.Dispose(); foreach (var release in Releases) release(); Stop.Dispose();
                    binding.leases.Remove(this);
                }
            }
            internal ApplicationRows(MenuItem parent, IReadOnlyList<(MenuItem Item, string Id)> items, MenuSources sources, Ownership owner)
            {
                this.parent = parent; this.items = items.ToList(); this.sources = sources; this.owner = owner;
                parent.SubmenuOpened += Opened; parent.SubmenuClosed += Closed; sources.Changed += Changed;
            }
            private async void Opened(object sender, RoutedEventArgs args)
            {
                if (!ReferenceEquals(args.Source, parent) || disposed) return;
                if (current != null) { current.Closed = true; current.Retired = true; current.Dispose(); }
                var lease = new Lease(this); current = lease; leases.Add(lease);
                // Deferred WPF Click targets the old control. A fresh control
                // per opening prevents it acquiring a newly bound row action.
                for (int i = 0; i < items.Count; i++)
                {
                    var previous = items[i]; int index = parent.Items.IndexOf(previous.Item);
                    var item = new MenuItem { Header = new TextBlock { Text = DisplayString.sSettings_Taskbar_GroupByApplication }, IsEnabled = false };
                    parent.Items.RemoveAt(index); parent.Items.Insert(index, item); items[i] = (item, previous.Id);
                }
                try
                {
                    var result = await sources.OpenAsync(new("applications", Applications: items.Select(item => item.Id).ToArray()), lease.Stop.Token);
                    lease.Result = result;
                    if (lease.Disposed || lease.Closed || !ReferenceEquals(current, lease) || disposed)
                    { result.Dispose(); lease.Dispose(); return; }
                    if (result.Rows.Count != items.Count) return;
                    for (int i = 0; i < items.Count; i++)
                    {
                        var item = items[i].Item; var row = result.Rows[i];
                        item.Header = new TextBlock { Text = row.Label }; item.ToolTip = row.Label;
                        AutomationProperties.SetName(item, row.Label); item.IsEnabled = row.Available;
                        bool admitted = false;
                        RoutedEventHandler click = async (_, e) =>
                        {
                            if (!ReferenceEquals(e.Source, item) || admitted || disposed || owner.Disposed || lease.Disposed || lease.Retired || !ReferenceEquals(current, lease)) return;
                            admitted = true; e.Handled = true; lease.Active++;
                            try { await row.ActivateAsync(); }
                            finally { lease.Active--; if (lease.Closed) lease.Dispose(); }
                        };
                        item.Click += click; lease.Releases.Add(() => item.Click -= click);
                    }
                }
                catch (OperationCanceledException) { }
                catch { if (!disposed && ReferenceEquals(current, lease)) foreach (var item in items) item.Item.IsEnabled = false; }
            }
            private void Closed(object sender, RoutedEventArgs args)
            {
                if (!ReferenceEquals(args.Source, parent) || current == null) return;
                var lease = current; lease.Closed = true;
                parent.Dispatcher.BeginInvoke((Action)lease.Dispose, DispatcherPriority.ContextIdle);
            }
            private void Changed(object sender, MenuSourcesChangedEventArgs args)
            {
                if (disposed || !args.Sources.Contains("applications")) return;
                foreach (var item in items) item.Item.IsEnabled = false;
                if (current?.Closed == true) current.Dispose();
            }
            public void Dispose()
            {
                if (disposed) return; disposed = true;
                parent.SubmenuOpened -= Opened; parent.SubmenuClosed -= Closed; sources.Changed -= Changed;
                foreach (var lease in leases.ToArray()) lease.ForceDispose(); leases.Clear();
            }
        }
        private sealed class Branch : IDisposable
        {
            private readonly MenuItem parent;
            private readonly MenuSourceRequest request;
            private readonly MenuSources sources;
            private readonly Ownership owner;
            private readonly Opening ancestor;
            private readonly HashSet<Opening> openings = new();
            private Opening current;
            private bool disposed;
            internal sealed class Opening : IDisposable
            {
                private readonly Branch branch;
                internal readonly Opening Ancestor;
                internal readonly CancellationTokenSource Stop = new();
                internal readonly Ownership Children = new();
                internal MenuSourceResult Result;
                internal bool Closed, Disposed, Retired;
                internal int Active;
                internal bool CanAdmit => !Disposed && !Retired && (Ancestor?.CanAdmit ?? true);
                internal Opening(Branch branch, Opening ancestor) { this.branch = branch; Ancestor = ancestor; }
                internal void Begin() { Active++; Ancestor?.Begin(); }
                internal void End()
                {
                    Active--;
                    Ancestor?.End();
                    if (Closed && Active == 0) Dispose();
                }
                public void Dispose()
                {
                    if (Disposed || Active > 0) return;
                    ForceDispose();
                }
                internal void ForceDispose()
                {
                    if (Disposed) return; Disposed = true;
                    Stop.Cancel(); Result?.Dispose(); Children.Dispose(); Stop.Dispose();
                    branch.openings.Remove(this);
                    if (ReferenceEquals(branch.current, this) && Closed && !branch.disposed)
                        branch.Placeholder(DisplayString.sMenus_Loading);
                }
            }
            internal Branch(MenuItem parent, MenuSourceRequest request, MenuSources sources, Ownership owner, Opening ancestor = null)
            {
                this.parent = parent; this.request = request; this.sources = sources; this.owner = owner; this.ancestor = ancestor;
                Placeholder(DisplayString.sMenus_Loading);
                parent.SubmenuOpened += Opened; parent.SubmenuClosed += Closed; sources.Changed += Changed;
            }
            private void Placeholder(string label) { parent.Items.Clear(); parent.Items.Add(new MenuItem { Header = label, IsEnabled = false }); }
            private async void Opened(object sender, RoutedEventArgs e)
            {
                if (!ReferenceEquals(e.Source, parent) || disposed) return;
                if (current != null) { current.Closed = true; current.Retired = true; current.Dispose(); }
                var opening = new Opening(this, ancestor); current = opening; openings.Add(opening);
                Placeholder(DisplayString.sMenus_Loading);
                try
                {
                    var token = opening.Stop.Token;
                    var result = await sources.OpenAsync(request, token);
                    opening.Result = result;
                    if (opening.Disposed || opening.Closed || !ReferenceEquals(current, opening) || disposed)
                    { result.Dispose(); opening.Dispose(); return; }
                    parent.Items.Clear();
                    foreach (var row in result.Rows)
                    {
                        var item = new MenuItem { Header = new TextBlock { Text = row.Label }, IsEnabled = row.Available, ToolTip = row.Label };
                        AutomationProperties.SetName(item, row.Label);
                        if (row.Children != null)
                        {
                            var child = new Branch(item, row.Children, sources, owner, opening); opening.Children.Releases.Add(child.Dispose);
                        }
                        else
                        {
                            bool admitted = false;
                            RoutedEventHandler click = async (_, args) =>
                            {
                                if (!ReferenceEquals(args.Source, item) || admitted || disposed || owner.Disposed || !opening.CanAdmit || !ReferenceEquals(current, opening)) return;
                                admitted = true; args.Handled = true; opening.Begin();
                                try { await row.ActivateAsync(); }
                                finally { opening.End(); }
                            };
                            item.Click += click; opening.Children.Releases.Add(() => item.Click -= click);
                        }
                        parent.Items.Add(item);
                    }
                    if (result.Status == "source-limit") parent.Items.Add(new MenuItem { Header = DisplayString.sMenus_Limited, IsEnabled = false });
                    if (parent.Items.Count == 0) Placeholder(result.Status == null ? DisplayString.sMenus_Empty : DisplayString.sMenus_Unavailable);
                }
                catch (OperationCanceledException) { if (!disposed && ReferenceEquals(current, opening) && !opening.Closed) Placeholder(DisplayString.sMenus_Loading); }
                catch { if (!disposed && ReferenceEquals(current, opening) && !opening.Closed) Placeholder(DisplayString.sMenus_Unavailable); }
            }
            private void Closed(object sender, RoutedEventArgs e)
            {
                if (!ReferenceEquals(e.Source, parent) || current == null) return;
                var opening = current; opening.Closed = true;
                // WPF closes before Click. Keep this input turn admissible, but
                // a new Open immediately revokes all unadmitted old handlers.
                parent.Dispatcher.BeginInvoke((Action)opening.Dispose, DispatcherPriority.ContextIdle);
            }
            private void Changed(object sender, MenuSourcesChangedEventArgs args)
            {
                if (disposed || !args.Sources.Contains(request.Source) || current == null) return;
                if (current.Closed) current.Dispose();
                else foreach (var item in parent.Items.OfType<MenuItem>()) item.IsEnabled = false;
            }
            public void Dispose()
            {
                if (disposed) return; disposed = true;
                parent.SubmenuOpened -= Opened; parent.SubmenuClosed -= Closed; sources.Changed -= Changed;
                foreach (var opening in openings.ToArray()) opening.ForceDispose();
                openings.Clear();
            }
        }
        internal static void Normalize(MenuItem parent)
        {
            Separator pending = null; bool content = false;
            foreach (var value in parent.Items)
            {
                if (value is Separator separator) { separator.Visibility = Visibility.Collapsed; pending ??= separator; }
                else if (value is UIElement { Visibility: Visibility.Visible })
                {
                    if (content && pending != null) pending.Visibility = Visibility.Visible;
                    content = true; pending = null;
                }
            }
        }
        internal void SourceVisibility(string source, bool visible)
        {
            foreach (var item in sourceItems.Where(entry => entry.Value == source).Select(entry => entry.Key))
            {
                item.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                var parent = item.Parent as MenuItem ?? ItemsControl.ItemsControlFromItemContainer(item) as MenuItem;
                if (parent != null) Normalize(parent);
            }
        }
        private void TrackSource(MenuItem item, string source, Ownership owner)
        {
            if (source is not ("programs" or "places")) return;
            sourceItems.Add(item, source); owner.Releases.Add(() => sourceItems.Remove(item));
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            widgets.Dispose();
            foreach (var root in roots) root.Owner.Dispose(); roots.Clear(); subscriptions.Clear();
        }
    }
}
