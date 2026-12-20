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

namespace CairoDesktop.Taskbar
{
    /// <summary>Four independently owned presentations; native placement stays with the bar adapter.</summary>
    public partial class TaskbarWidgets : UserControl, ITaskWidgetPresentation, IDisposable
    {
        public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(nameof(Context), typeof(TaskWidgetContext), typeof(TaskbarWidgets));
        public TaskWidgetContext Context { get => (TaskWidgetContext)GetValue(ContextProperty); private set => SetValue(ContextProperty, value); }
        private TaskWidgetRuntime runtime;
        private bool disposed;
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
        }
        internal void Mount(TaskWidgetRuntime service, TaskWidgetContext context)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (runtime != null && (!ReferenceEquals(service, runtime) || !ReferenceEquals(context, Context)))
                throw new InvalidOperationException("Unmount a task surface before replacing its context.");
            runtime = service; Context = context;
            TasksList.Context = TasksList2.Context = context;
            TasksList.Settings = TasksList2.Settings = context.Settings;
            TasksList.Names = TasksList2.Names = context.Names;
            TasksList.Categories = TasksList2.Categories = context.Categories;
            TasksList.ItemsSource = context.Running; TasksList2.ItemsSource = context.Popup;
            quickLaunchList.ItemsSource = context.Catalog.QuickLaunch;
            var failures = service.Refresh(this);
            if (failures.Count != 0) throw new AggregateException(failures.Select(failure => failure.Error));
        }
        public bool HasService(Type type) => type == typeof(ITaskWidgetPresentation) && Context?.IsActive == true;
        public bool CanAttach(object view) => view is FrameworkElement element && element.Parent == null && VisualTreeHelper.GetParent(element) == null;
        public void Attach(object view)
        {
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
            WidgetPanel.Children.Remove((UIElement)view);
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
            TasksList.Context = TasksList2.Context = null; Context = null; runtime = null;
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
