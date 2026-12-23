// SPDX-License-Identifier: GPL-3.0-or-later
// Never referenced by shipping projects. DesktopWatchScenario copies this into
// a disposable source clone, attaches it to DEBUG startup, and restores sources.
#if DEBUG
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.Services;
using CairoDesktop.Infrastructure.ObjectModel;
using CairoDesktop.Testing.Physical;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CairoDesktop.Taskbar;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
namespace CairoDesktop.Testing
{
    internal static class DesktopWatchProbe
    {
        private static System.Collections.Generic.IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {if(root is T value)yield return value;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
        internal static void Attach(CairoApplication app)
        {
            string control=Environment.GetEnvironmentVariable("PLANB_PHYSICAL_WATCH_CONTROL");
            if(string.IsNullOrEmpty(control))return;
            bool busy=false;int revision=-1;
            var progressSamples=new System.Collections.Generic.Dictionary<int,System.Collections.Generic.List<object>>();
            var progressWritten=new System.Collections.Generic.Dictionary<int,DateTime>();
            var mismatchAttempts=new System.Collections.Generic.Dictionary<int,int>();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
            timer.Tick+=async(_,_)=>
            {
                if(busy||app.IsShuttingDown)return;
                busy=true;string phase="unread",stage="control-read";object lastState=null,bootstrapReload=null;Action failureSnapshot=()=>{};string snapshotFailure=null;
                try
                {
                    PhysicalDesktopPolicy.RejectLinks(control);
                    using var document=JsonDocument.Parse(File.ReadAllBytes(control));var request=document.RootElement;
                    int next=request.GetProperty("revision").GetInt32();if(next==revision)return;revision=next;
                    phase=request.GetProperty("phase").GetString();stage="review-read";
                    PhysicalDesktopPolicy.Require(new[]{"initial","xaml","csharp","compiler-error","repaired","config"}.Contains(phase,StringComparer.Ordinal),"watch-probe-phase");
                    var review=PhysicalDesktopPolicy.ReadReview(request.GetProperty("reviewFile").GetString(),request.GetProperty("reviewDigest").GetString());
                    PhysicalDesktopPolicy.Require(review.Scenario=="DesktopWatch" && PhysicalDesktopPolicy.SamePath(control,Path.Combine(review.OutputDirectory,"component","watch-control.json")),"watch-probe-control");
                    stage="controller-identity";
                    using var controller=Process.GetProcessById(request.GetProperty("controllerPid").GetInt32());
                    PhysicalDesktopPolicy.Require(!controller.HasExited && controller.SessionId==review.SessionId && controller.StartTime.ToUniversalTime().Ticks==request.GetProperty("controllerStartTicksUtc").GetInt64() && PhysicalDesktopPolicy.SamePath(controller.MainModule.FileName,review.DotnetPath),"watch-probe-controller");
                    stage="watcher-identity";
                    using var watcher=Process.GetProcessById(request.GetProperty("watcherPid").GetInt32());
                    PhysicalDesktopPolicy.Require(!watcher.HasExited && watcher.SessionId==review.SessionId && watcher.StartTime.ToUniversalTime().Ticks==request.GetProperty("watcherStartTicksUtc").GetInt64() && PhysicalDesktopPolicy.SamePath(watcher.MainModule.FileName,review.PwshPath),"watch-probe-watcher");
                    stage="application-identity";
                    using var self=Process.GetCurrentProcess();
                    string clone=PhysicalDesktopPolicy.Within(review.Workspace,"artifacts/physical-watch/"+review.RunId+"/source");
                    PhysicalDesktopPolicy.Require(self.MainModule.FileName.StartsWith(Path.Combine(clone,"artifacts","watch")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(self.MainModule.FileName)=="CairoDesktop.exe","watch-probe-executable");
                    stage="owned-profile-verify";PhysicalOwnedProfile.Verify(review,controller.Id,controller.StartTime.ToUniversalTime().Ticks,true);
                    void Progress(object detail,bool force=false)
                    {
                        if(!force && progressWritten.TryGetValue(revision,out var last) && DateTime.UtcNow-last<TimeSpan.FromSeconds(1))return;
                        progressWritten[revision]=DateTime.UtcNow;
                        if(!progressSamples.TryGetValue(revision,out var samples))progressSamples[revision]=samples=new();
                        object sample=new{at=DateTime.UtcNow.ToString("o"),stage,detail};if(samples.Count<8)samples.Add(sample);else samples[7]=sample;
                        string module=typeof(CairoDesktop.MenuBar.MenuBar).Assembly.Location;
                        PhysicalDesktopPolicy.RejectLinks(module);
                        PhysicalDesktopPolicy.Require(module.StartsWith(Path.Combine(clone,"artifacts","watch")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"watch-loaded-menu-module-scope");
                        string path=Path.Combine(Path.GetDirectoryName(control),"watch-progress-"+revision+"-"+self.Id+".json");
                        var value=new{status="waiting",phase,revision,pid=self.Id,startTicksUtc=self.StartTime.ToUniversalTime().Ticks,stage,
                            mismatchAttempts=mismatchAttempts.GetValueOrDefault(revision),samples,
                            menuAssemblySha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(module))),
                            menuSourceSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(clone,"Cairo Desktop","CairoDesktop.MenuBar","MenuBar.xaml"))))};
                        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(value));File.Move(path+".tmp",path,true);
                    }
                    if(!progressSamples.ContainsKey(revision))Progress(new{kind="probe-attached",dispatcherAccess=app.Dispatcher.CheckAccess()},true);
                    stage="resolve-window-manager-interface";
                    var windows=app.Host.Services.GetRequiredService<IWindowManager>() as WindowManager;
                    PhysicalDesktopPolicy.Require(windows!=null && ReferenceEquals(windows,app.Host.Services.GetRequiredService<IWindowManager>()),"watch-production-window-manager-singleton");
                    stage="resolve-shell-manager";var shell=app.Host.Services.GetRequiredService<ShellManagerService>();
                    stage="resolve-configuration-service";var coordinator=app.Host.Services.GetRequiredService<DesktopConfigurationService>();
                    void Observe()
                    {
                        lastState=new{stage,dispatcherAccess=app.Dispatcher.CheckAccess(),barCount=windows.ConfigurationWindows.Count,
                            bars=windows.ConfigurationWindows.Select(w=>new{handle=w.Handle.ToInt64(),w.IsVisible,bounds=w.Handle==IntPtr.Zero?null:HostedDesktopNative.WindowBounds(w.Handle),dpi=w.Handle==IntPtr.Zero?0:HostedDesktopNative.GetDpiForWindow(w.Handle)}).Take(4).ToArray(),
                            workArea=HostedDesktopNative.WorkArea(),explorerHidden=shell.ShellManager.ExplorerHelper.HideExplorerTaskbar,taskbarUnoccluded=HostedDesktopNative.TaskbarUnoccluded(),diagnostic=coordinator.Diagnostic?.Code};
                    }
                    failureSnapshot=Observe;
                    stage="native-bars-ready";Observe();
                    var end=DateTime.UtcNow.AddSeconds(20);
                    while(windows.ConfigurationWindows.Count!=2 || windows.ConfigurationWindows.Any(w=>w.Handle==IntPtr.Zero || !w.IsVisible)){if(DateTime.UtcNow>=end)throw new TimeoutException("watch native bars");await Task.Delay(50);}
                    stage="visible-source-edit";Observe();
                    var menu=windows.ConfigurationWindows.Single(w=>w.IsConfigurationMenuBar);
                    var icon=(Image)menu.FindName("MenuIcon");var cairo=(MenuItem)menu.FindName("CairoMenu");
                    double expectedMargin=request.GetProperty("expectedMenuMargin").GetDouble();
                    menu.UpdateLayout();
                    // The preceding working process sees the next request while
                    // Watch-Desktop compiles. It must not diagnose its own old
                    // image as failure of the replacement that has not started.
                    if(cairo.Margin.Left!=expectedMargin || !cairo.IsLoaded || !cairo.IsVisible)
                    {
                        mismatchAttempts[revision]=mismatchAttempts.GetValueOrDefault(revision)+1;
                        Progress(new{kind="layout-mismatch",expectedMargin,actualMargin=cairo.Margin.Left,cairo.IsLoaded,cairo.IsVisible,imageWidth=icon.Width,actualWidth=icon.ActualWidth,imageLoaded=icon.IsLoaded,imageVisible=icon.IsVisible,
                            icon.IsMeasureValid,icon.IsArrangeValid,desiredWidth=icon.DesiredSize.Width,renderedWidth=icon.RenderSize.Width,
                            minWidth=icon.MinWidth,maxWidth=double.IsFinite(icon.MaxWidth)?(double?)icon.MaxWidth:null,
                            imageParent=VisualTreeHelper.GetParent(icon)?.GetType().Name,windowVisible=menu.IsVisible,windowDpi=HostedDesktopNative.GetDpiForWindow(menu.Handle)});
                        revision=-1;return;
                    }
                    Progress(new{kind="requested-margin-observed",expectedMargin,actualMargin=cairo.Margin.Left,imageWidth=icon.Width,actualWidth=icon.ActualWidth,icon.IsLoaded,icon.IsVisible},true);
                    if(phase is "initial" or "xaml" or "csharp" or "repaired")
                    {
                        // Startup's configuration watcher publishes asynchronously
                        // after SetupWindowServices. Its real commit recomputes
                        // Explorer replacement visibility. Await that coordinator
                        // boundary before the fixture restores Explorer for evidence.
                        stage="startup-configuration-converged";Observe();
                        bootstrapReload=await coordinator.ReloadRequestedAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(25));
                    }
                    end=DateTime.UtcNow.AddSeconds(25);
                    bool NativeOwnersReady()=>!windows.IsSettingDisplays && coordinator.Diagnostic==null && windows.ConfigurationWindows.Count==2 &&
                        windows.ConfigurationWindows.All(w=>w.IsVisible && w.Handle!=IntPtr.Zero && w.AppBarMode==ManagedShell.AppBar.AppBarMode.Normal && HostedDesktopNative.WindowProcessId(w.Handle)==self.Id) &&
                        shell.ShellManager.AppBarManager.AppBars.Count==2 && shell.ShellManager.AppBarManager.AutoHideBars.Count==0 && shell.ShellManager.AppBarManager.OverlappingBars.Count==0 &&
                        windows.ConfigurationWindows.Select(w=>w.Handle).ToHashSet().SetEquals(shell.ShellManager.AppBarManager.AppBars.Select(w=>w.Handle));
                    async Task RestoreExplorer(string name)
                    {
                        stage=name+"-native-owners-settled";Observe();int stableOwners=0;string previous=null;
                        while(stableOwners<3)
                        {
                            string current=JsonSerializer.Serialize(windows.ConfigurationWindows.Select(w=>new{handle=w.Handle.ToInt64(),bounds=w.Handle==IntPtr.Zero?null:HostedDesktopNative.WindowBounds(w.Handle)}).ToArray());
                            bool ready=NativeOwnersReady();stableOwners=ready?(previous==current?stableOwners+1:1):0;previous=current;
                            if(DateTime.UtcNow>=end){Observe();throw new TimeoutException("watch native owners settled");}await Task.Delay(50);
                        }
                        stage=name+"-explorer-restore";Observe();shell.ShellManager.ExplorerHelper.HideExplorerTaskbar=false;
                        int stable=0;int[] previousArea=null;
                        while(stable<3)
                        {
                            int[] area=HostedDesktopNative.WorkArea();var explorer=HostedDesktopNative.ExplorerTaskbar();
                            bool ready=NativeOwnersReady() && !shell.ShellManager.ExplorerHelper.HideExplorerTaskbar && explorer!=IntPtr.Zero && HostedDesktopNative.IsWindowVisible(explorer) && HostedDesktopNative.TaskbarUnoccluded();
                            stable=ready?(previousArea?.SequenceEqual(area)==true?stable+1:1):0;previousArea=area;
                            if(DateTime.UtcNow>=end){Observe();throw new TimeoutException("watch visible explorer and workarea settled");}await Task.Delay(50);
                        }
                        Observe();
                    }
                    if(phase=="config")
                    {
                        stage="automatic-config-publication";Observe();
                        while(coordinator.Diagnostic!=null || AppearanceConfigurationState.Current.ClockFormat!="HH:mm:ss")
                        {if(DateTime.UtcNow>=end){Observe();throw new TimeoutException("watch live config");}await Task.Delay(50);}
                    }
                    await RestoreExplorer("visible-source-edit");
                    menu=windows.ConfigurationWindows.Single(w=>w.IsConfigurationMenuBar);icon=(Image)menu.FindName("MenuIcon");cairo=(MenuItem)menu.FindName("CairoMenu");
                    PhysicalDesktopPolicy.Require(cairo.Margin.Left==expectedMargin && cairo.IsVisible && icon.IsVisible && icon.Width==38,"watch-visible-source-edit-after-configuration");
                    menu.Activate();ManagedShell.Interop.NativeMethods.SetForegroundWindow(menu.Handle);
                    // Exercise the real menu and task-list actions in the actual
                    // watched application, then close popups before capture.
                    stage="programs-open";Observe();
                    PhysicalDesktopPolicy.Require(menu.ToggleNavigation(true),"watch-programs-command");
                    while(!menu.IsConfigurationPopupOpen){if(DateTime.UtcNow>=end)throw new TimeoutException("watch visible programs menu");await Task.Delay(50);}
                    var open=Find<MenuItem>(menu).FirstOrDefault(item=>item.IsSubmenuOpen && item.IsVisible);
                    PhysicalDesktopPolicy.Require(open!=null && open.Items.Count>0,"watch-programs-visible-items");open.SetCurrentValue(MenuItem.IsSubmenuOpenProperty,false);
                    while(menu.IsConfigurationPopupOpen){if(DateTime.UtcNow>=end)throw new TimeoutException("watch programs close");await Task.Delay(50);}
                    stage="task-list-open";Observe();
                    var task=windows.ConfigurationWindows.Single(w=>!w.IsConfigurationMenuBar);var taskView=(TaskbarWidgets)((CairoDesktop.Taskbar.Taskbar)task).FindName("TaskWidgets");
                    task.Activate();ManagedShell.Interop.NativeMethods.SetForegroundWindow(task.Handle);
                    PhysicalDesktopPolicy.Require(taskView.ListButton.IsEnabled && taskView.ListButton.Focus(),"watch-task-list-focus");
                    taskView.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty,true);taskView.ListButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    while(!taskView.Popup.IsOpen || taskView.Popup.Child?.IsVisible!=true){if(DateTime.UtcNow>=end)throw new TimeoutException("watch task list visible");await Task.Delay(50);}
                    taskView.ListButton.SetCurrentValue(ToggleButton.IsCheckedProperty,false);
                    while(taskView.Popup.IsOpen){if(DateTime.UtcNow>=end)throw new TimeoutException("watch task list closed");await Task.Delay(50);}
                    menu.Activate();ManagedShell.Interop.NativeMethods.SetForegroundWindow(menu.Handle);
                    stage="rendered-frames";Observe();
                    int frames=0;var presented=new TaskCompletionSource();EventHandler rendering=(_,_)=>{if(++frames>=3)presented.TrySetResult();};
                    CompositionTarget.Rendering+=rendering;
                    try{menu.UpdateLayout();menu.InvalidateVisual();await presented.Task.WaitAsync(TimeSpan.FromSeconds(10));}
                    finally{CompositionTarget.Rendering-=rendering;}
                    stage="visible-layout-displacement";Observe();
                    var programs=(MenuItem)menu.FindName("ProgramsMenu");
                    double dpiScale=HostedDesktopNative.GetDpiForWindow(menu.Handle)/96d;
                    int ownerLeft=HostedDesktopNative.WindowBounds(menu.Handle)[0];
                    double rootLeft=(cairo.PointToScreen(new Point()).X-ownerLeft)/dpiScale;
                    double imageLeft=(icon.PointToScreen(new Point()).X-ownerLeft)/dpiScale;
                    double programsLeft=(programs.PointToScreen(new Point()).X-ownerLeft)/dpiScale;
                    PhysicalDesktopPolicy.Require(cairo.IsLoaded && cairo.IsVisible && icon.IsLoaded && icon.IsVisible && programs.IsLoaded && programs.IsVisible,"watch-actual-layout-controls-visible");
                    if(request.TryGetProperty("baselineLayout",out var baseline) && baseline.ValueKind!=JsonValueKind.Null)
                    {
                        double delta=expectedMargin-baseline.GetProperty("margin").GetDouble();
                        PhysicalDesktopPolicy.Require(Math.Abs(rootLeft-baseline.GetProperty("rootLeftDip").GetDouble()-delta)*dpiScale<=1 &&
                            Math.Abs(imageLeft-baseline.GetProperty("imageLeftDip").GetDouble()-delta)*dpiScale<=1 &&
                            Math.Abs(programsLeft-baseline.GetProperty("programsLeftDip").GetDouble()-delta)*dpiScale<=1,"watch-visible-icon-and-programs-displacement-matches-source-edit");
                    }
                    var layout=new{margin=cairo.Margin.Left,rootLeftDip=rootLeft,imageLeftDip=imageLeft,programsLeftDip=programsLeft,dpi=HostedDesktopNative.GetDpiForWindow(menu.Handle),iconWidth=icon.ActualWidth};
                    var options=new System.Collections.Generic.Dictionary<string,string>{{"expected-dpi",PhysicalDesktopPolicy.Target(review.Scale).Dpi.ToString()},{"resolution",PhysicalDesktopPolicy.Target(review.Scale).Width+"x"+PhysicalDesktopPolicy.Target(review.Scale).Height}};
                    stage="owned-uia";Observe();
                    // WPF collection and Handle access stay on this dispatcher.
                    // Only immutable HWND/PID values cross into UIA's worker.
                    IntPtr[] uiaHandles=windows.ConfigurationWindows.Select(w=>w.Handle).ToArray();int ownerPid=self.Id;
                    var rows=await Task.Run(()=>{
                        var result=new System.Collections.Generic.List<object>();
                        foreach(IntPtr handle in uiaHandles)
                        {
                            var root=AutomationElement.FromHandle(handle);
                            foreach(AutomationElement element in root.FindAll(TreeScope.Subtree,System.Windows.Automation.Condition.TrueCondition))
                            {var x=element.Current;PhysicalDesktopPolicy.Require(x.ProcessId==ownerPid,"watch-uia-owner");PhysicalDesktopPolicy.Require(!new[]{"Budget-private-2026.xlsx","tab-CANARY",@"C:\Private\Docs\"}.Any(token=>x.Name.Contains(token,StringComparison.OrdinalIgnoreCase)||x.HelpText.Contains(token,StringComparison.OrdinalIgnoreCase)),"watch-uia-privacy");result.Add(new{x.Name,x.HelpText,x.AutomationId,type=x.ControlType.ProgrammaticName,x.IsOffscreen,x.HasKeyboardFocus});}
                        }return result;
                    }).WaitAsync(TimeSpan.FromSeconds(15));
                    string output=Path.GetDirectoryName(control),prefix="desktop-watch-"+phase+"-"+review.Scale;
                    File.WriteAllText(Path.Combine(output,prefix+".uia.json"),JsonSerializer.Serialize(rows));
                    end=DateTime.UtcNow.AddSeconds(25);await RestoreExplorer("capture");
                    stage="guarded-capture";Observe();
                    var capture=await TaskSurfaceCapture.Capture(menu,(FrameworkElement)menu.Content,false,output,prefix+".png",options);
                    var resultReport=new {status="passed",phase,stage,revision,lastState,bootstrapReload,pid=self.Id,startTicksUtc=self.StartTime.ToUniversalTime().Ticks,executable=self.MainModule.FileName,
                        binarySha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(self.MainModule.FileName),"CairoDesktop.dll")))),
                        windowManagerRegistration="IWindowManager",windowManagerImplementation=windows.GetType().FullName,iconWidth=icon.ActualWidth,layout,programsVisibleAndTaskAccess=true,previewSuppressed=!Settings.Instance.EnableTaskbarThumbnails,desktopDisabled=!Settings.Instance.EnableDesktop,
                        nativeTrayOwnerAbsent=shell.ShellManager.NotificationArea.Handle==IntPtr.Zero,barCount=windows.ConfigurationWindows.Count,
                        bars=windows.ConfigurationWindows.Select(w=>new{handle=w.Handle.ToInt64(),bounds=HostedDesktopNative.WindowBounds(w.Handle),dpi=HostedDesktopNative.GetDpiForWindow(w.Handle)}).ToArray(),
                        workArea=HostedDesktopNative.WorkArea(),diagnostic=coordinator.Diagnostic,clockFormat=AppearanceConfigurationState.Current.ClockFormat,capture};
                    string reportPath=Path.Combine(output,"watch-probe-"+revision+".json");File.WriteAllText(reportPath+".tmp",JsonSerializer.Serialize(resultReport));File.Move(reportPath+".tmp",reportPath,true);
                }
                catch(Exception error)
                {
                    try{failureSnapshot();}catch(Exception diagnosticError){snapshotFailure=diagnosticError.GetType().FullName;}
                    try{string path=Path.Combine(Path.GetDirectoryName(control),"watch-probe-"+revision+".json");File.WriteAllText(path,JsonSerializer.Serialize(new{status="failed",phase,stage,revision,pid=Environment.ProcessId,type=error.GetType().FullName,error.HResult,code=error is PhysicalGuardException?error.Message:null,lastState,bootstrapReload,snapshotFailure,locations=(new StackTrace(error,false).GetFrames()??Array.Empty<StackFrame>()).Take(12).Select(f=>f.GetMethod()?.DeclaringType?.FullName+"."+f.GetMethod()?.Name).ToArray(),capture=ProgramsRecoveryScenario.CaptureFailure.PublicEvidence(error)}));}catch{}
                }
                finally{busy=false;}
            };
            app.Exit+=(_,_)=>timer.Stop();timer.Start();
        }
    }
}
#endif
