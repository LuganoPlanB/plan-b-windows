// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    // Capture the intended action before WPF queues an automation invocation.
    // Ordinary pointer and keyboard input still use the owning control handlers.
    public sealed class TaskActionButton : Button
    {
        internal Func<Action> CaptureInputInvocation;
        private long invocationGeneration;
        public TaskActionButton()
        {
            IsEnabledChanged += (_, _) => ++invocationGeneration;
            DataContextChanged += (_, _) => ++invocationGeneration;
            Unloaded += (_, _) => ++invocationGeneration;
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer : ButtonAutomationPeer, IInvokeProvider
        {
            private readonly TaskActionButton button;
            internal Peer(TaskActionButton button) : base(button) => this.button = button;
            public override object GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);
            void IInvokeProvider.Invoke()
            {
                if (!button.IsEnabled) throw new ElementNotEnabledException();
                if (!button.IsLoaded || button.CaptureInputInvocation == null) throw new ElementNotAvailableException();
                var invoke = button.CaptureInputInvocation();
                if (invoke == null) throw new ElementNotAvailableException();
                long generation = button.invocationGeneration;
                var source = PresentationSource.FromVisual(button);
                button.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (button.IsLoaded && button.IsEnabled && generation == button.invocationGeneration &&
                        source != null && ReferenceEquals(source, PresentationSource.FromVisual(button))) invoke();
                }));
            }
        }
    }
}
