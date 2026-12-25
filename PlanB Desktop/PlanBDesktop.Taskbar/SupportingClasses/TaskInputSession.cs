// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    internal sealed record TaskInputTarget(object Value, long Handle, bool Shortcut = false, long Identity = 0, string Route = null);

    // One session per loaded control. These descriptors are internal gesture
    // operations, not additions to the public configurable-command catalog.
    internal sealed class TaskInputSession : IDisposable
    {
        private readonly Func<TaskInputTarget[]> targets;
        private readonly Func<bool> available;
        private readonly Action<TaskInputAction, object> invoke;
        private readonly Action<TaskPopupAction> popup;
        private bool disposed;
        private long revision;
        private readonly object owner = new object();
        private bool dispatching;
        internal TaskInputSession(Func<TaskInputTarget[]> targets, Func<bool> available,
            Action<TaskInputAction, object> invoke, Action<TaskPopupAction> popup)
        { this.targets = targets; this.available = available; this.invoke = invoke; this.popup = popup; }

        internal sealed class Ticket
        {
            internal readonly object Owner;
            internal readonly long Revision;
            internal readonly IReadOnlyList<TaskInputTarget> Targets;
            internal readonly IReadOnlyDictionary<string, TaskInputTarget> Bindings;
            internal bool Used;
            internal readonly BindingDocument Configuration = BindingConfigurationState.Current;
            internal Ticket(object owner, long revision, TaskInputTarget[] targets)
            {
                Owner = owner; Revision = revision; Targets = Array.AsReadOnly(targets);
                Bindings = targets.ToDictionary(target => (target.Shortcut ? "catalog." + Guid.NewGuid().ToString("N") : "window.") + Guid.NewGuid().ToString("N"), target => target);
            }
        }
        internal Ticket Capture() => new Ticket(owner, revision, Read());
        internal void Invalidate() => ++revision;
        internal void MembershipChanged() { if (!dispatching) ++revision; }
        private TaskInputTarget[] Read() => targets()?.Take(1025).ToArray() ?? Array.Empty<TaskInputTarget>();
        private bool Live(Ticket ticket) => !disposed && available() && ticket != null && ReferenceEquals(ticket.Owner, owner) && ticket.Revision == revision;
        private static bool Same(TaskInputTarget a, TaskInputTarget b) => a != null && b != null &&
            ReferenceEquals(a.Value, b.Value) && a.Handle == b.Handle && a.Shortcut == b.Shortcut && a.Identity == b.Identity && a.Route == b.Route;
        private bool Matches(Ticket ticket)
        {
            if (!Live(ticket) || ticket.Used || !ReferenceEquals(ticket.Configuration, BindingConfigurationState.Current) || ticket.Targets.Count > 1024 || ticket.Targets.Any(target => target?.Value == null) ||
                ticket.Targets.Select(target => target.Value).Distinct(ReferenceEqualityComparer.Instance).Count() != ticket.Targets.Count ||
                ticket.Targets.Where(target => !target.Shortcut).Select(target => target.Handle).Distinct().Count() != ticket.Targets.Count(target => !target.Shortcut)) return false;
            var current = Read();
            return current.Length == ticket.Targets.Count && current.Zip(ticket.Targets).All(pair => Same(pair.First, pair.Second));
        }
        internal bool IsCurrent(Ticket ticket) => Matches(ticket);

        internal static ActionDescriptor Describe(TaskInputAction action)
        {
            if (action == TaskInputAction.None || !Enum.IsDefined(action)) return null;
            string id = action switch
            {
                TaskInputAction.ActivateWindow => "window.activate",
                TaskInputAction.MinimizeWindow => "window.minimize",
                TaskInputAction.LaunchInstance => "window.new-instance",
                TaskInputAction.CloseWindow => "window.close",
                TaskInputAction.CloseGroup => "window.close-group",
                TaskInputAction.PinWindow => "window.pin",
                _ => "catalog.launch"
            };
            return ActionValidation.Freeze(new ActionDescriptor(id, action == TaskInputAction.LaunchShortcut ? ActionScope.Application : ActionScope.Window,
                false, Array.Empty<ActionParameterSchema>()));
        }

        internal bool Dispatch(TaskInputState state, Ticket ticket = null)
        {
            if (dispatching) return false;
            try
            {
                ticket ??= Capture();
                if (!Matches(ticket)) return false;
                // Consume an explicit override before legacy policy. A rejected
                // configured action never falls through to a different action.
                string gesture = state?.Gesture switch { TaskGesture.PointerActivate => "left", TaskGesture.MiddleRelease => "middle", _ => null };
                if (gesture != null && state.Available && !state.ReleaseAfterDrag)
                {
                    if ((state.Modifiers & TaskInputModifiers.Shift) != 0) gesture = "shift+" + gesture;
                    var surface = state.Surface switch { TaskInputSurface.Shortcut => BindingSurface.Shortcut,
                        TaskInputSurface.Thumbnail => BindingSurface.Thumbnail, _ => state.GroupCount > 1 ? BindingSurface.Group : BindingSurface.Task };
                    var configured = BindingConfigurationState.Current.Entries.FirstOrDefault(entry => entry.Surface == surface && entry.Gesture == gesture);
                    if (configured != null)
                    {
                        ticket.Used = true; dispatching = true;
                        bool Admission()
                        {
                            var current = Read();
                            return Live(ticket) && ReferenceEquals(ticket.Configuration, BindingConfigurationState.Current) && ticket.Targets.Count > 0 &&
                                current.Length == ticket.Targets.Count && current.Zip(ticket.Targets).All(pair => Same(pair.First, pair.Second));
                        }
                        return BindingConfigurationState.Invoke(configured, ticket.Targets.FirstOrDefault()?.Value, Admission);
                    }
                }
                ticket.Used = true;
                dispatching = true;
                var intent = TaskInputPolicy.Choose(state);
                if (intent.Action == TaskInputAction.None)
                {
                    if (intent.Popup == TaskPopupAction.None) return false;
                    if (!Live(ticket)) return false;
                    popup(intent.Popup); return true;
                }
                var descriptor = Describe(intent.Action);
                var selected = (intent.Action == TaskInputAction.CloseGroup ? ticket.Targets : ticket.Targets.Take(1)).ToArray();
                if (selected.Length == 0) return false;
                bool invoked = false;
                foreach (var target in selected)
                {
                    // Closing one member may remove it synchronously. Remaining
                    // captured members still qualify, added/replaced members never do.
                    if (!Live(ticket)) break;
                    if (target.Value == null || (!target.Shortcut && target.Handle == 0) ||
                        !Read().Any(current => Same(current, target))) continue;
                    if (target.Shortcut != (descriptor.Scope == ActionScope.Application)) return false;
                    string token = ticket.Bindings.Single(binding => ReferenceEquals(binding.Value, target)).Key;
                    var request = new ActionRequest(descriptor.Id, new ActionContext(descriptor.Scope, token), Array.Empty<ActionArgument>());
                    if (!ActionValidation.TryParameters(descriptor, request, out _) || !ticket.Bindings.TryGetValue(request.Context.Target, out var bound) ||
                        !ReferenceEquals(bound, target) || !Live(ticket) || !Read().Any(current => Same(current, bound))) continue;
                    // The validated descriptor selects the operation. The request's
                    // target token resolves only inside this owner-bound ticket.
                    var operation = request.Id switch
                    {
                        "window.activate" => TaskInputAction.ActivateWindow,
                        "window.minimize" => TaskInputAction.MinimizeWindow,
                        "window.new-instance" => TaskInputAction.LaunchInstance,
                        "window.close" => TaskInputAction.CloseWindow,
                        "window.close-group" => TaskInputAction.CloseGroup,
                        "window.pin" => TaskInputAction.PinWindow,
                        "catalog.launch" => TaskInputAction.LaunchShortcut,
                        _ => TaskInputAction.None
                    };
                    if (operation == TaskInputAction.None) return false;
                    invoke(operation, bound.Value); invoked = true;
                }
                if (invoked && Live(ticket) && intent.Popup != TaskPopupAction.None &&
                    (intent.Popup != TaskPopupAction.CloseIfSingle || state.GroupCount <= 1)) popup(intent.Popup);
                return invoked;
            }
            catch (Exception) { return false; }
            finally { dispatching = false; }
        }
        public void Dispose() { disposed = true; ++revision; }
    }
}
