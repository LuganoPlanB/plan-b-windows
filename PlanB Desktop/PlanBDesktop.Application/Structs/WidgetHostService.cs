// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Application.Structs
{
    /// <summary>
    /// Shared by all bars in one desktop session. The composition root supplies registrations;
    /// bar adapters consume mounts. Calls are serialized on the creating UI thread.
    /// </summary>
    public sealed class WidgetHostService : IDisposable
    {
        private sealed record Entry(WidgetPlacement Placement, WidgetRegistration Registration, WidgetInstance Instance, object View, bool Presented = false);
        private sealed record Mount(IWidgetHost Host, List<Entry> Entries);
        private readonly Dictionary<string, WidgetRegistration> _registrations = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Mount> _mounts = new(StringComparer.Ordinal);
        private readonly HashSet<object> _views = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<WidgetInstance> _instances = new(ReferenceEqualityComparer.Instance);
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private bool _disposed;
        private bool _busy;

        public WidgetHostService(IEnumerable<WidgetRegistration> registrations)
        {
            ArgumentNullException.ThrowIfNull(registrations);
            foreach (var registration in registrations)
            {
                if (registration?.Descriptor == null || registration.Create == null || !_registrations.TryAdd(registration.Descriptor.Id, registration))
                    throw new ArgumentException("Invalid or duplicate widget registration.");
            }
        }

        public void Register(WidgetRegistration registration)
        {
            Check();
            if (registration?.Descriptor == null || registration.Create == null || !_registrations.TryAdd(registration.Descriptor.Id, registration))
                throw new ArgumentException("Invalid or duplicate widget registration.");
        }

        public void RetireRegistration(string id)
        {
            Check();
            _busy = true;
            var errors = new List<Exception>();
            try
            {
                foreach (var mount in _mounts.Values)
                {
                    var retired = mount.Entries.Where(entry => entry.Registration.Descriptor.Id == id).ToList();
                    mount.Entries.RemoveAll(entry => entry.Registration.Descriptor.Id == id);
                    errors.AddRange(Release(new Mount(mount.Host, retired)));
                }
                if (errors.Count != 0) throw new AggregateException(errors);
                _registrations.Remove(id);
            }
            finally { _busy = false; }
        }

        // Preflight invokes no factory and creates no view. Service checks must be side-effect free.
        public void Validate(IWidgetHost host, IReadOnlyList<WidgetPlacement> placements)
        {
            Check();
            if (host == null || string.IsNullOrWhiteSpace(host.BarId) || string.IsNullOrWhiteSpace(host.MonitorId) || placements == null)
                throw new ArgumentException("Invalid widget host or placements.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var descriptors = new List<WidgetDescriptor>();
            foreach (var placement in placements)
            {
                if (placement == null || !WidgetDescriptor.ValidId(placement.InstanceId) || !ids.Add(placement.InstanceId) ||
                    placement.WidgetId == null || !_registrations.TryGetValue(placement.WidgetId, out var registration))
                    throw new ArgumentException("Invalid or duplicate widget placement.");
                var descriptor = registration.Descriptor;
                if (!descriptor.Locations.Contains(host.Location) || descriptor.RequiredServices.Any(service => !host.HasService(service)))
                    throw new ArgumentException("Unsupported widget location or missing service.");
                descriptor.ValidateSettings(placement.Settings);
                if (descriptor.Multiplicity != WidgetMultiplicity.PerPlacement &&
                    (descriptors.Any(other => other.Id == descriptor.Id) ||
                    _mounts.Values.Where(mount => mount.Host.BarId != host.BarId).Any(mount =>
                        (descriptor.Multiplicity == WidgetMultiplicity.SingleProcess || mount.Host.MonitorId == host.MonitorId) &&
                        mount.Entries.Any(entry => entry.Registration.Descriptor.Id == descriptor.Id))))
                    throw new ArgumentException("Singleton widget placement conflict.");
                descriptors.Add(descriptor);
            }
        }

        public void MountWidgets(IWidgetHost host, IReadOnlyList<WidgetPlacement> placements)
        {
            // Factories and host callbacks may run arbitrary extension code. Never enumerate
            // caller-owned layout/settings again after validation or while acquiring controls.
            placements = placements?.Select(placement => placement == null ? null : placement with
            {
                Settings = placement.Settings == null ? null : new System.Collections.ObjectModel.ReadOnlyDictionary<string, object>(
                    placement.Settings.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal))
            }).ToArray();
            Validate(host, placements);
            if (_mounts.TryGetValue(host.BarId, out var existing))
            {
                if (!ReferenceEquals(existing.Host, host) || !Same(existing.Entries, placements))
                    throw new InvalidOperationException("Unmount a bar before replacing its layout or host.");
                return;
            }
            _busy = true;
            var mounted = new Mount(host, new());
            try
            {
                foreach (var placement in placements)
                {
                    Add(mounted, placement);
                }
                _mounts.Add(host.BarId, mounted);
            }
            catch (Exception failure)
            {
                var errors = Release(mounted);
                if (errors.Count != 0) throw new AggregateException(new[] { failure }.Concat(errors));
                throw;
            }
            finally { _busy = false; }
        }

        public void Update(string barId, string instanceId, IReadOnlyDictionary<string, object> settings)
        {
            Check();
            var mount = _mounts[barId];
            var index = mount.Entries.FindIndex(entry => entry.Placement.InstanceId == instanceId);
            if (index < 0) throw new ArgumentException("Unknown widget instance.");
            var entry = mount.Entries[index];
            var validated = entry.Registration.Descriptor.ValidateSettings(settings);
            if (entry.Placement.Settings.OrderBy(p => p.Key, StringComparer.Ordinal).SequenceEqual(validated.OrderBy(p => p.Key, StringComparer.Ordinal))) return;
            _busy = true;
            try
            {
                entry.Instance.Update(new(mount.Host, validated));
                mount.Entries[index] = entry with { Placement = entry.Placement with { Settings = validated } };
            }
            finally { _busy = false; }
        }

        /// <summary>Reconcile a validated layout, preserving retained instances and isolating new factory faults.</summary>
        public IReadOnlyList<(string InstanceId, Exception Error)> ReconcileWidgets(IWidgetHost host, IReadOnlyList<WidgetPlacement> placements)
        {
            placements = placements?.Select(p => p == null ? null : p with { Settings = p.Settings == null ? null :
                new System.Collections.ObjectModel.ReadOnlyDictionary<string, object>(p.Settings.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)) }).ToArray();
            Validate(host, placements);
            if (_mounts.TryGetValue(host.BarId, out var current) && !ReferenceEquals(current.Host, host))
                throw new InvalidOperationException("Bar identity is already owned.");
            current ??= new Mount(host, new());
            var failures = new List<(string, Exception)>();
            var desired = new List<Entry>();
            _busy = true;
            try
            {
                foreach (var old in current.Entries.ToArray())
                    if (!placements.Any(p => p.InstanceId == old.Placement.InstanceId && p.WidgetId == old.Placement.WidgetId))
                    {
                        current.Entries.Remove(old);
                        foreach (var error in Release(new Mount(host, new List<Entry> { old }))) failures.Add((old.Placement.InstanceId, error));
                    }
                foreach (var placement in placements)
                {
                    var retained = current.Entries.FirstOrDefault(e => e.Placement.InstanceId == placement.InstanceId && e.Placement.WidgetId == placement.WidgetId);
                    if (retained != null)
                    {
                        var settings = retained.Registration.Descriptor.ValidateSettings(placement.Settings);
                        try
                        {
                            if (!Same(new List<Entry> { retained }, new[] { placement }))
                            {
                                retained.Instance.Update(new(host, settings));
                                retained = retained with { Placement = placement with { Settings = settings } };
                            }
                        }
                        catch (Exception error) { failures.Add((placement.InstanceId, error)); }
                        desired.Add(retained);
                        continue;
                    }
                    var pending = new Mount(host, new());
                    try
                    {
                        Add(pending, placement);
                        desired.AddRange(pending.Entries);
                    }
                    catch (Exception error)
                    {
                        var cleanup = Release(pending);
                        failures.Add((placement.InstanceId, cleanup.Count == 0 ? error : new AggregateException(new[] { error }.Concat(cleanup))));
                    }
                }
                current.Entries.Clear(); current.Entries.AddRange(desired);
                _mounts[host.BarId] = current;
                return failures.AsReadOnly();
            }
            finally { _busy = false; }
        }

        public IReadOnlyList<object> Views(string barId)
        {
            Check();
            return _mounts.TryGetValue(barId, out var mount) ? Array.AsReadOnly(mount.Entries.Select(e => e.View).ToArray()) : Array.Empty<object>();
        }

        private void Add(Mount mounted, WidgetPlacement placement)
        {
            var registration = _registrations[placement.WidgetId];
            var settings = registration.Descriptor.ValidateSettings(placement.Settings);
            var context = new WidgetContext(mounted.Host, settings);
            var instance = registration.Create(context) ?? throw new InvalidOperationException("Factory returned no instance.");
            if (!_instances.Add(instance)) throw new InvalidOperationException("Factory reused an owned instance.");
            object view;
            try
            {
                view = instance.View ?? throw new InvalidOperationException("Widget has no view.");
                if (!_views.Add(view)) throw new InvalidOperationException("Factory reused an owned view.");
            }
            catch { _instances.Remove(instance); instance.Dispose(); throw; }
            var entry = new Entry(placement with { Settings = settings }, registration, instance, view);
            mounted.Entries.Add(entry);
            if (!mounted.Host.CanAttach(view)) throw new InvalidOperationException("Widget view already has a parent.");
            instance.Attach(context);
            mounted.Entries[^1] = entry with { Presented = true };
            mounted.Host.Attach(view);
        }

        public void Unmount(string barId)
        {
            Check();
            if (!_mounts.Remove(barId, out var mount)) return;
            _busy = true;
            try
            {
                var errors = Release(mount);
                if (errors.Count != 0) throw new AggregateException(errors);
            }
            finally { _busy = false; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            Check();
            _disposed = true;
            var errors = new List<Exception>();
            foreach (var mount in _mounts.Values.Reverse()) errors.AddRange(Release(mount));
            _mounts.Clear();
            if (errors.Count != 0) throw new AggregateException(errors);
        }

        private List<Exception> Release(Mount mount)
        {
            var errors = new List<Exception>();
            foreach (var entry in mount.Entries.AsEnumerable().Reverse())
            {
                try { if (entry.Presented) mount.Host.Detach(entry.View); } catch (Exception ex) { errors.Add(ex); }
                try { entry.Instance.Dispose(); } catch (Exception ex) { errors.Add(ex); }
                _views.Remove(entry.View); _instances.Remove(entry.Instance);
            }
            mount.Entries.Clear();
            return errors;
        }

        private bool Same(List<Entry> entries, IReadOnlyList<WidgetPlacement> placements) => entries.Count == placements.Count &&
            entries.Zip(placements).All(pair => pair.First.Placement.InstanceId == pair.Second.InstanceId &&
                pair.First.Placement.WidgetId == pair.Second.WidgetId &&
                pair.First.Placement.Settings.OrderBy(p => p.Key, StringComparer.Ordinal).SequenceEqual(
                    pair.First.Registration.Descriptor.ValidateSettings(pair.Second.Settings).OrderBy(p => p.Key, StringComparer.Ordinal)));

        private void Check()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread != Environment.CurrentManagedThreadId || _busy) throw new InvalidOperationException("Widget lifecycle requires its idle owning thread.");
        }
    }
}
