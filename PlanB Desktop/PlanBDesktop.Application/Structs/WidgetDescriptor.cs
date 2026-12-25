// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace PlanBDesktop.Application.Structs
{
    public enum WidgetLocation { MenuBar, Taskbar }
    public enum WidgetMultiplicity { PerPlacement, PerMonitor, SingleProcess }
    public sealed record WidgetSetting(Type Type, object DefaultValue);

    /// <summary>A definition contains no live control or acquired service.</summary>
    public sealed class WidgetDescriptor
    {
        public string Id { get; }
        public IReadOnlyList<WidgetLocation> Locations { get; }
        public WidgetMultiplicity Multiplicity { get; }
        public IReadOnlyDictionary<string, WidgetSetting> Settings { get; }
        public IReadOnlyList<Type> RequiredServices { get; }
        public double MinimumWidth { get; }
        public double MinimumHeight { get; }

        public WidgetDescriptor(string id, IEnumerable<WidgetLocation> locations,
            WidgetMultiplicity multiplicity = WidgetMultiplicity.PerPlacement,
            IReadOnlyDictionary<string, WidgetSetting> settings = null, IEnumerable<Type> requiredServices = null,
            double minimumWidth = 0, double minimumHeight = 0)
        {
            if (!ValidId(id)) throw new ArgumentException("Invalid widget ID.", nameof(id));
            var supported = locations?.Distinct().ToArray();
            if (supported == null || supported.Length == 0 || supported.Any(value => !Enum.IsDefined(value)) || !Enum.IsDefined(multiplicity))
                throw new ArgumentException("Invalid widget locations or multiplicity.");
            if (!double.IsFinite(minimumWidth) || !double.IsFinite(minimumHeight) || minimumWidth < 0 || minimumHeight < 0)
                throw new ArgumentException("Invalid minimum size.");
            var schema = new Dictionary<string, WidgetSetting>(StringComparer.Ordinal);
            foreach (var pair in settings ?? new Dictionary<string, WidgetSetting>())
            {
                if (!ValidId(pair.Key) || pair.Value == null ||
                    (pair.Value.Type != typeof(bool) && pair.Value.Type != typeof(int) && pair.Value.Type != typeof(string)) ||
                    pair.Value.DefaultValue == null || pair.Value.DefaultValue.GetType() != pair.Value.Type)
                    throw new ArgumentException("Invalid widget setting schema.");
                schema.Add(pair.Key, pair.Value);
            }
            var services = requiredServices?.Distinct().ToArray() ?? Array.Empty<Type>();
            if (services.Any(type => type == null)) throw new ArgumentException("Invalid required service.");
            Id = id; Locations = Array.AsReadOnly(supported); Multiplicity = multiplicity;
            Settings = new ReadOnlyDictionary<string, WidgetSetting>(schema);
            RequiredServices = Array.AsReadOnly(services); MinimumWidth = minimumWidth; MinimumHeight = minimumHeight;
        }

        public IReadOnlyDictionary<string, object> ValidateSettings(IReadOnlyDictionary<string, object> values)
        {
            var result = Settings.ToDictionary(pair => pair.Key, pair => pair.Value.DefaultValue, StringComparer.Ordinal);
            foreach (var pair in values ?? new Dictionary<string, object>())
            {
                if (!Settings.TryGetValue(pair.Key, out var setting) || pair.Value == null || pair.Value.GetType() != setting.Type)
                    throw new ArgumentException("Unknown or invalid widget setting.");
                result[pair.Key] = pair.Value;
            }
            return new ReadOnlyDictionary<string, object>(result);
        }

        internal static bool ValidId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 80 &&
            id[0] >= 'a' && id[0] <= 'z' && id.All(c => c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-');
    }
}
