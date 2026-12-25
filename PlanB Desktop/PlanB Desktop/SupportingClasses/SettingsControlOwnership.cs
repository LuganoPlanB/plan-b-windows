// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace PlanBDesktop.SupportingClasses
{
    // WPF adapter only: retain local values and bindings, not inherited effective
    // IsEnabled (which can be false solely because a parent is disabled).
    internal sealed class SettingsControlOwnership
    {
        private sealed record State(object Enabled, BindingBase EnabledBinding,
            object Tooltip, BindingBase TooltipBinding, object ShowOnDisabled);
        private readonly Dictionary<Control, State> controls = new();

        internal void Update(Control control, bool owned, string key)
        {
            if (owned)
            {
                if (!controls.ContainsKey(control))
                    controls.Add(control, new(control.ReadLocalValue(UIElement.IsEnabledProperty),
                        BindingOperations.GetBindingBase(control, UIElement.IsEnabledProperty),
                        control.ReadLocalValue(FrameworkElement.ToolTipProperty),
                        BindingOperations.GetBindingBase(control, FrameworkElement.ToolTipProperty),
                        control.ReadLocalValue(ToolTipService.ShowOnDisabledProperty)));
                // Temporarily detach a live binding: a new source value must not
                // replace the ownership guard. The original binding is retained.
                control.SetValue(UIElement.IsEnabledProperty, false);
                control.SetValue(FrameworkElement.ToolTipProperty, "desktop.toml: " + key);
                ToolTipService.SetShowOnDisabled(control, true);
            }
            else if (controls.Remove(control, out var state))
            {
                Restore(UIElement.IsEnabledProperty, state.Enabled, state.EnabledBinding);
                // ClearValue can restore a default base value while retaining a
                // cached effective value. Re-evaluate the current parent's guard.
                control.CoerceValue(UIElement.IsEnabledProperty);
                Restore(FrameworkElement.ToolTipProperty, state.Tooltip, state.TooltipBinding);
                Restore(ToolTipService.ShowOnDisabledProperty, state.ShowOnDisabled, null);
            }

            void Restore(DependencyProperty property, object value, BindingBase binding)
            {
                if (binding != null) BindingOperations.SetBinding(control, property, binding);
                else if (value == DependencyProperty.UnsetValue) control.ClearValue(property);
                else control.SetValue(property, value);
            }
        }
    }
}
