// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using Tomlyn.Syntax;

namespace PlanBDesktop.Infrastructure.Services
{
    public static class TrustedWidgetSettings
    {
        // Explicitly scoped data file, using the existing bounded grammar and local-file reader.
        public static bool ReadAndApply(ExternalWidgetRegistry registry, string root) => Apply(registry, new DesktopConfigurationFiles(root).Read("desktop.toml"));
        internal static bool Apply(ExternalWidgetRegistry registry, TomlReadResult file)
        {
            try
            {
                if (!file.Success) throw new ArgumentException();
                var values = new Dictionary<string, ExternalWidgetSettings>(StringComparer.Ordinal);
                if (!file.Missing)
                {
                    if (file.Document.KeyValues.Any(k => !DesktopTomlReader.KeyParts(k.Key).SequenceEqual(new[] { "schema" }))) throw new ArgumentException();
                    foreach (var table in file.Document.Tables)
                    {
                        var name = DesktopTomlReader.KeyParts(table.Name);
                        if (table is TableArraySyntax || name.Length != 2 || name[0] != "widget") throw new ArgumentException();
                        bool enabled = true; var settings = new Dictionary<string, object>(StringComparer.Ordinal);
                        foreach (var field in table.Items)
                        {
                            var key = DesktopTomlReader.KeyParts(field.Key);
                            if (key.Length != 1) throw new ArgumentException();
                            if (key[0] == "enabled")
                            { if (field.Value is not BooleanValueSyntax flag) throw new ArgumentException(); enabled = flag.Value; continue; }
                            object value = field.Value switch
                            {
                                StringValueSyntax text => text.Value,
                                BooleanValueSyntax flag => flag.Value,
                                IntegerValueSyntax number when number.Value >= int.MinValue && number.Value <= int.MaxValue => (int)number.Value,
                                _ => throw new ArgumentException()
                            };
                            settings.Add(key[0], value);
                        }
                        values.Add(name[1], new(enabled, settings));
                    }
                }
                registry.Configure(values);
                return true;
            }
            catch
            {
                registry.Report("Trusted widget settings rejected; check config/desktop.toml schema, widget ID and declared setting types. Previous settings retained.");
                return false;
            }
        }
    }
}
