// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace PlanBDesktop.Testing
{
    // A scheduled interactive token does not establish foreground input rights.
    // Admit the physical fixture through a real, visible, owned input surface.
    // No target action under test is retried or repaired by this fixture.
    internal static class PhysicalInputFixture
    {
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);

        internal static bool IsForeground(Window owner) => GetForegroundWindow() == new WindowInteropHelper(owner).Handle;
        internal static object Observe(Window owner, MenuItem root = null)
        {
            IntPtr foreground = GetForegroundWindow(); GetWindowThreadProcessId(foreground, out uint process);
            Popup popup = null;
            try { popup = root?.Template?.FindName("SubMenuPopup", root) as Popup; } catch { }
            return new
            {
                owner.IsLoaded, owner.IsActive, owner.IsVisible, nativeForeground = IsForeground(owner),
                foregroundOwned = process == Environment.ProcessId,
                root = root == null ? null : new
                {
                    root.IsLoaded, root.IsVisible, root.IsEnabled, root.IsKeyboardFocused, root.IsKeyboardFocusWithin,
                    root.IsSubmenuOpen, root.HasItems, role = root.Role.ToString(), root.ActualWidth, root.ActualHeight,
                    presentation = PresentationSource.FromVisual(root) is HwndSource,
                    template = root.Template != null, popupPart = popup != null, popupOpen = popup?.IsOpen,
                    popupLoaded = (popup?.Child as FrameworkElement)?.IsLoaded,
                    popupPresentation = popup?.Child is System.Windows.Media.Visual visual && PresentationSource.FromVisual(visual) is HwndSource
                }
            };
        }
        internal static async Task Acquire(Window owner, ICollection<string> checks, ICollection<object> observations)
        {
            if (!PhysicalDesktopAuthorization.IsPhysical) return;
            var area = SystemParameters.WorkArea;
            var button = new Button { Content = "Owned synthetic input", Margin = new Thickness(12) };
            var window = new Window
            {
                Title = "Synthetic input fixture", Content = button, ShowInTaskbar = false, ShowActivated = true,
                WindowStyle = WindowStyle.SingleBorderWindow, ResizeMode = ResizeMode.NoResize, Topmost = true,
                Width = 260, Height = 110, Left = area.Left + (area.Width - 260) / 2, Top = area.Top + (area.Height - 110) / 2
            };
            bool cursorSaved = false; NativePoint cursor = default; string phase = "physical-input-initialize";
            try
            {
                observations.Add(new { stage = "physical-input-before", state = Observe(owner) });
                window.Show();
                phase = "physical-input-surface-loaded";
                await Wait(() => window.IsLoaded && button.IsLoaded && button.IsVisible && button.ActualWidth > 0 &&
                    PresentationSource.FromVisual(button) is HwndSource, phase);
                IntPtr handle = new WindowInteropHelper(window).Handle;
                GetWindowThreadProcessId(handle, out uint process);
                if (process != Environment.ProcessId) throw new InvalidOperationException("physical-input-surface-owner");
                window.Activate(); SetForegroundWindow(handle);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
                bool clicked = false;
                if (!IsForeground(window))
                {
                    phase = "physical-input-owned-hit-test";
                    cursorSaved = GetCursorPos(out cursor);
                    if (!cursorSaved) throw new InvalidOperationException("physical-input-cursor-observation");
                    var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                    var point = new NativePoint { X = (int)center.X, Y = (int)center.Y };
                    // This is a verified owned visible WPF surface, never an
                    // attempt to click or activate the prior foreground app.
                    if (!HostedDesktopNative.IsWindowVisible(handle) || !HostedDesktopNative.WindowUnoccluded(handle) ||
                        WindowFromPoint(point) != handle || !SetCursorPos(point.X, point.Y) || WindowFromPoint(point) != handle)
                        throw new InvalidOperationException("physical-input-owned-hit-test");
                    mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero); clicked = true;
                }
                phase = "physical-input-surface-native-foreground";
                await Wait(() => IsForeground(window), phase);
                if (!button.Focus()) throw new InvalidOperationException("physical-input-surface-keyboard-focus");
                phase = "physical-input-surface-actual-focus";
                await Wait(() => button.IsKeyboardFocused && IsForeground(window), phase);
                observations.Add(new { stage = "physical-input-acquired", nativeClick = clicked, state = Observe(window) });
                SetForegroundWindow(new WindowInteropHelper(owner).Handle); owner.Activate();
                phase = "physical-input-handoff-to-owned-bar";
                await Wait(() => IsForeground(owner), phase);
                checks.Add("physical-input-owned-surface-and-native-handoff");
            }
            catch
            {
                observations.Add(new { stage = "physical-input-failed", phase, state = Observe(window) }); throw;
            }
            finally
            {
                window.Close();
                if (cursorSaved && !SetCursorPos(cursor.X, cursor.Y)) throw new InvalidOperationException("physical-input-cursor-restoration");
            }
            await owner.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
            if (!IsForeground(owner)) throw new InvalidOperationException("physical-input-handoff-survives-fixture-close");
            observations.Add(new { stage = "physical-input-fixture-closed", state = Observe(owner) });
        }
        // The shipping app owns the target HWND. This temporary controller button
        // obtains foreground rights without constructing or substituting its UI.
        internal static async Task AcquireExternal(IntPtr owner,int process,Action identityGuard,ICollection<string> checks,ICollection<object> observations)
        {
            identityGuard();
            if(owner==IntPtr.Zero || HostedDesktopNative.WindowProcessId(owner)!=process || process==Environment.ProcessId)
                throw new InvalidOperationException("installed-input-target-identity");
            var area=SystemParameters.WorkArea;var button=new Button{Content="Owned installed test input",Margin=new Thickness(12)};
            var fixture=new Window{Title="Synthetic installed input",Content=button,ShowInTaskbar=false,ShowActivated=true,Topmost=true,
                Width=260,Height=110,Left=area.Left+(area.Width-260)/2,Top=area.Top+(area.Height-110)/2,ResizeMode=ResizeMode.NoResize};
            bool saved=false;NativePoint cursor=default;
            try
            {
                fixture.Show();await Wait(()=>fixture.IsLoaded && button.IsLoaded && button.IsVisible && button.ActualWidth>0,"installed-input-fixture-loaded");
                IntPtr handle=new WindowInteropHelper(fixture).Handle;identityGuard();
                if(HostedDesktopNative.WindowProcessId(handle)!=Environment.ProcessId)throw new InvalidOperationException("installed-input-controller-owner");
                fixture.Activate();SetForegroundWindow(handle);
                if(!IsForeground(fixture))
                {
                    saved=GetCursorPos(out cursor);if(!saved)throw new InvalidOperationException("installed-input-cursor-observation");
                    var position=button.PointToScreen(new Point(button.ActualWidth/2,button.ActualHeight/2));var point=new NativePoint{X=(int)position.X,Y=(int)position.Y};
                    identityGuard();
                    if(!HostedDesktopNative.WindowUnoccluded(handle) || WindowFromPoint(point)!=handle || !SetCursorPos(point.X,point.Y) || WindowFromPoint(point)!=handle)
                        throw new InvalidOperationException("installed-input-owned-hit-test");
                    mouse_event(2,0,0,0,UIntPtr.Zero);mouse_event(4,0,0,0,UIntPtr.Zero);
                }
                await Wait(()=>IsForeground(fixture),"installed-input-fixture-foreground");identityGuard();SetForegroundWindow(owner);
                await Wait(()=>HostedDesktopNative.WindowProcessId(GetForegroundWindow())==process,"installed-input-native-handoff");
                observations.Add(new{phase="installed-input-native-handoff",controllerOwned=true,shippingProcessOwned=true});
            }
            finally
            {fixture.Close();if(saved && !SetCursorPos(cursor.X,cursor.Y))throw new InvalidOperationException("installed-input-cursor-restore");}
            await Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.Input);
            if(HostedDesktopNative.WindowProcessId(GetForegroundWindow())!=process)throw new InvalidOperationException("installed-input-handoff-after-close");
            checks.Add("installed-input-owned-controller-to-shipping-process");
        }

        private static async Task Wait(Func<bool> ready, string id)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!ready())
            {
                if (DateTime.UtcNow >= deadline) throw new TimeoutException(id);
                await Task.Delay(20);
            }
        }
    }
}
