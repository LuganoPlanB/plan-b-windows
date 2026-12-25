// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using PlanBDesktop.Common;
using ManagedShell.AppBar;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using PlanBDesktop.Taskbar.SupportingClasses;
using ManagedShell.WindowsTasks;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Threading;

namespace PlanBDesktop.Taskbar
{
    /// <summary>
    /// Interaction logic for TaskThumbWindow.xaml
    /// </summary>
    public partial class TaskThumbWindow : Window, INotifyPropertyChanged
    {
        public bool ShowThumbnails => TaskPreviewPolicy.CanShow(_settings.EnableTaskbarThumbnails && TaskButton?.PreviewFailed != true,
            IsDwmEnabled, TaskButton?.WindowGroup?.Count ?? 0);

        public AppBarEdge AppBarEdge
        {
            get => _settings.TaskbarEdge;
        }

        internal TaskButton TaskButton;
        internal bool IsAnimating = true;
        internal bool IsDwmEnabled;
        internal bool IsContextMenuOpen;

        private bool isClosing;
        private DispatcherOperation pendingCaptionFocus;
        private long captionFocusGeneration;
        private IntPtr handle;
        private readonly Settings _settings;
        private readonly TaskDisplayNames _names;
        internal Func<ITaskPreviewNative, ITaskPreviewNative> PreviewNativeDecorator;
        internal bool CanPreview(ApplicationWindow window) => !isClosing && TaskButton?.IsLoaded == true && _names != null &&
            _names.ResolveRules(window).Previews.Value &&
            _names.Previews.Allows(window, _settings.EnableTaskbarThumbnails && !TaskButton.PreviewFailed, IsDwmEnabled,
                TaskButton.WindowGroup?.Count ?? 0, TaskButton.WindowGroup?.Any(member => ReferenceEquals(member, window)) == true,
                _names.GetName(window)?.HasIdentity == true);

        public TaskThumbWindow(TaskButton parent)
        {
            _settings = parent.Settings ?? parent.Context?.Settings ?? throw new ArgumentException("Taskbar settings required.", nameof(parent));
            TaskButton = parent;
            PreviewNativeDecorator = parent.PreviewNativeDecorator;
            _names = TaskNameBinding.GetOwner(parent);
            InitializeComponent();

            TaskButton = parent;
            TaskNameBinding.SetOwner(this, TaskNameBinding.GetOwner(parent));
            DataContext = TaskButton;

            TaskButton.SetParentPopupOpen(true);

            IsDwmEnabled = NativeMethods.DwmIsCompositionEnabled();
            _settings.PropertyChanged += PreviewPolicyChanged;
            if (_names != null) { _names.PropertyChanged += PreviewPolicyChanged; _names.Previews.PropertyChanged += PreviewPolicyChanged; }
        }
        private void PreviewPolicyChanged(object sender, PropertyChangedEventArgs args) => OnPropertyChanged(nameof(ShowThumbnails));
        internal void CloseForPreviewFailure()
        {
            TaskButton.PreviewFailed = true;
            if (!isClosing) Close();
        }
        internal void FocusCaption()
        {
            if (isClosing || !IsVisible || !ReferenceEquals(TaskButton?.ThumbWindow, this)) return;
            pendingCaptionFocus?.Abort(); pendingCaptionFocus = null;
            long request = ++captionFocusGeneration;
            Activate();
            if (TryFocusCaption()) return;
            // A newly generated item may not yet be loaded. Never focus a stale
            // popup or steal focus back after the user activates another window.
            pendingCaptionFocus = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                pendingCaptionFocus = null;
                if (request == captionFocusGeneration && !isClosing && IsActive) TryFocusCaption();
            }));
        }
        private bool IsCurrentCaption(TaskThumbnail caption) => caption.IsLoaded && caption.IsVisible && caption.IsEnabled &&
            caption.Focusable && caption.IsTabStop && ReferenceEquals(caption.ThumbWindow, this) &&
            caption.DataContext is ApplicationWindow window && TaskButton?.WindowGroup?.Any(member => ReferenceEquals(member, window)) == true;
        private bool TryFocusCaption()
        {
            if (isClosing || !IsLoaded || !IsVisible || !ReferenceEquals(TaskButton?.ThumbWindow, this)) return false;
            var caption = Descendants<TaskThumbnail>(this).FirstOrDefault(IsCurrentCaption);
            return caption != null && caption.Focus() && caption.IsKeyboardFocused;
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            // hide from alt-tab
            WindowInteropHelper helper = new WindowInteropHelper(this);
            handle = helper.Handle;
            WindowHelper.HideWindowFromTasks(handle);

            if (_settings.TaskbarEdge == AppBarEdge.Top)
            {
                // taskbar on top
                bdrThumb.Style = FindResource("TaskThumbWindowBorderTopStyle") as Style;
                bdrThumbInner.Style = FindResource("TaskThumbWindowInnerBorderTopStyle") as Style;

                bdrTranslate.Y *= -1;

                ToolTipService.SetPlacement(this, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            }

            SetPosition();

            if (TaskButton != null && TaskButton.WindowGroup != null)
            {
                ((INotifyCollectionChanged)TaskButton.WindowGroup).CollectionChanged += TaskThumbWindow_CollectionChanged;
            }
        }

        private void TaskThumbWindow_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged("ShowThumbnails");
            if (IsKeyboardFocusWithin && Keyboard.FocusedElement is TaskThumbnail focused && !IsCurrentCaption(focused)) FocusCaption();
        }

        private void SetPosition()
        {
            if (TaskButton == null || TaskButton.Context == null)
            {
                var owner = TaskButton == null ? null : Window.GetWindow(TaskButton);
                if (owner != null)
                {
                    Point anchor = TaskButton.GetThumbnailAnchor();
                    Left = Math.Clamp(anchor.X, owner.Left, Math.Max(owner.Left, owner.Left + owner.ActualWidth - ActualWidth));
                    Top = anchor.Y + TaskButton.ActualHeight;
                }
                return;
            }

            Point taskButtonPoint = TaskButton.GetThumbnailAnchor();

            if (_settings.TaskbarEdge == AppBarEdge.Top)
            {
                // taskbar on top
                Top = taskButtonPoint.Y + TaskButton.ActualHeight;
            }
            else
            {
                Top = taskButtonPoint.Y - ActualHeight;
            }

            double desiredLeft = taskButtonPoint.X - ((ActualWidth - TaskButton.ActualWidth) / 2);

            if (desiredLeft < TaskButton.Context.Bounds().Left)
            {
                Left = TaskButton.Context.Bounds().Left;
            }
            else if (desiredLeft + ActualWidth > TaskButton.Context.Bounds().Right)
            {
                double bump = desiredLeft + ActualWidth - (TaskButton.Context.Bounds().Right);
                Left = desiredLeft - bump;
            }
            else
            {
                Left = desiredLeft;
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            isClosing = true;
            ++captionFocusGeneration; pendingCaptionFocus?.Abort(); pendingCaptionFocus = null;
            OnPropertyChanged(nameof(ShowThumbnails)); // unregister/stop Peek before HWND teardown
            foreach (var entry in Descendants<TaskThumbnail>(this)) entry.StopPreview();
            _settings.PropertyChanged -= PreviewPolicyChanged;
            if (_names != null) { _names.PropertyChanged -= PreviewPolicyChanged; _names.Previews.PropertyChanged -= PreviewPolicyChanged; }
            TaskButton.ThumbWindow = null;
            TaskButton.SetParentPopupOpen(false);

            if (TaskButton != null && TaskButton.WindowGroup != null)
            {
                ((INotifyCollectionChanged)TaskButton.WindowGroup).CollectionChanged -= TaskThumbWindow_CollectionChanged;
            }
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T value) yield return value;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        private void Window_MouseLeave(object sender, MouseEventArgs e)
        {
            if (!isClosing && !IsContextMenuOpen && !IsKeyboardFocusWithin && !TaskButton.IsMouseOver)
                Close();
        }

        private void Storyboard_Completed(object sender, EventArgs e)
        {
            IsAnimating = false;
        }

        #region INotifyPropertyChanged
        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
        #endregion

        private void ThumbWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            SetPosition();
        }
    }
}
