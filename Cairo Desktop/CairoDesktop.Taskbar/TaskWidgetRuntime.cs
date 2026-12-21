// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CairoDesktop.Taskbar
{
    internal interface ITaskWidgetPresentation : IWidgetHost { WidgetInstance CreateWidget(string id); }
    /// <summary>Session owner shared by all native taskbars, with one geometry registry.</summary>
    public sealed class TaskWidgetRuntime : IDisposable
    {
        internal static readonly string[] Ids = { "show-desktop", "quicklaunch", "task-list", "windows" };
        public TaskGeometryOwners Geometry { get; } = new();
        private readonly WidgetHostService widgets = new(Ids.Select(id => new WidgetRegistration(
            new WidgetDescriptor(id, new[] { WidgetLocation.Taskbar }, WidgetMultiplicity.PerMonitor,
                requiredServices: new[] { typeof(ITaskWidgetPresentation) }), context => ((ITaskWidgetPresentation)context.Host).CreateWidget(id))));
        internal IReadOnlyList<(string InstanceId, Exception Error)> Refresh(IWidgetHost host, IReadOnlyList<WidgetPlacement> placements = null) =>
            widgets.ReconcileWidgets(host, placements ?? Ids.Select(id => new WidgetPlacement(id, id)).ToArray());
        internal void Remove(string barId) => widgets.Unmount(barId);
        internal IReadOnlyList<object> Views(string barId) => widgets.Views(barId);
        public void Dispose() => widgets.Dispose();
    }
}
