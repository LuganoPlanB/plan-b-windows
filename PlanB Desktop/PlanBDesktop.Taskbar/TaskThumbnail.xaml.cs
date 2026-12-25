// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PlanBDesktop.Taskbar.SupportingClasses;
using PlanBDesktop.Infrastructure.Services;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Linq;

namespace PlanBDesktop.Taskbar
{
    /// <summary>
    /// Interaction logic for TaskThumbnail.xaml
    /// </summary>
    public partial class TaskThumbnail : UserControl
    {
        private ApplicationWindow _window;
        private bool _isLoaded;
        private IntPtr _taskbarHwnd;
        private long _actionGeneration;
        private TaskThumbWindow _previewOwner;
        private bool _decorated;
        private TaskInputSession _input;
        private TaskInputSession.Ticket _pointerTicket;
        private TaskInputSession.Ticket _menuTicket;
        private bool _pressCancelled;
        private MouseButton? _pressedButton;
        internal Action<TaskInputAction, object> InputActionOverride;

        public static DependencyProperty ThumbWindowProperty = DependencyProperty.Register("ThumbWindow", typeof(TaskThumbWindow), typeof(TaskThumbnail), new PropertyMetadata(null, ThumbOwnerChanged));

        public TaskThumbWindow ThumbWindow
        {
            get { return (TaskThumbWindow)GetValue(ThumbWindowProperty); }
            set { SetValue(ThumbWindowProperty, value); }
        }

        public TaskThumbnail()
        {
            InitializeComponent();
            closeButton.Click += Button_Click;
            closeButton.PreviewKeyDown += (_, args) =>
            {
                if (args.Key != Key.Enter && args.Key != Key.Space) return;
                args.Handled = true;
                if (!args.IsRepeat) DispatchInput(TaskGesture.Close);
            };
            dwmThumbnail.CleanupFailed += () =>
            {
                ThumbWindow?.CloseForPreviewFailure();
            };
            DataContextChanged += (_, _) => { ++_actionGeneration; _input?.Invalidate(); StopPreview(); _window = DataContext as ApplicationWindow; if (_isLoaded) SetupThumbnail(); };
            IsEnabledChanged += (_, _) => { ++_actionGeneration; _input?.Invalidate(); };
            PreviewMouseDown += (_, args) => { _pressCancelled = false; _pressedButton = args.ChangedButton; _pointerTicket = _input?.Capture(); };
            LostMouseCapture += (_, _) => { if (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.MiddleButton == MouseButtonState.Pressed) _pressCancelled = true; };
        }
        private static void ThumbOwnerChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        {
            if (sender is TaskThumbnail thumbnail)
            {
                ++thumbnail._actionGeneration;
                thumbnail._input?.Invalidate();
                if (thumbnail.ThumbWindow != null) TaskNameBinding.SetOwner(thumbnail, TaskNameBinding.GetOwner(thumbnail.ThumbWindow));
                else thumbnail.ClearValue(TaskNameBinding.OwnerProperty);
                if (thumbnail._isLoaded) thumbnail.BindPreviewOwner();
            }
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            ++_actionGeneration;
            if (_isLoaded) return;
            _isLoaded = true; _window = DataContext as ApplicationWindow;
            _input = new TaskInputSession(() => _window != null && (ThumbWindow == null || ThumbWindow.TaskButton?.WindowGroup?.Any(member => ReferenceEquals(member, _window)) == true)
                ? new[] { new TaskInputTarget(_window, _window.Handle.ToInt64(), Identity: TaskNameBinding.GetOwner(this)?.GetName(_window)?.IdentityRevision ?? 0) } : Array.Empty<TaskInputTarget>(),
                () => _isLoaded && IsLoaded && IsEnabled && ReferenceEquals(DataContext, _window),
                (action, target) =>
                {
                    if (action == TaskInputAction.CloseWindow) StopPreview();
                    if (InputActionOverride != null) InputActionOverride(action, target);
                    else TaskInputNative.Invoke(action, (ApplicationWindow)target);
                }, popup =>
                {
                    if (popup == TaskPopupAction.Close || popup == TaskPopupAction.CloseIfSingle && (ThumbWindow?.TaskButton?.WindowGroup?.Count ?? 0) <= 1) ThumbWindow?.Close();
                });
            closeButton.CaptureInputInvocation = () =>
            {
                var session = _input; var ticket = session?.Capture();
                return ticket == null ? null : () =>
                {
                    if (ReferenceEquals(session, _input)) DispatchInput(TaskGesture.Close, ticket);
                };
            };
            BindPreviewOwner();
        }
        private void BindPreviewOwner()
        {
            StopPreview();
            if (_previewOwner != null) _previewOwner.PropertyChanged -= ThumbWindow_PropertyChanged;
            _previewOwner = ThumbWindow;
            if (_previewOwner != null)
            {
                _previewOwner.PropertyChanged += ThumbWindow_PropertyChanged;
                if (!_decorated && _previewOwner.PreviewNativeDecorator != null)
                { dwmThumbnail.DecorateNative(_previewOwner.PreviewNativeDecorator); _decorated = true; }
            }
            SetupThumbnail();
        }
        private void SetupThumbnail()
        {
            if (!_isLoaded || ThumbWindow?.CanPreview(_window) != true) { DisableThumbnail(); return; }
            var state = TaskNameBinding.GetOwner(ThumbWindow)?.GetName(_window);
            dwmThumbnail.Visibility = Visibility.Visible;
            dwmThumbnail.DpiScale = VisualTreeHelper.GetDpi(ThumbWindow).DpiScaleX;
            dwmThumbnail.ThumbnailOpacity = ThumbWindow.IsAnimating ? (byte)0 : (byte)255;
            dwmThumbnail.ConfigurePreview(true, _window.Handle, state.IdentityRevision);
            if (!_isLoaded || ThumbWindow?.CanPreview(_window) != true) { StopPreview(); return; }
            _taskbarHwnd = new System.Windows.Interop.WindowInteropHelper(ThumbWindow.TaskButton?.Context?.Owner ?? ThumbWindow.Owner ?? ThumbWindow).Handle;
            CompositionTarget.Rendering -= CompositionTarget_Rendering;
            if (ThumbWindow.IsAnimating) CompositionTarget.Rendering += CompositionTarget_Rendering;
        }
        private void DisableThumbnail()
        {
            StopPreview();
            dwmThumbnail.Visibility = Visibility.Collapsed;
        }
        internal void StopPreview()
        {
            CompositionTarget.Rendering -= CompositionTarget_Rendering;
            dwmThumbnail?.ConfigurePreview(false, IntPtr.Zero, 0);
        }

        private void CloseWindow()
        {
            var ticket = _pointerTicket; _pointerTicket = null;
            if (!_pressCancelled && ticket != null && _pressedButton == MouseButton.Left) DispatchInput(TaskGesture.Close, ticket);
        }

        private void ThumbWindow_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            _input?.MembershipChanged();
            SetupThumbnail();
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            ++_actionGeneration;
            _input?.Dispose(); _input = null; _pointerTicket = null;
            closeButton.CaptureInputInvocation = null;
            StopPreview();
            if (_previewOwner != null) _previewOwner.PropertyChanged -= ThumbWindow_PropertyChanged;
            _previewOwner = null; _window = null; _isLoaded = false;
        }
        private void CompositionTarget_Rendering(object sender, EventArgs e)
        {
            if (ThumbWindow?.CanPreview(_window) != true) { DisableThumbnail(); return; }
            dwmThumbnail.ThumbnailOpacity = ThumbWindow.IsAnimating ? Convert.ToByte(ThumbWindow.bdrThumb.Opacity * 255) : (byte)255;
            dwmThumbnail.Refresh();
            if (!ThumbWindow.IsAnimating) CompositionTarget.Rendering -= CompositionTarget_Rendering;
        }
        private void Preview_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.IsRepeat && (e.Key == Key.Enter || e.Key == Key.Space)) { e.Handled = true; return; }
            if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; _pointerTicket = null; DispatchInput(TaskGesture.KeyboardActivate); }
            else if (e.Key == Key.Escape) { e.Handled = true; _pressCancelled = true; DispatchInput(TaskGesture.Cancel); }
        }

        private void bdrThumbInner_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_pressCancelled || _pointerTicket == null || _pressedButton != e.ChangedButton) return;
            _pressedButton = null;
            if (e.ChangedButton == MouseButton.Left)
            {
                var ticket = _pointerTicket; _pointerTicket = null; DispatchInput(TaskGesture.PointerActivate, ticket);
            }
            else if (e.ChangedButton == MouseButton.Middle)
            {
                var ticket = _pointerTicket; _pointerTicket = null; DispatchInput(TaskGesture.MiddleRelease, ticket);
            }
        }

        public void SelectWindow()
        {
            DispatchInput(TaskGesture.Activate);
        }

        internal bool DispatchInput(TaskGesture gesture, TaskInputSession.Ticket ticket = null, TaskInputModifiers? modifiers = null)
        {
            Dispatcher.VerifyAccess();
            return _input?.Dispatch(new TaskInputState
            {
                Surface = TaskInputSurface.Thumbnail, Gesture = gesture, Available = _isLoaded && IsEnabled,
                HasWindow = _window != null, GroupCount = ThumbWindow?.TaskButton?.WindowGroup?.Count ?? 1,
                IsActive = _window?.State == ApplicationWindow.WindowState.Active, CanMinimize = _window?.CanMinimize == true,
                IsUwp = _window?.IsUWP == true,
                Modifiers = modifiers ?? ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? TaskInputModifiers.Shift : TaskInputModifiers.None)
            }, ticket) == true;
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ThumbnailPeer(this);
        private sealed class ThumbnailPeer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            internal ThumbnailPeer(TaskThumbnail owner) : base(owner) { }
            protected override string GetNameCore() => TaskNameBinding.GetAccessibleName(Owner);
            public override object GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);
            public void Invoke()
            {
                if (!Owner.IsEnabled) throw new ElementNotEnabledException();
                var thumbnail = (TaskThumbnail)Owner;
                if (!thumbnail.IsLoaded || thumbnail._window == null) throw new ElementNotAvailableException();
                long generation = thumbnail._actionGeneration;
                var inputTicket = thumbnail._input?.Capture();
                IntPtr handle = thumbnail._window.Handle;
                var names = TaskNameBinding.GetOwner(thumbnail);
                var state = names?.GetName(thumbnail._window);
                var expectedOwner = names == null ? null : new WeakReference<TaskDisplayNames>(names);
                var expectedState = state == null ? null : new WeakReference<ApplicationNameState>(state);
                long identity = state?.IdentityRevision ?? 0;
                var weakOwner = new WeakReference<TaskThumbnail>(thumbnail);
                var weakWindow = new WeakReference<ApplicationWindow>(thumbnail._window);
                Owner.Dispatcher.BeginInvoke(() =>
                {
                    if (weakOwner.TryGetTarget(out var current) && weakWindow.TryGetTarget(out var window) &&
                        current.IsLoaded && current.IsEnabled && current._actionGeneration == generation &&
                        ReferenceEquals(current._window, window) && ReferenceEquals(current.DataContext, window) && window.Handle == handle)
                    {
                        var owner = TaskNameBinding.GetOwner(current);
                        bool ownerMatches = expectedOwner == null ? owner == null : expectedOwner.TryGetTarget(out var oldOwner) && ReferenceEquals(owner, oldOwner);
                        bool stateMatches = expectedState == null ? owner?.GetName(window) == null : expectedState.TryGetTarget(out var oldState) && ReferenceEquals(owner?.GetName(window), oldState) && oldState.IdentityRevision == identity;
                        if (ownerMatches && stateMatches && inputTicket != null) current.DispatchInput(TaskGesture.Activate, inputTicket);
                    }
                });
            }
        }

        #region Context menu
        private void UserControl_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            _menuTicket = _input?.Capture();
            if (ThumbWindow != null) ThumbWindow.IsContextMenuOpen = true;

            if (_window == null)
            {
                return;
            }

            NativeMethods.WindowShowStyle wss = _window.ShowStyle;
            int ws = _window.WindowStyles;

            miMaximize.IsEnabled = wss != NativeMethods.WindowShowStyle.ShowMaximized && (ws & (int)NativeMethods.WindowStyles.WS_MAXIMIZEBOX) != 0;
            miMinimize.IsEnabled = wss != NativeMethods.WindowShowStyle.ShowMinimized && _window.CanMinimize;
            miRestore.IsEnabled = wss != NativeMethods.WindowShowStyle.ShowNormal;
            miMove.IsEnabled = wss == NativeMethods.WindowShowStyle.ShowNormal;
            miSize.IsEnabled = wss == NativeMethods.WindowShowStyle.ShowNormal && (ws & (int)NativeMethods.WindowStyles.WS_MAXIMIZEBOX) != 0;
        }

        private void ContextMenu_Closed(object sender, RoutedEventArgs e)
        {
            if (ThumbWindow != null) { ThumbWindow.IsContextMenuOpen = false; ThumbWindow.Close(); }
        }

        private void miRestore_Click(object sender, RoutedEventArgs e)
        {
            NativeMenuAction(window => window.Restore());
        }

        private void miMove_Click(object sender, RoutedEventArgs e)
        {
            NativeMenuAction(window => window.Move());
        }

        private void miSize_Click(object sender, RoutedEventArgs e)
        {
            NativeMenuAction(window => window.Size());
        }

        private void miMinimize_Click(object sender, RoutedEventArgs e)
        {
            NativeMenuAction(window => window.Minimize());
        }

        private void miMaximize_Click(object sender, RoutedEventArgs e)
        {
            NativeMenuAction(window => window.Maximize());
        }

        private void miClose_Click(object sender, RoutedEventArgs e)
        {
            DispatchInput(TaskGesture.Close, _menuTicket);
        }
        private void NativeMenuAction(Action<ApplicationWindow> action)
        {
            if (_input?.IsCurrent(_menuTicket) == true && _menuTicket.Targets.FirstOrDefault()?.Value is ApplicationWindow window)
            { _menuTicket.Used = true; action(window); }
        }
        #endregion

        private void bdrThumbInner_OnMouseEnter(object sender, MouseEventArgs e)
        {
            if (closeButton.Visibility != Visibility.Visible)
            {
                closeButton.Visibility = Visibility.Visible;
            }

            if (ThumbWindow?.CanPreview(_window) == true) dwmThumbnail.Peek(true, _taskbarHwnd);
        }

        private void bdrThumbInner_OnMouseLeave(object sender, MouseEventArgs e)
        {
            if (!IsMouseCaptureWithin && !IsMouseOver) { _pointerTicket = null; _pressedButton = null; }
            if (closeButton.Visibility == Visibility.Visible)
            {
                closeButton.Visibility = Visibility.Hidden;
            }

            dwmThumbnail.Peek(false, _taskbarHwnd);
        }

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            CloseWindow();
        }
    }
}
