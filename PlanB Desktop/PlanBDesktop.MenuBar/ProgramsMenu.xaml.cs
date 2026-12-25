// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Logging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace PlanBDesktop.MenuBar
{
    /// <summary>
    /// Interaction logic for ProgramsMenu.xaml
    /// </summary>
    public partial class ProgramsMenu : UserControl
    {
        public NavigationContext Context { get; set; }
        public IAppGrabber AppGrabber { get; set; }
        // Standalone component hosts can supply preferences without a native bar context.
        public Settings ViewSettings { get; set; }
        private Settings Preferences => Context?.Settings ?? ViewSettings;
        internal static Category PreferredCategory(CategoryList categories, Settings preferences) =>
            categories.GetCategory(preferences?.DefaultProgramsCategory) ?? categories.FirstOrDefault(category => category.ShowInMenu);
        internal MenuItem OwnerMenuRoot { get; set; }
        private bool menuLifetimeRevoked;
        internal void SetMenuLifetime(bool active) { menuLifetimeRevoked = !active; IsEnabled = active; }
        private IAppGrabber Catalog => AppGrabber ?? Context?.Catalog;
        private AppGrabberService observedCatalog;

        private void Catalog_EditCompleted(object sender, CatalogSaveResult result)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            CatalogApplicationNames.Prepare(SearchApplications());
            _searchResults.Clear();
            if (categorizedProgramsList.SelectedIndex < 0)
                categorizedProgramsList.SelectedItem = PreferredCategory(Catalog.CategoryList, Preferences);
            if (!string.IsNullOrEmpty(txtProgramsSearch.Text)) RunSearch(txtProgramsSearch.Text);
            txtCatalogError.Text = result.Message;
            txtCatalogError.Visibility = result.Succeeded ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            CatalogApplicationNames.Changed -= ApplicationNamesChanged;
            if (observedCatalog != null) observedCatalog.EditCompleted -= Catalog_EditCompleted;
            observedCatalog = null;
        }

        bool hasLoaded;

        private readonly ObservableCollection<ApplicationInfo> _searchResults = new ObservableCollection<ApplicationInfo>();
        private List<ApplicationInfo> _searchAppsCache;
        private bool _isFetchingSearchCache;

        private const int MAX_SEARCH_RESULTS = 50;

        public ProgramsMenu()
        {
            InitializeComponent();
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            CatalogApplicationNames.Changed -= ApplicationNamesChanged;
            CatalogApplicationNames.Changed += ApplicationNamesChanged;
            if (Catalog == null) return;
            if (observedCatalog == null && Catalog is AppGrabberService service)
            {
                observedCatalog = service;
                service.EditCompleted += Catalog_EditCompleted;
                Catalog_EditCompleted(service, service.LastSaveResult);
            }
            if (!hasLoaded)
            {
                // Set Programs Menu to use appGrabber's ProgramList as its source
                categorizedProgramsList.ItemsSource = Catalog.CategoryList;
                searchResultsList.ItemsSource = _searchResults;
                btnClearProgramsSearch.Visibility = Visibility.Hidden;

                // set tab based on user preference
                int i = categorizedProgramsList.Items.IndexOf(PreferredCategory(Catalog.CategoryList, Preferences));
                categorizedProgramsList.SelectedIndex = i;

                hasLoaded = true;
            }
        }

        #region Sidebar items
        private void btnAppGrabber_Click(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            if (Catalog == null)
            {
                return;
            }
            
            if (OwnerMenuRoot != null) OwnerMenuRoot.IsSubmenuOpen = false;

            // Buttons capture the mouse; need to release so that mouse events go to the intended recipient after closing
            Mouse.Capture(null);

            Catalog.ShowDialog();
        }

        private void btnUninstallApps_Click(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive != true) return;
            // Buttons capture the mouse; need to release so that mouse events go to the intended recipient after closing
            Mouse.Capture(null);

            if (!Context.Commands.InvokeCommand("OpenProgramsControlPanel"))
                PlanBMessage.Show(DisplayString.sError_CantOpenAppWiz, DisplayString.sError_OhNo, MessageBoxButton.OK, PlanBMessageImage.Error);
        }
        #endregion

        #region Search
        /// <summary>
        /// Focuses the search box and kicks off a refresh of the all-apps cache used to search.
        /// Called by MenuBar when the Programs menu submenu opens.
        /// </summary>
        public void FocusSearchBox()
        {
            RefreshSearchCache();
            FocusSearchTextBox();
        }

        /// <summary>
        /// Clears the search box, returning the menu to the categorized view.
        /// Called by MenuBar when the Programs menu submenu closes.
        /// </summary>
        public void ResetSearch()
        {
            txtProgramsSearch.Clear();
        }

        private void FocusSearchTextBox()
        {
            txtProgramsSearch.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (menuLifetimeRevoked || Context?.IsActive == false || !IsLoaded) return;
                txtProgramsSearch.Focusable = true;
                txtProgramsSearch.Focus();
                Keyboard.Focus(txtProgramsSearch);
            }), DispatcherPriority.Render);
        }

        /// <summary>
        /// Refreshes the cache of all apps known to App Grabber (Start Menu + UWP), used as the
        /// search source. This performs a filesystem/registry scan, so it is run off the UI thread
        /// and only triggered once per menu open rather than per keystroke.
        /// </summary>
        private void RefreshSearchCache()
        {
            if (_isFetchingSearchCache || Catalog is null)
            {
                return;
            }

            _isFetchingSearchCache = true;

            Task.Run(Catalog.GetApps).ContinueWith(t =>
            {
                _isFetchingSearchCache = false;

                if (menuLifetimeRevoked || Context?.IsActive == false || !IsLoaded) return;

                if (t.IsFaulted)
                {
                    ShellLogger.Warning("ProgramsMenu: Unable to refresh app search cache.");
                    return;
                }

                _searchAppsCache = t.Result;
                if (Catalog == null) return;
                CatalogApplicationNames.Prepare(SearchApplications());

                if (!string.IsNullOrEmpty(txtProgramsSearch.Text))
                {
                    RunSearch(txtProgramsSearch.Text);
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void RunSearch(string query)
        {
            if (Catalog is null)
            {
                _searchResults.Clear();
                return;
            }

            var matches = CatalogApplicationNames.Search(SearchApplications(), query, MAX_SEARCH_RESULTS);
            var focused = (Keyboard.FocusedElement as FrameworkElement)?.DataContext as ApplicationInfo;
            bool hadFocus = focused != null && searchResultsList.IsKeyboardFocusWithin;
            // Reconcile by action reference. Alias text and changed sort order
            // cannot select a different launch profile or destroy unchanged rows.
            for (int i = _searchResults.Count - 1; i >= 0; i--)
                if (!matches.Any(app => ReferenceEquals(app, _searchResults[i]))) _searchResults.RemoveAt(i);
            for (int i = 0; i < matches.Count; i++)
            {
                int previous = -1;
                for (int j = 0; j < _searchResults.Count; j++)
                    if (ReferenceEquals(_searchResults[j], matches[i])) { previous = j; break; }
                if (previous < 0) _searchResults.Insert(i, matches[i]);
                else if (previous != i) _searchResults.Move(previous, i);
            }
            if (hadFocus)
            {
                searchResultsList.UpdateLayout();
                if (matches.Any(app => ReferenceEquals(app, focused)))
                {
                    int index = Enumerable.Range(0, _searchResults.Count).First(i => ReferenceEquals(_searchResults[i], focused));
                    var container = searchResultsList.ItemContainerGenerator.ContainerFromIndex(index) as DependencyObject;
                    FindRow(container)?.Focus();
                }
                else txtProgramsSearch.Focus();
            }
            static MenuItem FindRow(DependencyObject node)
            {
                if (node is MenuItem row) return row;
                if (node == null) return null;
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                    if (FindRow(System.Windows.Media.VisualTreeHelper.GetChild(node, i)) is { } child) return child;
                return null;
            }
        }

        private IEnumerable<ApplicationInfo> SearchApplications() => Catalog.CategoryList.Where(category => category.Type == AppCategoryType.QuickLaunch)
            .SelectMany(category => category).Concat(Catalog.CategoryList.FlatList)
            .Concat(_searchAppsCache ?? Enumerable.Empty<ApplicationInfo>());

        private bool namesRefreshQueued;
        private void ApplicationNamesChanged(object sender, EventArgs e)
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            lock (_searchResults)
            {
                if (namesRefreshQueued) return;
                namesRefreshQueued = true;
            }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                lock (_searchResults) namesRefreshQueued = false;
                if (!IsLoaded || Catalog == null) return;
                if (!string.IsNullOrEmpty(txtProgramsSearch.Text)) RunSearch(txtProgramsSearch.Text);
                else CatalogApplicationNames.Prepare(SearchApplications());
            }));
        }

        private void txtProgramsSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            string query = txtProgramsSearch.Text;
            bool isEmpty = string.IsNullOrEmpty(query);

            txtProgramsSearchPlaceholder.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;

            // SearchTextBoxClearButton's built-in empty-state trigger targets an element named
            // "searchStr" (from the original Search feature), which doesn't exist in this control,
            // so it never fires here; set the button's visibility directly instead.
            btnClearProgramsSearch.Visibility = isEmpty ? Visibility.Hidden : Visibility.Visible;

            if (isEmpty)
            {
                searchResultsList.Visibility = Visibility.Collapsed;
                categorizedProgramsList.Visibility = Visibility.Visible;
                _searchResults.Clear();
                return;
            }

            categorizedProgramsList.Visibility = Visibility.Collapsed;
            searchResultsList.Visibility = Visibility.Visible;

            RunSearch(query);
        }

        private void txtProgramsSearch_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            if (e.Key is Key.Return)
            {
                if (_searchResults.Count > 0)
                {
                    LaunchFromMenu(_searchResults[0]);
                    OwnerMenuRoot?.SetCurrentValue(MenuItem.IsSubmenuOpenProperty, false);
                }

                e.Handled = true;
            }
            else if (e.Key is Key.Escape && !string.IsNullOrEmpty(txtProgramsSearch.Text))
            {
                // clear the search on the first Escape; let a second Escape close the menu as usual
                txtProgramsSearch.Clear();
                e.Handled = true;
            }
        }

        private void btnClearProgramsSearch_Click(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            txtProgramsSearch.Clear();

            FocusSearchTextBox();
        }

        private void ctxSearchResultItem_Opened(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            ContextMenu menu = sender as ContextMenu;
            ApplicationInfo app = menu?.DataContext as ApplicationInfo;

            if (app is null)
            {
                return;
            }

            bool isPinned = app.Category != null;

            foreach (Control item in menu.Items)
            {
                switch (item.Name)
                {
                    case "miSearchResultAdmin":
                        item.Visibility = app.AllowRunAsAdmin ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    case "miSearchResultAdd":
                    case "sepSearchResultAdd":
                        item.Visibility = isPinned ? Visibility.Collapsed : Visibility.Visible;
                        break;
                    default:
                        break;
                }
            }
        }

        private void searchResults_AddToMenu(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem item = (MenuItem)sender;
            ApplicationInfo app = item.DataContext as ApplicationInfo;

            if (app.IsStoreApp)
            {
                Catalog.AddStoreApp(app.Target, AppCategoryType.Standard);
            }
            else
            {
                Catalog.AddByPath(app.Path, AppCategoryType.Standard);
            }

            // re-run the filter so this item now reflects its pinned state
            RunSearch(txtProgramsSearch.Text);
        }
        #endregion

        #region Context menu
        private void ctxProgramsItem_Opened(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            ContextMenu menu = sender as ContextMenu;

            foreach (Control item in menu.Items)
            {
                ApplicationInfo app = item.DataContext as ApplicationInfo;

                switch (item.Name)
                {
                    case "miProgramsItemAdmin":
                        item.Visibility = app.AllowRunAsAdmin ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    case "miProgramsItemRunAs":
                        item.Visibility = KeyboardUtilities.IsKeyDown(System.Windows.Forms.Keys.ShiftKey) && !app.IsStoreApp ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    default:
                        break;
                }
            }
        }

        private void programsMenu_Open(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem item = (MenuItem)sender;
            ApplicationInfo app = item.DataContext as ApplicationInfo;

            LaunchFromMenu(app);
        }

        private void LaunchFromMenu(ApplicationInfo app)
        {
            if (menuLifetimeRevoked) return;
            if (Context != null) Context.Launch(app);
            else Catalog.LaunchProgram(app);
        }

        private void programsMenu_OpenAsAdmin(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem item = (MenuItem)sender;
            ApplicationInfo app = item.DataContext as ApplicationInfo;

            Catalog.LaunchProgramAdmin(app);
        }

        private void programsMenu_OpenRunAs(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem item = (MenuItem)sender;
            ApplicationInfo app = item.DataContext as ApplicationInfo;

            Catalog.LaunchProgramVerb(app, "runasuser");
        }

        private void programsMenu_AddToQuickLaunch(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem item = (MenuItem)sender;
            ApplicationInfo app = item.DataContext as ApplicationInfo;

            Catalog.QuickLaunchManager.AddToQuickLaunch(app);
        }

        private void programsMenu_Rename(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem item = (MenuItem)sender;
            ApplicationInfo app = item.DataContext as ApplicationInfo;

            Catalog.RenameAppDialog(app, (bool? result) =>
            {
                Context?.OpenPrograms();
            });
        }

        private void programsMenu_Remove(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem item = (MenuItem)sender;
            ApplicationInfo app = item.DataContext as ApplicationInfo;

            Catalog.RemoveAppConfirm(app, (bool? result) =>
            {
                Context?.OpenPrograms();
            });
        }

        private void programsMenu_Properties(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem item = (MenuItem)sender;
            ApplicationInfo app = item.DataContext as ApplicationInfo;

            Catalog.ShowAppProperties(app);
        }

        private void miProgramsChangeCategory_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem mi = sender as MenuItem;
            ApplicationInfo ai = mi.DataContext as ApplicationInfo;
            mi.Items.Clear();

            // Dynamically add existing categories
            foreach (Category cat in Catalog.CategoryList)
            {
                if (cat.Type == 0 && cat != ai.Category)
                {
                    MenuItem newItem = new MenuItem();
                    newItem.Header = cat.DisplayName;

                    object[] appNewCat = new object[] { ai, cat };
                    newItem.DataContext = appNewCat;

                    newItem.Click += new RoutedEventHandler(miProgramsChangeCategory_Click);
                    mi.Items.Add(newItem);
                }
            }

            // Add separated option to add new category
            if (mi.Items.Count > 0)
            {
                mi.Items.Add(new Separator());
            }

            MenuItem addCategoryItem = new MenuItem();
            addCategoryItem.Header = DisplayString.sProgramsMenu_AddToNewCategory;
            addCategoryItem.Click += miProgramsAddCategory_Click;
            addCategoryItem.DataContext = ai;

            mi.Items.Add(addCategoryItem);
        }

        private void miProgramsChangeCategory_Click(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem mi = sender as MenuItem;
            object[] appNewCat = mi.DataContext as object[];
            ApplicationInfo ai = appNewCat[0] as ApplicationInfo;
            Category newCat = appNewCat[1] as Category;

            CatalogEditor.For(Catalog).Move(ai, newCat);
        }

        private void miProgramsAddCategory_Click(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem mi = sender as MenuItem;
            ApplicationInfo ai = mi.DataContext as ApplicationInfo;

            Common.MessageControls.Input inputControl = new Common.MessageControls.Input();
            inputControl.Initialize(DisplayString.sAppGrabber_Untitled);

            PlanBMessage.ShowControl(DisplayString.sProgramsMenu_AddCategoryInfo,
                DisplayString.sProgramsMenu_AddCategoryTitle,
                PlanBMessageImage.Default,
                inputControl,
                DisplayString.sInterface_OK,
                DisplayString.sInterface_Cancel,
                (bool? result) => {
                    if (result == true)
                    {
                        CatalogEditor.For(Catalog).AddCategory(inputControl.Text, ai);
                    }

                    Context?.OpenPrograms();
                });
        }
        #endregion

        #region Category context menu
        private void ContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            ContextMenu menu = sender as ContextMenu;
            Category category = menu.DataContext as Category;

            bool enableItems = category.Type <= 0;

            foreach (Control item in menu.Items)
            {
                item.IsEnabled = enableItems;

                if (item is MenuItem mi)
                {
                    if ((string)mi.CommandParameter == "MoveUp" && category.ParentCategoryList.IndexOf(category) <= CategoryList.MIN_CATEGORIES)
                    {
                        item.IsEnabled = false;
                    }
                    else if ((string)mi.CommandParameter == "MoveDown" && category.ParentCategoryList.IndexOf(category) >= category.ParentCategoryList.Count - 1)
                    {
                        item.IsEnabled = false;
                    }
                }
            }
        }
        
        private void categoryMenu_Rename(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem menuItem = sender as MenuItem;
            Category category = menuItem.DataContext as Category;

            Common.MessageControls.Input inputControl = new Common.MessageControls.Input();
            inputControl.Initialize(category.Name);

            PlanBMessage.ShowControl(string.Format(DisplayString.sProgramsMenu_RenameCategoryInfo, category.DisplayName),
                string.Format(DisplayString.sProgramsMenu_RenameTitle, category.DisplayName),
                PlanBMessageImage.Default,
                inputControl,
                DisplayString.sInterface_Rename,
                DisplayString.sInterface_Cancel,
                (bool? result) => {
                    if (result == true)
                    {
                        CatalogEditor.For(Catalog).Rename(category, inputControl.Text);
                    }

                    Context?.OpenPrograms();
                });
        }

        private void categoryMenu_Delete(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem menuItem = sender as MenuItem;
            Category category = menuItem.DataContext as Category;
            CategoryList catList = category.ParentCategoryList;

            PlanBMessage.ShowOkCancel(string.Format(DisplayString.sProgramsMenu_DeleteCategoryInfo, category.DisplayName, Catalog.CategoryList.GetSpecialCategory(AppCategoryType.All)),
                string.Format(DisplayString.sProgramsMenu_DeleteCategoryTitle, category.DisplayName),
                PlanBMessageImage.Warning,
                DisplayString.sInterface_Yes,
                DisplayString.sInterface_No,
                (bool? result) => {
                    if (result == true)
                    {
                        CatalogEditor.For(Catalog).Delete(category);
                    }

                    Context?.OpenPrograms();
                });
        }

        private void categoryMenu_MoveUp(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem menuItem = sender as MenuItem;
            Category category = menuItem.DataContext as Category;
            CategoryList catList = category.ParentCategoryList;

            CatalogEditor.For(Catalog).Reorder(category, catList.IndexOf(category) - 1);
        }

        private void categoryMenu_MoveDown(object sender, RoutedEventArgs e)
        {
            if (menuLifetimeRevoked || Context?.IsActive == false) return;
            MenuItem menuItem = sender as MenuItem;
            Category category = menuItem.DataContext as Category;
            CategoryList catList = category.ParentCategoryList;

            CatalogEditor.For(Catalog).Reorder(category, catList.IndexOf(category) + 1);
        }
        #endregion
    }

    // TabControl's item peer exposes its categories but omits buttons supplied
    // by this template. Retain the category peers and expose the actual actions.
    public sealed class ProgramsCategoryTabs : TabControl
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new ProgramsCategoryTabsPeer(this);

        private sealed class ProgramsCategoryTabsPeer : TabControlAutomationPeer
        {
            internal ProgramsCategoryTabsPeer(ProgramsCategoryTabs owner) : base(owner) { }

            protected override List<AutomationPeer> GetChildrenCore()
            {
                var children = base.GetChildrenCore() ?? new List<AutomationPeer>();
                var tabs = (ProgramsCategoryTabs)Owner;
                tabs.ApplyTemplate();
                foreach (string part in new[] { "btnAppGrabber", "btnUninstallApps" })
                {
                    if (tabs.Template?.FindName(part, tabs) is Button button && button.IsVisible)
                    {
                        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
                        if (peer != null && !children.Contains(peer)) children.Add(peer);
                    }
                }
                return children;
            }
        }
    }

    // ItemsControl's data-item peer does not expose a MenuItem nested in a
    // ContentPresenter. Publish the actual realized controls and their bindings.
    public sealed class ProgramsApplicationList : ItemsControl
    {
        private bool automationRefreshQueued;
        private readonly HashSet<MenuItem> observedRows = new();
        public ProgramsApplicationList()
        {
            ItemContainerGenerator.StatusChanged += (_, __) => RefreshAutomationChildren();
            Loaded += (_, __) => RefreshAutomationChildren();
            IsVisibleChanged += (_, __) => RefreshAutomationChildren();
            Unloaded += (_, __) => { ObserveRows(Array.Empty<MenuItem>()); RefreshAutomationChildren(); };
        }
        protected override void OnItemsChanged(NotifyCollectionChangedEventArgs e)
        {
            base.OnItemsChanged(e);
            RefreshAutomationChildren();
        }
        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            RefreshAutomationChildren();
        }
        private void RowLoaded(object sender, RoutedEventArgs e) => RefreshAutomationChildren();
        private void RowChanged(object sender, DependencyPropertyChangedEventArgs e) => RefreshAutomationChildren();
        private void ObserveRows(IEnumerable<MenuItem> rows)
        {
            var current = rows.ToHashSet();
            foreach (var row in observedRows.Except(current).ToArray())
            {
                row.Loaded -= RowLoaded; row.Unloaded -= RowLoaded;
                row.IsVisibleChanged -= RowChanged; row.DataContextChanged -= RowChanged;
                observedRows.Remove(row);
            }
            foreach (var row in current.Except(observedRows))
            {
                row.Loaded += RowLoaded; row.Unloaded += RowLoaded;
                row.IsVisibleChanged += RowChanged; row.DataContextChanged += RowChanged;
                observedRows.Add(row);
            }
        }
        private void RefreshAutomationChildren()
        {
            if (automationRefreshQueued || Dispatcher.HasShutdownStarted) return;
            automationRefreshQueued = true;
            Dispatcher.BeginInvoke(new Action(() => {
                automationRefreshQueued = false;
                if (Dispatcher.HasShutdownStarted) return;
                ObserveRows(IsLoaded ? Rows() : Array.Empty<MenuItem>());
                if (UIElementAutomationPeer.FromElement(this) is AutomationPeer peer)
                {
                    peer.ResetChildrenCache();
                    peer.InvalidatePeer();
                }
            }), DispatcherPriority.Loaded);
        }
        private IEnumerable<MenuItem> Rows()
        {
            for (int i = 0; i < Items.Count; i++)
                if (ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject container)
                    foreach (var row in Descendants(container)) yield return row;
            static IEnumerable<MenuItem> Descendants(DependencyObject node)
            {
                if (node is MenuItem row) { yield return row; yield break; }
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                    foreach (var child in Descendants(System.Windows.Media.VisualTreeHelper.GetChild(node, i))) yield return child;
            }
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new ProgramsApplicationListPeer(this);
        private sealed class ProgramsApplicationListPeer : FrameworkElementAutomationPeer
        {
            internal ProgramsApplicationListPeer(ProgramsApplicationList owner) : base(owner) { }
            protected override string GetClassNameCore() => nameof(ProgramsApplicationList);
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
            protected override List<AutomationPeer> GetChildrenCore()
            {
                var result = new List<AutomationPeer>();
                var list = (ProgramsApplicationList)Owner;
                foreach (var item in list.Rows())
                    if (item.IsVisible && UIElementAutomationPeer.CreatePeerForElement(item) is AutomationPeer peer) result.Add(peer);
                return result;
            }
        }
    }
}
