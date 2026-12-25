// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Structs;
using System;
using System.Collections.Generic;

namespace PlanBDesktop.Application.Interfaces
{
    // Opaque inventory-to-action relationship. Identity is never presentation
    // text and retains the original current window object, without its title.
    public sealed record WindowActionReference(string Reference, object Identity)
    { public override string ToString() => nameof(WindowActionReference); }
    public interface IWindowActionInventory
    {
        IReadOnlyList<WindowActionReference> CaptureWindowReferences();
    }
    public interface IApplicationActionInventory
    {
        string ReferenceFor(object identity);
    }
    public interface IConfigurableActionService
    {
        IReadOnlyCollection<ActionDescriptor> Descriptors { get; }
        bool Validate(ActionRequest request);
        bool Invoke(ActionRequest request);
    }

    public interface IConfigurableActionPresentation
    {
        IPlanBCommandInfo GetCommandInfo(string actionId);
    }

    // A consumer-owned boundary. Validation methods never launch or activate.
    // Implementations re-resolve and revalidate the exact target at dispatch.
    public interface IConfigurableActionTargets
    {
        IReadOnlyCollection<string> CatalogReferences { get; }
        IReadOnlyCollection<string> WindowReferences { get; }
        bool CanLaunch(string reference);
        bool Launch(string reference, Func<bool> admission);
        bool CanActivate(string reference);
        bool Activate(string reference, Func<bool> admission);
    }

    // Explicit trusted composition, separate from plugin command metadata.
    // An ID match alone never grants configurable command exposure.
    public sealed class ConfigurableCommandBinding
    {
        public Type Implementation { get; }
        public ActionDescriptor Descriptor { get; }
        public ConfigurableCommandBinding(Type implementation, ActionDescriptor descriptor)
        {
            if (implementation == null || !typeof(IPlanBCommand).IsAssignableFrom(implementation) || implementation.IsAbstract)
                throw new ArgumentException("A concrete command implementation is required.");
            Implementation = implementation;
            Descriptor = ActionValidation.Freeze(descriptor);
            if (Descriptor.Scope != ActionScope.Shell) throw new ArgumentException("Registered commands require shell context.");
        }
    }
}
