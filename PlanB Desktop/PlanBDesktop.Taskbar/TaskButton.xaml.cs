// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Common;
using ManagedShell.Interop;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Threading;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.WindowsTasks;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Collections.Specialized;
using PlanBDesktop.Taskbar.SupportingClasses;
using System.Windows.Media.Animation;
using System.Linq;

namespace PlanBDesktop.Taskbar
{
    public partial class TaskButton
    {
        public static readonly DependencyProperty ListModeProperty = DependencyProperty.Register("ListMode", typeof(bool), typeof(TaskButton), new PropertyMetadata(new bool()));
        public static DependencyProperty ParentTaskbarProperty = DependencyProperty.Register("ParentTaskbar", typeof(Taskbar), typeof(TaskButton),
            new PropertyMetadata(null, ParentTaskbarChanged));
        public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(nameof(Settings), typeof(Settings), typeof(TaskButton),
            new PropertyMetadata(null, SettingsChanged));
        public Settings Settings { get => (Settings)GetValue(SettingsProperty); set => SetValue(SettingsProperty, value); }
        public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(nameof(Context), typeof(TaskWidgetContext), typeof(TaskButton), new PropertyMetadata(null, ParentTaskbarChanged));
        public TaskWidgetContext Context { get => (TaskWidgetContext)GetValue(ContextProperty) ?? ParentTaskbar?.WidgetContext; set => SetValue(ContextProperty, value); }
        private TaskWidgetContext attachedContext;
        private readonly List<IDisposable> geometryLeases = new();

        public bool ListMode
        {
            get { return (bool)GetValue(ListModeProperty); }
            set { SetValue(ListModeProperty, value); }
        }

        public Taskbar ParentTaskbar
        {
            get { return (Taskbar)GetValue(ParentTaskbarProperty); }
            set { SetValue(ParentTaskbarProperty, value); }
        }

        public ReadOnlyObservableCollection<object> WindowGroup { get; set; }

        private DispatcherTimer dragTimer;
        private DispatcherTimer thumbTimer;
        private DispatcherTimer closeThumbTimer;
        public TaskThumbWindow ThumbWindow;
        private TaskGroup taskGroup;
        private Settings _settings;
        private bool _attached;
        private TaskInputSession _input;
        private TaskInputSession.Ticket _pointerTicket, _hoverTicket, _dragTicket, _menuTicket;
        private bool _pressCancelled;
        private MouseButton? _pressedButton;
        internal Action<TaskInputAction, object> InputActionOverride;
        private TaskDisplayNames _previewNames;
        private readonly Dictionary<object, long> _previewIdentities = new Dictionary<object, long>(ReferenceEqualityComparer.Instance);
        private long _previewGeneration, _hoverGeneration;
        internal Func<ITaskPreviewNative, ITaskPreviewNative> PreviewNativeDecorator;
        internal bool PreviewFailed;
        private readonly DependencyPropertyDescriptor _previewOwnerProperty = DependencyPropertyDescriptor.FromProperty(TaskNameBinding.OwnerProperty, typeof(TaskButton));

        private static void ParentTaskbarChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        {
            if (sender is TaskButton button)
            {
                if (button.Context != null) BindingOperations.SetBinding(button, TaskNameBinding.OwnerProperty,
                    new Binding(nameof(TaskWidgetContext.Names)) { Source = button.Context });
                else button.ClearValue(TaskNameBinding.OwnerProperty);
                if (button.IsLoaded) { button.Detach(); button.Attach(); }
            }
        }
        private static void SettingsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        { if (sender is TaskButton button && button.IsLoaded) { button.Detach(); button.Attach(); } }

        private bool _isGroup => WindowGroup != null && WindowGroup.Count > 1;

        public TaskButton()
        {
            InitializeComponent();
            // Wire inherited routed events directly. Custom-button BAML loading
            // need not resolve the owner's handlers through reflection.
            btn.Click += btnClick;
            btn.MouseUp += btn_MouseUp;
            btn.ContextMenuOpening += ContextMenu_Opening;
            btn.DragEnter += btn_DragEnter;
            btn.DragLeave += btn_DragLeave;
            btn.MouseEnter += btn_MouseEnter;
            btn.MouseLeave += btn_MouseLeave;
            DataContextChanged += TaskDataContextChanged;

        }

        private ApplicationWindow getWindow()
        {
            if (WindowGroup == null || WindowGroup.Count < 1)
            {
                return null;
            }

            return WindowGroup[0] as ApplicationWindow;
        }

        public void SelectWindow()
        {
            DispatchInput(TaskGesture.Activate);
        }

        internal bool DispatchInput(TaskGesture gesture, TaskInputSession.Ticket ticket = null, TaskInputModifiers? modifiers = null)
        {
            Dispatcher.VerifyAccess();
            var window = getWindow();
            return _input?.Dispatch(new TaskInputState
            {
                Gesture = gesture, Surface = TaskInputSurface.Task, Available = _attached && IsEnabled,
                HasWindow = window != null && Context?.IsActive != false, GroupCount = WindowGroup?.Count ?? 0,
                IsActive = window?.State == ApplicationWindow.WindowState.Active, CanMinimize = window?.CanMinimize == true,
                IsUwp = window?.IsUWP == true, ListMode = ListMode, PreviewsEnabled = _settings?.EnableTaskbarThumbnails == true,
                MiddleClickMode = _settings?.TaskbarMiddleClick ?? 0,
                Modifiers = modifiers ?? ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? TaskInputModifiers.Shift : TaskInputModifiers.None),
                PointerOver = IsMouseOver, HoverCurrent = _hoverGeneration == _previewGeneration, InDrag = inDrag
            }, ticket) == true;
        }

        private void InvokeInput(TaskInputAction action, object target)
        {
            if (InputActionOverride != null) { InputActionOverride(action, target); return; }
            var window = (ApplicationWindow)target;
            if (action == TaskInputAction.PinWindow)
            {
                if (Context?.Catalog.QuickLaunchManager.GetQuickLaunchApplicationInfo(window) == null)
                    Context?.Catalog.QuickLaunchManager.AddToQuickLaunch(window.IsUWP, window.IsUWP ? window.AppUserModelID : window.WinFileName);
            }
            else TaskInputNative.Invoke(action, window);
        }

        private void ApplyInputPopup(TaskPopupAction popup)
        {
            if (popup == TaskPopupAction.Open || popup == TaskPopupAction.OpenAndFocus) openThumb();
            if (popup == TaskPopupAction.OpenAndFocus) ThumbWindow?.FocusCaption();
            if (popup == TaskPopupAction.Close) closeThumb(true);
        }

        private void InputMouseDown(object sender, MouseButtonEventArgs args) { _pressCancelled = false; _pressedButton = args.ChangedButton; _pointerTicket = _input?.Capture(); }
        private void InputCaptureLost(object sender, MouseEventArgs args)
        { if (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.MiddleButton == MouseButtonState.Pressed) _pressCancelled = true; }
        private void NativeMenuAction(Action<ApplicationWindow> action)
        {
            if (_input?.IsCurrent(_menuTicket) == true && _menuTicket.Targets.FirstOrDefault()?.Value is ApplicationWindow window)
            { _menuTicket.Used = true; action(window); }
        }

        public void SetParentPopupOpen(bool isPopupOpen)
        {
            if (!ListMode) Context?.SetPopup(isPopupOpen);
        }

        private void closeWindows()
        {
            DispatchInput(TaskGesture.Close);
        }

        private TimeSpan getDelayInterval()
        {
            int autoHideDelay = _settings != null && BarPlacement.TaskbarAutoHides(_settings.TaskbarMode) ? _settings.AutoHideShowDelayMs : 0;
            return TaskInputPolicy.HoverDelay(SystemParameters.MouseHoverTime, true, autoHideDelay);
        }

        private void animate()
        {
            var ease = new SineEase();
            ease.EasingMode = EasingMode.EaseInOut;

            DoubleAnimation animation = new DoubleAnimation();
            animation.From = 0;
            animation.To = Context?.ButtonWidth() ?? ActualWidth;
            animation.Duration = new Duration(TimeSpan.FromMilliseconds(250));
            animation.FillBehavior = FillBehavior.Stop;
            animation.EasingFunction = ease;
            Storyboard.SetTarget(animation, this);
            Storyboard.SetTargetProperty(animation, new PropertyPath(WidthProperty));

            Storyboard storyboard = new Storyboard();
            storyboard.Children.Add(animation);
            storyboard.Begin();
        }

        #region Events
        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        { Attach(); }

        private void Attach()
        {
            if (_attached) return;
            _settings = Settings ?? Context?.Settings;
            if (_settings == null) return;
            if (Context?.IsActive == false) return;
            _attached = true;
            attachedContext = Context;
            if (attachedContext != null) { attachedContext.Revoked += ContextRevoked; attachedContext.LayoutInvalidated += ContextLayoutInvalidated; }
            _input = new TaskInputSession(() => WindowGroup?.OfType<ApplicationWindow>().Select(window => new TaskInputTarget(window, window.Handle.ToInt64(), Identity: _previewNames?.GetName(window)?.IdentityRevision ?? 0)).ToArray(),
                () => _attached && IsLoaded && IsEnabled, InvokeInput, ApplyInputPopup);
            btn.PreviewMouseDown += InputMouseDown;
            btn.CaptureInputInvocation = () =>
            {
                var session = _input; var ticket = session?.Capture();
                return ticket == null ? null : () => { if (ReferenceEquals(session, _input)) DispatchInput(TaskGesture.KeyboardActivate, ticket); };
            };
            btn.LostMouseCapture += InputCaptureLost;
            IsEnabledChanged += InputEnabledChanged;
            _settings.PropertyChanged += Instance_PropertyChanged;
            BindTaskData();
            _previewOwnerProperty.AddValueChanged(this, PreviewOwnerChanged);
            PreviewOwnerChanged(this, EventArgs.Empty);
            btn.PreviewKeyDown += Preview_KeyDown;

            if (!ListMode)
            {
                setLabelVisibility();
                setIconSize();
                setToolTip();
                animate();
            }
            else
            {
                // Task list display changes
                btn.Style = FindResource("PlanBTaskListButtonStyle") as Style;
                pbProgress.Style = FindResource("TaskListProgressBar") as Style;
                imgIcon.Style = FindResource("TaskListIcon") as Style;
                WinTitle.Style = FindResource("TaskListTitle") as Style;
                ToolTipService.SetPlacement(btn, System.Windows.Controls.Primitives.PlacementMode.Right);
            }

            TimeSpan interval = getDelayInterval();
            // drag support - delayed activation using system setting
            dragTimer = new DispatcherTimer { Interval = interval };
            dragTimer.Tick += dragTimer_Tick;

            // thumbnails - delayed activation using system setting
            thumbTimer = new DispatcherTimer { Interval = interval };
            thumbTimer.Tick += thumbTimer_Tick;

            // thumbnails - delayed closing
            closeThumbTimer = new DispatcherTimer { Interval = TimeSpan.FromTicks(interval.Ticks / 2) };
            closeThumbTimer.Tick += closeThumbTimer_Tick;
        }

        private void TaskDataContextChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (!_attached) return;
            _input?.Invalidate();
            closeThumb(true);
            dragTimer?.Stop(); inDrag = false;
            UnbindTaskData();
            BindTaskData();
            PreviewChanged(this, null);
        }

        private void PreviewMembershipChanged(object sender, NotifyCollectionChangedEventArgs args)
        { _input?.MembershipChanged(); RebindGeometry(); ++_previewGeneration; thumbTimer?.Stop(); PreviewChanged(sender, null); }
        private void ContextRevoked(object sender, EventArgs args) => Detach();
        private void ContextLayoutInvalidated(object sender, EventArgs args)
        {
            _input?.Invalidate(); ++_previewGeneration; thumbTimer?.Stop(); closeThumbTimer?.Stop(); closeThumb(true);
            _pointerTicket = _hoverTicket = null; _pressCancelled = true;
        }
        private void RebindGeometry()
        {
            foreach (var lease in geometryLeases) lease.Dispose(); geometryLeases.Clear();
            if (attachedContext == null || ListMode || WindowGroup == null) return;
            foreach (var target in WindowGroup)
                geometryLeases.Add(attachedContext.Geometry.Track(target, this, () => _attached && IsLoaded && IsVisible && attachedContext?.ReportsBounds == true));
        }

        private void InputEnabledChanged(object sender, DependencyPropertyChangedEventArgs args) => _input?.Invalidate();

        private void BindTaskData()
        {
            if (DataContext is TaskGroup group)
            {
                taskGroup = group;
                taskGroup.Activate();
                WindowGroup = taskGroup.Windows;
                if (!ListMode) taskGroup.GetWindowButtonRect += Data_GetWindowButtonRect;
                taskGroup.PropertyChanged += Data_PropertyChanged;
            }
            else if (DataContext is ApplicationWindow window)
            {
                WindowGroup = new ReadOnlyObservableCollection<object>(new ObservableCollection<object>() { window });
                if (!ListMode) window.GetButtonRect += Data_GetButtonRect;
                window.PropertyChanged += Data_PropertyChanged;
            }
            if (WindowGroup != null) ((INotifyCollectionChanged)WindowGroup).CollectionChanged += PreviewMembershipChanged;
            RebindGeometry();

        }

        private void TaskButton_OnUnloaded(object sender, RoutedEventArgs e)
        { Detach(); }

        private void Detach()
        {
            if (!_attached) return;
            _attached = false;
            if (attachedContext != null) { attachedContext.Revoked -= ContextRevoked; attachedContext.LayoutInvalidated -= ContextLayoutInvalidated; }
            _input?.Dispose(); _input = null;
            _pointerTicket = _hoverTicket = _dragTicket = null;
            btn.PreviewMouseDown -= InputMouseDown;
            btn.CaptureInputInvocation = null;
            btn.LostMouseCapture -= InputCaptureLost;
            IsEnabledChanged -= InputEnabledChanged;
            _previewOwnerProperty.RemoveValueChanged(this, PreviewOwnerChanged);
            btn.PreviewKeyDown -= Preview_KeyDown;
            DetachPreviewOwner();
            closeThumb(true);
            UnbindTaskData();
            attachedContext = null;
            if (_settings != null) _settings.PropertyChanged -= Instance_PropertyChanged;
            _settings = null;
            if (dragTimer != null) { dragTimer.Stop(); dragTimer.Tick -= dragTimer_Tick; dragTimer = null; }
            if (thumbTimer != null) { thumbTimer.Stop(); thumbTimer.Tick -= thumbTimer_Tick; thumbTimer = null; }
            if (closeThumbTimer != null) { closeThumbTimer.Stop(); closeThumbTimer.Tick -= closeThumbTimer_Tick; closeThumbTimer = null; }
            inDrag = false;
        }

        private void UnbindTaskData()
        {
            foreach (var lease in geometryLeases) lease.Dispose(); geometryLeases.Clear();
            if (WindowGroup != null) ((INotifyCollectionChanged)WindowGroup).CollectionChanged -= PreviewMembershipChanged;
            if (taskGroup != null)
            {
                taskGroup.GetWindowButtonRect -= Data_GetWindowButtonRect;
                taskGroup.PropertyChanged -= Data_PropertyChanged;
                taskGroup.Dispose();
                taskGroup = null;
            }
            else if (getWindow() is ApplicationWindow window)
            {
                window.GetButtonRect -= Data_GetButtonRect;
                window.PropertyChanged -= Data_PropertyChanged;
            }

            WindowGroup = null;
        }

        private void Instance_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_settings != null && e != null && !string.IsNullOrWhiteSpace(e.PropertyName))
            {
                switch (e.PropertyName)
                {
                    case "EnableTaskbarThumbnails":
                        if (_settings.EnableTaskbarThumbnails) PreviewFailed = false;
                        ++_previewGeneration; thumbTimer?.Stop();
                        setToolTip();
                        break;
                    case "TaskbarIconSize":
                    case "ShowTaskbarLabels":
                        setLabelVisibility();
                        setIconSize();
                        break;
                    case "ShowTaskbarBadges":
                        setIconBadges();
                        break;
                    case "AutoHideShowDelayMs":
                        TimeSpan interval = getDelayInterval();
                        if (dragTimer != null) dragTimer.Interval = interval;
                        if (thumbTimer != null) thumbTimer.Interval = interval;
                        break;
                }
            }
        }

        private void Data_GetButtonRect(ref NativeMethods.ShortRect rect)
            => Data_GetWindowButtonRect(getWindow(), ref rect);
        private void Data_GetWindowButtonRect(ApplicationWindow window, ref NativeMethods.ShortRect rect)
        {
            if (ListMode || attachedContext?.ReportsBounds != true || WindowGroup == null ||
                !attachedContext.Geometry.IsOwner(window, this))
            {
                // If there are multiple instances of a button, use the button on the primary display only
                return;
            }

            Point buttonTopLeft = PointToScreen(new Point(0, 0));
            Point buttonBottomRight = PointToScreen(new Point(ActualWidth, ActualHeight));
            rect.Top = (short)buttonTopLeft.Y;
            rect.Left = (short)buttonTopLeft.X;
            rect.Bottom = (short)buttonBottomRight.Y;
            rect.Right = (short)buttonBottomRight.X;
        }

        private void Data_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                // handle progress changes
                case "ProgressState":
                    if (sender is TaskGroup group)
                    {
                        pbProgress.IsIndeterminate = group.ProgressState == NativeMethods.TBPFLAG.TBPF_INDETERMINATE;
                    }
                    else if (sender is ApplicationWindow window)
                    {
                        pbProgress.IsIndeterminate = window.ProgressState == NativeMethods.TBPFLAG.TBPF_INDETERMINATE;
                    }
                    break;
            }
        }

        private void setToolTip()
        {
            if (_settings == null) return;
            // list mode always shows tooltips; button mode only shows when thumbnails are disabled
            if (!ListMode)
            {
                bool suppressed = _previewNames?.Previews.IsSuppressed(getWindow()) != false;
                ToolTipService.SetIsEnabled(btn, !_settings.EnableTaskbarThumbnails || suppressed);
            }
        }

        private void setLabelVisibility()
        {
            if (_settings == null) return;
            if (!ListMode)
            {
                WinTitle.Visibility = _settings.ShowTaskbarLabels ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void setIconSize()
        {
            if (_settings == null) return;
            if (!ListMode)
            {
                int size = IconHelper.GetSize(_settings.TaskbarIconSize);

                imgIcon.Width = size;
                imgIcon.Height = size;

                setIconBadges();
            }
        }

        private void setIconBadges()
        {
            if (_settings == null) return;
            if (ListMode || _settings.TaskbarIconSize == IconSize.Small || !_settings.ShowTaskbarBadges)
            {
                overlayIcon.Visibility = Visibility.Collapsed;
            }
            else
            {
                overlayIcon.Visibility = Visibility.Visible;
            }
        }

        private void btnClick(object sender, RoutedEventArgs e)
        {
            var ticket = _pointerTicket; _pointerTicket = null;
            if (_pressCancelled) return;
            DispatchInput(TaskGesture.PointerActivate, ticket);
        }

        private void btn_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_settings == null) return;
            if (e.ChangedButton == MouseButton.Middle)
            {
                var ticket = _pointerTicket; _pointerTicket = null;
                if (_pressCancelled || ticket == null || _pressedButton != MouseButton.Middle) return;
                _pressedButton = null;
                DispatchInput(TaskGesture.MiddleRelease, ticket);
            }
        }

        private void btn_MouseEnter(object sender, MouseEventArgs e)
        {
            _hoverGeneration = _previewGeneration;
            _hoverTicket = _input?.Capture();
            if (!ListMode && (_settings?.EnableTaskbarThumbnails == true || _isGroup))
                thumbTimer?.Start();
        }

        private void btn_MouseLeave(object sender, MouseEventArgs e)
        {
            if (!btn.IsMouseCaptured) { _pointerTicket = null; _pressedButton = null; }
            if (!ListMode)
            {
                thumbTimer?.Stop();
                closeThumbTimer?.Start();
            }
        }
        #endregion

        #region Context menu

        private void ContextMenu_Opening(object sender, RoutedEventArgs e)
        {
            _menuTicket = _input?.Capture();
            ApplicationWindow window = getWindow();

            if (window == null || Context?.IsActive != true)
            {
                return;
            }

            Visibility pinVisibility = Visibility.Collapsed;
            Visibility singleWindowVisibility = _isGroup ? Visibility.Collapsed : Visibility.Visible;
            NativeMethods.WindowShowStyle wss = window.ShowStyle;
            int ws = window.WindowStyles;

            // show pin option if this app is not yet in quick launch
            if (Context.Catalog.QuickLaunchManager.GetQuickLaunchApplicationInfo(window) == null)
            {
                pinVisibility = Visibility.Visible;
            }

            miPin.Visibility = pinVisibility;
            miPinSeparator.Visibility = pinVisibility;

            // show/hide single window controls
            miMaximize.Visibility = singleWindowVisibility;
            miMinimize.Visibility = singleWindowVisibility;
            miRestore.Visibility = singleWindowVisibility;
            miMove.Visibility = singleWindowVisibility;
            miSize.Visibility = singleWindowVisibility;
            miSingleWindowSeparator.Visibility = singleWindowVisibility;

            if (!_isGroup)
            {
                // disable window operations depending on current window state. originally tried implementing via bindings but found there is no notification we get regarding maximized state
                miMaximize.IsEnabled = wss != NativeMethods.WindowShowStyle.ShowMaximized && (ws & (int)NativeMethods.WindowStyles.WS_MAXIMIZEBOX) != 0;
                miMinimize.IsEnabled = wss != NativeMethods.WindowShowStyle.ShowMinimized && window.CanMinimize;
                miRestore.IsEnabled = wss != NativeMethods.WindowShowStyle.ShowNormal;
                miMove.IsEnabled = wss == NativeMethods.WindowShowStyle.ShowNormal;
                miSize.IsEnabled = wss == NativeMethods.WindowShowStyle.ShowNormal && (ws & (int)NativeMethods.WindowStyles.WS_MAXIMIZEBOX) != 0;
            }
        }

        private void ContextMenu_Closed(object sender, RoutedEventArgs e)
        {
            if (!IsMouseOver) closeThumb(true);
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

        private void miNewWindow_Click(object sender, RoutedEventArgs e)
        {
            DispatchInput(TaskGesture.NewInstance, _menuTicket);
        }

        private void miClose_Click(object sender, RoutedEventArgs e)
        {
            DispatchInput(TaskGesture.Close, _menuTicket);
        }

        private void miPin_Click(object sender, RoutedEventArgs e)
        {
            DispatchInput(TaskGesture.Pin, _menuTicket);
        }

        private void miTaskMan_Click(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartTaskManager();
        }

        #endregion

        #region Drag support
        private bool inDrag = false;

        private void dragTimer_Tick(object sender, EventArgs e)
        {
            DispatchInput(TaskGesture.DragHoverElapsed, _dragTicket);

            dragTimer?.Stop();
        }

        private void btn_DragEnter(object sender, DragEventArgs e)
        {
            if (_attached && !inDrag)
            {
                inDrag = true;
                _dragTicket = _input?.Capture();
                dragTimer?.Start();
            }
        }

        private void btn_DragLeave(object sender, DragEventArgs e)
        {
            if (inDrag)
            {
                dragTimer?.Stop();
                inDrag = false;
            }
        }
        #endregion

        #region Thumbnails
        private void thumbTimer_Tick(object sender, EventArgs e)
        {
            thumbTimer?.Stop();
            DispatchInput(TaskGesture.HoverElapsed, _hoverTicket);
        }

        private void DetachPreviewOwner()
        {
            ++_previewGeneration; thumbTimer?.Stop();
            if (_previewNames != null)
            {
                _previewNames.PropertyChanged -= PreviewChanged;
                _previewNames.Previews.PropertyChanged -= PreviewChanged;
            }
            _previewNames = null; _previewIdentities.Clear();
        }
        private void PreviewOwnerChanged(object sender, EventArgs args)
        {
            closeThumb(true); DetachPreviewOwner();
            _previewNames = TaskNameBinding.GetOwner(this);
            if (_previewNames != null)
            {
                _previewNames.PropertyChanged += PreviewChanged;
                _previewNames.Previews.PropertyChanged += PreviewChanged;
            }
            PreviewChanged(this, null);
        }
        private void PreviewChanged(object sender, PropertyChangedEventArgs args)
        {
            bool changed = _previewIdentities.Count != (WindowGroup?.Count ?? 0) || ReferenceEquals(sender, _previewNames?.Previews);
            if (WindowGroup != null)
                foreach (var window in WindowGroup)
                {
                    long revision = _previewNames?.GetName(window)?.IdentityRevision ?? -1;
                    if (!_previewIdentities.TryGetValue(window, out long old) || old != revision) changed = true;
                }
            _previewIdentities.Clear();
            if (WindowGroup != null)
                foreach (var window in WindowGroup) _previewIdentities[window] = _previewNames?.GetName(window)?.IdentityRevision ?? -1;
            if (changed) { _input?.MembershipChanged(); ++_previewGeneration; thumbTimer?.Stop(); }
            setToolTip();
        }
        private void Preview_KeyDown(object sender, System.Windows.Input.KeyEventArgs args)
        {
            if (args.Key == Key.Escape) { _pressCancelled = true; args.Handled = true; DispatchInput(TaskGesture.Cancel); return; }
            if (args.Key == Key.Enter || args.Key == Key.Space)
            {
                if (args.IsRepeat) { args.Handled = true; return; }
                args.Handled = true; _pointerTicket = null; DispatchInput(TaskGesture.KeyboardActivate);
            }
        }

        private void closeThumbTimer_Tick(object sender, EventArgs e)
        {
            closeThumbTimer?.Stop();

            if (!IsMouseOver)
                closeThumb();
        }

        private void openThumb()
        {
            if (_settings != null && !ListMode && ThumbWindow == null && (_settings.EnableTaskbarThumbnails || _isGroup))
            {
                ThumbWindow = new TaskThumbWindow(this);
                ThumbWindow.Owner = Context?.Owner ?? Window.GetWindow(this);
                ThumbWindow.Show();
            }
        }

        private void closeThumb(bool force = false)
        {
            thumbTimer?.Stop();
            if (!ListMode && ThumbWindow != null && (force || (!ThumbWindow.IsMouseOver && !ThumbWindow.IsKeyboardFocusWithin)))
            {
                ThumbWindow.Close();
                ThumbWindow = null;
            }
        }

        public Point GetThumbnailAnchor()
        {
            Window ancestor = Window.GetWindow(this);
            if (ancestor != null)
            {
                var generalTransform = TransformToAncestor(ancestor);
                var anchorPoint = generalTransform.Transform(new Point(0, 0));

                anchorPoint.Y += ancestor.Top;
                anchorPoint.X += ancestor.Left;

                return anchorPoint;
            }

            return new Point(0, 0);
        }
        #endregion
    }
}
