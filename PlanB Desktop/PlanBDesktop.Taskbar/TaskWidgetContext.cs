// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Taskbar.SupportingClasses;
using System;
using System.Collections;
using System.ComponentModel;
using System.Windows;

namespace PlanBDesktop.Taskbar
{
    /// <summary>Per-bar operations and shared data; views never own the native appbar or task inventory.</summary>
    public sealed class TaskWidgetContext : INotifyPropertyChanged
    {
        public Settings Settings { get; }
        public IAppGrabber Catalog { get; }
        public TaskDisplayNames Names { get; private set; }
        public event PropertyChangedEventHandler PropertyChanged;
        internal void SetNames(TaskDisplayNames names)
        {
            if (ReferenceEquals(Names, names)) return;
            Names = names; PropertyChanged?.Invoke(this, new(nameof(Names)));
        }
        public TaskCategoryNames Categories { get; }
        public Window Owner { get; }
        public string MonitorId { get; }
        public IEnumerable Running { get; }
        public IEnumerable Popup { get; }
        public TaskGeometryOwners Geometry { get; }
        public Func<Rect> Bounds { get; }
        public Func<double> ButtonWidth { get; }
        private readonly Func<bool> reportsBounds;
        private readonly Action focus, resize, anchor;
        private readonly Action<bool> popupState;
        private readonly Action<string> command;
        public bool IsActive { get; private set; } = true;
        public event EventHandler Revoked;
        public event EventHandler LayoutInvalidated;
        public void InvalidateLayout() { if (IsActive) LayoutInvalidated?.Invoke(this, EventArgs.Empty); }
        public TaskWidgetContext(Settings settings, IAppGrabber catalog, TaskDisplayNames names, TaskCategoryNames categories,
            Window owner, string monitorId, IEnumerable running, IEnumerable popup, TaskGeometryOwners geometry,
            Func<Rect> bounds, Func<double> buttonWidth, Func<bool> reportsBounds, Action focus, Action resize,
            Action anchor, Action<bool> popupState, Action<string> command)
        {
            Settings = settings ?? throw new ArgumentNullException(nameof(settings)); Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Owner = owner ?? throw new ArgumentNullException(nameof(owner));
            if (string.IsNullOrWhiteSpace(monitorId)) throw new ArgumentException("Monitor identity required.", nameof(monitorId));
            Names = names; Categories = categories; MonitorId = monitorId;
            Running = running ?? throw new ArgumentNullException(nameof(running)); Popup = popup ?? throw new ArgumentNullException(nameof(popup));
            Geometry = geometry ?? throw new ArgumentNullException(nameof(geometry)); Bounds = bounds ?? throw new ArgumentNullException(nameof(bounds));
            ButtonWidth = buttonWidth ?? throw new ArgumentNullException(nameof(buttonWidth)); this.reportsBounds = reportsBounds ?? throw new ArgumentNullException(nameof(reportsBounds));
            this.focus = focus ?? throw new ArgumentNullException(nameof(focus)); this.resize = resize ?? throw new ArgumentNullException(nameof(resize));
            this.anchor = anchor ?? throw new ArgumentNullException(nameof(anchor)); this.popupState = popupState ?? throw new ArgumentNullException(nameof(popupState));
            this.command = command ?? throw new ArgumentNullException(nameof(command));
        }
        public bool ReportsBounds => IsActive && reportsBounds();
        public void Focus() { if (IsActive) focus(); }
        public void Resize() { if (IsActive) resize(); }
        public void AnchorPopup() { if (IsActive) anchor(); }
        public void SetPopup(bool open) { if (IsActive) popupState(open); }
        public void Invoke(string id) { if (IsActive) command(id); }
        public void Revoke()
        {
            if (!IsActive) return; IsActive = false;
            popupState(false); Revoked?.Invoke(this, EventArgs.Empty); Revoked = null; LayoutInvalidated = null;
        }
    }
}
