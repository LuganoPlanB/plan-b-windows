// Test tooling only. Every call is gated by HostedDesktop.ps1's hosted-job checks.
using System;
using System.Runtime.InteropServices;
using System.Text;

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
    private delegate bool WindowCallback(IntPtr window, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int index, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettings(ref Mode mode, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr data);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")] private static extern bool GetParameter(uint action, uint count, StringBuilder value, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")] private static extern bool SetParameter(uint action, uint count, string value, uint flags);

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
    public static string Wallpaper()
    {
        StringBuilder value = new StringBuilder(32768);
        if (!GetParameter(0x73, (uint)value.Capacity, value, 0)) throw new InvalidOperationException("Wallpaper observation failed.");
        return value.ToString();
    }
    public static void Wallpaper(string value)
    {
        if (!SetParameter(20, 0, value, 3)) throw new InvalidOperationException("Wallpaper change failed.");
    }
    public static IntPtr DesktopIcons()
    {
        IntPtr found = IntPtr.Zero;
        WindowCallback callback = delegate(IntPtr window, IntPtr unused) {
            IntPtr view = FindWindowEx(window, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view != IntPtr.Zero) found = FindWindowEx(view, IntPtr.Zero, "SysListView32", "FolderView");
            return found == IntPtr.Zero;
        };
        EnumWindows(callback, IntPtr.Zero);
        return found;
    }
}
