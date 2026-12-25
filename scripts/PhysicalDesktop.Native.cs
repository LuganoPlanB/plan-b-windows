// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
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

namespace PlanBDesktop.Testing.Physical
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
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window,uint flags);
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
            state.ProfileLocalDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "plan-b-windows");
            state.ProfileRoamingDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "plan-b-windows");
            return state;
        }
        public static ConsoleState ReadIdentityAndDisplay()
        {
            var state=ReadIdentity();if(OperatingSystem.IsWindows())state.Display=ReadDisplay();return state;
        }
        private static DisplayState ReadDisplay()
        {
            try
            {
                var mode=HostedDesktopNative.Current();int text;
                try{text=TextPercent();}catch{text=0;}
                return new DisplayState{Width=(int)mode.w,Height=(int)mode.h,Dpi=(int)HostedDesktopNative.GetDpiForWindow(HostedDesktopNative.FindWindow("Shell_TrayWnd",null)),TextPercent=text,Frequency=(int)mode.hz,BitsPerPixel=(int)mode.bpp,Orientation=(int)mode.orientation};
            }
            catch{return null;}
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
            PhysicalDesktopPolicy.ValidateLiveConsole(review, state);
            return state;
        }
        // Observation alone authorizes no action. The caller still runs every
        // clean-desktop gate before opening the reviewed Settings controls.
        public static ConsoleState ReadLiveThemeObservation(PhysicalReview review, int childPid, long startTicksUtc)
        {
            PhysicalDesktopPolicy.Require(review.Scenario is "LiveTheme" or "DesktopTransitions", "physical-live-theme-scenario");
            using (var child = Process.GetProcessById(childPid))
                PhysicalDesktopPolicy.Require(!child.HasExited && child.SessionId == review.SessionId &&
                    child.StartTime.ToUniversalTime().Ticks == startTicksUtc && PhysicalDesktopPolicy.SamePath(child.MainModule.FileName, review.DotnetPath), "physical-live-theme-child");
            var state = ReadContextCore(childPid);
            if (review.Scenario == "DesktopTransitions")
            {
                state.OwnedSyntheticProfile = PhysicalOwnedProfile.Verify(review, childPid, startTicksUtc);
                state.DesktopClearExceptOwnedEdgeBars = DesktopClearExceptOwnedEdgeBars(childPid);
            }
            PhysicalDesktopPolicy.ValidateConsole(review, state, false, false);
            return state;
        }

        // A live full-width edge bar may cover the original 7/8 desktop probe
        // after real DPI growth. Preserve that original result; this separate
        // observation permits only an exact child's narrow, unowned WPF edge HWND.
        public static bool DesktopClearExceptOwnedEdgeBars(int childPid) => PhysicalCoordinates(()=>
        {
            var mode=HostedDesktopNative.Current();int width=(int)mode.w,height=(int)mode.h;
            foreach(int x in new[]{1,4,7})foreach(int y in new[]{1,4,7})
            {
                var point=new CursorPoint{X=width*x/8,Y=height*y/8};IntPtr hit=WindowFromPoint(point);
                // GA_ROOT, never a popup's owner.
                IntPtr root=GetAncestor(hit,2);if(root==IntPtr.Zero)return false;
                var name=new StringBuilder(128);if(GetClassName(root,name,name.Capacity)==0)return false;
                if(name.ToString() is "Progman" or "WorkerW")
                {
                    using var owner=Process.GetProcessById((int)HostedDesktopNative.WindowProcessId(root));
                    if(!PhysicalDesktopPolicy.SamePath(owner.MainModule.FileName,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")))return false;
                    continue;
                }
                int[] bounds=HostedDesktopNative.WindowBounds(root);
                if(HostedDesktopNative.WindowProcessId(root)!=childPid || !name.ToString().StartsWith("HwndWrapper[",StringComparison.Ordinal) ||
                    GetWindow(root,4)!=IntPtr.Zero || !HostedDesktopNative.IsWindowVisible(root) || bounds[0]!=0 || bounds[2]!=width ||
                    bounds[3]<=bounds[1] || bounds[3]-bounds[1]>height/5 || bounds[1]<0 || bounds[3]>height || !(bounds[1]==0 || bounds[3]>=height*4/5 && bounds[1]>=height*4/5))return false;
            }
            return true;
        });

        // The shipping process is separate from the controller. No exemption is available
        // without the exact canonical installed image, PID/start/session and review consent.
        public static ConsoleState ReadInstalledObservation(PhysicalReview review,int appPid,long appStart,string imageHash)
        {
            PhysicalDesktopPolicy.Require(review.Scenario=="InstalledRecovery" && review.AllowPerUserInstallation,"physical-installation-not-authorized");
            PhysicalDesktopPolicy.ValidateConsole(review,ReadIdentity(),false,false);
            string expected=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","plan-b-windows","PlanBDesktop.exe");
            PhysicalDesktopPolicy.RejectLinks(expected);
            using(var app=Process.GetProcessById(appPid))
                PhysicalDesktopPolicy.Require(!app.HasExited && app.SessionId==review.SessionId && app.StartTime.ToUniversalTime().Ticks==appStart &&
                    PhysicalDesktopPolicy.SamePath(app.MainModule.FileName,expected) && PhysicalDesktopPolicy.Hash(imageHash,64) &&
                    string.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(expected))),imageHash,StringComparison.OrdinalIgnoreCase),"physical-installed-process");
            var state=ReadContextCore(appPid);
            PhysicalDesktopPolicy.ValidateConsole(review,state,false,true);
            state.DesktopClearExceptOwnedEdgeBars=PhysicalCoordinates(()=>
            {
                var mode=HostedDesktopNative.Current();
                foreach(int x in new[]{1,4,7})foreach(int y in new[]{1,4,7})
                {
                    IntPtr root=GetAncestor(WindowFromPoint(new CursorPoint{X=(int)mode.w*x/8,Y=(int)mode.h*y/8}),2);
                    if(root==IntPtr.Zero)return false;
                    if(HostedDesktopNative.WindowProcessId(root)==appPid && HostedDesktopNative.IsWindowVisible(root))continue;
                    if(!(NativeClass(root) is "Progman" or "WorkerW") || !ExplorerOwns(root,review.SessionId))return false;
                }
                return true;
            });
            return state;
        }

        private static ConsoleState ReadContextCore(int ownedChildPid, IntPtr verifiedSearchForeground=default,int verifiedSearchProcess=0)
        {
            var state = ReadIdentity(); if (!OperatingSystem.IsWindows()) return state;
            state.ProfileAbsent = !Directory.Exists(state.ProfileLocalDirectory) && !File.Exists(state.ProfileLocalDirectory) && !Directory.Exists(state.ProfileRoamingDirectory) && !File.Exists(state.ProfileRoamingDirectory);
            foreach (var process in Process.GetProcessesByName("PlanBDesktop"))
                using (process) { try { state.OtherApplication |= process.Id!=ownedChildPid && process.SessionId == state.SessionId; } catch { state.OtherApplication = true; } }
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
                        // Only the private recovery path supplies its immediately verified exact Search foreground HWND.
                        if(window==verifiedSearchForeground && verifiedSearchForeground!=IntPtr.Zero && pid==verifiedSearchProcess && NativeClass(window)=="Windows.UI.Core.CoreWindow") return true;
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
            state.Display=ReadDisplay();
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
            desktopUnoccluded = state.DesktopUnoccluded, otherApplication = state.OtherApplication, unrelatedWindows = state.UnrelatedWindows, unrelatedWindowCount = state.UnrelatedWindowCount, verifiedClosedSettingsPair=state.VerifiedClosedSettingsPair, blockerCategories=state.BlockerCategories, profileAbsent = state.ProfileAbsent, ownedSyntheticProfile = state.OwnedSyntheticProfile, desktopClearExceptOwnedEdgeBars = state.DesktopClearExceptOwnedEdgeBars,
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
        // Read-only classification for the installed harness quiet period. This
        // does not exclude any window from ReadContextCore or permit recovery/input.
        public static bool ConfirmInstalledExplorerTransient(PhysicalReview review,ConsoleState state)=>PhysicalCoordinates(()=>
        {
            PhysicalDesktopPolicy.Require(review?.Scenario=="InstalledRecovery" && review.AllowPerUserInstallation,"physical-installation-not-authorized");
            PhysicalDesktopPolicy.ValidateConsole(review,state,false,true);
            if(!OperatingSystem.IsWindows())return false;
            IntPtr taskbar=HostedDesktopNative.ExplorerTaskbar();
            if(!HostedDesktopNative.IsWindowVisible(taskbar) || !ExplorerOwns(taskbar,state.SessionId))return false;
            uint shellPid=HostedDesktopNative.WindowProcessId(taskbar);int matches=0;var taskbarBounds=HostedDesktopNative.WindowBounds(taskbar);
            bool complete=EnumWindows((window,parameter)=>
            {
                var name=new StringBuilder(128);GetClassName(window,name,name.Capacity);
                if(name.ToString()!="Xaml_WindowedPopupClass" || !HostedDesktopNative.IsWindowVisible(window))return true;
                try
                {
                    long style=GetWindowLongPtr(window,-20).ToInt64();int cloak;
                    if(HostedDesktopNative.WindowProcessId(window)==shellPid && ExplorerOwns(window,state.SessionId) &&
                        !IsIconic(window) && (style&0x40080L)==0 && DwmGetWindowAttribute(window,14,out cloak,sizeof(int))==0 && cloak==0 &&
                        PhysicalDesktopPolicy.TaskbarTooltipGeometry(state.Display,HostedDesktopNative.WindowBounds(window),taskbarBounds))matches++;
                }
                catch{return true;}
                return true;
            },IntPtr.Zero);
            return complete && matches==1;
        });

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
        public static TaskbarTooltipHover PlanInstalledTaskbarTooltipHover(PhysicalReview review,bool stoppedExitOrPrelaunch,Action verifyOwnedStoppedProfile)=>PhysicalCoordinates(()=>
        {
            if(review?.Scenario!="InstalledRecovery" || !review.AllowPerUserInstallation || !review.AllowTaskbarTooltipHoverRecovery || !stoppedExitOrPrelaunch)return null;
            PhysicalDesktopPolicy.Require(verifyOwnedStoppedProfile!=null,"installed-tooltip-profile-proof-required");verifyOwnedStoppedProfile();
            var state=ReadContext();PhysicalDesktopPolicy.ValidateConsole(review,state,false,true);state.OwnedSyntheticProfile=true;
            IntPtr taskbar=HostedDesktopNative.ExplorerTaskbar();
            if(!ExplorerOwns(taskbar,state.SessionId) || !ExpectedExplorerForeground(taskbar,state.SessionId) || !KeysIdle())return null;
            var matches=new List<IntPtr>();int[] taskbarBounds=HostedDesktopNative.WindowBounds(taskbar);
            bool complete=EnumWindows((window,parameter)=>
            {
                if(NativeClass(window)!="Xaml_WindowedPopupClass" || !HostedDesktopNative.IsWindowVisible(window))return true;
                try
                {
                    long style=GetWindowLongPtr(window,-20).ToInt64();int cloak;
                    if(DwmGetWindowAttribute(window,14,out cloak,sizeof(int))!=0)return true;
                    bool explorer=ExplorerOwns(window,state.SessionId) && HostedDesktopNative.WindowProcessId(window)==HostedDesktopNative.WindowProcessId(taskbar);
                    if(PhysicalDesktopPolicy.CanRecoverInstalledTaskbarTooltip(review,state,true,true,explorer,true,NativeClass(window),true,IsIconic(window),
                        (style&0x40000L)!=0,(style&0x80L)!=0,cloak,HostedDesktopNative.WindowBounds(window),taskbarBounds))matches.Add(window);
                }catch{}
                return true;
            },IntPtr.Zero);
            if(!complete || matches.Count!=1)return null;
            var point=new CursorPoint{X=taskbarBounds[0]+(taskbarBounds[2]-taskbarBounds[0])/4,Y=taskbarBounds[1]+(taskbarBounds[3]-taskbarBounds[1])/2};
            if(WindowFromPoint(point)!=taskbar)return null;
            return new TaskbarTooltipHover{Taskbar=taskbar,Popup=matches[0],ExplorerProcess=HostedDesktopNative.WindowProcessId(taskbar),Point=point,
                PopupBounds=HostedDesktopNative.WindowBounds(matches[0]),TaskbarBounds=taskbarBounds};
        });
        // While a reviewed hover is held, inspect only its pinned target. A
        // disappearing popup is expected; full desktop classification follows return.
        public static bool ConfirmInstalledTooltipHeldTarget(PhysicalReview review,TaskbarTooltipHover expected)=>PhysicalCoordinates(()=>
        {
            PhysicalDesktopPolicy.Require(review?.Scenario=="InstalledRecovery" && review.AllowPerUserInstallation && review.AllowTaskbarTooltipHoverRecovery,"installed-tooltip-not-authorized");
            PhysicalDesktopPolicy.ValidateConsole(review,ReadIdentity(),false,false);
            IntPtr taskbar=HostedDesktopNative.ExplorerTaskbar();
            if(expected==null || taskbar!=expected.Taskbar || !HostedDesktopNative.IsWindowVisible(taskbar) ||
                HostedDesktopNative.WindowProcessId(taskbar)!=expected.ExplorerProcess || !ExplorerOwns(taskbar,review.SessionId) ||
                !ExpectedExplorerForeground(taskbar,review.SessionId) || !KeysIdle() ||
                expected.TaskbarBounds?.Length!=4 || !HostedDesktopNative.WindowBounds(taskbar).SequenceEqual(expected.TaskbarBounds))return false;
            var target=PhysicalDesktopPolicy.Target(review.Scale);var mode=HostedDesktopNative.Current();
            return mode.w==target.Width && mode.h==target.Height && HostedDesktopNative.GetDpiForWindow(taskbar)==target.Dpi && CursorAtTooltipTarget(expected);
        });
        public static void HoverInstalledTaskbarTooltip(PhysicalReview review,TaskbarTooltipHover expected,bool stoppedExitOrPrelaunch,
            Action verifyOwnedStoppedProfile,DateTime deadline)=>PhysicalCoordinates(()=>
        {
            var current=PlanInstalledTaskbarTooltipHover(review,stoppedExitOrPrelaunch,verifyOwnedStoppedProfile);
            PhysicalDesktopPolicy.Require(SameTaskbarTooltip(current,expected),"installed-tooltip-hover-changed");
            PhysicalDesktopPolicy.Require(KeysIdle() && DateTime.UtcNow.AddMilliseconds(800)<deadline,"installed-tooltip-hover-idle-deadline");
            PhysicalDesktopPolicy.Require(SetCursorPos(current.Point.X,current.Point.Y),"installed-tooltip-hover-pointer");return true;
        });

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
        [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Tick; }
        [StructLayout(LayoutKind.Explicit,Size=40)] private struct RecoveryInput
        { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public ushort Key; [FieldOffset(12)] public uint Flags; [FieldOffset(16)] public uint Tick; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern uint SendInput(uint count,RecoveryInput[] input,int size);
        private static uint InputTick()
        {
            var value=new LastInput{Size=(uint)Marshal.SizeOf<LastInput>()};
            PhysicalDesktopPolicy.Require(GetLastInputInfo(ref value),"physical-search-input-observation");return value.Tick;
        }
        private static bool KeysIdle()
        { for(int key=1;key<256;key++)if(GetAsyncKeyState(key)<0)return false;return true; }
        private static string NativeClass(IntPtr window)
        { var name=new StringBuilder(128);return GetClassName(window,name,name.Capacity)>0?name.ToString():""; }
        private static bool SameCursor(CursorPoint a,CursorPoint b)=>a.X==b.X && a.Y==b.Y;
        private static bool DesktopForeground(IntPtr foreground,int session)=>foreground!=IntPtr.Zero &&
            NativeClass(foreground) is "Progman" or "WorkerW" && ExplorerOwns(foreground,session);
        private sealed class SearchPlan
        {
            internal IntPtr Window,Desktop;
            internal int Process;
            internal long Start;
            internal int SearchMask,DesktopMask;
        }
        // Exactly the observed center column; other probe hits are never dismissed.
        private static SearchPlan ObserveBackgroundSearch(PhysicalReview review)=>PhysicalCoordinates(()=>
        {
            var mode=HostedDesktopNative.Current();var plan=new SearchPlan{Desktop=GetForegroundWindow()};int bit=0;
            string expected=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"SystemApps","MicrosoftWindows.Client.CBS_cw5n1h2txyewy","SearchHost.exe");
            foreach(int x in new[]{1,4,7})foreach(int y in new[]{1,4,7})
            {
                IntPtr root=GetAncestor(WindowFromPoint(new CursorPoint{X=(int)mode.w*x/8,Y=(int)mode.h*y/8}),2);
                string kind=NativeClass(root);
                if(kind is "Progman" or "WorkerW")
                {if(!ExplorerOwns(root,review.SessionId))return null;plan.DesktopMask|=1<<bit;}
                else
                {
                    if(x!=4 || kind!="Windows.UI.Core.CoreWindow" || root==IntPtr.Zero)return null;
                    using var owner=Process.GetProcessById((int)HostedDesktopNative.WindowProcessId(root));
                    if(owner.SessionId!=review.SessionId || !PhysicalDesktopPolicy.SamePath(owner.MainModule.FileName,expected) ||
                        plan.Window!=IntPtr.Zero && plan.Window!=root)return null;
                    plan.Window=root;plan.Process=owner.Id;plan.Start=owner.StartTime.ToUniversalTime().Ticks;plan.SearchMask|=1<<bit;
                }
                bit++;
            }
            return plan.SearchMask==0x38 && plan.DesktopMask==0x1c7?plan:null;
        });
        private static async Task VerifySearchSignature(string path)
        {
            // Fixed protected OS tool, same adapter family as TextPercent. No profile, UI or arbitrary script.
            string tool=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","WindowsPowerShell","v1.0","powershell.exe");
            PhysicalDesktopPolicy.RejectLinks(tool);PhysicalDesktopPolicy.Require(File.Exists(tool),"physical-search-signature-tool");
            var start=new ProcessStartInfo(tool){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            string command="$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';if((Get-AuthenticodeSignature -LiteralPath '"+path.Replace("'","''")+"').Status -eq 'Valid'){'VALID'}else{exit 3}";
            foreach(string value in new[]{"-NoLogo","-NoProfile","-NonInteractive","-Command",command})start.ArgumentList.Add(value);
            using var child=Process.Start(start);var output=child.StandardOutput.ReadToEndAsync();var error=child.StandardError.ReadToEndAsync();
            try
            {
                await Task.WhenAll(new Task[]{output,error,child.WaitForExitAsync()}).WaitAsync(TimeSpan.FromSeconds(10));
                PhysicalDesktopPolicy.Require(child.ExitCode==0 && output.Result.Trim()=="VALID" && error.Result.Length==0,"physical-search-signature");
            }
            finally
            {if(!child.HasExited){try{child.Kill();await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));}catch{}}}
        }
        private static void SearchChild(PhysicalReview review,int childPid,long start)
        {
            using var child=Process.GetProcessById(childPid);
            PhysicalDesktopPolicy.Require(!child.HasExited && child.SessionId==review.SessionId && child.StartTime.ToUniversalTime().Ticks==start &&
                PhysicalDesktopPolicy.SamePath(child.MainModule.FileName,review.DotnetPath),"physical-search-child");
            PhysicalDesktopPolicy.Require(PhysicalOwnedProfile.Verify(review,childPid,start),"physical-search-profile");
        }
        private static bool SearchOwner(SearchPlan plan,PhysicalReview review,string expected)
        {
            try
            {
                using var owner=Process.GetProcessById(plan.Process);
                return !owner.HasExited && owner.SessionId==review.SessionId && owner.StartTime.ToUniversalTime().Ticks==plan.Start &&
                    PhysicalDesktopPolicy.SamePath(owner.MainModule.FileName,expected);
            }catch{return false;}
        }
        private static RecoveryInput RecoveryKey(ushort key,bool up,uint tick)=>new RecoveryInput{Type=1,Key=key,Flags=up?2u:0u,Tick=tick};
        private static uint SearchKeys(IntPtr expectedForeground,uint previous,CursorPoint cursor,bool escape)
        {
            PhysicalDesktopPolicy.Require(expectedForeground!=IntPtr.Zero && GetForegroundWindow()==expectedForeground && InputTick()==previous &&
                KeysIdle() && SameCursor(Cursor(),cursor),"physical-search-input-raced");
            uint tick=unchecked((uint)Environment.TickCount);
            PhysicalDesktopPolicy.Require(tick!=previous,"physical-search-input-clock");
            RecoveryInput[] keys=escape?new[]{RecoveryKey(27,false,tick),RecoveryKey(27,true,tick)}:
                new[]{RecoveryKey(91,false,tick),RecoveryKey(83,false,tick),RecoveryKey(83,true,tick),RecoveryKey(91,true,tick)};
            uint sent=SendInput((uint)keys.Length,keys,40);
            if(sent!=keys.Length)
            {
                // Release only keys this failed batch actually pressed; never a general keyboard reset.
                var release=new List<RecoveryInput>();
                if(escape && sent==1)release.Add(RecoveryKey(27,true,tick));
                if(!escape && sent>=2 && sent<3)release.Add(RecoveryKey(83,true,tick));
                if(!escape && sent>=1 && sent<4)release.Add(RecoveryKey(91,true,tick));
                if(release.Count>0)SendInput((uint)release.Count,release.ToArray(),40);
                throw new PhysicalGuardException("physical-search-input-partial");
            }
            return tick;
        }
        // No recovery in admission, scale changes, capture, input fixtures, or general cleanup.
        // Caller permits this only after a verified Explorer replacement, once per restart.
        public static async Task<bool> TryRecoverSearchHost(PhysicalReview review,int childPid,long childStart,bool afterExplorerRestart,
            Func<bool> outsideCaptureAndInput,Action<object> observed)
        {
            if(!review.AllowSearchHostRecovery || review.Scenario!="DesktopTransitions")return false;
            SearchPlan plan=null;string stage="probe";var clock=Stopwatch.StartNew();bool opened=false,escaped=false;
            try
            {
                plan=ObserveBackgroundSearch(review);if(plan==null)return false;stage="candidate";
                PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow);
                PhysicalDesktopPolicy.ValidateConsole(review,ReadIdentity(),false,false);
                SearchChild(review,childPid,childStart);
                string expected=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"SystemApps","MicrosoftWindows.Client.CBS_cw5n1h2txyewy","SearchHost.exe");
                PhysicalDesktopPolicy.RejectLinks(expected);
                // Keep the exact verified image protected against write/delete throughout the action.
                using var image=new FileStream(expected,FileMode.Open,FileAccess.Read,FileShare.Read);
                CursorPoint cursor=Cursor();uint last=InputTick();
                PhysicalDesktopPolicy.Require(KeysIdle() && unchecked((uint)Environment.TickCount-last)>=250,"physical-search-input-busy");
                stage="signature";await VerifySearchSignature(expected);await Task.Delay(250);
                var fresh=ObserveBackgroundSearch(review);
                bool same=fresh!=null && fresh.Window==plan.Window && fresh.Process==plan.Process && fresh.Start==plan.Start && fresh.Desktop==plan.Desktop;
                var state=ReadLiveThemeObservation(review,childPid,childStart);
                var proof=new SearchHostRecoveryState{AfterExplorerRestart=afterExplorerRestart,OutsideCaptureAndInput=outsideCaptureAndInput?.Invoke()==true,
                    OwnedChild=true,ExactSignedSearchHost=SearchOwner(plan,review,expected),SearchSameSession=true,
                    ExpectedForeground=same && GetForegroundWindow()==plan.Desktop && DesktopForeground(plan.Desktop,review.SessionId),
                    NoUserInput=InputTick()==last && unchecked((uint)Environment.TickCount-last)>=250 && KeysIdle(),
                    PointerUnchanged=SameCursor(Cursor(),cursor),SearchBackground=GetForegroundWindow()!=plan.Window,SearchProbeMask=plan.SearchMask,DesktopProbeMask=plan.DesktopMask};
                stage="before-open";PhysicalDesktopPolicy.Require(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof),"physical-search-open-guard");
                SearchChild(review,childPid,childStart);
                uint own=SearchKeys(plan.Desktop,last,cursor,false);opened=true;stage="await-search";
                var end=DateTime.UtcNow.AddSeconds(6);IntPtr foreground;
                do
                {
                    await Task.Delay(50);uint input=InputTick();
                    PhysicalDesktopPolicy.Require((input==last || input==own) && SameCursor(Cursor(),cursor),"physical-search-user-input");
                    foreground=GetForegroundWindow();
                    if(foreground!=IntPtr.Zero && HostedDesktopNative.WindowProcessId(foreground)==plan.Process)break;
                    PhysicalDesktopPolicy.Require(foreground==plan.Desktop,"physical-search-foreign-foreground");
                }while(DateTime.UtcNow<end);
                PhysicalDesktopPolicy.ValidateConsole(review,ReadIdentity(),false,false);SearchChild(review,childPid,childStart);
                PhysicalDesktopPolicy.Require(SearchOwner(plan,review,expected) && foreground!=IntPtr.Zero &&
                    HostedDesktopNative.WindowProcessId(foreground)==plan.Process && NativeClass(foreground)=="Windows.UI.Core.CoreWindow","physical-search-opened-owner");
                // Ignore only this verified exact foreground during the next strict enumeration.
                // All other windows, including other Search windows, retain the original classifier.
                state=ReadContextCore(childPid,foreground,plan.Process);state.OwnedSyntheticProfile=PhysicalOwnedProfile.Verify(review,childPid,childStart);
                PhysicalDesktopPolicy.Require(SearchOwner(plan,review,expected) && HostedDesktopNative.WindowProcessId(foreground)==plan.Process && NativeClass(foreground)=="Windows.UI.Core.CoreWindow","physical-search-close-owner-raced");
                proof.OutsideCaptureAndInput=outsideCaptureAndInput?.Invoke()==true;
                proof.ExpectedForeground=GetForegroundWindow()==foreground;proof.NoUserInput=InputTick()==own && KeysIdle();
                proof.PointerUnchanged=SameCursor(Cursor(),cursor);proof.SearchBackground=false;proof.OpenedByThisAttempt=true;proof.Attempt=1;
                stage="before-escape";PhysicalDesktopPolicy.Require(PhysicalDesktopPolicy.CanCloseRecoveredSearchHost(review,state,proof),"physical-search-close-guard");
                uint closed=SearchKeys(foreground,own,cursor,true);escaped=true;stage="await-clean";
                end=DateTime.UtcNow.AddSeconds(8);int stable=0;
                do
                {
                    await Task.Delay(100);
                    PhysicalDesktopPolicy.Require(InputTick()==closed && KeysIdle() && SameCursor(Cursor(),cursor),"physical-search-user-input");
                    state=ReadLiveThemeObservation(review,childPid,childStart);
                    bool clean=state.Explorer && state.TaskbarVisible && state.TaskbarUnoccluded && !state.UnrelatedWindows && !state.OtherApplication &&
                        (state.DesktopUnoccluded || state.DesktopClearExceptOwnedEdgeBars) && DesktopForeground(GetForegroundWindow(),review.SessionId);
                    stable=clean?stable+1:0;if(stable>=2)break;
                }while(DateTime.UtcNow<end);
                PhysicalDesktopPolicy.Require(stable>=2,"physical-search-not-clean-after");
                PhysicalDesktopPolicy.ValidateLiveConsole(review,state);
                observed?.Invoke(new{attempt=1,stage="clean-after",opened,escaped,searchProbeCount=3,desktopProbeCount=6,elapsedMs=clock.ElapsedMilliseconds,restoredExplorerDesktopFocus=true});
                return true;
            }
            catch(Exception error)
            {
                observed?.Invoke(new{attempt=1,stage,opened,escaped,outcome="failed-closed",code=error is PhysicalGuardException?error.Message:"physical-search-observation-failed",elapsedMs=clock.ElapsedMilliseconds});
                throw;
            }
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
