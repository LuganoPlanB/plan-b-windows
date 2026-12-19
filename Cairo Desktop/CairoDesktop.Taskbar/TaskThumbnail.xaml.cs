using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CairoDesktop.Taskbar.SupportingClasses;
using CairoDesktop.Infrastructure.Services;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace CairoDesktop.Taskbar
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

        public static DependencyProperty ThumbWindowProperty = DependencyProperty.Register("ThumbWindow", typeof(TaskThumbWindow), typeof(TaskThumbnail), new PropertyMetadata(null, ThumbOwnerChanged));

        public TaskThumbWindow ThumbWindow
        {
            get { return (TaskThumbWindow)GetValue(ThumbWindowProperty); }
            set { SetValue(ThumbWindowProperty, value); }
        }

        public TaskThumbnail()
        {
            InitializeComponent();
            dwmThumbnail.CleanupFailed += () =>
            {
                ThumbWindow?.CloseForPreviewFailure();
            };
            DataContextChanged += (_, _) => { ++_actionGeneration; StopPreview(); _window = DataContext as ApplicationWindow; if (_isLoaded) SetupThumbnail(); };
            IsEnabledChanged += (_, _) => ++_actionGeneration;
        }
        private static void ThumbOwnerChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        {
            if (sender is TaskThumbnail thumbnail)
            {
                ++thumbnail._actionGeneration;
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
            _taskbarHwnd = ThumbWindow.TaskButton?.ParentTaskbar?.Handle ?? new System.Windows.Interop.WindowInteropHelper(ThumbWindow.Owner ?? ThumbWindow).Handle;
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
            bool closeThumbWindow = true;

            if (ThumbWindow?.TaskButton?.WindowGroup?.Count > 1)
            {
                closeThumbWindow = false;
            }

            StopPreview();
            _window?.Close();

            if (closeThumbWindow)
            {
                ThumbWindow?.Close();
            }
        }

        private void ThumbWindow_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            SetupThumbnail();
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            ++_actionGeneration;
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
            if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; SelectWindow(); }
            else if (e.Key == Key.Escape) { e.Handled = true; ThumbWindow?.Close(); }
        }

        private void bdrThumbInner_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                SelectWindow();
            }
            else if (e.ChangedButton == MouseButton.Middle)
            {
                CloseWindow();
            }
        }

        public void SelectWindow()
        {
                if (!IsLoaded || !IsEnabled || _window == null)
                {
                    return;
                }

                if (Keyboard.IsKeyDown(Key.LeftShift) ||
                    Keyboard.IsKeyDown(Key.RightShift))
                {
                    ShellHelper.StartProcess(_window.IsUWP ? "appx:" + _window.AppUserModelID : _window.WinFileName);
                    return;
                }

                if (_window.State == ApplicationWindow.WindowState.Active && _window.CanMinimize)
                {
                    _window.Minimize();
                }
                else
                {
                    _window.BringToFront();
                }

                ThumbWindow?.Close();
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
                        if (ownerMatches && stateMatches) current.SelectWindow();
                    }
                });
            }
        }

        #region Context menu
        private void UserControl_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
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
            _window?.Restore();
        }

        private void miMove_Click(object sender, RoutedEventArgs e)
        {
            _window?.Move();
        }

        private void miSize_Click(object sender, RoutedEventArgs e)
        {
            _window?.Size();
        }

        private void miMinimize_Click(object sender, RoutedEventArgs e)
        {
            _window?.Minimize();
        }

        private void miMaximize_Click(object sender, RoutedEventArgs e)
        {
            _window?.Maximize();
        }

        private void miClose_Click(object sender, RoutedEventArgs e)
        {
            _window?.Close();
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
