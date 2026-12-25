// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PlanBDesktop.SupportingClasses;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class SettingsControlOwnershipTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OverrideRemovalRestoresLocalEnablementUnderDisabledParent(bool localDisabled)
        {
            OnSta(() =>
            {
                var parent = new StackPanel { IsEnabled = false };
                var control = new CheckBox();
                if (localDisabled) control.IsEnabled = false;
                parent.Children.Add(control);
                Assert.False(parent.IsEnabled);
                Assert.Same(parent, control.Parent);
                Assert.False(control.IsEnabled); // establish inherited baseline before ownership
                var ownership = new SettingsControlOwnership();
                ownership.Update(control, true, "taskbar.labels");
                ownership.Update(control, true, "taskbar.labels");
                Assert.False(control.IsEnabled);
                Assert.Equal("desktop.toml: taskbar.labels", control.ToolTip);
                parent.IsEnabled = true;
                Assert.False(control.IsEnabled); // ownership survives parent changes
                parent.IsEnabled = false;
                ownership.Update(control, false, "taskbar.labels");
                Assert.False(control.IsEnabled);
                Assert.Null(control.ToolTip);
                parent.IsEnabled = true;
                Assert.Equal(!localDisabled, control.IsEnabled);
                Assert.Equal(localDisabled ? (object)false : DependencyProperty.UnsetValue,
                    control.ReadLocalValue(UIElement.IsEnabledProperty));
                ownership.Update(control, false, "taskbar.labels");
            });
        }

        [Fact]
        public void OverrideRemovalRestoresBindingsAndDisabledTooltipPolicy()
        {
            OnSta(() =>
            {
                var source = new CheckBox { IsChecked = true, ToolTip = "Original tooltip" };
                var control = new CheckBox();
                BindingOperations.SetBinding(control, UIElement.IsEnabledProperty, new Binding("IsChecked") { Source = source });
                BindingOperations.SetBinding(control, FrameworkElement.ToolTipProperty, new Binding("ToolTip") { Source = source });
                ToolTipService.SetShowOnDisabled(control, false);
                var ownership = new SettingsControlOwnership();
                ownership.Update(control, true, "taskbar.labels");
                Assert.False(control.IsEnabled);
                Assert.True(ToolTipService.GetShowOnDisabled(control));
                source.IsChecked = false;
                source.IsChecked = true;
                source.ToolTip = "Updated tooltip";
                Assert.False(control.IsEnabled); // a live source cannot overwrite ownership
                Assert.Equal("desktop.toml: taskbar.labels", control.ToolTip);
                ownership.Update(control, false, "taskbar.labels");
                Assert.True(control.IsEnabled);
                Assert.Equal("Updated tooltip", control.ToolTip);
                Assert.False(ToolTipService.GetShowOnDisabled(control));
                source.IsChecked = false;
                Assert.False(control.IsEnabled);
                Assert.NotNull(BindingOperations.GetBindingBase(control, UIElement.IsEnabledProperty));
            });
        }

        private static void OnSta(Action action)
        {
            Exception failure = null;
            var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
