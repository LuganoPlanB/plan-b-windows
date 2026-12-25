// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Windows;
using System.Collections.Specialized;
using System.ComponentModel;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using System.Collections.ObjectModel;
using System.Windows.Threading;
using System.Collections.Generic;

namespace PlanBDesktop.MenuBarExtensions
{
    public partial class SystemTray
    {
        private bool _isLoaded;
        private readonly NotificationArea _notificationArea;
        private readonly Settings _settings;
        internal Settings Settings => _settings;
        private readonly Dictionary<DispatcherTimer, (NotifyIcon Icon, EventHandler Handler)> _promotions = new();

        internal IMenuBar Host;

        public ObservableCollection<NotifyIcon> PromotedIcons { get; private set; }

        public SystemTray(IMenuBar host, NotificationArea notificationArea, Settings settings)
        {
            PromotedIcons = new ObservableCollection<NotifyIcon>();

            InitializeComponent();
            
            _notificationArea = notificationArea;
            _settings = settings;
            DataContext = _notificationArea;
            Host = host;

            ((INotifyCollectionChanged)PinnedItems.Items).CollectionChanged += PinnedItems_CollectionChanged;
            ((INotifyCollectionChanged)UnpinnedItems.Items).CollectionChanged += UnpinnedItems_CollectionChanged;

            if (_settings.SysTrayAlwaysExpanded)
            {
                PromotedItems.Visibility = Visibility.Collapsed;
                UnpinnedItems.Visibility = Visibility.Visible;
            }
        }

        public void SetTrayHostSizeData()
        {
            if (Host?.GetIsPrimaryDisplay() == true)
            {
                // set current menu bar to return placement for ABM_GETTASKBARPOS message
                _notificationArea.SetTrayHostSizeData(GetTrayHostSizeData());
            }
        }

        private void PinnedItems_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (PinnedItems.Items.Count > 0)
            {
                PinnedItems.Margin = new Thickness(16, 0, 0, 0);
            }
            else
            {
                PinnedItems.Margin = new Thickness(0, 0, 0, 0);
            }
        }

        private void UnpinnedItems_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            SetToggleVisibility();
        }

        private void NotificationArea_NotificationBalloonShown(object sender, NotificationBalloonEventArgs e)
        {
            // This is used to promote unpinned icons to show when the tray is collapsed.

            if (_notificationArea == null)
            {
                return;
            }

            NotifyIcon notifyIcon = e.Balloon.NotifyIcon;
            int duration = SystemTrayIcon.GetAdjustedBalloonTimeout(e.Balloon);

            if (Host?.GetIsPrimaryDisplay() == true)
            {
                Host.PeekDuringAutoHide(duration);
            }

            Promote(notifyIcon, duration);
        }

        private void Promote(NotifyIcon notifyIcon, int duration)
        {
            if (_notificationArea.PinnedIcons.Contains(notifyIcon))
            {
                // Do not promote pinned icons (they're already there!)
                return;
            }

            if (PromotedIcons.Contains(notifyIcon))
            {
                // Do not duplicate promoted icons
                return;
            }

            PromotedIcons.Add(notifyIcon);

            DispatcherTimer unpromoteTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(duration + 400) // Keep it around a few ms for the animation to complete
            };
            EventHandler handler = (object timerSender, EventArgs timerE) =>
            {
                unpromoteTimer.Stop();
                if (_promotions.Remove(unpromoteTimer, out var promotion)) unpromoteTimer.Tick -= promotion.Handler;
                if (PromotedIcons.Contains(notifyIcon))
                {
                    PromotedIcons.Remove(notifyIcon);
                }
            };
            _promotions.Add(unpromoteTimer, (notifyIcon, handler));
            unpromoteTimer.Tick += handler;
            unpromoteTimer.Start();
        }

        private void btnToggle_Click(object sender, RoutedEventArgs e)
        {
            if (UnpinnedItems.Visibility == Visibility.Visible)
            {
                PromotedItems.Visibility = Visibility.Visible;
                UnpinnedItems.Visibility = Visibility.Collapsed;
            }
            else
            {
                PromotedItems.Visibility = Visibility.Collapsed;
                UnpinnedItems.Visibility = Visibility.Visible;
            }
        }

        private void SetToggleVisibility()
        {
            if (_settings.SysTrayAlwaysExpanded)
            {
                return;
            }

            if (UnpinnedItems.Items.Count > 0)
            {
                btnToggle.Visibility = Visibility.Visible;
            }
            else
            {
                btnToggle.Visibility = Visibility.Collapsed;
            }
        }

        private TrayHostSizeData GetTrayHostSizeData()
        {
            MenuBarDimensions dimensions = Host.GetDimensions();

            return new TrayHostSizeData
            {
                edge = (NativeMethods.ABEdge)dimensions.ScreenEdge,
                rc = new NativeMethods.Rect
                {
                    Top = (int)(dimensions.Top * dimensions.DpiScale),
                    Left = (int)(dimensions.Left * dimensions.DpiScale),
                    Bottom = (int)((dimensions.Top + dimensions.Height) * dimensions.DpiScale),
                    Right = (int)((dimensions.Left + dimensions.Width) * dimensions.DpiScale)
                }
            };
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.PropertyName))
            {
                return;
            }

            if (e.PropertyName != "SysTrayAlwaysExpanded")
            {
                return;
            }

            if (_settings.SysTrayAlwaysExpanded)
            {
                btnToggle.Visibility = Visibility.Collapsed;
                PromotedItems.Visibility = Visibility.Collapsed;
                UnpinnedItems.Visibility = Visibility.Visible;
            }
            else
            {
                btnToggle.IsChecked = false;
                PromotedItems.Visibility = Visibility.Visible;
                UnpinnedItems.Visibility = Visibility.Collapsed;
                SetToggleVisibility();
            }
        }

        private void PlanBSystemTray_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isLoaded)
            {
                return;
            }

            _settings.PropertyChanged += Settings_PropertyChanged;
            _notificationArea.NotificationBalloonShown += NotificationArea_NotificationBalloonShown;

            _isLoaded = true;
        }

        private void PlanBSystemTray_Unloaded(object sender, RoutedEventArgs e)
        {
            Stop();
        }
        internal void Stop()
        {
            foreach (var promotion in _promotions) { promotion.Key.Stop(); promotion.Key.Tick -= promotion.Value.Handler; }
            _promotions.Clear();
            try { PromotedIcons.Clear(); }
            finally
            {
                if (_isLoaded)
                {
                    _settings.PropertyChanged -= Settings_PropertyChanged;
                    _notificationArea.NotificationBalloonShown -= NotificationArea_NotificationBalloonShown;
                    _isLoaded = false;
                }
            }
        }
    }
}
