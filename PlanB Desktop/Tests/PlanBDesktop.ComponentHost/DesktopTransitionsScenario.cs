// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Taskbar;
using PlanBDesktop.Taskbar.SupportingClasses;
using ManagedShell.AppBar;
using System.Runtime.InteropServices;
using PlanBDesktop.Tests.Fixtures;
using PlanBDesktop.Testing.Physical;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using ManagedShell.WindowsTasks;

namespace PlanBDesktop.Testing
{
    internal static class DesktopTransitionsScenario
    {
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x,int y);
        [DllImport("user32.dll")] private static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetDpiAwarenessContextForProcess(IntPtr process);
        [DllImport("user32.dll")] private static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool AreDpiAwarenessContextsEqual(IntPtr left,IntPtr right);
        internal static IntPtr EnterDpiContext()
        {
            IntPtr previous=HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            PhysicalDesktopPolicy.Require(previous!=IntPtr.Zero && AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(),new IntPtr(-4)),"transition-dispatcher-pmv2-before-wpf");
            return previous;
        }
        internal static object DpiAwareness(IntPtr window=default)
        {
            using var self=Process.GetCurrentProcess();
            return new{processAwareness=GetAwarenessFromDpiAwarenessContext(GetDpiAwarenessContextForProcess(self.Handle)),
                dispatcherPmV2=AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(),new IntPtr(-4)),
                windowPmV2=window!=IntPtr.Zero && AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(window),new IntPtr(-4))};
        }
        internal static void RestoreDpiContext(IntPtr previous)
        {
            HostedDesktopNative.SetThreadDpiAwarenessContext(previous);
            PhysicalDesktopPolicy.Require(AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(),previous),"transition-dispatcher-dpi-restore");
        }
        private sealed class PreviewAudit { public int Registers,Peeks; }
        private sealed class SuppressedNative(ITaskPreviewNative native,PreviewAudit audit):ITaskPreviewNative
        {
            public IntPtr Register(IntPtr destination,IntPtr source){audit.Registers++;throw new InvalidOperationException("transition-prohibited-thumbnail-register");}
            public void Unregister(IntPtr thumbnail)=>native.Unregister(thumbnail);
            public void Refresh(IntPtr thumbnail)=>native.Refresh(thumbnail);
            public void Peek(bool enabled,IntPtr source,IntPtr taskbar){if(enabled){audit.Peeks++;throw new InvalidOperationException("transition-prohibited-peek");}native.Peek(false,source,taskbar);}
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject
        {if(root is T value)yield return value;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Descendants<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
        private const string Combined = "schema=1\n[[bar]]\nid='integrated'\nreplaces=['menubar','taskbar']\nsize=48\nleft=['programs','quicklaunch']\ncenter=['windows']\nright=['clock','task-list']\n";
        internal static async Task Run(Dictionary<string,string> options, System.Windows.Application app, IHost host, Settings settings,
            ShellManagerService shell, WindowManager manager, DesktopConfigurationService coordinator, HorizontalBarWindowService layout,
            List<ApplicationWindow> members, Dictionary<string,byte[]> preserved, string config, Dictionary<string,object> report, List<string> checks)
        {
            var review = PhysicalDesktopPolicy.ReadReview(options["physical-review"], options["physical-review-sha256"]);
            string output = options["output-directory"], parent = Path.GetDirectoryName(output), desktop = Path.Combine(config,"desktop.toml"), scale = review.Scale;
            using var self = Process.GetCurrentProcess(); long started = self.StartTime.ToUniversalTime().Ticks;
            var states = new List<object>(); var restarts = new List<object>(); var restartStates=new List<object>(); var dpiEvents = new List<object>();
            report["transitionStates"] = states; report["restart"] = restarts;report["explorerRestartStates"]=restartStates; report["dpiEvents"] = dpiEvents;
            var searchRecoveries=new List<object>();report["searchHostRecoveries"]=searchRecoveries;
            report["allowSearchHostRecovery"]=review.AllowSearchHostRecovery;
            var runtime = host.Services.GetRequiredService<TaskWidgetRuntime>();
            string stage = "start"; int callbacks = 0,actualDpiChanges=0; var subscribed=new HashSet<Window>();
            void Require(bool good,string id) { stage=id;report["transitionStage"]=id;if(!good)throw new InvalidOperationException(id);checks.Add(id); }
            void Observe(string phase)
            {
                states.Add(new {phase,at=DateTime.UtcNow.ToString("o"),process=self.Id,callbackCount=callbacks,
                    bars=manager.ConfigurationWindows.Select(w=>new {handle=w.Handle.ToInt64(),role=w is HorizontalBarWindow?"combined":w.IsConfigurationMenuBar?"menubar":"taskbar",dpi=HostedDesktopNative.GetDpiForWindow(w.Handle),w.IsVisible,wpfDpi=VisualTreeHelper.GetDpi(w).PixelsPerInchX,awareness=DpiAwareness(w.Handle),bounds=HostedDesktopNative.WindowBounds(w.Handle),mode=(int)w.AppBarMode}).ToArray(),
                    normal=shell.ShellManager.AppBarManager.AppBars.Select(w=>w.Handle.ToInt64()).ToArray(),autoHide=shell.ShellManager.AppBarManager.AutoHideBars.Count,overlap=shell.ShellManager.AppBarManager.OverlappingBars.Count,
                    runtime.Geometry.TargetCount,runtime.Geometry.ClaimCount,handlers=members.Select(TaskWidgetsScenario.BoundsSubscriberCount).ToArray(),
                    diagnostic=coordinator.Diagnostic,workArea=HostedDesktopNative.WorkArea(),explorerHidden=shell.ShellManager.ExplorerHelper.HideExplorerTaskbar,
                    explorerUnoccluded=HostedDesktopNative.TaskbarUnoccluded(),textPercent=PhysicalDesktopNative.TextPercent()});
            }
            async Task Until(Func<bool> ready,string id,int seconds=20,Func<Task> whileWaiting=null)
            {
                stage=id;report["transitionStage"]=id;var end=DateTime.UtcNow.AddSeconds(seconds);
                while(!ready())
                {
                    string abort=Path.Combine(parent,"desktop-transitions-abort.json");
                    if(File.Exists(abort)) {PhysicalDesktopPolicy.RejectLinks(abort);using var d=JsonDocument.Parse(File.ReadAllBytes(abort));PhysicalDesktopPolicy.Require(d.RootElement.GetProperty("reviewDigest").GetString()==review.Digest && d.RootElement.GetProperty("pid").GetInt32()==self.Id,"physical-transition-abort-identity");throw new OperationCanceledException("owned wrapper abort");}
                    if(DateTime.UtcNow>=end){Observe("timeout-"+id);throw new TimeoutException(id);}if(whileWaiting!=null)await whileWaiting();await Task.Delay(50);
                }
                checks.Add(id);
            }
            bool Owners(int count) => manager.ConfigurationWindows.Count==count && manager.ConfigurationWindows.All(w=>w.IsVisible && w.Handle!=IntPtr.Zero) &&
                shell.ShellManager.AppBarManager.AppBars.Count==count && shell.ShellManager.AppBarManager.AutoHideBars.Count==0 && shell.ShellManager.AppBarManager.OverlappingBars.Count==0 &&
                manager.ConfigurationWindows.Select(w=>w.Handle).ToHashSet().SetEquals(shell.ShellManager.AppBarManager.AppBars.Select(w=>w.Handle)) &&
                runtime.Geometry.TargetCount==5 && runtime.Geometry.ClaimCount==5 && members.All(m=>TaskWidgetsScenario.BoundsSubscriberCount(m)==1);
            async Task RestoreExplorer(string phase,bool afterExplorerRestart=false)
            {
                Observe(phase+"-before-explorer-restore");
                shell.ShellManager.ExplorerHelper.HideExplorerTaskbar=false;
                int stable=0;string previous=null;bool recoveredSearch=false;
                async Task RecoverSearch()
                {
                    if(!review.AllowSearchHostRecovery || !afterExplorerRestart || recoveredSearch)return;
                    recoveredSearch=await PhysicalDesktopNative.TryRecoverSearchHost(review,self.Id,started,true,
                        ()=>manager.ConfigurationWindows.All(w=>!w.IsConfigurationPopupOpen),
                        value=>{if(searchRecoveries.Count<6)searchRecoveries.Add(new{phase,state=value});});
                }
                await Until(()=>
                {
                    var explorer=HostedDesktopNative.ExplorerTaskbar();
                    bool ready=!shell.ShellManager.ExplorerHelper.HideExplorerTaskbar && explorer!=IntPtr.Zero && HostedDesktopNative.IsWindowVisible(explorer) &&
                        HostedDesktopNative.TaskbarUnoccluded() && PhysicalDesktopNative.DesktopClearExceptOwnedEdgeBars(self.Id) && Owners(manager.ConfigurationWindows.Count);
                    string current=JsonSerializer.Serialize(new{workArea=HostedDesktopNative.WorkArea(),bars=manager.ConfigurationWindows.Select(w=>HostedDesktopNative.WindowBounds(w.Handle)).ToArray()});
                    stable=ready?(previous==current?stable+1:1):0;previous=current;return stable>=3;
                },phase+"-visible-unoccluded-explorer-and-workarea-settled",20,afterExplorerRestart?RecoverSearch:null);
                PhysicalOwnedProfile.Verify(review,self.Id,started);Observe(phase);
            }
            void Marker(string name)
            {
                string path=Path.Combine(parent,name+".json");PhysicalDesktopPolicy.RejectLinks(path);
                using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                JsonSerializer.Serialize(stream,new {reviewDigest=review.Digest,pid=self.Id,startTicksUtc=started});
            }
            async Task Reload(string text,int count,string name)
            {
                if(text==null)File.Delete(desktop);else File.WriteAllText(desktop,text);
                var result=await coordinator.ReloadRequestedAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
                report["reload-"+name]=result;
                await Until(()=>coordinator.Diagnostic==null && Owners(count) && (text==null?!BarConfigurationState.IsExplicit:BarConfigurationState.Current?.ContentIdentity==Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))),name+"-coherent-owners");
                foreach(var window in manager.ConfigurationWindows) if(subscribed.Add(window))window.DpiChanged+=DpiChanged;
                Require(manager.ConfigurationWindows.All(w=>AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(w.Handle),new IntPtr(-4))),name+"-actual-native-windows-pmv2");
                await RestoreExplorer(name+"-ready");
            }
            void DpiChanged(object sender,DpiChangedEventArgs e)
            {
                if(e.OldDpi.PixelsPerInchX!=e.NewDpi.PixelsPerInchX)actualDpiChanges++;
                dpiEvents.Add(new{phase=stage,handle=new WindowInteropHelper((Window)sender).Handle.ToInt64(),oldDpi=e.OldDpi.PixelsPerInchX,newDpi=e.NewDpi.PixelsPerInchX});
                report["actualDpiChanges"]=actualDpiChanges;
            }
            void TaskbarCreated(object sender,EventArgs e){callbacks++;}
            manager.TaskbarCreated+=TaskbarCreated;
            TaskbarWidgets TaskView(PlanBAppBarWindow window) => window is HorizontalBarWindow horizontal
                ?(TaskbarWidgets)typeof(TaskBarPresentation).GetField("view",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(typeof(HorizontalBarWindow).GetField("task",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(horizontal))
                :(TaskbarWidgets)((PlanBDesktop.Taskbar.Taskbar)window).FindName("TaskWidgets");
            async Task CheckSurfaces(string phase)
            {
                var taskWindow=manager.ConfigurationWindows.First(w=>!w.IsConfigurationMenuBar || w is HorizontalBarWindow);
                var view=TaskView(taskWindow);
                bool Geometry()
                {
                    var area=HostedDesktopNative.WorkArea();
                    foreach(var window in manager.ConfigurationWindows)
                    {
                        var bounds=HostedDesktopNative.WindowBounds(window.Handle);
                        if(bounds[2]<=bounds[0] || bounds[3]<=bounds[1])return false;
                        int edge=(int)window.AppBarEdge;
                        if(window.AppBarMode!=AppBarMode.Normal || area[edge]!=(edge is 0 or 1?bounds[edge+2]:bounds[edge-2]))return false;
                    }
                    foreach(var member in members.Where(m=>m.Handle!=IntPtr.Zero))
                    {
                        var button=Descendants<TaskButton>(view.Windows).SingleOrDefault(b=>b.IsVisible && b.WindowGroup?.Contains(member)==true);
                        if(button?.IsLoaded!=true || button.ActualWidth<=0 || button.ActualHeight<=0)return false;
                        var a=button.PointToScreen(new Point());var b=button.PointToScreen(new Point(button.ActualWidth,button.ActualHeight));var native=TaskWidgetsScenario.Query(member);
                        if(native.Left!=(short)a.X || native.Top!=(short)a.Y || native.Right!=(short)b.X || native.Bottom!=(short)b.Y)return false;
                    }
                    return true;
                }
                int stable=0;string prior=null;
                await Until(()=>{bool valid=Owners(manager.ConfigurationWindows.Count) && Geometry();string now=JsonSerializer.Serialize(new{area=HostedDesktopNative.WorkArea(),bars=manager.ConfigurationWindows.Select(w=>HostedDesktopNative.WindowBounds(w.Handle)).ToArray(),queries=members.Where(m=>m.Handle!=IntPtr.Zero).Select(TaskWidgetsScenario.Query).ToArray()});stable=valid && now==prior?stable+1:valid?1:0;prior=now;return stable>=3;},phase+"-measured-reservation-and-task-geometry");
                await PhysicalInputFixture.Acquire(taskWindow,checks,states);
                Require(view.ListButton.Focus(),phase+"-task-access-focus");view.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty,true);view.ListButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Until(()=>view.Popup.IsOpen && view.PopupList.Items.Count==members.Count && view.Popup.Child.IsVisible,phase+"-task-popup-visible");
                IntPtr popupHandle=((HwndSource)PresentationSource.FromVisual(view.Popup.Child)).Handle;
                var taskUia=await Task.Run(()=>AutomationElement.FromHandle(popupHandle).FindAll(TreeScope.Subtree,System.Windows.Automation.Condition.TrueCondition).Cast<AutomationElement>().Select(element=>{var row=element.Current;if(row.ProcessId!=self.Id)throw new InvalidOperationException("transition-foreign-popup-uia");return new ProgramsRecoveryScenario.UiaValue(row.Name,row.HelpText,row.AutomationId,row.ControlType.ProgrammaticName,row.IsEnabled,row.IsOffscreen,row.HasKeyboardFocus);}).ToList()).WaitAsync(TimeSpan.FromSeconds(15));
                Require(AppNamePrivacyFixtures.FindLeaks(taskUia.Select(r=>r.Name+" "+r.Help)).Count==0 && !taskUia.Any(r=>r.Name.Contains("classic-one") || r.Name.Contains("classic-two")),phase+"-task-popup-uia-private");
                view.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty,false);await Until(()=>!view.Popup.IsOpen,phase+"-task-popup-closed");
                var navigation=manager.ConfigurationWindows.First(w=>w.IsConfigurationMenuBar);
                await PhysicalInputFixture.Acquire(navigation,checks,states);
                Require(navigation.ToggleNavigation(true),phase+"-programs-command-available");
                MenuItem open=null;
                await Until(()=>{open=Descendants<MenuItem>(navigation).FirstOrDefault(m=>m.IsSubmenuOpen && m.IsVisible);return open!=null && open.Items.Count>0 && navigation.IsConfigurationPopupOpen;},phase+"-programs-menu-actually-visible");
                open.SetCurrentValue(MenuItem.IsSubmenuOpenProperty,false);await Until(()=>!navigation.IsConfigurationPopupOpen,phase+"-programs-menu-closed");
                int grouping=settings.TaskbarGroupingStyle;var pointer=PhysicalDesktopNative.Cursor();var audit=new PreviewAudit();
                try
                {
                    settings.TaskbarGroupingStyle=2;
                    await Until(()=>Descendants<TaskButton>(view.Windows).Any(b=>b.IsLoaded && b.IsVisible && b.WindowGroup?.Contains(members[0])==true && b.WindowGroup.Count>=2),phase+"-group-hover-ready");
                    var group=Descendants<TaskButton>(view.Windows).Single(b=>b.IsVisible && b.WindowGroup?.Contains(members[0])==true);
                    group.PreviewNativeDecorator=native=>new SuppressedNative(native,audit);
                    await PhysicalInputFixture.Acquire(taskWindow,checks,states);
                    async Task Move(FrameworkElement element)
                    {
                        await ComponentScenario.Present(taskWindow);var point=element.PointToScreen(new Point(element.ActualWidth/2,element.ActualHeight/2));
                        Require(element.IsLoaded && element.IsVisible && element.IsArrangeValid && HostedDesktopNative.OwnsPoint(taskWindow.Handle,(int)point.X,(int)point.Y),phase+"-owned-hover-target");
                        Require(SetCursorPos((int)point.X,(int)point.Y),phase+"-native-pointer-moved");
                    }
                    await Move(view.ListButton);await Until(()=>!group.IsMouseOver,phase+"-pointer-left-group");
                    Require(!settings.EnableTaskbarThumbnails,phase+"-global-thumbnail-preference-disabled");
                    await Move((FrameworkElement)group.FindName("btn"));
                    await Until(()=>group.IsMouseOver && group.ThumbWindow?.IsVisible==true,phase+"-production-hover-caption-visible");
                    Require(ReferenceEquals(group.ThumbWindow.Owner,taskWindow) && !group.ThumbWindow.ShowThumbnails && Descendants<DwmThumbnail>(group.ThumbWindow).All(t=>!t.IsRegistered) && audit.Registers==0 && audit.Peeks==0,phase+"-production-hover-suppresses-native-pixels");
                    var uia=await ProgramsRecoveryScenario.Uia(group.ThumbWindow);
                    Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(r=>r.Name+" "+r.Help)).Count==0 && !uia.Any(r=>r.Name.Contains("classic-one") || r.Name.Contains("classic-two")) && uia.Any(r=>r.Name.StartsWith("Draw",StringComparison.Ordinal)),phase+"-hover-caption-safe-uia");
                    states.Add(new{phase,previewRegisters=audit.Registers,previewPeekStarts=audit.Peeks,captionRows=Descendants<TaskThumbnail>(group.ThumbWindow).Count()});
                }
                finally
                {
                    foreach(var button in Descendants<TaskButton>(view.Windows).ToArray()){button.ThumbWindow?.Close();button.ThumbWindow=null;button.PreviewNativeDecorator=null;}
                    settings.TaskbarGroupingStyle=grouping;PhysicalDesktopNative.RestoreCursor(review,pointer);
                }
                // Restoring grouping is a production configuration transaction.
                // It can temporarily release geometry and recompute Explorer's
                // replacement visibility after the hover audit has returned.
                int restoredCount=manager.ConfigurationWindows.Count,restoredStable=0;
                await Until(()=>{bool ready=settings.TaskbarGroupingStyle==grouping && Owners(restoredCount);restoredStable=ready?restoredStable+1:0;return restoredStable>=3;},phase+"-grouping-restore-native-owners-settled");
                Require(!settings.EnableTaskbarThumbnails,phase+"-preview-preference-retained");Observe(phase+"-surfaces-verified");
            }
            async Task Capture(string name,int dpi,string suffix)
            {
                foreach(var window in manager.ConfigurationWindows.ToArray())
                {
                    string role=window is HorizontalBarWindow?"combined":window.IsConfigurationMenuBar?"menubar":"taskbar";
                    await PhysicalInputFixture.Acquire(window,checks,states);await ComponentScenario.Present(window);
                    var uia=await ProgramsRecoveryScenario.Uia(window);
                    Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(r=>r.Name+" "+r.Help)).Count==0 && !uia.Any(r=>(r.Name+" "+r.Help).Contains("classic-one") || (r.Name+" "+r.Help).Contains("classic-two")),name+"-"+role+"-uia-safe"+suffix);
                    string prefix="desktop-transitions-"+name+"-"+role+suffix+"-"+scale;
                    File.WriteAllText(Path.Combine(output,prefix+".uia.json"),JsonSerializer.Serialize(uia));
                    var captureOptions=new Dictionary<string,string>(options){["expected-dpi"]=dpi.ToString(System.Globalization.CultureInfo.InvariantCulture)};
                    var surface=window is HorizontalBarWindow horizontal?horizontal.Surface:(FrameworkElement)window.Content;
                    stage="capture-"+prefix;report["transitionStage"]=stage;
                    // Match the integrated fixture: visibility is restored after
                    // all preceding policy edits, directly at each capture boundary.
                    await RestoreExplorer("capture-"+prefix);
                    await ComponentScenario.Present(window);
                    report[prefix+"SourceState"]=new{geometryTargets=runtime.Geometry.TargetCount,geometryClaims=runtime.Geometry.ClaimCount,handlers=members.Select(TaskWidgetsScenario.BoundsSubscriberCount).ToArray(),explorerHidden=shell.ShellManager.ExplorerHelper.HideExplorerTaskbar,taskbarUnoccluded=HostedDesktopNative.TaskbarUnoccluded(),workArea=HostedDesktopNative.WorkArea()};
                    stage="capture-"+prefix;report["transitionStage"]=stage;
                    report[prefix]=await TaskSurfaceCapture.Capture(window,surface,false,output,prefix+".png",captureOptions);
                    if(name=="combined" && suffix=="")
                    {File.Copy(Path.Combine(output,prefix+".png"),Path.Combine(output,"desktop-transitions-"+scale+".png"),true);File.WriteAllText(Path.Combine(output,"desktop-transitions-"+scale+".uia.json"),JsonSerializer.Serialize(uia));}
                }
            }
            try
            {
                foreach(string name in new[]{"default","combined","recovered"})
                {
                    if(name=="default")await Reload(null,2,name);
                    else if(name=="combined")await Reload(Combined,1,name);
                    else
                    {
                        var handles=manager.ConfigurationWindows.Select(w=>w.Handle).ToArray();
                        File.WriteAllText(desktop,"schema=1\n[[bar]]\nsize='invalid'\n");await coordinator.ReloadAsync();
                        await Until(()=>coordinator.Diagnostic?.Code=="invalid-or-duplicate-bar-id","recovery-located-diagnostic");
                        Require(manager.ConfigurationWindows.Select(w=>w.Handle).SequenceEqual(handles),"invalid-layout-retains-known-good-native-windows");
                        await Reload(null,2,name);report["recoveredMeaning"]="Invalid layout rejected without rewriting; removal restores lower-layer default bars, not installed recovery mode.";
                    }
                    int count=name=="combined"?1:2;string prefix="desktop-transitions-"+name;
                    await CheckSurfaces(name+"-before-dpi");await Capture(name,PhysicalDesktopPolicy.Target(scale).Dpi, "-before");
                    await RestoreExplorer(name+"-before-dpi");Marker(prefix+"-ready");
                    int away=review.Scale=="Low"?120:96,awayText=review.Scale=="Low"?125:100;
                    await Until(()=>File.Exists(Path.Combine(parent,prefix+"-away.json")) && Owners(count) && manager.ConfigurationWindows.All(w=>HostedDesktopNative.GetDpiForWindow(w.Handle)==away && Math.Abs(VisualTreeHelper.GetDpi(w).PixelsPerInchX-away)<0.1) && PhysicalDesktopNative.TextPercent()==awayText,name+"-native-and-wpf-dpi-away",150);
                    Require(Environment.ProcessId==self.Id,name+"-same-process-away");Observe(name+"-dpi-away");
                    await RestoreExplorer(name+"-away-stable");await CheckSurfaces(name+"-dpi-away");await Capture(name,away,"-away");Marker(prefix+"-return-ready");
                    int target=PhysicalDesktopPolicy.Target(scale).Dpi;
                    await Until(()=>File.Exists(Path.Combine(parent,prefix+"-restored.json")) && Owners(count) && manager.ConfigurationWindows.All(w=>HostedDesktopNative.GetDpiForWindow(w.Handle)==target && Math.Abs(VisualTreeHelper.GetDpi(w).PixelsPerInchX-target)<0.1) && PhysicalDesktopNative.TextPercent()==PhysicalDesktopPolicy.Target(scale).TextPercent,name+"-native-and-wpf-dpi-restored",150);
                    await RestoreExplorer(name+"-restored-stable");await CheckSurfaces(name+"-dpi-restored");
                    for(int cycle=0;cycle<2;cycle++)
                    {
                        int before=callbacks;stage=name+"-explorer-restart-"+cycle;report["transitionStage"]=stage;
                        await RestoreExplorer(name+"-before-explorer-restart-"+cycle);
                        var receipt=await TraySettingsNamesScenario.RestartExplorer(value=>{if(restartStates.Count<96)restartStates.Add(new{layout=name,cycle,state=value});},async()=>
                        {
                            await Until(()=>callbacks>before && Owners(count),name+"-replacement-native-presentation-ready-"+cycle);
                            await RestoreExplorer(name+"-replacement-presentation-settled-"+cycle,true);
                        });restarts.Add(new {layout=name,cycle,receipt});
                        await Until(()=>callbacks>before && Owners(count),name+"-native-registration-renewed-"+cycle);
                        await RestoreExplorer(name+"-explorer-restored-"+cycle);
                        await CheckSurfaces(name+"-explorer-restored-"+cycle);
                    }
                    await RestoreExplorer(name+"-before-final-capture");await Capture(name,target,"");Observe(name+"-completed");
                }
                Require(dpiEvents.Count>=6 && actualDpiChanges>=6,"real-dpi-events-observed");
                Require(preserved.All(p=>File.ReadAllBytes(p.Key).SequenceEqual(p.Value)),"transition-synthetic-profile-bytes-preserved");
                Require(PhysicalOwnedProfile.Verify(review,self.Id,started),"transition-owned-profile-verified");
                report["transitionCoverage"]="One approved physical console; three layouts each with actual same-process DPI away/back and two actual Explorer restarts. No docking, RDP, sign-in or installed recovery.";
            }
            finally
            {
                manager.TaskbarCreated-=TaskbarCreated;foreach(var window in subscribed)window.DpiChanged-=DpiChanged;
                Observe("transition-final-state");
            }
        }
    }
}
