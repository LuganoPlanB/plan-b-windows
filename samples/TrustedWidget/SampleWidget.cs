// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace PlanB.SampleWidget
{
    [Export(typeof(IExternalWidget))]
    [ExportMetadata("ApiVersion", 1)]
    public sealed class SampleWidget : IExternalWidget
    {
        public static int ActiveInstances { get; private set; }
        public static int ActiveTimers { get; private set; }
        public static int Ticks { get; private set; }
        public WidgetDescriptor Descriptor => new("external-sample", new[] { WidgetLocation.MenuBar },
            WidgetMultiplicity.PerMonitor, new Dictionary<string, WidgetSetting>
            {
                ["label"] = new(typeof(string), "Sample clock"),
                ["offset-minutes"] = new(typeof(int), 60),
                ["format"] = new(typeof(string), "HH:mm:ss")
            }, minimumWidth: 180, minimumHeight: 28);
        public WidgetInstance Create(WidgetContext context) => new Instance();
        private sealed class Instance : WidgetInstance
        {
            private readonly TextBlock view = CreateView();
            private DispatcherTimer timer;
            private string label, format;
            private int offset;
            public override object View => view;
            private static TextBlock CreateView()
            {
                var result = new TextBlock { Focusable = true, Padding = new Thickness(6), FontSize = 16,
                    Foreground = SystemColors.ControlTextBrush, Background = SystemColors.ControlBrush };
                result.GotKeyboardFocus += (_, _) => result.TextDecorations = TextDecorations.Underline;
                result.LostKeyboardFocus += (_, _) => result.TextDecorations = null;
                return result;
            }
            protected override void OnAttach(WidgetContext context)
            {
                OnUpdate(context);
                timer = new DispatcherTimer(DispatcherPriority.Background, view.Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
                timer.Tick += Tick; timer.Start(); ActiveTimers++; ActiveInstances++;
            }
            protected override void OnUpdate(WidgetContext context)
            {
                string nextLabel = (string)context.Settings["label"], nextFormat = (string)context.Settings["format"];
                int nextOffset = (int)context.Settings["offset-minutes"];
                if (nextOffset < -840 || nextOffset > 840 || string.IsNullOrWhiteSpace(nextLabel) || nextLabel.Length > 40 ||
                    nextFormat is not ("HH:mm" or "HH:mm:ss")) throw new ArgumentException("Unsupported sample clock settings.");
                label = nextLabel; format = nextFormat; offset = nextOffset; Render();
            }
            private void Tick(object sender, EventArgs args) { Ticks++; Render(); }
            private void Render()
            {
                view.Text = label + " " + DateTimeOffset.UtcNow.AddMinutes(offset).ToString(format, CultureInfo.InvariantCulture);
                AutomationProperties.SetName(view, view.Text);
            }
            protected override void OnDetach()
            {
                if (timer != null) { timer.Stop(); timer.Tick -= Tick; timer = null; ActiveTimers--; ActiveInstances--; }
                view.Text = ""; AutomationProperties.SetName(view, "");
            }
            protected override void OnDispose() => OnDetach();
        }
    }
}
