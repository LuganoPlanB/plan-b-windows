// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

// Test tooling only. Every call is gated by HostedDesktop.ps1's hosted-job checks.
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

public static class HostedDesktopNative
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        public ushort spec, driver, size, pad;
        public uint fields;
        public int x, y;
        public uint orientation, fixedOutput;
        public short color, duplex, yResolution, tt, collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string form;
        public ushort logPixels;
        public uint bpp, w, h, flags, hz, method, intent, media, dither, reserved1, reserved2, panningW, panningH;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int left, top, right, bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int index, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettings(ref Mode mode, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("dwmapi.dll")] public static extern int DwmFlush();

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    public static uint[] DisplayCapacity()
    {
        uint active, activeModes, all, allModes;
        int a = GetDisplayConfigBufferSizes(2, out active, out activeModes);
        int b = GetDisplayConfigBufferSizes(1, out all, out allModes);
        if (a != 0 || b != 0) throw new InvalidOperationException("Display path capacity unavailable.");
        return new uint[] { active, all };
    }

    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint value, out Rect rect, uint flags);
    public static int[] WorkArea()
    {
        Rect rect;
        if (!SystemParametersInfo(0x30, 0, out rect, 0)) throw new InvalidOperationException("Work area observation failed.");
        return new int[] { rect.left, rect.top, rect.right, rect.bottom };
    }
    public static int[] WindowBounds(IntPtr window)
    {
        Rect rect;
        if (!GetWindowRect(window, out rect)) throw new InvalidOperationException("Window geometry unavailable.");
        return new int[] { rect.left, rect.top, rect.right, rect.bottom };
    }
    public static bool OwnsPoint(IntPtr window, int x, int y)
    {
        Point point = new Point(); point.x = x; point.y = y;
        return GetAncestor(WindowFromPoint(point), 2) == window;
    }
    public static Mode Current()
    {
        Mode mode = new Mode(); mode.size = (ushort)Marshal.SizeOf(typeof(Mode));
        if (!EnumDisplaySettings(null, -1, ref mode)) throw new InvalidOperationException("Physical display observation failed.");
        return mode;
    }
    public static int Resolution(uint width, uint height, bool test)
    {
        Mode mode = Current(); mode.w = width; mode.h = height; mode.fields = 0x180000;
        return ChangeDisplaySettings(ref mode, test ? 2u : 0u);
    }
    public static bool TaskbarUnoccluded()
    {
        IntPtr old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (old == IntPtr.Zero) return false;
        try {
            IntPtr bar = ExplorerTaskbar();
            Rect rect;
            if (bar == IntPtr.Zero || !IsWindowVisible(bar) || !GetWindowRect(bar, out rect)) return false;
            int width = rect.right - rect.left, height = rect.bottom - rect.top;
            if (width < 8 || height < 8) return false;
            foreach (int fraction in new int[] { 1, 4, 7 }) {
                Point point = new Point();
                point.x = rect.left + (width >= height ? width * fraction / 8 : width / 2);
                point.y = rect.top + (width >= height ? height / 2 : height * fraction / 8);
                IntPtr hit = WindowFromPoint(point);
                if (hit == IntPtr.Zero || GetAncestor(hit, 2) != bar) return false;
            }
            return true;
        } finally { SetThreadDpiAwarenessContext(old); }
    }
    // ManagedShell's hidden notification owner intentionally shares this window class.
    // Select the unique bar owned by the verified current-session Explorer desktop;
    // never make a hidden window visible merely because it has the tray class name.
    public static IntPtr ExplorerTaskbar()
    {
        uint shellProcess = WindowProcessId(GetShellWindow());
        if (shellProcess == 0) return IntPtr.Zero;
        try {
            using (Process shell = Process.GetProcessById((int)shellProcess))
            using (Process current = Process.GetCurrentProcess()) {
                string expected = Path.Combine(Environment.GetEnvironmentVariable("SystemRoot"), "explorer.exe");
                if (shell.SessionId != current.SessionId || !string.Equals(shell.MainModule.FileName, expected, StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
                var windows = new List<IntPtr>(); var owners = new List<uint>(); var classes = new List<string>();
                if (!EnumWindows((window, parameter) => {
                    var name = new StringBuilder(64);
                    if (GetClassName(window, name, name.Capacity) != 0 && name.ToString() == "Shell_TrayWnd") {
                        windows.Add(window); owners.Add(WindowProcessId(window)); classes.Add(name.ToString());
                    }
                    return true;
                }, IntPtr.Zero)) return IntPtr.Zero;
                return SelectExplorerTaskbar(windows.ToArray(), owners.ToArray(), classes.ToArray(), shellProcess, (uint)current.Id);
            }
        } catch { return IntPtr.Zero; }
    }
    public static uint WindowProcessId(IntPtr window)
    {
        uint process;
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out process) != 0 ? process : 0;
    }
    // Pure selection boundary for contract fixtures; native identity and occlusion
    // remain independently required by ExplorerTaskbar and TaskbarUnoccluded.
    public static IntPtr SelectExplorerTaskbar(IntPtr[] windows, uint[] owners, string[] classes, uint shellProcess, uint ownProcess)
    {
        if (windows == null || owners == null || classes == null || windows.Length != owners.Length || windows.Length != classes.Length)
            throw new ArgumentException("Inconsistent taskbar inventory.");
        if (shellProcess == 0 || shellProcess == ownProcess) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        for (int i = 0; i < windows.Length; i++) {
            if (windows[i] == IntPtr.Zero || owners[i] != shellProcess || classes[i] != "Shell_TrayWnd") continue;
            if (found != IntPtr.Zero) return IntPtr.Zero;
            found = windows[i];
        }
        return found;
    }
    public static bool DesktopUnoccluded()
    {
        IntPtr old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (old == IntPtr.Zero) return false;
        try {
            Mode mode = Current();
            foreach (int x in new int[] { 1, 4, 7 }) foreach (int y in new int[] { 1, 4, 7 }) {
                Point point = new Point(); point.x = (int)mode.w * x / 8; point.y = (int)mode.h * y / 8;
                IntPtr hit = WindowFromPoint(point);
                if (hit == IntPtr.Zero) return false;
                StringBuilder cls = new StringBuilder(64);
                if (GetClassName(GetAncestor(hit, 2), cls, cls.Capacity) == 0) return false;
                if (cls.ToString() != "Progman" && cls.ToString() != "WorkerW") return false;
            }
            return true;
        } finally { SetThreadDpiAwarenessContext(old); }
    }
    public static bool WindowUnoccluded(IntPtr window)
    {
        IntPtr old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (old == IntPtr.Zero) return false;
        try {
            Rect rect;
            if (!IsWindowVisible(window) || !GetWindowRect(window, out rect)) return false;
            foreach (int x in new int[] { 1, 4, 7 }) foreach (int y in new int[] { 1, 4, 7 }) {
                Point point = new Point(); point.x = rect.left + (rect.right - rect.left) * x / 8; point.y = rect.top + (rect.bottom - rect.top) * y / 8;
                if (GetAncestor(WindowFromPoint(point), 2) != window) return false;
            }
            return true;
        } finally { SetThreadDpiAwarenessContext(old); }
    }
}
