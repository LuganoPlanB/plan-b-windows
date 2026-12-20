// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.AppGrabber;
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using System;
using System.Windows;

namespace CairoDesktop.MenuBar
{
    /// <summary>Operations supplied by a bar; navigation views never own its native window.</summary>
    public sealed class NavigationContext
    {
        public IAppGrabber Catalog { get; }
        public ICommandService Commands { get; }
        public Settings Settings { get; }
        public StacksManager Stacks { get; }
        public Func<double> PopupWidth { get; }
        public Func<bool> DesktopAvailable { get; }
        public string MonitorId { get; }
        private readonly Action openPrograms;
        private readonly Action<IAppGrabber, ApplicationInfo> launch;
        private bool disposed;

        public NavigationContext(IAppGrabber catalog, ICommandService commands, Settings settings,
            StacksManager stacks, Func<double> popupWidth, Func<bool> desktopAvailable,
            Action openPrograms, Action<IAppGrabber, ApplicationInfo> launch, string monitorId = "navigation")
        {
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Commands = commands ?? throw new ArgumentNullException(nameof(commands));
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            Stacks = stacks;
            PopupWidth = popupWidth ?? throw new ArgumentNullException(nameof(popupWidth));
            DesktopAvailable = desktopAvailable ?? throw new ArgumentNullException(nameof(desktopAvailable));
            this.openPrograms = openPrograms ?? throw new ArgumentNullException(nameof(openPrograms));
            this.launch = launch ?? throw new ArgumentNullException(nameof(launch));
            MonitorId = monitorId;
        }
        public bool IsActive => !disposed;
        public void OpenPrograms() { if (!disposed) openPrograms(); }
        public void Launch(ApplicationInfo app) { if (!disposed) launch(Catalog, app); }
        public DragDropEffects ProgramsDragEffects(IDataObject data, DragDropEffects current)
        {
            if (disposed) return DragDropEffects.None;
            if (data.GetDataPresent(DataFormats.FileDrop)) return DragDropEffects.Link;
            return data.GetDataPresent(typeof(ApplicationInfo)) ? current : DragDropEffects.None;
        }
        public void DropPrograms(IDataObject data)
        {
            if (disposed) return;
            if (data.GetData(DataFormats.FileDrop) is string[] files) Catalog.AddByPath(files, AppCategoryType.Uncategorized);
            else if (data.GetData(typeof(ApplicationInfo)) is ApplicationInfo app) Catalog.AddByPath(app.Path, AppCategoryType.Uncategorized);
        }
        public void Revoke() => disposed = true;
    }
}
