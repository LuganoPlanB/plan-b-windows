// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using ManagedShell.Interop;
using ManagedShell.Common.Helpers;
using PlanBDesktop.Taskbar.SupportingClasses;

namespace PlanBDesktop.Taskbar
{
    /// <summary>
    /// Interaction logic for DwmThumbnail.xaml
    /// </summary>
    public partial class DwmThumbnail : UserControl
    {
        public byte ThumbnailOpacity = 255;
        public double DpiScale = 1.0;

        public DwmThumbnail()
        {
            InitializeComponent();
            native = new NativePreview(this);
            session = new TaskPreviewSession(native);

        }

        private void UserControl_Initialized(object sender, EventArgs e)
        {

        }

        public IntPtr Handle
        {
            get
            {
                HwndSource source = (HwndSource)PresentationSource.FromVisual(this);

                if (source == null)
                {
                    return IntPtr.Zero;
                }

                IntPtr handle = source.Handle;
                return handle;
            }
        }

        private IntPtr _sourceWindowHandle;
        private bool permitted, cleanupReported;
        private long identity;
        private ITaskPreviewNative native;
        private TaskPreviewSession session;
        internal bool IsRegistered => session.IsRegistered;
        internal event Action CleanupFailed;
        internal void DecorateNative(Func<ITaskPreviewNative, ITaskPreviewNative> decorate)
        {
            if (session.IsRegistered || session.CleanupUncertain) throw new InvalidOperationException();
            session.Dispose();
            native = decorate(native) ?? throw new InvalidOperationException();
            session = new TaskPreviewSession(native);
        }
        internal void ConfigurePreview(bool permit, IntPtr source, long revision)
        {
            permitted = permit; _sourceWindowHandle = permit ? source : IntPtr.Zero; identity = revision;
            Refresh();
        }
        internal void Peek(bool enabled, IntPtr taskbar)
        { session.SetPeek(enabled, taskbar); ReportCleanupFailure(); }
        public IntPtr SourceWindowHandle
        {
            get => _sourceWindowHandle;
            set
            {
                // Retargeting does not grant permission, including a reused HWND.
                permitted = false; identity = 0; _sourceWindowHandle = value; Refresh();
            }
        }

        public NativeMethods.Rect Rect
        {
            get
            {
                try
                {
                    if (this == null)
                        return new NativeMethods.Rect(0, 0, 0, 0);

                    Window ancestor = Window.GetWindow(this);
                    if (ancestor != null)
                    {
                        var generalTransform = TransformToAncestor(ancestor);
                        var leftTopPoint = generalTransform.Transform(new Point(0, 0));
                        return new NativeMethods.Rect(
                              (int)(leftTopPoint.X * DpiScale),
                              (int)(leftTopPoint.Y * DpiScale),
                              (int)(leftTopPoint.X * DpiScale) + (int)(ActualWidth * DpiScale),
                              (int)(leftTopPoint.Y * DpiScale) + (int)(ActualHeight * DpiScale)
                             );
                    }
                    else
                    {
                        return new NativeMethods.Rect(0, 0, 0, 0);
                    }
                }
                catch
                {
                    return new NativeMethods.Rect(0, 0, 0, 0);
                }
            }
        }

        public void Refresh()
        {
            if (session == null) return;
            session.Configure(permitted && IsLoaded && ActualWidth > 0 && ActualHeight > 0, Handle, _sourceWindowHandle, identity);
            session.Refresh();
            if (session.HasFailed) Visibility = Visibility.Collapsed;
            ReportCleanupFailure();
        }
        private void ReportCleanupFailure()
        {
            if (session.CleanupUncertain && !cleanupReported)
            { cleanupReported = true; permitted = false; Visibility = Visibility.Collapsed; CleanupFailed?.Invoke(); }
        }

        private void RefreshNative(IntPtr thumbnail)
        {
            if (this != null)
            {
                if (NativeMethods.DwmQueryThumbnailSourceSize(thumbnail, out NativeMethods.PSIZE size) != 0 || size.x <= 0 || size.y <= 0) throw new InvalidOperationException();
                double aspectRatio = (double)size.x / size.y;

                var props = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
                {
                    fVisible = true,
                    dwFlags = NativeMethods.DWM_TNP_VISIBLE | NativeMethods.DWM_TNP_RECTDESTINATION | NativeMethods.DWM_TNP_OPACITY,
                    opacity = ThumbnailOpacity,
                    rcDestination = Rect
                };

                if (this != null)
                {
                    if (size.x <= Rect.Width && size.y <= Rect.Height)
                    {
                        // do not scale
                        props.rcDestination.Top += (Rect.Height - size.y) / 2;
                        props.rcDestination.Left += (Rect.Width - size.x) / 2;
                        props.rcDestination.Right = props.rcDestination.Left + size.x;
                        props.rcDestination.Bottom = props.rcDestination.Top + size.y;
                    }
                    else
                    {
                        // scale, preserving aspect ratio and center
                        double controlAspectRatio = (double) Rect.Width / Rect.Height;

                        if (aspectRatio > controlAspectRatio)
                        {
                            // wide
                            int height = (int) (Rect.Width / aspectRatio);

                            props.rcDestination.Top += (Rect.Height - height) / 2;
                            props.rcDestination.Bottom = props.rcDestination.Top + height;
                        }
                        else if (aspectRatio < controlAspectRatio)
                        {
                            // tall
                            int width = (int) (Rect.Height * aspectRatio);

                            props.rcDestination.Left += (Rect.Width - width) / 2;
                            props.rcDestination.Right = props.rcDestination.Left + width;
                        }
                    }
                }

                if (this != null)
                    if (NativeMethods.DwmUpdateThumbnailProperties(thumbnail, ref props) != 0) throw new InvalidOperationException();
            }
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            ConfigurePreview(false, IntPtr.Zero, 0);
        }

        private sealed class NativePreview : ITaskPreviewNative
        {
            private readonly DwmThumbnail owner;
            internal NativePreview(DwmThumbnail owner) => this.owner = owner;
            public IntPtr Register(IntPtr destination, IntPtr source)
            {
                int result = NativeMethods.DwmRegisterThumbnail(destination, source, out var thumbnail);
                if (result == 0) return thumbnail;
                if (thumbnail != IntPtr.Zero) Unregister(thumbnail);
                return IntPtr.Zero;
            }
            public void Unregister(IntPtr thumbnail)
            { if (NativeMethods.DwmUnregisterThumbnail(thumbnail) != 0) throw new InvalidOperationException(); }
            public void Refresh(IntPtr thumbnail) => owner.RefreshNative(thumbnail);
            public void Peek(bool enabled, IntPtr source, IntPtr taskbar) => WindowHelper.PeekWindow(enabled, source, taskbar);
        }

        private void UserControl_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            Refresh();
        }

        private void UserControl_LayoutUpdated(object sender, EventArgs e)
        {
            Refresh();
        }
    }
}