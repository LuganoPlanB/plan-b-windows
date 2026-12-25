// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace PlanBDesktop.Testing
{
    internal sealed record CaptureBackdropState(long Surface, long Backdrop, int SurfaceProcess, int BackdropProcess,
        Rectangle Crop, Rectangle SurfaceBounds, Rectangle Bounds, bool Visible, bool OpaqueOwnedBrush, bool NoActivate, bool ToolWindow,
        bool DirectlyBehind, bool SquareCorners, bool TransitionsDisabled, bool ForegroundUnchanged,
        bool SolidFill, bool CompositionSettled);

    internal sealed record PublicCaptureBackdropState(bool SurfaceOwned, bool BackdropOwned, bool DistinctWindows,
        Rectangle Crop, Rectangle SurfaceBounds, Rectangle Bounds, bool Visible, bool OpaqueOwnedBrush, bool NoActivate,
        bool ToolWindow, bool DirectlyBehind, bool SquareCorners, bool TransitionsDisabled, bool ForegroundUnchanged,
        bool SolidFill, bool CompositionSettled, long VerifiedPixelCount);

    // A hit-tested layered HWND can still blend real desktop pixels. Every
    // captured pixel must instead have this independently verified opaque base.
    internal static class CapturePrivacyPolicy
    {
        internal static IReadOnlyDictionary<string, object> SanitizeMetrics(IDictionary<string, object> metrics)
        {
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "surface", "surfaceSize", "surfaceMargin", "dpi", "expectedDpi", "screenWidth", "screenHeight",
                "windowBounds", "workArea", "wholeWindowUnoccluded", "windowUnoccluded", "taskbarUnoccluded", "cropBounds", "probeInset", "probeSpacing",
                "probes", "missedProbes", "causeType", "causeHresult", "backgroundStep" };
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var pair in metrics)
            {
                if (pair.Key == "backgroundState")
                {
                    if (pair.Value is CaptureBackdropState state) result[pair.Key] = SyntheticCaptureBackdrop.PublicObservation(state);
                    else if (pair.Value is PublicCaptureBackdropState published) result[pair.Key] = published;
                }
                else if (allowed.Contains(pair.Key) && pair.Value is bool or int or double or string or int[] or double[]) result[pair.Key] = pair.Value;
            }
            return result;
        }

        internal static bool Protected(CaptureBackdropState state, int process) => ProtectedActors(state,process,process);
        internal static bool ProtectedExternal(CaptureBackdropState state,int app,int controller)=>app>0 && app!=controller && controller==Environment.ProcessId && ProtectedActors(state,app,controller);
        private static bool ProtectedActors(CaptureBackdropState state,int app,int controller) => state != null && app > 0 && controller > 0 &&
            state.Surface != 0 && state.Backdrop != 0 && state.Surface != state.Backdrop &&
            state.SurfaceProcess == app && state.BackdropProcess == controller &&
            state.Crop.Width > 0 && state.Crop.Height > 0 && state.SurfaceBounds.Contains(state.Crop) && state.Bounds == state.Crop &&
            state.Visible && state.OpaqueOwnedBrush && state.NoActivate && state.ToolWindow && state.DirectlyBehind &&
            state.SquareCorners && state.TransitionsDisabled && state.ForegroundUnchanged && state.SolidFill && state.CompositionSettled;
    }

    internal sealed class SyntheticCaptureBackdrop : IDisposable
    {
        private readonly IntPtr surface, foreground;
        private readonly Rectangle crop;
        private readonly int expectedSurfaceProcess;
        private readonly Func<bool> verifyExternalOwner;
        private IntPtr backdrop, brush, instance, procedurePointer;
        private readonly string className = "PlanB.SyntheticCapture." + Guid.NewGuid().ToString("N");
        private readonly WindowProcedure procedure = Paint;
        private bool registered;
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct WindowClass
        {
            public uint Size, Style; public IntPtr Procedure; public int ClassExtra, WindowExtra;
            public IntPtr Instance, Icon, Cursor, Background, MenuName;
            [MarshalAs(UnmanagedType.LPWStr)] public string Name;
            public IntPtr SmallIcon;
        }
        [StructLayout(LayoutKind.Sequential)] private struct PaintState
        {
            public IntPtr Dc; public int Erase; public NativeRect Rectangle; public int Restore, Incremental;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Reserved;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WindowClass windowClass);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool UnregisterClassW(string name, IntPtr instance);
        [DllImport("user32.dll")] private static extern IntPtr GetClassLongPtrW(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr window, out PaintState paint);
        [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr window, ref PaintState paint);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeRect rectangle);
        [DllImport("user32.dll")] private static extern int FillRect(IntPtr dc, ref NativeRect rectangle, IntPtr brush);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(uint color);
        private static IntPtr Paint(IntPtr window, uint message, IntPtr wparam, IntPtr lparam)
        {
            void Fill(IntPtr dc)
            {
                if (dc != IntPtr.Zero && GetClientRect(window, out var rectangle)) FillRect(dc, ref rectangle, GetClassLongPtrW(window, -10));
            }
            if (message == 0x000F)
            {
                IntPtr dc = BeginPaint(window, out var paint);
                try { Fill(dc); } finally { EndPaint(window, ref paint); }
                return IntPtr.Zero;
            }
            if (message is 0x0014 or 0x0317 or 0x0318) { Fill(wparam); return new IntPtr(1); }
            return DefWindowProcW(window, message, wparam, lparam);
        }
        private bool transitionsDisabled, compositionSettled, legacySquare;
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader
        {
            public uint Size; public int Width, Height; public ushort Planes, BitCount;
            public uint Compression, SizeImage; public int XPels, YPels; public uint Used, Important;
        }
        [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo { public BitmapHeader Header; public uint Color; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint exStyle, string name, string text, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr window, IntPtr rectangle, IntPtr region, uint flags);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int maximum);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, uint attribute, ref int value, uint size);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, uint size);
        [DllImport("dwmapi.dll")] private static extern int DwmFlush();
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

        internal SyntheticCaptureBackdrop(IntPtr surface, Rectangle crop) : this(surface,crop,Environment.ProcessId,null) { }
        internal static SyntheticCaptureBackdrop ForOwnedInstalledProcess(IntPtr surface,Rectangle crop,int process,Func<bool> verifyOwner)
        {
            if(process<=0 || process==Environment.ProcessId || verifyOwner==null || !verifyOwner())throw new InvalidOperationException("capture-external-owner-proof");
            return new(surface,crop,process,verifyOwner);
        }
        private SyntheticCaptureBackdrop(IntPtr surface,Rectangle crop,int expectedProcess,Func<bool> verifyOwner)
        {
            expectedSurfaceProcess=expectedProcess;verifyExternalOwner=verifyOwner;
            this.surface = surface; this.crop = crop; foreground = GetForegroundWindow();
            GetWindowThreadProcessId(surface, out int process);
            if (process != expectedSurfaceProcess || (verifyExternalOwner!=null && !verifyExternalOwner()) || !IsWindowVisible(surface) || crop.Width <= 0 || crop.Height <= 0)
                throw new InvalidOperationException("capture-background-source");
            IntPtr awareness = SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (awareness == IntPtr.Zero) throw new InvalidOperationException("capture-background-awareness");
            try
            {
                if (!GetWindowRect(surface, out var sourceRect) || !Rectangle.FromLTRB(sourceRect.Left, sourceRect.Top, sourceRect.Right, sourceRect.Bottom).Contains(crop))
                    throw new InvalidOperationException("capture-background-source-bounds");
                // A private class paints with an explicitly owned RGB(0,0,0)
                // brush. SS_BLACKRECT uses system frame color on some themes.
                instance = GetModuleHandleW(null); brush = CreateSolidBrush(0);
                if (brush == IntPtr.Zero) throw new InvalidOperationException("capture-background-brush");
                procedurePointer = Marshal.GetFunctionPointerForDelegate(procedure);
                var windowClass = new WindowClass { Size = (uint)Marshal.SizeOf<WindowClass>(), Procedure = procedurePointer,
                    Instance = instance, Background = brush, Name = className };
                registered = RegisterClassExW(ref windowClass) != 0;
                if (!registered) throw new InvalidOperationException("capture-background-class");
                backdrop = CreateWindowExW(0x08000080, className, "", 0x80000000,
                    crop.X, crop.Y, crop.Width, crop.Height, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
                if (backdrop == IntPtr.Zero) throw new InvalidOperationException("capture-background-create");
                int square = 1, noTransitions = 1;
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                {
                    if (DwmSetWindowAttribute(backdrop, 33, ref square, 4) != 0) throw new InvalidOperationException("capture-background-corners");
                }
                else
                {
                    // The retained hosted Server 2022 path predates rounded
                    // top-level corners. Disable nonclient rendering there.
                    legacySquare = DwmSetWindowAttribute(backdrop, 2, ref square, 4) == 0;
                    if (!legacySquare) throw new InvalidOperationException("capture-background-corners");
                }
                transitionsDisabled = DwmSetWindowAttribute(backdrop, 3, ref noTransitions, 4) == 0;
                if (!transitionsDisabled || !SetWindowPos(backdrop, surface, crop.X, crop.Y, crop.Width, crop.Height, 0x0250))
                    throw new InvalidOperationException("capture-background-position");
                compositionSettled = RedrawWindow(backdrop, IntPtr.Zero, IntPtr.Zero, 0x0105) && DwmFlush() == 0;
                Verify();
            }
            catch { Dispose(); throw; }
            finally { SetThreadDpiAwarenessContext(awareness); }
        }

        internal static PublicCaptureBackdropState PublicObservation(CaptureBackdropState state) => PublicObservation(state,Environment.ProcessId);
        internal static PublicCaptureBackdropState PublicObservation(CaptureBackdropState state,int expectedApp) => new(
            state.SurfaceProcess == expectedApp, state.BackdropProcess == Environment.ProcessId,
            state.Surface != 0 && state.Backdrop != 0 && state.Surface != state.Backdrop,
            state.Crop, state.SurfaceBounds, state.Bounds, state.Visible, state.OpaqueOwnedBrush, state.NoActivate, state.ToolWindow,
            state.DirectlyBehind, state.SquareCorners, state.TransitionsDisabled, state.ForegroundUnchanged, state.SolidFill, state.CompositionSettled,
            state.SolidFill ? (long)state.Crop.Width * state.Crop.Height : 0);
        internal CaptureBackdropState Verify()
        {
            IntPtr awareness = SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (awareness == IntPtr.Zero) throw new InvalidOperationException("capture-background-awareness");
            try
            {
                if(verifyExternalOwner!=null && !verifyExternalOwner())throw new InvalidOperationException("capture-external-owner-changed");
                GetWindowThreadProcessId(surface, out int surfaceProcess); GetWindowThreadProcessId(backdrop, out int backdropProcess);
                if (!GetWindowRect(surface, out var sourceRect)) throw new InvalidOperationException("capture-background-source-bounds");
                if (!GetWindowRect(backdrop, out var rectangle)) throw new InvalidOperationException("capture-background-bounds");
                var name = new StringBuilder(64); GetClassNameW(backdrop, name, name.Capacity);
                long style = GetWindowLongPtrW(backdrop, -16).ToInt64(), ex = GetWindowLongPtrW(backdrop, -20).ToInt64();
                bool square = legacySquare || DwmGetWindowAttribute(backdrop, 33, out int corner, 4) == 0 && corner == 1;
                var state = new CaptureBackdropState(surface.ToInt64(), backdrop.ToInt64(), surfaceProcess, backdropProcess, crop, Rectangle.FromLTRB(sourceRect.Left, sourceRect.Top, sourceRect.Right, sourceRect.Bottom),
                    Rectangle.FromLTRB(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom), IsWindowVisible(backdrop),
                    name.ToString().Equals(className, StringComparison.Ordinal) && GetClassLongPtrW(backdrop, -10) == brush &&
                    GetClassLongPtrW(backdrop, -24) == procedurePointer && (ex & 0x80020) == 0,
                    (ex & 0x08000000) != 0, (ex & 0x80) != 0, GetWindow(surface, 2) == backdrop, square, transitionsDisabled,
                    GetForegroundWindow() == foreground, surfaceProcess == expectedSurfaceProcess && backdropProcess == Environment.ProcessId && SolidPixels(), compositionSettled && DwmFlush() == 0);
                if (!(verifyExternalOwner==null?CapturePrivacyPolicy.Protected(state,Environment.ProcessId):CapturePrivacyPolicy.ProtectedExternal(state,expectedSurfaceProcess,Environment.ProcessId)))
                {
                    var error = new InvalidOperationException("capture-background-unverified");
                    error.Data[nameof(CaptureBackdropState)] = state; throw error;
                }
                return state;
            }
            finally { SetThreadDpiAwarenessContext(awareness); }
        }

        private bool SolidPixels()
        {
            // Print only this owned native window into sentinel-filled memory.
            // Nothing is saved: every pixel must be painted black, including
            // corners. A no-op paint cannot pass because the sentinel is colored.
            int count = checked(crop.Width * crop.Height);
            if (count > 8388608) return false;
            var pixels = new int[count]; Array.Fill(pixels, 0x007EC35A);
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero), bitmap = IntPtr.Zero, previous = IntPtr.Zero;
            try
            {
                if (dc == IntPtr.Zero) return false;
                var info = new BitmapInfo { Header = new BitmapHeader { Size = 40, Width = crop.Width, Height = -crop.Height, Planes = 1, BitCount = 32 } };
                bitmap = CreateDIBSection(dc, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
                if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) return false;
                previous = SelectObject(dc, bitmap); Marshal.Copy(pixels, 0, bits, count);
                if (!PrintWindow(backdrop, dc, 1)) return false;
                Marshal.Copy(bits, pixels, 0, count);
                return pixels.All(pixel => (pixel & 0x00FFFFFF) == 0);
            }
            finally
            {
                if (previous != IntPtr.Zero) SelectObject(dc, previous);
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                if (dc != IntPtr.Zero) DeleteDC(dc);
            }
        }
        internal static void ReleaseClassBrush(ref bool registered, ref IntPtr brush, Func<bool> unregister, Func<IntPtr, bool> deleteBrush)
        {
            if (registered)
            {
                if (!unregister()) throw new InvalidOperationException("capture-background-class-cleanup");
                // Registration transferred the background brush to Windows;
                // successful UnregisterClass has already deleted that brush.
                registered = false; brush = IntPtr.Zero;
            }
            if (brush != IntPtr.Zero)
            {
                // Registration failed: this brush is still caller-owned.
                if (!deleteBrush(brush)) throw new InvalidOperationException("capture-background-brush-cleanup");
                brush = IntPtr.Zero;
            }
        }
        public void Dispose()
        {
            if (backdrop != IntPtr.Zero)
            {
                GetWindowThreadProcessId(backdrop, out int process);
                if (process != Environment.ProcessId || !DestroyWindow(backdrop) || IsWindow(backdrop)) throw new InvalidOperationException("capture-background-cleanup");
                backdrop = IntPtr.Zero;
            }
            ReleaseClassBrush(ref registered, ref brush, () => UnregisterClassW(className, instance), DeleteObject);
            GC.KeepAlive(procedure);
        }
    }
}
