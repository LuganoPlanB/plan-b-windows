// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.Infrastructure.ObjectModel;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.ShellFolders;
using ManagedShell.ShellFolders.Enums;

namespace PlanBDesktop.MenuBar
{
    /// <summary>
    /// Interaction logic for StacksScroller.xaml
    /// </summary>
    public partial class StacksScroller : UserControl
    {
        public static DependencyProperty ParentContainerProperty = DependencyProperty.Register("ParentContainer", typeof(StacksContainer), typeof(StacksScroller), new PropertyMetadata(null));
        public StacksContainer ParentContainer
        {
            get { return (StacksContainer)GetValue(ParentContainerProperty); }
            set { SetValue(ParentContainerProperty, value); }
        }

        public MenuItem ParentMenuItem;
        internal ICommandService _commandService;
        
        private FolderView folderView;
        private ShellFolder stateFolder;
        private object savedSelection;
        private double savedOffset;
        private int bindingVersion;
        private Icon LastIconSelected;
        private Dictionary<uint, string> ContextMenuCommandUIDs = new Dictionary<uint, string>();

        public StacksScroller()
        {
            InitializeComponent();
        }

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            if (ParentContainer != null && ParentContainer.Context?.IsActive != true) return;
            if (sender == null)
            {
                return;
            }

            Close();

            ParentContainer?.OpenDir((sender as ICommandSource).CommandParameter.ToString());
        }

        private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender != null)
            {
                var scrollViewer = VisualTreeHelper.GetChild(sender as ListView, 0) as ScrollViewer;

                if (scrollViewer == null)
                    return;

                if (e.Delta < 0)
                    scrollViewer.LineRight();
                else
                    scrollViewer.LineLeft();

                e.Handled = true;
            }
        }

        private void StacksScroller_OnLoaded(object sender, RoutedEventArgs e)
        {
            Scroller.SetBinding(WidthProperty, new Binding("PopupWidth") { Source = ParentContainer });
            BindFolder();
        }

        private void StacksScroller_OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsLoaded) BindFolder();
            else if (!ReferenceEquals(e.NewValue, stateFolder))
            {
                ReleaseFolder();
                stateFolder = null;
                savedSelection = null;
                savedOffset = 0;
            }
        }

        private void StacksScroller_OnUnloaded(object sender, RoutedEventArgs e) { ReleaseFolder(); }

        private void ReleaseFolder()
        {
            bindingVersion++;
            if (folderView == null) return;
            savedSelection = Scroller.SelectedItem;
            savedOffset = FindScroller()?.HorizontalOffset ?? 0;
            folderView.Dispose();
            folderView = null;
            Scroller.ItemsSource = null;
            LastIconSelected = null;
        }

        private ScrollViewer FindScroller()
        {
            return VisualTreeHelper.GetChildrenCount(Scroller) > 0 ? VisualTreeHelper.GetChild(Scroller, 0) as ScrollViewer : null;
        }

        private void BindFolder()
        {
            ReleaseFolder();
            if (!(DataContext is ShellFolder folder)) { stateFolder = null; savedSelection = null; savedOffset = 0; return; }
            if (!ReferenceEquals(stateFolder, folder)) { savedSelection = null; savedOffset = 0; }
            stateFolder = folder;
            var next = new FolderView(folder);
            folderView = next;
            Scroller.ItemsSource = next.DisplayItems;
            if (savedSelection != null && Scroller.Items.Contains(savedSelection)) Scroller.SelectedItem = savedSelection;
            int version = ++bindingVersion;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsLoaded && version == bindingVersion && ReferenceEquals(folderView, next)) FindScroller()?.ScrollToHorizontalOffset(savedOffset);
            }));
        }

        private void Close()
        {
            try
            {
                // For some reason the framework throws an NRE here if you attempt to drag a non-filesystem file, so catch it
                if (ParentMenuItem != null)
                {
                    ParentMenuItem.IsSubmenuOpen = false;

                    // Stacks capture the mouse; need to release so that mouse events go to the intended recipient after closing
                    Mouse.Capture(null);
                }
            }
            catch (Exception e)
            {
                ShellLogger.Warning($"StacksScroller: Unable to close stack: {e.Message}");
            }
            
        }
        
        #region Icons
        private void Icon_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            Icon icon = sender as Icon;
            if (icon == null || icon.IsRenaming)
            {
                return;
            }

            e.Handled = true;

            ShellFile file = icon.DataContext as ShellFile;
            
            Close();

            if (file == null || string.IsNullOrWhiteSpace(file.Path))
            {
                PlanBMessage.Show(DisplayString.sError_FileNotFoundInfo, DisplayString.sError_OhNo, MessageBoxButton.OK,
                    PlanBMessageImage.Error);
                return;
            }

            if (!InvokeContextMenu(file, false))
            {
                PlanBMessage.Show(DisplayString.sError_FileNotFoundInfo, DisplayString.sError_OhNo, MessageBoxButton.OK,
                    PlanBMessageImage.Error);
            }
        }

        private void Icon_OnMouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            Icon icon = sender as Icon;
            if (icon == null || icon.IsRenaming)
            {
                return;
            }

            icon.CaptureMouse();
            ShellFile file = icon.DataContext as ShellFile;
            LastIconSelected = icon;

            if (InvokeContextMenu(file, true))
            {
                e.Handled = true;

                if (LastIconSelected != null && LastIconSelected.IsRenaming)
                {
                    LastIconSelected = null;
                    
                    // user selected rename, so keep things open
                    return;
                }

                LastIconSelected = null;

                Close();
            }
        }
        #endregion

        #region Context menu
        private ShellMenuCommandBuilder GetFileCommandBuilder(ShellFile file)
        {
            if (file == null)
            {
                return new ShellMenuCommandBuilder();
            }

            ShellMenuCommandBuilder builder = new ShellMenuCommandBuilder();

            var commands = _commandService.Commands.Where(command => command is IShellItemCommandInfo);
            uint uid = (uint)Enum.GetValues(typeof(CommonContextMenuItem)).Cast<CommonContextMenuItem>().Max();

            ContextMenuCommandUIDs.Clear();

            foreach (var command in commands)
            {
                if (command is IShellItemCommandInfo fileCommand && fileCommand.IsAvailableForShellItem(file))
                {
                    uid++;
                    ContextMenuCommandUIDs.Add(uid, command.Identifier);
                    builder.AddCommand(new ShellMenuCommand
                    {
                        Flags = MFT.BYCOMMAND,
                        Label = fileCommand.LabelForShellItem(file),
                        UID = uid
                    });
                }
            }

            if (builder.Commands.Count > 0)
            {
                // Folder activation uses the configured file manager, including Shift clicks.
                if (ContextMenuCommandUIDs.ContainsValue("OpenLocation"))
                {
                    builder.DefaultItemUID = ContextMenuCommandUIDs.FirstOrDefault(item => item.Value == "OpenLocation").Key;
                }

                builder.AddSeparator();
            }

            return builder;
        }

        private bool InvokeContextMenu(ShellFile file, bool isInteractive)
        {
            if (ParentContainer != null && ParentContainer.Context?.IsActive != true) return false;
            if (file == null)
            {
                return false;
            }
            
            var _ = new ShellItemContextMenu(new ShellItem[] { file }, DataContext as ShellFolder, IntPtr.Zero, HandleFileAction, isInteractive, GetFileCommandBuilder(file), new ShellMenuCommandBuilder());
            return true;
        }

        private bool HandleFileAction(string action, ShellItem[] items, bool allFolders)
        {
            // Handle a retired callback without permitting a native default action.
            if (ParentContainer != null && ParentContainer.Context?.IsActive != true) return true;
            if (items.Length < 1)
            {
                return false;
            }

            bool handled = false;
            switch (action)
            {
                case CommonContextMenuVerb.Rename:
                    LastIconSelected?.BeginRename();
                    return true; // don't reset LastIconSelected yet so that we can tell that it entered rename mode
                default:
                    // handle desktop commands
                    if (uint.TryParse(action, out uint planBAction) && ContextMenuCommandUIDs.TryGetValue(planBAction, out string identifier))
                    {
                        _commandService.InvokeCommand(identifier, ("Path", items[0].Path));
                        handled = true;
                    }
                    break;
            }

            LastIconSelected = null;
            return handled;
        }
        #endregion
    }
}
