// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using ManagedShell.Common.Helpers;
using PlanBDesktop.Taskbar.SupportingClasses;
using System.Linq;
using System.Collections.Specialized;

namespace PlanBDesktop.Taskbar
{
	public partial class QuickLaunchButton
	{
        public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(nameof(Settings), typeof(Settings), typeof(QuickLaunchButton), new PropertyMetadata(null, InputSettingsChanged));
        public Settings Settings { get => (Settings)GetValue(SettingsProperty); set => SetValue(SettingsProperty, value); }
        private Settings _settings;
        private bool _attached, _releaseAfterDrag, sideMenu, sideFocus;
        private TaskInputSession _input;
        private TaskInputSession.Ticket _pressTicket;
        private TaskInputSession.Ticket _menuTicket, _dropTicket;
        private ApplicationInfo _item;
        private Category _category;
        internal IAppGrabber InputCatalog;
        internal Action<TaskInputAction, object> InputActionOverride;
        private IAppGrabber Catalog => Context?.Catalog ?? InputCatalog;
        public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(nameof(Context), typeof(TaskWidgetContext), typeof(QuickLaunchButton), new PropertyMetadata(null, InputSettingsChanged));
        public TaskWidgetContext Context { get => (TaskWidgetContext)GetValue(ContextProperty) ?? ParentTaskbar?.WidgetContext; set => SetValue(ContextProperty, value); }
        private TaskWidgetContext attachedContext;
        private static void InputSettingsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        { if (sender is QuickLaunchButton button && button.IsLoaded) { button.DetachInput(); button.AttachInput(); } }
        public static DependencyProperty ParentTaskbarProperty = DependencyProperty.Register("ParentTaskbar", typeof(Taskbar), typeof(QuickLaunchButton), new PropertyMetadata(null, InputSettingsChanged));
        public Taskbar ParentTaskbar
        {
            get { return (Taskbar)GetValue(ParentTaskbarProperty); }
            set { SetValue(ParentTaskbarProperty, value); }
        }

        public QuickLaunchButton()
		{
			InitializeComponent();
            Loaded += (_, _) => AttachInput();
            DataContextChanged += (_, _) => { _input?.Invalidate(); if (_attached) BindItem(); };
            IsEnabledChanged += (_, _) => _input?.Invalidate();
            btn.PreviewKeyDown += (_, args) =>
            {
                if (args.Key == Key.Enter || args.Key == Key.Space)
                { args.Handled = true; if (args.IsRepeat) return; _pressTicket = null; _releaseAfterDrag = false; DispatchInput(TaskGesture.KeyboardActivate); }
                else if (args.Key == Key.Escape) { _releaseAfterDrag = true; _input?.Invalidate(); }
            };
            btn.LostMouseCapture += (_, _) => { if (Mouse.LeftButton == MouseButtonState.Pressed) { _releaseAfterDrag = true; _input?.Invalidate(); } };
            btn.ContextMenuOpening += (_, _) =>
            {
                if (Context?.Owner is PlanBDesktop.Infrastructure.ObjectModel.PlanBAppBarWindow owner && BarGeometry.IsVertical(owner.AppBarEdge))
                {
                    sideMenu = true;
                    btn.ContextMenu.PlacementTarget = btn;
                    btn.ContextMenu.Placement = owner.AppBarEdge == ManagedShell.AppBar.AppBarEdge.Left
                        ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.Left;
                    var screen = owner.Screen.Bounds;
                    var room = BarGeometry.PopupRoom(new(screen.Left / owner.DpiScale, screen.Top / owner.DpiScale, screen.Width / owner.DpiScale, screen.Height / owner.DpiScale),
                        new(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight), owner.AppBarEdge);
                    btn.ContextMenu.MaxWidth = room.Width; btn.ContextMenu.MaxHeight = room.Height;
                }
                else if (sideMenu)
                {
                    sideMenu = false;
                    btn.ContextMenu.ClearValue(ContextMenu.PlacementTargetProperty); btn.ContextMenu.ClearValue(ContextMenu.PlacementProperty);
                    btn.ContextMenu.ClearValue(MaxWidthProperty); btn.ContextMenu.ClearValue(MaxHeightProperty);
                }
            };
            btn.DragLeave += (_, _) => _dropTicket = null;
            btn.MouseLeave += (_, _) => { if (!btn.IsMouseCaptured) _pressTicket = null; };
        }

        private void AttachInput()
        {
            if (_attached) return;
            _settings = Settings ?? Context?.Settings;
            if (_settings == null) return;
            if (Context?.IsActive == false) return;
            _attached = true;
            attachedContext = Context;
            if (attachedContext != null) { attachedContext.Revoked += ContextRevoked; attachedContext.LayoutInvalidated += ContextLayoutInvalidated; }
            _settings.PropertyChanged += Instance_PropertyChanged;
            setIconSize(); UpdateTooltipPlacement();
            BindItem();
            _category = Catalog?.QuickLaunch;
            if (_category != null) _category.CollectionChanged += InputMembershipChanged;
            _input = new TaskInputSession(() => DataContext is ApplicationInfo app && Catalog?.QuickLaunch.Any(item => ReferenceEquals(item, app)) == true
                ? new[] { new TaskInputTarget(app, 0, true, Route: app.Path + "\0" + app.Target) } : Array.Empty<TaskInputTarget>(),
                () => _attached && IsLoaded && IsEnabled,
                (action, target) => { if (InputActionOverride != null) InputActionOverride(action, target); else Catalog?.LaunchProgram((ApplicationInfo)target); }, _ => { });
            btn.CaptureInputInvocation = () =>
            {
                var session = _input; var ticket = session?.Capture();
                return ticket == null ? null : () => { if (ReferenceEquals(session, _input)) DispatchInput(TaskGesture.KeyboardActivate, ticket); };
            };
        }
        private void DetachInput()
        {
            if (attachedContext != null) { attachedContext.Revoked -= ContextRevoked; attachedContext.LayoutInvalidated -= ContextLayoutInvalidated; }
            attachedContext = null;
            _attached = false; _input?.Dispose(); _input = null; _pressTicket = _menuTicket = _dropTicket = null;
            btn.CaptureInputInvocation = null;
            if (_item != null) _item.PropertyChanged -= InputItemChanged;
            _item = null;
            if (_category != null) _category.CollectionChanged -= InputMembershipChanged;
            _category = null;
            if (_settings != null) _settings.PropertyChanged -= Instance_PropertyChanged;
            _settings = null; startPoint = null; inDrag = false; _releaseAfterDrag = false;
        }
        private void ContextRevoked(object sender, EventArgs args) => DetachInput();
        private void ContextLayoutInvalidated(object sender, EventArgs args)
        { _input?.Invalidate(); _pressTicket = _menuTicket = _dropTicket = null; startPoint = null; inDrag = false; _releaseAfterDrag = false; UpdateTooltipPlacement(); }
        private void UpdateTooltipPlacement()
        {
            var edge = (Context?.Owner as PlanBDesktop.Infrastructure.ObjectModel.PlanBAppBarWindow)?.AppBarEdge;
            bool vertical = edge is ManagedShell.AppBar.AppBarEdge.Left or ManagedShell.AppBar.AppBarEdge.Right;
            if (vertical && !sideFocus) { btn.FocusVisualStyle = PlanBDesktop.Infrastructure.ObjectModel.HorizontalRegionHost.CreateLauncherFocusVisual(); sideFocus = true; }
            else if (!vertical && sideFocus) { btn.ClearValue(Control.FocusVisualStyleProperty); sideFocus = false; }
            ToolTipService.SetPlacement(btn, edge == ManagedShell.AppBar.AppBarEdge.Left ? System.Windows.Controls.Primitives.PlacementMode.Right :
                edge == ManagedShell.AppBar.AppBarEdge.Right ? System.Windows.Controls.Primitives.PlacementMode.Left : System.Windows.Controls.Primitives.PlacementMode.Top);
        }
        private void BindItem()
        {
            if (_item != null) _item.PropertyChanged -= InputItemChanged;
            _item = DataContext as ApplicationInfo;
            if (_item != null) _item.PropertyChanged += InputItemChanged;
        }
        private void InputItemChanged(object sender, PropertyChangedEventArgs args)
        { if (args.PropertyName == nameof(ApplicationInfo.Path) || args.PropertyName == nameof(ApplicationInfo.Target)) _input?.Invalidate(); }
        private void InputMembershipChanged(object sender, NotifyCollectionChangedEventArgs args) => _input?.MembershipChanged();
        internal bool DispatchInput(TaskGesture gesture, TaskInputSession.Ticket ticket = null)
        {
            Dispatcher.VerifyAccess();
            return _input?.Dispatch(new TaskInputState { Surface = TaskInputSurface.Shortcut, Gesture = gesture,
                HasShortcut = DataContext is ApplicationInfo, Available = _attached && IsEnabled, ReleaseAfterDrag = _releaseAfterDrag }, ticket) == true;
        }

        private void Instance_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e != null && !string.IsNullOrWhiteSpace(e.PropertyName))
            {
                switch (e.PropertyName)
                {
                    case "TaskbarIconSize":
                        setIconSize();
                        break;
                }
            }
        }

        private void setIconSize()
        {
            if (_settings == null) return;
            imgIcon.Width = IconHelper.GetSize(_settings.TaskbarIconSize);
            imgIcon.Height = IconHelper.GetSize(_settings.TaskbarIconSize);
        }

        private void LaunchProgram(object sender, RoutedEventArgs e)
        {
            var ticket = _pressTicket; _pressTicket = null;
            DispatchInput(TaskGesture.PointerActivate, ticket);
        }

        private void programsMenu_Open(object sender, RoutedEventArgs e)
        {
            if (_menuTicket != null) DispatchInput(TaskGesture.KeyboardActivate, _menuTicket);
        }

        private void programsMenu_OpenAsAdmin(object sender, RoutedEventArgs e)
        {
            if (TryMenuTarget(out var app) && app.AllowRunAsAdmin) Catalog.LaunchProgramAdmin(app);
        }

        private void programsMenu_OpenRunAs(object sender, RoutedEventArgs e)
        {
            if (TryMenuTarget(out var app) && !app.IsStoreApp) Catalog.LaunchProgramVerb(app, "runasuser");
        }

        private void programsMenu_Remove(object sender, RoutedEventArgs e)
        {
            if (TryMenuTarget(out var app)) Catalog.RemoveAppConfirm(app, null);
        }

        private void programsMenu_Rename(object sender, RoutedEventArgs e)
        {
            if (TryMenuTarget(out var app)) Catalog.RenameAppDialog(app, null);
        }

        private void programsMenu_Properties(object sender, RoutedEventArgs e)
        {
            if (TryMenuTarget(out var app)) Catalog.ShowAppProperties(app);
        }
        private bool TryMenuTarget(out ApplicationInfo app)
        {
            app = null;
            if (_input?.IsCurrent(_menuTicket) != true) return false;
            app = _menuTicket.Targets.FirstOrDefault()?.Value as ApplicationInfo;
            _menuTicket.Used = true;
            return app != null;
        }

        #region Drag and drop reordering

        private Point? startPoint = null;
        private bool inDrag = false;

        // receive drop functions
        private void btn_DragOver(object sender, DragEventArgs e)
        {
            _dropTicket ??= _input?.Capture();
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Link;
            }
            else if (!e.Data.GetDataPresent(typeof(ApplicationInfo)))
            {
                e.Effects = DragDropEffects.None;
            }

            e.Handled = true;
        }

        private void btn_Drop(object sender, DragEventArgs e)
        {
            var ticket = _dropTicket; _dropTicket = null;
            if (_input?.IsCurrent(ticket) != true || ticket.Targets.FirstOrDefault()?.Value is not ApplicationInfo replacedApp) { e.Handled = true; return; }
            ticket.Used = true;

            string[] fileNames = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (fileNames != null)
            {
                int dropIndex = CatalogEditor.IndexOfEntry(Catalog.QuickLaunch, replacedApp);
                Catalog.InsertByPath(fileNames, dropIndex, AppCategoryType.QuickLaunch);
            }
            else if (e.Data.GetDataPresent(typeof(ApplicationInfo)))
            {
                ApplicationInfo dropData = e.Data.GetData(typeof(ApplicationInfo)) as ApplicationInfo;

                int dropIndex = CatalogEditor.IndexOfEntry(Catalog.QuickLaunch, replacedApp);
                CatalogEditor.For(Catalog).ReorderPin(dropData, dropIndex);
            }

            e.Handled = true;
        }

        // send drag functions
        private void btn_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Store the mouse position
            startPoint = e.GetPosition(this);
            _releaseAfterDrag = false; _pressTicket = _input?.Capture();
        }

        private void btn_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!inDrag && startPoint != null)
            {
                inDrag = true;

                Point mousePos = e.GetPosition(this);
                Vector diff = (Point)startPoint - mousePos;

                if (TaskInputPolicy.BeginShortcutDrag(false, true, e.LeftButton == MouseButtonState.Pressed,
                    ((Point)startPoint).Y, mousePos.Y, ActualHeight, diff.X, diff.Y, SystemParameters.MinimumHorizontalDragDistance, SystemParameters.MinimumVerticalDragDistance))
                {
                    Button button = sender as Button;
                    if (_input?.IsCurrent(_pressTicket) != true || _pressTicket.Targets.FirstOrDefault()?.Value is not ApplicationInfo selectedApp)
                    { startPoint = null; _releaseAfterDrag = true; inDrag = false; return; }

                    try
                    {
                        _releaseAfterDrag = true; _input?.Invalidate();
                        DragDrop.DoDragDrop(button, selectedApp, DragDropEffects.Move);
                    }
                    catch { }

                    // reset the stored mouse position
                    startPoint = null;
                }
                else if (e.LeftButton != MouseButtonState.Pressed)
                {
                    // reset the stored mouse position
                    startPoint = null;
                }

                inDrag = false;
            }

            e.Handled = true;
        }

        #endregion

        private void ContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            _menuTicket = _input?.Capture();
            ContextMenu menu = sender as ContextMenu;

            foreach (Control item in menu.Items)
            {
                ApplicationInfo app = _menuTicket?.Targets.FirstOrDefault()?.Value as ApplicationInfo;

                switch (item.Name)
                {
                    case "miProgramsItemAdmin":
                        item.Visibility = app?.AllowRunAsAdmin == true ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    case "miProgramsItemRunAs":
                        item.Visibility = app != null && KeyboardUtilities.IsKeyDown(System.Windows.Forms.Keys.ShiftKey) && !app.IsStoreApp ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    default:
                        break;
                }
            }
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            DetachInput();
        }
    }
}
