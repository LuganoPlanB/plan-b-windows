// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Application.Structs
{
    /// <summary>Session definitions only. The existing widget host owns all live instances.</summary>
    public sealed class ExternalWidgetRegistry : IDisposable
    {
        public const int ApiVersion = 1;
        private readonly List<WidgetRegistration> registrations = new();
        private readonly List<string> diagnostics = new();
        private readonly List<IDisposable> owners = new();
        private bool disposed;
        private Dictionary<string, ExternalWidgetSettings> configuration = new(StringComparer.Ordinal);
        private readonly Action<string> diagnosticSink;
        public ExternalWidgetRegistry(Action<string> diagnosticSink = null) => this.diagnosticSink = diagnosticSink;
        public IReadOnlyList<WidgetRegistration> Registrations => registrations.AsReadOnly();
        public IReadOnlyList<string> Diagnostics => diagnostics.AsReadOnly();
        public void Configure(IReadOnlyDictionary<string, ExternalWidgetSettings> values)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var candidate = new Dictionary<string, ExternalWidgetSettings>(StringComparer.Ordinal);
            foreach (var pair in values)
            {
                var descriptor = registrations.SingleOrDefault(r => r.Descriptor.Id == pair.Key)?.Descriptor;
                if (descriptor == null || pair.Value == null) throw new ArgumentException("Unknown external widget settings.");
                candidate.Add(pair.Key, new(pair.Value.Enabled, descriptor.ValidateSettings(pair.Value.Values)));
            }
            configuration = candidate;
        }
        public WidgetPlacement Placement(string id)
        {
            if (!configuration.TryGetValue(id, out var value)) return new(id, id);
            return value.Enabled ? new(id, id, value.Values) : null;
        }
        public void Report(string diagnostic)
        {
            if (diagnostics.Count >= 64 || diagnostics.Contains(diagnostic)) return;
            diagnostics.Add(diagnostic);
            try { diagnosticSink?.Invoke(diagnostic); } catch { /* Diagnostics cannot stop a built-in bar. */ }
        }
        public void Own(IDisposable owner) => owners.Add(owner);
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var owner in owners.AsEnumerable().Reverse())
                try { owner.Dispose(); } catch { Report("Trusted widget discovery cleanup failed; restart in recovery mode."); }
            owners.Clear();
            registrations.Clear();
        }

        public void Add(object version, Func<IExternalWidget> load)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (version is not int number || number != ApiVersion)
            {
                Report("External widget rejected: missing or unsupported ApiVersion; rebuild against API 1.");
                return;
            }
            try
            {
                var widget = load();
                var descriptor = widget?.Descriptor;
                // A namespace prevents collisions with shipped and legacy descriptors.
                // v1 deliberately supports only menu bars and no host-private service lookup.
                if (descriptor == null || !descriptor.Id.StartsWith("external-", StringComparison.Ordinal) ||
                    descriptor.Locations.Count != 1 || descriptor.Locations[0] != WidgetLocation.MenuBar ||
                    descriptor.RequiredServices.Count != 0 || descriptor.Multiplicity != WidgetMultiplicity.PerMonitor ||
                    registrations.Any(r => r.Descriptor.Id == descriptor.Id))
                {
                    Report("External widget rejected: invalid or duplicate ID/placement; use a unique external- ID, MenuBar and PerMonitor.");
                    return;
                }
                registrations.Add(new(descriptor, widget.Create));
            }
            catch
            {
                Report("External widget initialization failed; rebuild against API 1 or remove the trusted widget and restart.");
            }
        }
    }
    public sealed record ExternalWidgetSettings(bool Enabled, IReadOnlyDictionary<string, object> Values);
}
