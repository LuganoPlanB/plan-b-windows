// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Infrastructure.Services
{
    public sealed class ConfigurableActionService : IConfigurableActionService, IConfigurableActionPresentation
    {
        private readonly CommandService commands;
        private readonly IConfigurableActionTargets targets;
        private readonly IReadOnlyDictionary<string, ConfigurableCommandBinding> bindings;
        private static readonly ActionDescriptor Catalog = ActionValidation.Freeze(new ActionDescriptor(
            "catalog.launch", ActionScope.Application, false, Array.Empty<ActionParameterSchema>()));
        private static readonly ActionDescriptor Window = ActionValidation.Freeze(new ActionDescriptor(
            "window.activate", ActionScope.Window, false, Array.Empty<ActionParameterSchema>()));
        public static IReadOnlyList<ActionDescriptor> TargetDescriptors { get; } = Array.AsReadOnly(new[] { Catalog, Window });

        public ConfigurableActionService(ICommandService commands, IConfigurableActionTargets targets,
            IEnumerable<ConfigurableCommandBinding> bindings)
        {
            this.commands = commands as CommandService;
            this.targets = targets ?? throw new ArgumentNullException(nameof(targets));
            // Ambiguous exposure registrations fail closed, including attempts
            // to replace the two target operations with registered commands.
            this.bindings = bindings.GroupBy(item => item.Descriptor.Id, StringComparer.Ordinal)
                .Where(group => group.Count() == 1 && group.Key != Catalog.Id && group.Key != Window.Id)
                .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        }

        public IReadOnlyCollection<ActionDescriptor> Descriptors
        {
            get
            {
                var result = new List<ActionDescriptor>();
                if (commands?.IsActive != true) return result.AsReadOnly();
                foreach (var binding in bindings.Values)
                    if (Accepted(binding, out _)) result.Add(binding.Descriptor);
                result.Add(Catalog);
                result.Add(Window);
                return result.AsReadOnly();
            }
        }

        private bool Accepted(ConfigurableCommandBinding binding, out CommandRegistry.Entry entry)
        {
            entry = null;
            return commands != null && commands.TryGetRegistered(binding.Descriptor.Id, out entry) &&
                entry.Command.GetType() == binding.Implementation;
        }

        public bool Validate(ActionRequest request) => Prepare(request, out _, out _);

        public IPlanBCommandInfo GetCommandInfo(string actionId) => actionId != null && bindings.TryGetValue(actionId, out var binding) &&
            Accepted(binding, out var entry) ? entry.Info : null;

        private bool Prepare(ActionRequest request, out CommandRegistry.Entry entry,
            out (string name, object value)[] parameters)
        {
            entry = null;
            parameters = null;
            try
            {
                if (commands?.IsActive != true || request == null || !ActionValidation.Identifier(request.Id)) return false;
                if (request.Id == Catalog.Id)
                    return ActionValidation.TryParameters(Catalog, request, out parameters) && targets.CanLaunch(request.Context.Target) && commands.IsActive;
                if (request.Id == Window.Id)
                    return ActionValidation.TryParameters(Window, request, out parameters) && targets.CanActivate(request.Context.Target) && commands.IsActive;
                return request.Id != null && bindings.TryGetValue(request.Id, out var binding) &&
                    ActionValidation.TryParameters(binding.Descriptor, request, out parameters) && Accepted(binding, out entry) &&
                    entry.Info.IsAvailable && commands.IsActive;
            }
            catch (Exception) { return false; }
        }

        public bool Invoke(ActionRequest request)
        {
            try
            {
                if (!Prepare(request, out var entry, out var parameters)) return false;
                // Targets revalidate their captured identity at the boundary.
                if (request.Id == Catalog.Id) return targets.Launch(request.Context.Target, () => commands.IsActive);
                if (request.Id == Window.Id) return targets.Activate(request.Context.Target, () => commands.IsActive);
                return commands.InvokeRegistered(entry, parameters);
            }
            catch (Exception) { return false; }
        }
    }
}
