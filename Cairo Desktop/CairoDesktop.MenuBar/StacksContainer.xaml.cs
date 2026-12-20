using CairoDesktop.Common;
using CairoDesktop.Infrastructure.ObjectModel;
using ManagedShell.ShellFolders;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CairoDesktop.MenuBar
{
    /// <summary>
    /// Interaction logic for StacksContainer.xaml
    /// </summary>
    public partial class StacksContainer : UserControl
    {
        private NavigationContext context;
        public NavigationContext Context
        {
            get => context;
            set
            {
                context = value;
                if (value == null) CloseMenus(this);
                DataContext = value?.Stacks;
            }
        }
        private static void CloseMenus(DependencyObject node)
        {
            if (node is FrameworkElement element && element.ContextMenu != null) element.ContextMenu.IsOpen = false;
            if (node is MenuItem root) root.IsSubmenuOpen = false;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                CloseMenus(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
        }

        public static DependencyProperty PopupWidthProperty = DependencyProperty.Register("PopupWidth", typeof(double), typeof(StacksContainer), new PropertyMetadata(new double()));
        public double PopupWidth
        {
            get { return (double)GetValue(PopupWidthProperty); }
            set { SetValue(PopupWidthProperty, value); }
        }

        public StacksContainer()
        {
            InitializeComponent();

            // Shared catalog is injected; the view owns no monitor or native resource.
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (Context?.IsActive != true) return;
            Context.Stacks.RemoveLocation((sender as MenuItem).CommandParameter as ShellFolder);
        }

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            if (Context?.IsActive != true) return;
            OpenDir((sender as ICommandSource).CommandParameter.ToString(), true);
        }

        private void OpenDesktop_Click(object sender, RoutedEventArgs e)
        {
            if (Context?.IsActive != true) return;
            OpenDir((sender as ICommandSource).CommandParameter.ToString(), false);
        }

        private void NameLabel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (Context?.IsActive != true) return;
            // set popup width in case the display changed
            if (e.ChangedButton == MouseButton.Left && Context?.IsActive == true)
            {
                PopupWidth = Context.PopupWidth();
            }
        }

        private void NameLabel_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (Context?.IsActive != true) return;
            // Open folders with middle button clicks.
            if (e.ChangedButton == MouseButton.Middle)
            {
                // Some checks just in case.
                ICommandSource cmdsrc = sender as ICommandSource;
                if (cmdsrc?.CommandParameter is ShellFolder cmdparam)
                {
                    OpenDir(cmdparam.Path, !Context.Settings.FoldersOpenDesktopOverlay);
                    e.Handled = true;
                }
            }
        }

        /// <summary>
        /// Launches the FileManager specified in the application Settings object to the specified directory.
        /// </summary>
        /// <param name="directoryPath">Directory to open.</param>
        /// <param name="alwaysOpenWithShell">If true, user preferences will not be honored and the shell will always be used to open the directory.</param>
        internal void OpenDir(string directoryPath, bool alwaysOpenWithShell)
        {
            if (Context?.IsActive != true) return;
            if (!Context.Commands.InvokeCommand(alwaysOpenWithShell ? "OpenLocationInWindow" : "OpenLocation", ("Path", directoryPath)))
            {
                CairoMessage.Show(Common.Localization.DisplayString.sError_FileNotFoundInfo, Common.Localization.DisplayString.sError_OhNo, MessageBoxButton.OK, CairoMessageImage.Error);
            }
        }

        #region Drag and drop

        private Point? startPoint;
        private bool ctxOpen;
        private bool inMove;

        private void locationDisplay_DragEnter(object sender, DragEventArgs e)
        {
            if (Context?.IsActive != true) return;
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Link;
            }
            else if (e.Data.GetDataPresent(typeof(ShellFolder)))
            {
                e.Effects = DragDropEffects.Move;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }

            e.Handled = true;
        }

        private void locationDisplay_DragOver(object sender, DragEventArgs e)
        {
            if (Context?.IsActive != true) return;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop) && !e.Data.GetDataPresent(typeof(ShellFolder)))
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
            }
            else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                // check to see if there at least one path we can add
                string[] fileNames = e.Data.GetData(DataFormats.FileDrop) as string[];
                bool canAdd = false;
                if (fileNames != null)
                {
                    foreach (string fileName in fileNames)
                    {
                        if (Context.Stacks.CanAdd(fileName))
                        {
                            canAdd = true;
                            break;
                        }
                    }
                }

                if (!canAdd)
                {
                    e.Effects = DragDropEffects.None;
                    e.Handled = true;
                }
            }
        }

        private void locationDisplay_Drop(object sender, DragEventArgs e)
        {
            if (Context?.IsActive != true) return;
            string[] fileNames = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (fileNames != null)
            {
                foreach (string fileName in fileNames)
                {
                    Context.Stacks.AddLocation(fileName);
                }
            }
            else if (e.Data.GetDataPresent(typeof(ShellFolder)))
            {
                ShellFolder dropData = e.Data.GetData(typeof(ShellFolder)) as ShellFolder;

                int initialIndex = Context.Stacks.StackLocations.IndexOf(dropData);
                Context.Stacks.StackLocations.Move(initialIndex, Context.Stacks.StackLocations.Count - 1);
            }

            e.Handled = true;
        }

        private void StackMenu_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (Context?.IsActive != true) return;
            if (!ctxOpen)
            {
                // Store the mouse position
                startPoint = e.GetPosition(this);
            }
        }

        private void StackMenu_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (Context?.IsActive != true) return;
            if (!inMove && startPoint != null && !ctxOpen)
            {
                inMove = true;

                Point mousePos = e.GetPosition(this);
                Vector diff = (Point)startPoint - mousePos;

                if (mousePos.Y <= ActualHeight && ((Point)startPoint).Y <= ActualHeight && e.LeftButton == MouseButtonState.Pressed && (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance))
                {
                    Menu menu = sender as Menu;
                    ShellFolder selectedDir = menu.DataContext as ShellFolder;

                    try
                    {
                        DragDrop.DoDragDrop(menu, selectedDir, DragDropEffects.Move);
                    }
                    catch { }

                    // reset the stored mouse position
                    startPoint = null;

                    e.Handled = true;
                }

                inMove = false;
            }
        }

        private void StackMenu_Drop(object sender, DragEventArgs e)
        {
            if (Context?.IsActive != true) return;
            Menu dropContainer = sender as Menu;
            ShellFolder replacedDir = dropContainer.DataContext as ShellFolder;

            string[] fileNames = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (fileNames != null)
            {
                foreach (string fileName in fileNames)
                {
                    if (Context.Stacks.AddLocation(fileName))
                    {
                        int dropIndex = Context.Stacks.StackLocations.IndexOf(replacedDir);
                        Context.Stacks.StackLocations.Move(Context.Stacks.StackLocations.Count - 1, dropIndex);
                    }
                }
            }
            else if (e.Data.GetDataPresent(typeof(ShellFolder)))
            {
                ShellFolder dropData = e.Data.GetData(typeof(ShellFolder)) as ShellFolder;

                int initialIndex = Context.Stacks.StackLocations.IndexOf(dropData);
                int dropIndex = Context.Stacks.StackLocations.IndexOf(replacedDir);
                Context.Stacks.StackLocations.Move(initialIndex, dropIndex);
            }

            e.Handled = true;
        }

        private void StackMenu_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (Context?.IsActive != true) return;
            // reset the stored mouse position
            startPoint = null;
        }

        private void ContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (Context?.IsActive != true) return;
            startPoint = null;
            ctxOpen = true;
            // TODO: When this becomes an extension, use injected IDesktopManager
            bool desktopAvailable = Context?.DesktopAvailable() == true;

            ContextMenu menu = (sender as ContextMenu);
            foreach (Control item in menu.Items)
            {
                if (item.Name == "miOpenOnDesktop")
                {
                    item.Visibility = (!Context.Settings.EnableDynamicDesktop || !desktopAvailable) ?
                        Visibility.Collapsed : Visibility.Visible;
                    return;
                }
            }
        }

        private void ContextMenu_Closed(object sender, RoutedEventArgs e)
        {
            if (Context?.IsActive != true) return;
            ctxOpen = false;
        }

        #endregion

        private void MenuItem_OnSubmenuOpened(object sender, RoutedEventArgs e)
        {
            if (Context?.IsActive != true) return;
            if (sender is MenuItem menuItem)
            {
                if (menuItem.Items.Count > 0 && menuItem.Items[0] is MenuItem subMenuItem)
                {
                    StacksScroller scroller = new StacksScroller()
                    {
                        DataContext = menuItem.DataContext,
                        ParentContainer = this,
                        ParentMenuItem = menuItem,
                        _commandService = Context.Commands
                    };
                    subMenuItem.Header = scroller;
                }
            }
        }
    }
}
