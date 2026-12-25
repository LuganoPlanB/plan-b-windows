// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: 2026-2027 Denis Roio, Plan B foundation
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Threading;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;

namespace PlanBDesktop.MenuBar
{
    internal sealed class ForegroundApplicationCaption : IDisposable
    {
        private readonly TextBlock caption;
        private readonly WindowMetadataService metadata;
        private readonly DispatcherTimer timer;
        private ApplicationNameState name;
        private IntPtr current;
        private WindowLabelSession session;

        internal ForegroundApplicationCaption(TextBlock caption, WindowMetadataService metadata)
        {
            this.caption = caption;
            this.metadata = metadata;
            timer = new DispatcherTimer(DispatcherPriority.Background, caption.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            timer.Tick += ForegroundChanged;
            timer.Start();
            Refresh();
        }

        private void ForegroundChanged(object sender, EventArgs e) => Refresh();

        private void Refresh()
        {
            var window = GetForegroundWindow();
            if (window == current) return;
            GetWindowThreadProcessId(window, out uint process);
            // The bar may briefly take focus while opening one of its menus.
            if (process == Environment.ProcessId) return;

            current = window;
            ResetSession();
            caption.Text = "";
            if (process == 0 || window == GetShellWindow()) return;
            name = new ApplicationNameState();
            name.PropertyChanged += NameChanged;
            session = metadata.CreateSession(name, window, new DispatcherSynchronizationContext(caption.Dispatcher));
            _ = session.RefreshAsync(CultureInfo.CurrentUICulture);
        }

        private void NameChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ApplicationNameState.Name) || session == null) return;
            var result = name.Name;
            caption.Text = result.Source == AppNameSource.Generic ? "" : result.Label;
        }

        public void Dispose()
        {
            timer.Stop();
            timer.Tick -= ForegroundChanged;
            ResetSession();
        }

        private void ResetSession()
        {
            if (name != null) name.PropertyChanged -= NameChanged;
            name = null;
            session?.Dispose();
            session = null;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    }
}
