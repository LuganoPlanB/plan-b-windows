// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.ShellFolders;
using ManagedShell.ShellFolders.Enums;

namespace PlanBDesktop.Common
{
    /// <summary>
    /// Interaction logic for Icon.xaml
    /// </summary>
    public partial class Icon : UserControl
    {
        private static readonly string[] ImageFileTypes = { ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".png" };
        
        public bool IsRenaming { get; private set; }
        public ShellFile File { get; private set; }

        private readonly FileOperationWorker _fileWorker;

        public Icon()
        {
            InitializeComponent();
            
            _fileWorker = new FileOperationWorker();
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            // set ShellFile from binding
            File = DataContext as ShellFile;
            if (File != null)
            {
                txtFilename.Height = 35;
                txtRename.Height = 34;
                txtRename.Margin = new Thickness(5, 0, 5, 2);
                Binding iconBinding = new Binding("LargeIcon");
                iconBinding.Mode = BindingMode.OneWay;
                iconBinding.FallbackValue = FindResource("NullIcon") as BitmapImage;
                iconBinding.TargetNullValue = FindResource("NullIcon") as BitmapImage;
                imgIcon.SetBinding(Image.SourceProperty, iconBinding);
                
                if (!File.IsFolder && ImageFileTypes.Contains(Path.GetExtension(File.Path).ToLower()))
                {
                    // set icon thumbnail shadow
                    imgIcon.Effect = new DropShadowEffect
                    {
                        Color = Color.FromRgb(0, 0, 0),
                        Direction = 270,
                        ShadowDepth = 1,
                        BlurRadius = 4,
                        Opacity = 0.5
                    };
                }
                else
                {
                    imgIcon.Effect = null;
                }

            }
        }

        #region Rename
        public void BeginRename()
        {
            txtRename.Visibility = Visibility.Visible;
            bdrFilename.Visibility = Visibility.Collapsed;

            int selectionLength = txtFilename.Text.Length;
            if (txtFilename.Text.Contains("."))
            {
                selectionLength = txtFilename.Text.LastIndexOf('.');
            }
            
            txtRename.Focus();
            txtRename.Select(0, selectionLength);

            IsRenaming = true;
        }

        private void txtRename_LostKeyboardFocus(object sender, RoutedEventArgs e)
        {
            TextBox box = sender as TextBox;

            if (box == null || File == null)
            {
                return;
            }
            
            try
            {
                File.Rename(box.Text);
            }
            catch (Exception exception)
            {
                box.Text = File.FileName;
                PlanBMessage.Show("The file was unable to be renamed because: " + exception.Message, "Unable to rename", MessageBoxButton.OK, PlanBMessageImage.Error);
            }

            foreach (UIElement peer in (box.Parent as DockPanel).Children)
            {
                if (peer is Border)
                {
                    peer.Visibility = Visibility.Visible;
                }
            }

            box.Visibility = Visibility.Collapsed;
            IsRenaming = false;
        }

        private void txtRename_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                (sender as TextBox)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }

            e.Handled = true;
        }
        #endregion

        #region Drop
        private bool isDropMove;
        private void btnFile_DragOver(object sender, DragEventArgs e)
        {
            if (!IsRenaming)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(typeof(ShellItem)))
                {
                    if ((e.KeyStates & DragDropKeyStates.RightMouseButton) != 0)
                    {
                        e.Effects = DragDropEffects.Copy;
                        isDropMove = false;
                    }
                    else if ((e.KeyStates & DragDropKeyStates.LeftMouseButton) != 0)
                    {
                        e.Effects = DragDropEffects.Move;
                        isDropMove = true;
                    }
                }
                else
                {
                    e.Effects = DragDropEffects.None;
                    isDropMove = false;
                }

                e.Handled = true;
            }
        }

        private void btnFile_Drop(object sender, DragEventArgs e)
        {
            if (!IsRenaming)
            {
                string[] fileNames = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (e.Data.GetDataPresent(typeof(ShellItem)) && e.Data.GetData(typeof(ShellItem)) is ShellItem dropData)
                {
                    fileNames = new[] { dropData.Path };
                }

                if (fileNames != null && _fileWorker != null)
                {
                    _fileWorker.PerformOperation(isDropMove ? FileOperation.Move : FileOperation.Copy, 
                        fileNames, 
                        File.IsFolder ? File.Path : Path.GetDirectoryName(File.Path));

                    e.Handled = true;
                }
            }
        }
        #endregion

        #region Drag
        private Point? startPoint;
        private bool inDrag;

        private void btnFile_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            // Store the mouse position
            if (!IsRenaming)
            {
                startPoint = e.GetPosition(this);
            }
        }

        private void btnFile_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            // Reset the mouse position
            if (!IsRenaming)
            {
                startPoint = null;
            }
        }

        private void btnFile_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (File == null)
            {
                return;
            }

            if (!File.IsFileSystem)
            {
                // we can only perform file operations on filesystem objects
                return;
            }
            
            if (!IsRenaming)
            {
                if (!inDrag && startPoint != null)
                {
                    inDrag = true;

                    Point mousePos = e.GetPosition(this);

                    if (mousePos.X == 0 && mousePos.Y == 0)
                    {
                        // sometimes we get an invalid position, ignore it so we don't start a drag operation
                        startPoint = null;
                        return;
                    }
                    
                    Vector diff = (Point)startPoint - mousePos;

                    if (mousePos.Y <= ActualHeight && ((Point)startPoint).Y <= ActualHeight &&
                        (e.LeftButton == MouseButtonState.Pressed || e.RightButton == MouseButtonState.Pressed) &&
                        (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
                            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance))
                    {
                        Button button = sender as Button;
                        DataObject dragObject = new DataObject();

                        try
                        {
                            dragObject.SetFileDropList(
                                new System.Collections.Specialized.StringCollection { File.Path });
                            
                            DragDrop.DoDragDrop(button, dragObject,
                                (e.RightButton == MouseButtonState.Pressed
                                    ? DragDropEffects.All
                                    : DragDropEffects.Move) | DragDropEffects.Link);
                        }
                        catch (Exception exception)
                        {
                            ShellLogger.Warning($"Icon: Unable to perform drag-drop operation: {exception.Message}");
                        }

                        // reset the stored mouse position
                        startPoint = null;
                    }
                    else if (e.LeftButton != MouseButtonState.Pressed && e.RightButton != MouseButtonState.Pressed)
                    {
                        // reset the stored mouse position
                        startPoint = null;
                    }

                    inDrag = false;
                }

                e.Handled = true;
            }
        }
        #endregion

    }
}
