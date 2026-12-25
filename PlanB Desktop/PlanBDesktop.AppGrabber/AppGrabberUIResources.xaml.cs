// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;

namespace PlanBDesktop.AppGrabber
{
    partial class AppGrabberUIResources : ResourceDictionary
    {
        bool isDragging = false;

        private void DelCatButtonShown(object sender, EventArgs e)
        {
            Button button = sender as Button;
            Category actionableCategory = button.CommandParameter as Category;
            if (actionableCategory.Type > 0)
            {
                button.Visibility = Visibility.Collapsed;
            }
        }

        private void Category_Block_DoubleClick(object sender, MouseEventArgs e)
        {
            if (e.RightButton == MouseButtonState.Pressed)
            {
                TextBlock block = sender as TextBlock;
                // Do not allow special category to be renamed.
                if ((block.DataContext as Category).Type > 0) return;

                foreach (UIElement peer in (block.Parent as DockPanel).Children)
                {
                    if (peer is TextBox)
                    {
                        peer.Visibility = Visibility.Visible;
                        peer.Focus();
                        (peer as TextBox).ContextMenu = null;
                        (peer as TextBox).SelectAll();
                    }
                }
                block.Visibility = Visibility.Collapsed;
            }
        }

        private void CategoryButtonClicked(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            Category actionableCategory = button.CommandParameter as Category;
            CategoryList catList = actionableCategory.ParentCategoryList;
            switch (button.Content as string)
            {
                case "5":
                    new CatalogEditor(catList).Reorder(actionableCategory, catList.IndexOf(actionableCategory) - 1);
                    break;
                case "6":
                    new CatalogEditor(catList).Reorder(actionableCategory, catList.IndexOf(actionableCategory) + 1);
                    break;
                case "r":
                    new CatalogEditor(catList).Delete(actionableCategory);
                    break;
            }
        }

        private void TextBox_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                (sender as TextBox).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
        }

        private void Category_Label_Edit_End(object sender, RoutedEventArgs e)
        {
            TextBox box = sender as TextBox;
            if (box.DataContext is Category category)
                new CatalogEditor(category.ParentCategoryList).Rename(category, box.Text);
            foreach (UIElement peer in (box.Parent as DockPanel).Children)
            {
                if (peer is TextBlock)
                {
                    peer.Visibility = Visibility.Visible;
                }
            }
            box.Visibility = Visibility.Collapsed;
        }

        private void ListView_Focus_Lost(object sender, RoutedEventArgs e)
        {
            ListView view = sender as ListView;
            view.SelectedIndex = -1;
        }

        private void ListView_DragEnter(object sender, DragEventArgs e)
        {
            if (isDragging && e.Data.GetData(typeof(ApplicationInfo)) is ApplicationInfo)
            {
                e.Effects = DragDropEffects.Move | DragDropEffects.Copy;
            }
        }

        private void ListView_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(ApplicationInfo)))
            {
                ApplicationInfo dropData = e.Data.GetData(typeof(ApplicationInfo)) as ApplicationInfo;
                ListView dropTarget = sender as ListView;

                if (dropTarget.ItemsSource is Category)
                {
                    Category target = dropTarget.ItemsSource as Category;

                    if (target.Type == AppCategoryType.QuickLaunch)
                    {
                        e.Effects = DragDropEffects.Copy;

                        int index = (e.OriginalSource as FrameworkElement)?.DataContext is ApplicationInfo over ? CatalogEditor.IndexOfEntry(target, over) : -1;
                        var editor = new CatalogEditor(target.ParentCategoryList);
                        if (target.Contains(dropData)) editor.ReorderPin(dropData, index);
                        else editor.Pin(dropData, index);
                    }
                    else if (sourceView != null && sourceView != sender)
                    {
                        e.Effects = DragDropEffects.Move;

                        Category source = sourceView.ItemsSource as Category;

                        new CatalogEditor(target.ParentCategoryList).Move(dropData, target);

                        if (source.Type != AppCategoryType.QuickLaunch)
                        {
                            if (dropTarget.Items.Contains(dropData))
                            {
                                dropTarget.ScrollIntoView(dropTarget.Items[dropTarget.Items.IndexOf(dropData)]);
                            }
                        }
                    }
                }
                else
                {
                    e.Effects = DragDropEffects.Move;

                    (sourceView.ItemsSource as IList<ApplicationInfo>).Remove(dropData);
                    (dropTarget.ItemsSource as IList<ApplicationInfo>).Add(dropData);

                    if (dropTarget.Items.Contains(dropData))
                    {
                        dropTarget.ScrollIntoView(dropTarget.Items[dropTarget.Items.IndexOf(dropData)]);
                    }
                }
            }
            else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] fileNames = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (fileNames != null)
                {
                    ListView dropTarget = sender as ListView;

                    if (!(dropTarget.ItemsSource is Category))
                    {
                        foreach (String fileName in fileNames)
                        {

                            if (ShellHelper.Exists(fileName))
                            {
                                ApplicationInfo customApp = AppGrabberService.PathToApp(fileName, false, false);
                                if (!object.ReferenceEquals(customApp, null))
                                {
                                    (dropTarget.ItemsSource as IList<ApplicationInfo>).Add(customApp);

                                    if (dropTarget.Items.Contains(customApp))
                                    {
                                        dropTarget.ScrollIntoView(dropTarget.Items[dropTarget.Items.IndexOf(customApp)]);
                                    }
                                }
                            }
                        }
                    }
                }
            }

            sourceView = null;
            isDragging = false;
        }

        private void ListView_DragLeave(object sender, DragEventArgs e)
        {
            (sender as ListView).AllowDrop = true;
            e.Effects = DragDropEffects.Move | DragDropEffects.Copy;
        }

        ListView sourceView;
        private void ListView_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && e.OriginalSource.GetType() != typeof(System.Windows.Controls.Primitives.Thumb) && e.OriginalSource.GetType() != typeof(System.Windows.Controls.Primitives.RepeatButton) && e.OriginalSource.GetType() != typeof(System.Windows.Controls.Primitives.Track))
            {
                sourceView = sender as ListView;

                if (sourceView.SelectedItem != null)
                {
                    isDragging = true;
                    try
                    {
                        DragDrop.DoDragDrop(sourceView, sourceView.SelectedItem, DragDropEffects.Move | DragDropEffects.Copy);
                    }
                    catch (Exception ex)
                    {
                        //Output the reason to the debugger
                        ShellLogger.Warning("AppGrabber: operation unavailable.");
                    }
                }
            }
        }

        // Moving Categories Around
        private void TextBlock_PreviewDragEnter(object sender, DragEventArgs e)
        {
            string[] formats = e.Data.GetFormats();
            bool b = e.Data.GetDataPresent(typeof(Category));
            if (isDragging && e.Data.GetDataPresent(typeof(Category)) && (e.AllowedEffects & DragDropEffects.Move) == DragDropEffects.Move)
            {
                if (e.Data.GetData(typeof(Category)) as Category != (sender as TextBlock).DataContext as Category)
                {
                    e.Effects = DragDropEffects.Move;
                }
            }
            if (isDragging && e.Data.GetDataPresent(typeof(ApplicationInfo)) && (e.AllowedEffects & DragDropEffects.Move) == DragDropEffects.Move)
            {
                e.Effects = DragDropEffects.Move;
            }
        }

        private void TextBlock_Drop(object sender, DragEventArgs e)
        {
            TextBlock dropBlock = sender as TextBlock;
            Category dropCategory = dropBlock.DataContext as Category;

            if (e.Data.GetDataPresent(typeof(Category)))
            {
                Category dropData = e.Data.GetData(typeof(Category)) as Category;

                CategoryList parent = dropCategory.ParentCategoryList;
                int dropIndex = parent.IndexOf(dropCategory);
                new CatalogEditor(parent).Reorder(dropData, dropIndex);
            }
            else if (e.Data.GetDataPresent(typeof(ApplicationInfo)))
            {
                ApplicationInfo dropData = e.Data.GetData(typeof(ApplicationInfo)) as ApplicationInfo;
                if (dropCategory.Type == AppCategoryType.QuickLaunch)
                {
                    e.Effects = DragDropEffects.Copy;

                    new CatalogEditor(dropCategory.ParentCategoryList).Pin(dropData);
                }
                else if (sourceView != null)
                {
                    e.Effects = DragDropEffects.Move;

                    new CatalogEditor(dropCategory.ParentCategoryList).Move(dropData, dropCategory);
                }

                sourceView = null;
            }

            isDragging = false;
        }

        private void TextBlock_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && !isDragging)
            {
                isDragging = true;
                TextBlock sourceBlock = sender as TextBlock;
                Category selectedCategory = sourceBlock.DataContext as Category;
                try
                {
                    DragDrop.DoDragDrop(sourceBlock, selectedCategory, DragDropEffects.Move);
                }
                catch (Exception ex)
                {
                    //Output the reason to the debugger
                    ShellLogger.Warning("AppGrabber: operation unavailable.");
                }
            }
        }
    }
}
