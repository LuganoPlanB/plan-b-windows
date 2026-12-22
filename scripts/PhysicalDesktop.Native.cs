// SPDX-License-Identifier: GPL-3.0-or-later
// Test tooling only. Mutation methods require independently reviewed physical consent.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace CairoDesktop.Testing.Physical
{
    public sealed class PhysicalMode
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public int Frequency { get; set; }
        public int BitsPerPixel { get; set; }
        public int Orientation { get; set; }
        public bool Testable { get; set; }
    }
    public static class PhysicalDesktopNative
    {
        [DllImport("kernel32.dll")] private static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int information, out IntPtr data, out int bytes);
        [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr data);
        [DllImport("user32.dll")] private static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr handle, int information, StringBuilder value, int bytes, out int required);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int index, ref HostedDesktopNative.Mode mode);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettings(ref HostedDesktopNative.Mode mode, uint flags);
        [StructLayout(LayoutKind.Sequential)] public struct CursorPoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(CursorPoint point);
        private delegate bool WindowCallback(IntPtr window, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, WindowCallback callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder value, int capacity);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int bytes);

        private static string ObjectName(IntPtr handle)
        {
            var value = new StringBuilder(128); int needed;
            return handle != IntPtr.Zero && GetUserObjectInformation(handle, 2, value, value.Capacity * 2, out needed) ? value.ToString() : "";
        }
        private static bool Active(int session)
        {
            IntPtr data; int bytes;
            if (!WTSQuerySessionInformation(IntPtr.Zero, session, 8, out data, out bytes)) return false;
            try { return bytes >= 4 && Marshal.ReadInt32(data) == 0; }
            finally { WTSFreeMemory(data); }
        }
        private static bool DefaultDesktop()
        {
            IntPtr input = OpenInputDesktop(0, false, 1);
            try { return ObjectName(GetProcessWindowStation()) == "WinSta0" && ObjectName(GetThreadDesktop(GetCurrentThreadId())) == "Default" && ObjectName(input) == "Default"; }
            finally { if (input != IntPtr.Zero) CloseDesktop(input); }
        }
        private static bool HasSettingsChild(IntPtr frame,int session)
        {
            bool found=false;
            EnumChildWindows(frame,(child,parameter)=>
            {
                try
                {
                    using(var process=Process.GetProcessById((int)HostedDesktopNative.WindowProcessId(child)))
                        if(process.SessionId==session && string.Equals(process.MainModule.FileName,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"ImmersiveControlPanel","SystemSettings.exe"),StringComparison.OrdinalIgnoreCase)) found=true;
                }
                catch { }
                return !found;
            },IntPtr.Zero);
            return found;
        }
        public static ConsoleState ReadIdentity()
        {
            var state = new ConsoleState();
            if (!OperatingSystem.IsWindows()) return state;
            using (var identity = WindowsIdentity.GetCurrent())
            {
                state.UserSid = identity.User == null ? "" : identity.User.Value;
                state.StandardToken = !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            state.MachineName = Environment.MachineName;
            state.Windows11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
            state.X64 = RuntimeInformation.ProcessArchitecture == Architecture.X64 && RuntimeInformation.OSArchitecture == Architecture.X64;
            state.SessionId = Process.GetCurrentProcess().SessionId;
            state.ConsoleSessionId = unchecked((int)WTSGetActiveConsoleSessionId());
            state.Active = Active(state.SessionId); state.Interactive = Environment.UserInteractive;
            state.DefaultInputDesktop = DefaultDesktop(); state.Remote = HostedDesktopNative.GetSystemMetrics(0x1000) != 0;
            state.Monitors = HostedDesktopNative.GetSystemMetrics(80);
            state.ProfileLocalDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlanB.Windows");
            state.ProfileRoamingDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PlanB.Windows");
            return state;
        }
        public static int TextPercent()
        {
            string executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
            PhysicalDesktopPolicy.Require(File.Exists(executable), "physical-winrt-text-tool");
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string value in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';$ui=[Windows.UI.ViewManagement.UISettings,Windows.UI.ViewManagement,ContentType=WindowsRuntime]::new();[int]($ui.TextScaleFactor*100)" }) start.ArgumentList.Add(value);
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
                if (!Task.WhenAll(new Task[] { output, error, process.WaitForExitAsync() }).Wait(15000))
                {
                    try { process.Kill(); process.WaitForExit(2000); } catch { }
                    throw new PhysicalGuardException("physical-winrt-text-timeout");
                }
                int text;
                PhysicalDesktopPolicy.Require(process.ExitCode == 0 && int.TryParse(output.GetAwaiter().GetResult().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out text), "physical-winrt-text-measurement");
                return int.Parse(output.GetAwaiter().GetResult().Trim(), CultureInfo.InvariantCulture);
            }
        }
        public static ConsoleState ReadContext()
            => ReadContextCore(0);

        [StructLayout(LayoutKind.Sequential)] private struct HighContrastState { public uint Size, Flags; public IntPtr Scheme; }
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint parameter, ref HighContrastState value, uint flags);
        public static uint ReadHighContrastFlags()
        {
            var value = new HighContrastState { Size = (uint)Marshal.SizeOf<HighContrastState>() };
            PhysicalDesktopPolicy.Require(SystemParametersInfo(0x42, value.Size, ref value, 0), "physical-high-contrast-read");
            return value.Flags;
        }
        public static void RestoreHighContrast(PhysicalReview review, uint original)
        {
            PhysicalDesktopPolicy.Require(review.Scenario == "LiveTheme", "physical-live-theme-scenario");
            PhysicalDesktopPolicy.ValidateConsole(review, ReadIdentity(), false, false);
            var value = new HighContrastState { Size = (uint)Marshal.SizeOf<HighContrastState>() };
            PhysicalDesktopPolicy.Require(SystemParametersInfo(0x42, value.Size, ref value, 0), "physical-high-contrast-read");
            if (value.Flags != original)
            {
                value.Flags = original;
                // SENDCHANGE only: the test never persists accessibility state.
                PhysicalDesktopPolicy.Require(SystemParametersInfo(0x43, value.Size, ref value, 2), "physical-high-contrast-restore");
            }
            PhysicalDesktopPolicy.Require(ReadHighContrastFlags() == original, "physical-high-contrast-not-restored");
        }

        // Only the reviewed LiveTheme wrapper may ignore its exact owned child.
        // All other windows still pass the original clean-desktop classifier.
        public static ConsoleState ReadLiveThemeContext(PhysicalReview review, int childPid, long startTicksUtc)
        {
            var state = ReadLiveThemeObservation(review, childPid, startTicksUtc);
            PhysicalDesktopPolicy.ValidateConsole(review, state, true, false);
            return state;
        }
        // Observation alone authorizes no action. The caller still runs every
        // clean-desktop gate before opening the reviewed Settings controls.
        public static ConsoleState ReadLiveThemeObservation(PhysicalReview review, int childPid, long startTicksUtc)
        {
            PhysicalDesktopPolicy.Require(review.Scenario == "LiveTheme", "physical-live-theme-scenario");
            using (var child = Process.GetProcessById(childPid))
                PhysicalDesktopPolicy.Require(!child.HasExited && child.SessionId == review.SessionId &&
                    child.StartTime.ToUniversalTime().Ticks == startTicksUtc && PhysicalDesktopPolicy.SamePath(child.MainModule.FileName, review.DotnetPath), "physical-live-theme-child");
            var state = ReadContextCore(childPid);
            PhysicalDesktopPolicy.ValidateConsole(review, state, false, false);
            return state;
        }

        private static ConsoleState ReadContextCore(int ownedChildPid)
        {
            var state = ReadIdentity(); if (!OperatingSystem.IsWindows()) return state;
            state.ProfileAbsent = !Directory.Exists(state.ProfileLocalDirectory) && !File.Exists(state.ProfileLocalDirectory) && !Directory.Exists(state.ProfileRoamingDirectory) && !File.Exists(state.ProfileRoamingDirectory);
            foreach (var process in Process.GetProcessesByName("CairoDesktop"))
                using (process) { try { state.OtherApplication |= process.SessionId == state.SessionId; } catch { state.OtherApplication = true; } }
            if (state.X64)
            {
                void Block(string category)
                {
                    state.UnrelatedWindowCount++;
                    int count; state.BlockerCategories.TryGetValue(category,out count); state.BlockerCategories[category]=count+1;
                }
                void Detail(string category, string nativeClass, Process process, IntPtr window, int[] bounds, bool visible, bool minimized, bool task, bool tool, bool cloaked)
                {
                    if(state.BlockerDetails.Count>=8){state.OmittedBlockerDetails++;return;}
                    string owner="unavailable";
                    try
                    {
                        string executable=process.MainModule.FileName,windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                        string[] exact={"explorer.exe","ImmersiveControlPanel/SystemSettings.exe","System32/ApplicationFrameHost.exe","System32/RuntimeBroker.exe","System32/rundll32.exe","System32/control.exe","System32/dllhost.exe","System32/taskhostw.exe"};
                        string[] labels={"os-explorer","os-settings","os-frame","os-runtime-broker","os-control-host","os-control-panel","os-com-surrogate","os-task-host"};
                        owner="unverified";
                        for(int i=0;i<exact.Length;i++) if(PhysicalDesktopPolicy.SamePath(executable,Path.Combine(windows,exact[i].Replace('/',Path.DirectorySeparatorChar))))
                        { PhysicalDesktopPolicy.RejectLinks(executable);owner=labels[i];break; }
                        if(owner=="unverified" && executable.StartsWith(Path.Combine(windows,"SystemApps")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                        {PhysicalDesktopPolicy.RejectLinks(executable);owner="os-system-app";}
                    }catch{owner="unavailable";}
                    IntPtr nativeOwner=GetWindow(window,4);
                    state.BlockerDetails.Add(new { category, windowClass=PhysicalDesktopPolicy.PublicWindowClass(nativeClass), verifiedOwner=owner,
                        bounds,visible,minimized,task,tool,cloaked,ownerIsChild=ownedChildPid!=0 && nativeOwner!=IntPtr.Zero && HostedDesktopNative.WindowProcessId(nativeOwner)==ownedChildPid });
                }
                // No title, command line, UIA name or screenshot is read. Small,
                // minimized and hidden APPWINDOW candidates cannot evade probes.
                var explorerOwners = new Dictionary<uint, bool>();
                var textInputOwners = new Dictionary<uint, bool>();
                var osOwners = new Dictionary<uint, bool>();
                var settingsOwners = new Dictionary<uint, bool>();
                var frameOwners = new Dictionary<uint, bool>();
                var shellExperienceOwners = new Dictionary<uint, bool>();
                int closedSettingsFrames=0, settingsCoreWindows=0;
                bool enumerated = EnumWindows((window, parameter) =>
                {
                    bool visible = HostedDesktopNative.IsWindowVisible(window), minimized = IsIconic(window);
                    long extended = GetWindowLongPtr(window, -20).ToInt64();
                    bool task = (extended & 0x40000L) != 0, tool = (extended & 0x80L) != 0;
                    if (!visible && !minimized || !visible && !task) return true;
                    try
                    {
                        int[] bounds=HostedDesktopNative.WindowBounds(window);
                        int width=bounds[2]-bounds[0], height=bounds[3]-bounds[1];
                        if(tool && !task && !minimized && (width<=0 || height<=0)) return true;
                        uint pid = HostedDesktopNative.WindowProcessId(window);
                        if (pid == ownedChildPid) { state.OwnedChildWindows++; return true; }
                        using (var process = Process.GetProcessById((int)pid))
                        {
                            if (process.SessionId != state.SessionId) return true;
                            var name = new StringBuilder(128); GetClassName(window, name, name.Capacity);
                            int cloak; bool cloaked = DwmGetWindowAttribute(window, 14, out cloak, sizeof(int)) == 0 && cloak != 0;
                            bool possibleOsSurface = name.ToString()=="Progman" || name.ToString()=="WorkerW" || name.ToString()=="Shell_TrayWnd" ||
                                cloaked && !minimized && !task && (name.ToString()=="Windows.UI.Core.CoreWindow" || name.ToString()=="ApplicationFrameWindow" || name.ToString()=="EdgeUiInputTopWndClass" || tool && (name.ToString()=="ThumbnailDeviceHelperWnd" || name.ToString()=="DummyDWMListenerWindow")) ||
                                tool && !minimized && !task && width<=1 && height<=1;
                            if(!possibleOsSurface) {
                                string category=PhysicalDesktopPolicy.WindowBlockerCategory(minimized,task,cloaked,false);
                                Detail(category,name.ToString(),process,window,bounds,visible,minimized,task,tool,cloaked);
                                Block(category); return true;
                            }
                            bool explorer;
                            if (!explorerOwners.TryGetValue(pid, out explorer))
                            {
                                string executable = process.MainModule.FileName;
                                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                                explorer = string.Equals(executable, Path.Combine(windows, "explorer.exe"), StringComparison.OrdinalIgnoreCase);
                                explorerOwners.Add(pid, explorer);
                                bool textInput = Path.GetFileName(executable).Equals("TextInputHost.exe", StringComparison.OrdinalIgnoreCase) &&
                                    executable.StartsWith(Path.Combine(windows, "SystemApps") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                                if (textInput) PhysicalDesktopPolicy.RejectLinks(executable);
                                textInputOwners.Add(pid, textInput);
                                bool os = explorer || new[] {"System32","SysWOW64","SystemApps"}.Any(folder=>executable.StartsWith(Path.Combine(windows,folder)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
                                if (os) PhysicalDesktopPolicy.RejectLinks(executable);
                                osOwners.Add(pid,os);
                                bool shellExperience=Path.GetFileName(executable).Equals("ShellExperienceHost.exe",StringComparison.OrdinalIgnoreCase) &&
                                    executable.StartsWith(Path.Combine(windows,"SystemApps")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
                                if(shellExperience) PhysicalDesktopPolicy.RejectLinks(executable);
                                shellExperienceOwners.Add(pid,shellExperience);
                                bool settings=string.Equals(executable,Path.Combine(windows,"ImmersiveControlPanel","SystemSettings.exe"),StringComparison.OrdinalIgnoreCase);
                                bool frame=string.Equals(executable,Path.Combine(windows,"System32","ApplicationFrameHost.exe"),StringComparison.OrdinalIgnoreCase);
                                if(settings || frame) PhysicalDesktopPolicy.RejectLinks(executable);
                                settingsOwners.Add(pid,settings);frameOwners.Add(pid,frame);
                            }
                            bool settingsWindow=settingsOwners[pid] || frameOwners[pid] && name.ToString()=="ApplicationFrameWindow" && cloaked && HasSettingsChild(window,state.SessionId);
                            if(settingsOwners[pid] && name.ToString()=="Windows.UI.Core.CoreWindow" && cloak==2 && !minimized && !task) settingsCoreWindows++;
                            if(frameOwners[pid] && name.ToString()=="ApplicationFrameWindow" && cloak==2 && !minimized && !task && !settingsWindow)
                            { closedSettingsFrames++;return true; }
                            if (PhysicalDesktopPolicy.BlocksCleanDesktop(name.ToString(), explorer, true, visible, minimized, task, cloaked, tool, textInputOwners[pid],width,height,osOwners[pid],settingsWindow,shellExperienceOwners[pid],cloak,bounds[0],bounds[1])) {
                                string category=PhysicalDesktopPolicy.WindowBlockerCategory(minimized,task,cloaked,true);
                                Detail(category,name.ToString(),process,window,bounds,visible,minimized,task,tool,cloaked);Block(category);
                            }
                        }
                    }
                    catch { Block("inaccessible-or-racing-window"); }
                    return true;
                }, IntPtr.Zero);
                state.VerifiedClosedSettingsPair=enumerated && closedSettingsFrames==1 && settingsCoreWindows==1;
                if(closedSettingsFrames>0 && !PhysicalDesktopPolicy.AdmitsPairedClosedSettingsFrame(closedSettingsFrames,settingsCoreWindows,state.UnrelatedWindowCount))
                    for(int i=0;i<closedSettingsFrames;i++) Block("cloaked-unverified-frame");
                if(!enumerated) Block("window-enumeration-incomplete");
                state.UnrelatedWindows = state.UnrelatedWindowCount > 0;
            }
            IntPtr taskbar = HostedDesktopNative.ExplorerTaskbar();
            if (taskbar != IntPtr.Zero)
            {
                try
                {
                    using (var explorer = Process.GetProcessById((int)HostedDesktopNative.WindowProcessId(taskbar)))
                        state.Explorer = explorer.SessionId == state.SessionId && string.Equals(explorer.MainModule.FileName, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), StringComparison.OrdinalIgnoreCase) && HostedDesktopNative.GetShellWindow() != IntPtr.Zero;
                }
                catch { state.Explorer = false; }
            }
            state.TaskbarVisible = HostedDesktopNative.IsWindowVisible(taskbar);
            CursorPoint cursor;
            if (state.Explorer && GetCursorPos(out cursor))
            {
                int[] bounds=HostedDesktopNative.WindowBounds(taskbar);
                state.PointerObservationAvailable=true;
                state.PointerOverTaskbar=cursor.X>=bounds[0] && cursor.X<bounds[2] && cursor.Y>=bounds[1] && cursor.Y<bounds[3];
            }
            state.TaskbarUnoccluded = HostedDesktopNative.TaskbarUnoccluded(); state.DesktopUnoccluded = HostedDesktopNative.DesktopUnoccluded();
            try
            {
                var mode = HostedDesktopNative.Current(); int text;
                try { text = TextPercent(); } catch { text = 0; }
                state.Display = new DisplayState { Width = (int)mode.w, Height = (int)mode.h, Dpi = (int)HostedDesktopNative.GetDpiForWindow(taskbar), TextPercent = text, Frequency = (int)mode.hz, BitsPerPixel = (int)mode.bpp, Orientation = (int)mode.orientation };
            }
            catch { state.Display = null; }
            return state;
        }
        private static IEnumerable<HostedDesktopNative.Mode> Modes()
        {
            for (int index = 0; index < 512; index++)
            {
                var mode = new HostedDesktopNative.Mode(); mode.size = (ushort)Marshal.SizeOf(typeof(HostedDesktopNative.Mode));
                if (!EnumDisplaySettings(null, index, ref mode)) yield break;
                yield return mode;
            }
        }
        public static PhysicalMode[] SupportedModes()
        {
            if (!OperatingSystem.IsWindows()) return Array.Empty<PhysicalMode>();
            return Modes().GroupBy(mode => new { mode.w, mode.h, mode.hz, mode.bpp, mode.orientation }).Select(group =>
            {
                var mode = group.First();
                return new PhysicalMode { Width = (int)mode.w, Height = (int)mode.h, Frequency = (int)mode.hz, BitsPerPixel = (int)mode.bpp, Orientation = (int)mode.orientation, Testable = ChangeDisplaySettings(ref mode, 2) == 0 };
            }).OrderBy(mode => mode.Width).ThenBy(mode => mode.Height).ThenBy(mode => mode.Frequency).ToArray();
        }
        public static object PublicObservation(ConsoleState state) => new
        {
            windows11 = state.Windows11, x64 = state.X64, standardToken = state.StandardToken, interactive = state.Interactive,
            activeConsole = state.Active && state.SessionId > 0 && state.SessionId == state.ConsoleSessionId,
            defaultInputDesktop = state.DefaultInputDesktop, remote = state.Remote, monitors = state.Monitors,
            explorer = state.Explorer, taskbarVisible = state.TaskbarVisible, taskbarUnoccluded = state.TaskbarUnoccluded,
            pointerObservationAvailable=state.PointerObservationAvailable, pointerOverTaskbar=state.PointerOverTaskbar,
            desktopUnoccluded = state.DesktopUnoccluded, otherApplication = state.OtherApplication, unrelatedWindows = state.UnrelatedWindows, unrelatedWindowCount = state.UnrelatedWindowCount, verifiedClosedSettingsPair=state.VerifiedClosedSettingsPair, blockerCategories=state.BlockerCategories, profileAbsent = state.ProfileAbsent,
            blockerDetails=state.BlockerDetails,omittedBlockerDetails=state.OmittedBlockerDetails,ownedChildWindows=state.OwnedChildWindows,
            display = state.Display, displayObservationAvailable = state.Display != null && state.Display.Dpi > 0 && state.Display.TextPercent > 0
        };
        public static object Probe()
        {
            var state = ReadContext(); var modes = SupportedModes();
            bool complete = true;
            if (OperatingSystem.IsWindows())
            {
                var extra = new HostedDesktopNative.Mode(); extra.size = (ushort)Marshal.SizeOf(typeof(HostedDesktopNative.Mode));
                complete = !EnumDisplaySettings(null, 512, ref extra);
            }
            return new { kind = "physical-console-capability", at = DateTimeOffset.UtcNow, authorization = "not granted by probe", observation = PublicObservation(state), modes,
                modeEnumerationLimit = 512, modeEnumerationComplete = complete,
                lowResolutionTestable = modes.Any(mode => mode.Width == 1366 && mode.Height == 768 && mode.Testable),
                highResolutionTestable = modes.Any(mode => mode.Width == 1920 && mode.Height == 1080 && mode.Testable),
                scaleControlAutomation = "separate explicitly reviewed OS Settings UIA adapter; probe does not open Settings", capture = "none", mutation = "none; display tests use CDS_TEST only" };
        }
        public static void SetSupportedResolution(PhysicalReview review, DisplayState requested, bool exactMode)
        {
            PhysicalDesktopPolicy.Require(review.AllowResolutionChanges, "physical-resolution-not-authorized");
            PhysicalDesktopPolicy.ValidateConsole(review, ReadIdentity(), false, false);
            var current = HostedDesktopNative.Current();
            var choices = Modes().Where(mode => mode.w == requested.Width && mode.h == requested.Height &&
                (exactMode ? mode.hz == requested.Frequency && mode.bpp == requested.BitsPerPixel && mode.orientation == requested.Orientation : mode.hz == current.hz && mode.bpp == current.bpp && mode.orientation == current.orientation)).ToArray();
            PhysicalDesktopPolicy.Require(choices.Length > 0, "physical-resolution-not-advertised");
            var selected = choices[0];
            PhysicalDesktopPolicy.Require(ChangeDisplaySettings(ref selected, 2) == 0, "physical-resolution-test-failed");
            PhysicalDesktopPolicy.Require(ChangeDisplaySettings(ref selected, 0) == 0, "physical-resolution-change-failed");
        }
        private static T PhysicalCoordinates<T>(Func<T> action)
        {
            IntPtr previous=HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            PhysicalDesktopPolicy.Require(previous!=IntPtr.Zero,"physical-dpi-context");
            try{return action();}finally{HostedDesktopNative.SetThreadDpiAwarenessContext(previous);}
        }
        public static CursorPoint Cursor() => PhysicalCoordinates(()=>
        { CursorPoint point; PhysicalDesktopPolicy.Require(GetCursorPos(out point), "physical-cursor-observation"); return point; });
        public sealed class TaskbarTooltipHover
        {
            public IntPtr Taskbar { get; internal set; }
            public IntPtr Popup { get; internal set; }
            public uint ExplorerProcess { get; internal set; }
            public CursorPoint Point { get; internal set; }
            public int[] PopupBounds { get; internal set; }
            public int[] TaskbarBounds { get; internal set; }
        }
        public static bool SameTooltipIdentity(TaskbarTooltipHover a,TaskbarTooltipHover b) => a!=null && b!=null &&
            a.Taskbar==b.Taskbar && a.Popup==b.Popup && a.ExplorerProcess==b.ExplorerProcess;
        public static bool SameTaskbarTooltip(TaskbarTooltipHover a,TaskbarTooltipHover b) => SameTooltipIdentity(a,b) &&
            a.Point.X==b.Point.X && a.Point.Y==b.Point.Y && a.PopupBounds?.Length==4 && b.PopupBounds?.Length==4 && a.TaskbarBounds?.Length==4 && b.TaskbarBounds?.Length==4 &&
            a.PopupBounds.SequenceEqual(b.PopupBounds) && a.TaskbarBounds.SequenceEqual(b.TaskbarBounds);
        public static bool CursorOutsideTaskbar(TaskbarTooltipHover plan,CursorPoint point) => plan?.TaskbarBounds?.Length==4 &&
            (point.X<plan.TaskbarBounds[0] || point.X>=plan.TaskbarBounds[2] || point.Y<plan.TaskbarBounds[1] || point.Y>=plan.TaskbarBounds[3]);
        public static bool CursorAtTooltipTarget(TaskbarTooltipHover plan) => PhysicalCoordinates(()=>
        {
            CursorPoint point;return plan!=null && GetCursorPos(out point) && point.X==plan.Point.X && point.Y==plan.Point.Y && WindowFromPoint(point)==plan.Taskbar;
        });
        private static bool ExplorerOwns(IntPtr window,int session)
        {
            try
            {
                using(var process=Process.GetProcessById((int)HostedDesktopNative.WindowProcessId(window)))
                {
                    string path=process.MainModule.FileName;
                    if(process.SessionId!=session || !string.Equals(path,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),StringComparison.OrdinalIgnoreCase)) return false;
                    PhysicalDesktopPolicy.RejectLinks(path);return true;
                }
            }catch{return false;}
        }
        private static bool ExpectedExplorerForeground(IntPtr taskbar,int session)
        {
            IntPtr foreground=GetForegroundWindow();
            return (foreground==taskbar || foreground==HostedDesktopNative.GetShellWindow()) && ExplorerOwns(foreground,session);
        }
        public static TaskbarTooltipHover PlanTaskbarTooltipHover(PhysicalReview review) => PhysicalCoordinates(()=>PlanTaskbarTooltipHoverCore(review));
        private static TaskbarTooltipHover PlanTaskbarTooltipHoverCore(PhysicalReview review)
        {
            var state=ReadContext();PhysicalDesktopPolicy.ValidateConsole(review,state,false,false);
            if(!review.AllowTaskbarTooltipHoverRecovery || !state.UnrelatedWindows) return null;
            IntPtr taskbar=HostedDesktopNative.ExplorerTaskbar();
            if(!ExplorerOwns(taskbar,state.SessionId) || !ExpectedExplorerForeground(taskbar,state.SessionId)) return null;
            var matches=new List<IntPtr>();int[] taskbarBounds=HostedDesktopNative.WindowBounds(taskbar);
            bool complete=EnumWindows((window,parameter)=>
            {
                var name=new StringBuilder(128);GetClassName(window,name,name.Capacity);
                if(name.ToString()!="Xaml_WindowedPopupClass" || !HostedDesktopNative.IsWindowVisible(window)) return true;
                try
                {
                    long style=GetWindowLongPtr(window,-20).ToInt64();int cloak;
                    if(DwmGetWindowAttribute(window,14,out cloak,sizeof(int))!=0) return true;
                    bool explorer=ExplorerOwns(window,state.SessionId) && HostedDesktopNative.WindowProcessId(window)==HostedDesktopNative.WindowProcessId(taskbar);
                    if(PhysicalDesktopPolicy.CanRecoverTaskbarTooltip(review,state,explorer,true,name.ToString(),true,IsIconic(window),
                        (style&0x40000L)!=0,(style&0x80L)!=0,cloak,HostedDesktopNative.WindowBounds(window),taskbarBounds)) matches.Add(window);
                }catch{}
                return true;
            },IntPtr.Zero);
            if(!complete || matches.Count!=1) return null;
            var point=new CursorPoint {X=taskbarBounds[0]+(taskbarBounds[2]-taskbarBounds[0])/4,Y=taskbarBounds[1]+(taskbarBounds[3]-taskbarBounds[1])/2};
            // The observed empty quarter must be the taskbar HWND itself, not
            // an icon's child window. UIA verifies the background again in PS.
            if(WindowFromPoint(point)!=taskbar) return null;
            return new TaskbarTooltipHover {Taskbar=taskbar,Popup=matches[0],ExplorerProcess=HostedDesktopNative.WindowProcessId(taskbar),Point=point,
                PopupBounds=HostedDesktopNative.WindowBounds(matches[0]),TaskbarBounds=taskbarBounds};
        }
        public static void HoverTaskbarTooltip(PhysicalReview review,TaskbarTooltipHover expected,DateTime deadline)
        {
            PhysicalCoordinates(()=>
            {
            // Revalidate after UIA inspection and immediately before motion.
            var current=PlanTaskbarTooltipHover(review);
            PhysicalDesktopPolicy.Require(SameTaskbarTooltip(current,expected),"physical-tooltip-hover-changed");
            PhysicalDesktopPolicy.Require(DateTime.UtcNow.AddMilliseconds(800)<deadline,"physical-tooltip-hover-deadline");
            PhysicalDesktopPolicy.Require(SetCursorPos(current.Point.X,current.Point.Y),"physical-tooltip-hover-pointer");
            return true;
            });
        }
        public static bool TooltipStillVisible(TaskbarTooltipHover plan) => HostedDesktopNative.IsWindowVisible(plan.Popup);
        public static void RestoreCursor(PhysicalReview review, CursorPoint point)
        {
            PhysicalDesktopPolicy.ValidateConsole(review, ReadIdentity(), false, false);
            PhysicalCoordinates(()=>{PhysicalDesktopPolicy.Require(SetCursorPos(point.X, point.Y), "physical-cursor-restore");return true;});
        }
        public static void RestoreExplorerVisibility(PhysicalReview review)
        {
            PhysicalDesktopPolicy.ValidateConsole(review, ReadIdentity(), false, false);
            var context = ReadContext();
            // Restart only the expected OS executable if this approved scenario
            // left its same-session shell absent. Do not terminate any Explorer.
            if (!context.Explorer)
            {
                var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = true };
                Process.Start(start)?.Dispose(); return;
            }
            // Do not activate an already visible taskbar during verification
            // cleanup. Reveal a hidden one without stealing native foreground.
            IntPtr taskbar = HostedDesktopNative.ExplorerTaskbar();
            if (!HostedDesktopNative.IsWindowVisible(taskbar)) HostedDesktopNative.ShowWindow(taskbar, 8);
        }
    }
}
