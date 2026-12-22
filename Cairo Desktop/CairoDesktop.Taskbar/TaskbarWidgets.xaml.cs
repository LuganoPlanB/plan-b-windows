// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.AppGrabber;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Data;
using CairoDesktop.Infrastructure.ObjectModel;
using System.Collections.Generic;

namespace CairoDesktop.Taskbar
{
    /// <summary>Four independently owned presentations; native placement stays with the bar adapter.</summary>
    public partial class TaskbarWidgets : UserControl, ITaskWidgetPresentation, IDisposable
    {
        public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(nameof(Context), typeof(TaskWidgetContext), typeof(TaskbarWidgets));
        public TaskWidgetContext Context { get => (TaskWidgetContext)GetValue(ContextProperty); private set => SetValue(ContextProperty, value); }
        private TaskWidgetRuntime runtime;
        private bool disposed;
        private HorizontalRegionHost layout;
        private bool vertical;
        private ItemsPanelTemplate horizontalPins;
        private Style horizontalPinStyle;
        internal ScrollViewer PopupViewport { get; private set; }
        private Panel popupRows;
        private string[] selected = TaskWidgetRuntime.Ids;
        public static readonly DependencyProperty PresentationContextProperty = DependencyProperty.RegisterAttached("PresentationContext", typeof(TaskWidgetContext), typeof(TaskbarWidgets), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
        public static TaskWidgetContext GetPresentationContext(DependencyObject target) => (TaskWidgetContext)target.GetValue(PresentationContextProperty);
        public static void SetPresentationContext(DependencyObject target, TaskWidgetContext value) => target.SetValue(PresentationContextProperty, value);
        public string BarId { get; } = Guid.NewGuid().ToString("N");
        public string MonitorId => Context?.MonitorId;
        public WidgetLocation Location => WidgetLocation.Taskbar;
        internal TaskWindowList Windows => TasksList;
        internal TaskWindowList PopupList => TasksList2;
        internal ListView Pins => quickLaunchList;
        internal ToggleButton Desktop => btnDesktopOverlay;
        internal ToggleButton ListButton => btnTaskList;
        internal Popup Popup => CairoTaskbarTaskList;
        internal Border PopupBorder => bdrTaskListPopup;
        internal Border TaskView => bdrTaskView;
        public TaskbarWidgets() : this(null) { }
        internal TaskbarWidgets(ResourceDictionary resources)
        {
            if (resources != null) Resources.MergedDictionaries.Add(resources);
            InitializeComponent(); WidgetPanel.Children.Clear();
            TasksList2.PreviewKeyDown += (_, args) =>
            {
                if (vertical && args.Key == Key.Escape)
                {
                    btnTaskList.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                    Context?.SetPopup(false); btnTaskList.Focus(); args.Handled = true;
                }
            };
            btnTaskList.PreviewKeyDown += (_, args) =>
            {
                if (vertical && CairoTaskbarTaskList.IsOpen && args.Key is Key.Down or Key.Up)
                {
                    TasksList2.MoveFocus(new TraversalRequest(args.Key == Key.Down ? FocusNavigationDirection.First : FocusNavigationDirection.Last));
                    args.Handled = true;
                }
            };
        }
        internal void Mount(TaskWidgetRuntime service, TaskWidgetContext context)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (runtime != null && (!ReferenceEquals(service, runtime) || !ReferenceEquals(context, Context)))
                throw new InvalidOperationException("Unmount a task surface before replacing its context.");
            runtime = service; Context = context;
            TasksList.Context = TasksList2.Context = context;
            TasksList.Settings = TasksList2.Settings = context.Settings;
            foreach (var list in new[] { TasksList, TasksList2 })
                BindingOperations.SetBinding(list, TaskWindowList.NamesProperty, new Binding(nameof(TaskWidgetContext.Names)) { Source = context });
            TasksList.Categories = TasksList2.Categories = context.Categories;
            TasksList.ItemsSource = context.Running; TasksList2.ItemsSource = context.Popup;
            quickLaunchList.ItemsSource = context.Catalog.QuickLaunch;
            foreach (var view in new FrameworkElement[] { quickLaunchList, TasksList, TaskListWidget, btnDesktopOverlay }) SetPresentationContext(view, context);
            var failures = service.Refresh(this, selected.Select(id => new WidgetPlacement(id, id)).ToArray());
            if (failures.Count != 0) throw new AggregateException(failures.Select(failure => failure.Error));
        }
        internal void RefreshNames()
        {
            TasksList.GetBindingExpression(TaskWindowList.NamesProperty)?.UpdateTarget();
            TasksList2.GetBindingExpression(TaskWindowList.NamesProperty)?.UpdateTarget();
        }
        public bool HasService(Type type) => type == typeof(ITaskWidgetPresentation) && Context?.IsActive == true;
        public bool CanAttach(object view) => view is FrameworkElement element && element.Parent == null && VisualTreeHelper.GetParent(element) == null;
        public void Attach(object view)
        {
            if (layout != null) { string id = Id(view); layout.Attach(BarId + id, id, (FrameworkElement)view); return; }
            // DockPanel's last child fills: a remounted popup must precede running windows.
            object[] order = { btnDesktopOverlay, quickLaunchList, TaskListWidget, TasksList };
            int position = Array.IndexOf(order, view);
            int index = WidgetPanel.Children.Cast<object>().Count(child => Array.IndexOf(order, child) < position);
            WidgetPanel.Children.Insert(index, (UIElement)view);
        }
        public void Detach(object view)
        {
            if (ReferenceEquals(view, TaskListWidget))
            {
                btnTaskList.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                CairoTaskbarTaskList.SetCurrentValue(Popup.IsOpenProperty, false);
            }
            if (layout != null) layout.Detach(BarId + Id(view)); else WidgetPanel.Children.Remove((UIElement)view);
        }
        private string Id(object view) => ReferenceEquals(view, btnDesktopOverlay) ? "show-desktop" : ReferenceEquals(view, quickLaunchList) ? "quicklaunch" : ReferenceEquals(view, TaskListWidget) ? "task-list" : "windows";
        internal void SetVertical(bool value)
        {
            if (vertical == value) return;
            vertical = value;
            popupRows ??= (Panel)TasksList2.Parent;
            if (value)
            {
                popupRows.Children.Remove(TasksList2);
                PopupViewport = new ScrollViewer { Content = TasksList2, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, CanContentScroll = false };
                popupRows.Children.Insert(0, PopupViewport);
            }
            else if (PopupViewport != null)
            {
                PopupViewport.Content = null; popupRows.Children.Remove(PopupViewport);
                popupRows.Children.Insert(0, TasksList2); PopupViewport = null;
            }
            horizontalPins ??= quickLaunchList.ItemsPanel;
            horizontalPinStyle ??= quickLaunchList.ItemContainerStyle;
            if (value)
            {
                var panel = new FrameworkElementFactory(typeof(StackPanel));
                panel.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);
                quickLaunchList.ItemsPanel = new ItemsPanelTemplate(panel);
                var items = new Style(typeof(ListViewItem), horizontalPinStyle);
                items.Setters.Add(new Setter(MinHeightProperty, 32d));
                items.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
                quickLaunchList.ItemContainerStyle = items;
            }
            else { quickLaunchList.ItemsPanel = horizontalPins; quickLaunchList.ItemContainerStyle = horizontalPinStyle; }
            TaskListWidget.MinHeight = value ? 32 : 0;
            foreach (var button in new[] { btnTaskList, btnDesktopOverlay })
            {
                if (value) { button.Width = double.NaN; button.MinHeight = 32; button.Margin = new Thickness(0); button.FocusVisualStyle = HorizontalRegionHost.CreateLauncherFocusVisual(); }
                else { button.ClearValue(WidthProperty); button.ClearValue(MinHeightProperty); button.ClearValue(MarginProperty); button.ClearValue(Control.FocusVisualStyleProperty); }
            }
            quickLaunchList.Margin = value ? new Thickness(0) : new Thickness(0, 0, 5, 0);
        }
        internal void ConfigureLayout(HorizontalRegionHost host, IEnumerable<string> ids)
        {
            if (runtime != null && !ReferenceEquals(layout, host)) throw new InvalidOperationException("Task host cannot change while mounted.");
            layout = host; selected = ids.Where(id => TaskWidgetRuntime.Ids.Contains(id)).ToArray();
            if (runtime != null)
            {
                var failures = runtime.Refresh(this, selected.Select(id => new WidgetPlacement(id, id)).ToArray());
                if (failures.Count != 0) throw new AggregateException(failures.Select(failure => failure.Error));
            }
        }
        WidgetInstance ITaskWidgetPresentation.CreateWidget(string id) => new Instance(id switch
        {
            "show-desktop" => btnDesktopOverlay, "quicklaunch" => quickLaunchList,
            "task-list" => TaskListWidget, "windows" => TasksList, _ => throw new ArgumentException("Unknown task widget.")
        });
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            Context?.Revoke(); runtime?.Remove(BarId);
            TasksList.ItemsSource = TasksList2.ItemsSource = quickLaunchList.ItemsSource = null;
            TasksList.Context = TasksList2.Context = null;
            BindingOperations.ClearBinding(TasksList, TaskWindowList.NamesProperty); BindingOperations.ClearBinding(TasksList2, TaskWindowList.NamesProperty);
            Context = null; runtime = null;
            foreach (var view in new FrameworkElement[] { quickLaunchList, TasksList, TaskListWidget, btnDesktopOverlay }) SetPresentationContext(view, null);
        }
        private void btnDesktopOverlay_Click(object sender, RoutedEventArgs args) => Context?.Invoke("ToggleDesktopOverlay");
        private void TaskView_Click(object sender, RoutedEventArgs args) => Context?.Invoke("TaskView");
        private void btnTaskList_Click(object sender, RoutedEventArgs args)
        { Context?.AnchorPopup(); Context?.Focus(); Context?.SetPopup(btnTaskList.IsChecked == true); }
        private void CairoTaskbarTaskList_Closed(object sender, EventArgs args) => Context?.SetPopup(false);
        private void quickLaunchList_SizeChanged(object sender, SizeChangedEventArgs args) => Context?.Resize();
        private void TaskButton_MouseRightButtonUp(object sender, MouseButtonEventArgs args) => Context?.Focus();
        private void quickLaunchList_DragEnter(object sender, DragEventArgs args)
        { args.Effects = Context?.IsActive == true && args.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; args.Handled = true; }
        private void quickLaunchList_Drop(object sender, DragEventArgs args)
        { if (Context?.IsActive == true && args.Data.GetData(DataFormats.FileDrop) is string[] files) Context.Catalog.AddByPath(files, AppCategoryType.QuickLaunch); args.Handled = true; }
        private sealed class Instance(object view) : WidgetInstance
        {
            public override object View => view;
            protected override void OnAttach(WidgetContext context) { }
            protected override void OnUpdate(WidgetContext context) { }
            protected override void OnDetach() { }
        }
    }
}
