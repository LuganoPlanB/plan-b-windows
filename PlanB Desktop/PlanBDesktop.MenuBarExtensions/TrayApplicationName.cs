// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Collections.Specialized;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.Infrastructure.Services;
using ManagedShell.WindowsTray;

namespace PlanBDesktop.MenuBarExtensions
{
    public static class TrayApplicationName
    {
        public static readonly DependencyProperty MetadataProperty = DependencyProperty.RegisterAttached("Metadata", typeof(WindowMetadataService), typeof(TrayApplicationName), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, Reconfigure));
        public static readonly DependencyProperty ResolverProperty = DependencyProperty.RegisterAttached("Resolver", typeof(AppNameResolver), typeof(TrayApplicationName), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, Reconfigure));
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(TrayApplicationName), new PropertyMetadata(false, Enable));
        private static readonly DependencyPropertyKey NameKey = DependencyProperty.RegisterAttachedReadOnly("Name", typeof(string), typeof(TrayApplicationName), new PropertyMetadata("Application"));
        public static readonly DependencyProperty NameProperty = NameKey.DependencyProperty;
        private static readonly DependencyProperty LifetimeProperty = DependencyProperty.RegisterAttached("Lifetime", typeof(Lifetime), typeof(TrayApplicationName));
        public static void SetMetadata(DependencyObject target, WindowMetadataService value) => target.SetValue(MetadataProperty, value);
        public static WindowMetadataService GetMetadata(DependencyObject target) => (WindowMetadataService)target.GetValue(MetadataProperty);
        public static void SetResolver(DependencyObject target, AppNameResolver value) => target.SetValue(ResolverProperty, value);
        public static AppNameResolver GetResolver(DependencyObject target) => (AppNameResolver)target.GetValue(ResolverProperty);
        public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);
        public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
        public static string GetName(DependencyObject target) => (string)target.GetValue(NameProperty);
        public static Task WhenIdle(DependencyObject target) => (target.GetValue(LifetimeProperty) as Lifetime)?.Name?.Pending ?? Task.CompletedTask;
        private static AppNameResolver Resolver(DependencyObject target) => GetResolver(target) ?? new AppNameResolver(genericLabel: DisplayString.sSettings_Taskbar_GroupByApplication);
        private static void Enable(DependencyObject target, DependencyPropertyChangedEventArgs e)
        {
            if (target is not FrameworkElement element) return;
            (element.GetValue(LifetimeProperty) as Lifetime)?.Dispose();
            element.ClearValue(LifetimeProperty);
            element.SetValue(NameKey, Resolver(element).Resolve(new AppNameInput()).Label);
            if ((bool)e.NewValue) element.SetValue(LifetimeProperty, new Lifetime(element));
        }
        private static void Reconfigure(DependencyObject target, DependencyPropertyChangedEventArgs e) => (target.GetValue(LifetimeProperty) as Lifetime)?.Bind();
        private sealed class Lifetime : IDisposable
        {
            private readonly FrameworkElement element;
            private readonly DispatcherTimer timer;
            private NotifyIcon icon;
            private int ticks;
            private int callbackQueued;
            private bool disposed;
            internal TrayOwnerName Name;
            internal Lifetime(FrameworkElement element)
            {
                this.element = element;
                timer = new DispatcherTimer(DispatcherPriority.Background, element.Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
                timer.Tick += Tick;
                element.Loaded += Loaded; element.Unloaded += Unloaded; element.DataContextChanged += DataChanged;
                element.IsVisibleChanged += VisibilityChanged;
                Bind();
            }
            private void Loaded(object sender, RoutedEventArgs e) { Bind(); TrayIconList.RefreshForRow(element); }
            private void Unloaded(object sender, RoutedEventArgs e) { Clear(); TrayIconList.RefreshForRow(element); }
            private void DataChanged(object sender, DependencyPropertyChangedEventArgs e) { Bind(); TrayIconList.RefreshForRow(element); }
            private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => TrayIconList.RefreshForRow(element);
            internal void Bind()
            {
                Clear();
                if (disposed || !element.IsLoaded) return;
                icon = element.DataContext as NotifyIcon;
                Name = new TrayOwnerName(GetMetadata(element), () => icon?.HWnd ?? IntPtr.Zero,
                    new DispatcherSynchronizationContext(element.Dispatcher), Resolver(element));
                Name.PropertyChanged += Changed;
                if (icon != null) icon.PropertyChanged += IconChanged;
                Publish(); timer.Start();
            }
            private void IconChanged(object sender, PropertyChangedEventArgs e)
            {
                // ManagedShell changes Title before its non-notifying HWnd setter.
                // Inspect the owner after that callback unwinds; never read Title/Path.
                if (!element.Dispatcher.HasShutdownStarted && System.Threading.Interlocked.Exchange(ref callbackQueued, 1) == 0)
                    element.Dispatcher.BeginInvoke(new Action(() => {
                        System.Threading.Interlocked.Exchange(ref callbackQueued, 0);
                        if (!disposed) { Name?.CheckOwner(); Publish(); }
                    }), DispatcherPriority.DataBind);
            }
            private void Tick(object sender, EventArgs e)
            {
                Name?.CheckOwner();
                // Periodic revalidation also covers same-numeric-HWND reuse without
                // any ManagedShell notification; native reads remain bounded in L2.
                if (++ticks % 20 == 0) Name?.RefreshIdentity();
                Publish();
            }
            private void Changed(object sender, PropertyChangedEventArgs e) => Publish();
            private void Publish() => element.SetValue(NameKey, Name?.DisplayName ?? Resolver(element).Resolve(new AppNameInput()).Label);
            private void Clear()
            {
                timer.Stop(); ticks = 0;
                if (icon != null) icon.PropertyChanged -= IconChanged;
                icon = null;
                if (Name != null) { Name.PropertyChanged -= Changed; Name.Dispose(); Name = null; }
                element.SetValue(NameKey, Resolver(element).Resolve(new AppNameInput()).Label);
            }
            public void Dispose()
            {
                disposed = true; Clear(); timer.Tick -= Tick;
                element.Loaded -= Loaded; element.Unloaded -= Unloaded; element.DataContextChanged -= DataChanged;
                element.IsVisibleChanged -= VisibilityChanged;
            }
        }
    }

    // Border retains Settings' existing drag/drop and command identity contract.
    public sealed class TrayApplicationIcon : Border
    {
        public TrayApplicationIcon() => TrayApplicationName.SetEnabled(this, true);
        protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
    }
    public sealed class TrayIconList : ItemsControl
    {
        private bool automationRefreshQueued;
        public TrayIconList()
        {
            // This control exposes actual row peers rather than ItemsControl's
            // data-item peers, so it also owns their normal lifecycle invalidation.
            ItemContainerGenerator.StatusChanged += (_, __) => RefreshAutomationChildren();
            Loaded += (_, __) => RefreshAutomationChildren();
            IsVisibleChanged += (_, __) => RefreshAutomationChildren();
        }
        protected override void OnItemsChanged(NotifyCollectionChangedEventArgs e)
        {
            base.OnItemsChanged(e);
            RefreshAutomationChildren();
        }
        private void RefreshAutomationChildren()
        {
            if (automationRefreshQueued || Dispatcher.HasShutdownStarted) return;
            automationRefreshQueued = true;
            Dispatcher.BeginInvoke(new Action(() => {
                automationRefreshQueued = false;
                if (UIElementAutomationPeer.FromElement(this) is AutomationPeer peer)
                {
                    // For a List peer, InvalidatePeer's UpdateSubtree can keep a
                    // valid empty cache. Rebuild actual children explicitly first.
                    peer.ResetChildrenCache();
                    peer.InvalidatePeer();
                }
            }), DispatcherPriority.Loaded);
        }
        internal static void RefreshForRow(DependencyObject row)
        {
            for (var node = VisualTreeHelper.GetParent(row); node != null; node = VisualTreeHelper.GetParent(node))
                if (node is TrayIconList list) { list.RefreshAutomationChildren(); return; }
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new TrayIconListPeer(this);
        private sealed class TrayIconListPeer : FrameworkElementAutomationPeer
        {
            internal TrayIconListPeer(TrayIconList owner) : base(owner) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
            protected override List<AutomationPeer> GetChildrenCore()
            {
                var result = new List<AutomationPeer>();
                var list = (TrayIconList)Owner;
                for (int i = 0; i < list.Items.Count; i++)
                    if (list.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject node) Add(node);
                return result;
                void Add(DependencyObject node)
                {
                    if (node is SystemTrayIcon || node is TrayApplicationIcon)
                    {
                        if (node is UIElement element && element.IsVisible && UIElementAutomationPeer.CreatePeerForElement(element) is AutomationPeer peer) result.Add(peer);
                        return;
                    }
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Add(VisualTreeHelper.GetChild(node, i));
                }
            }
        }
    }
}
