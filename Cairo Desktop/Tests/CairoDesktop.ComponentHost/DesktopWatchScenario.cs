// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Common;
using CairoDesktop.Testing.Physical;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace CairoDesktop.Testing
{
    internal static class DesktopWatchScenario
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] private struct Startup { public int Size;public string Reserved,Desktop,Title;public int X,Y,Width,Height,CharsX,CharsY,Fill,Flags;public short Show,ReservedSize;public IntPtr ReservedPointer,Input,Output,Error; }
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo {public IntPtr Process,Thread;public int Pid,Tid;}
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool CreateProcessW(string app,StringBuilder command,IntPtr process,IntPtr thread,bool inherit,uint flags,IntPtr environment,string directory,ref Startup startup,out ProcessInfo info);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool AttachConsole(uint pid);
        [DllImport("kernel32.dll")] private static extern bool FreeConsole();
        [DllImport("kernel32.dll")] private static extern uint GetConsoleProcessList([Out]uint[] list,uint count);
        [DllImport("kernel32.dll")] private static extern bool SetConsoleCtrlHandler(IntPtr handler,bool add);
        [DllImport("kernel32.dll")] private static extern bool GenerateConsoleCtrlEvent(uint control,uint group);
        internal static int Run(Dictionary<string,string> options)
        {
            PhysicalDesktopPolicy.Require(PhysicalDesktopAuthorization.IsPhysical,"physical-watch-authorization");
            var review=PhysicalDesktopPolicy.ReadReview(options["physical-review"],options["physical-review-sha256"]);
            PhysicalDesktopPolicy.Require(review.Scenario=="DesktopWatch","physical-watch-scenario");
            string output=options["output-directory"];Directory.CreateDirectory(output);
            string privateRoot=PhysicalDesktopPolicy.Within(review.Workspace,"artifacts/physical-watch/"+review.RunId),clone=Path.Combine(privateRoot,"source"),control=Path.Combine(output,"watch-control.json");
            PhysicalDesktopPolicy.Require(!Directory.Exists(privateRoot),"physical-watch-private-root-preexists");Directory.CreateDirectory(privateRoot);
            var report=new Dictionary<string,object>{{"status","failed"},{"component","DesktopWatch"}};
            var checks=new List<string>();var cleanup=new List<string>();var observations=new List<object>();var builds=new List<object>();
            var processObservations=new List<object>();var seenProcesses=new HashSet<string>(StringComparer.Ordinal);
            var originals=new Dictionary<string,byte[]>();Process watcher=null;bool profileOwned=false;int revision=0;JsonElement? baselineLayout=null;string phase="initial",stage="setup";
            using var self=Process.GetCurrentProcess();long selfStart=self.StartTime.ToUniversalTime().Ticks;
            void Require(bool good,string id){stage=id;report["watchStage"]=id;if(!good)throw new InvalidOperationException(id);checks.Add(id);}
            string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            string Git(params string[] args)
            {
                var start=new ProcessStartInfo("git"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string arg in args)start.ArgumentList.Add(arg);
                using var process=Process.Start(start);var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();Require(process.WaitForExit(30000),"watch-git-timeout");Require(process.ExitCode==0,"watch-git-failed");return stdout.GetAwaiter().GetResult().Trim();
            }
            void SaveControl(string next,double margin)
            {
                phase=next;revision++;
                string text=JsonSerializer.Serialize(new{revision,phase,expectedMenuMargin=margin,baselineLayout,reviewFile=options["physical-review"],reviewDigest=review.Digest,controllerPid=self.Id,controllerStartTicksUtc=selfStart,watcherPid=watcher.Id,watcherStartTicksUtc=watcher.StartTime.ToUniversalTime().Ticks});
                File.WriteAllText(control+".tmp",text);File.Move(control+".tmp",control,true);
            }
            void ObserveOwnedProcesses()
            {
                foreach(int pid in OwnedApps(clone,review))
                {
                    try
                    {
                        using var process=Process.GetProcessById(pid);if(!IsOwnedApp(process,clone,review))continue;
                        long start=process.StartTime.ToUniversalTime().Ticks;string key=pid+":"+start;if(processObservations.Count>=24 || !seenProcesses.Add(key))continue;
                        string directory=Path.GetDirectoryName(process.MainModule.FileName),main=Path.Combine(directory,"CairoDesktop.dll"),menu=Path.Combine(directory,"CairoDesktop.MenuBar.dll");
                        PhysicalDesktopPolicy.RejectLinks(directory);
                        processObservations.Add(new{phase,at=DateTime.UtcNow.ToString("o"),pid,startTicksUtc=start,executable=process.MainModule.FileName,
                            mainAssemblySha256=File.Exists(main)?Hash(main):null,menuAssemblySha256=File.Exists(menu)?Hash(menu):null});
                    }
                    catch(Exception error){if(processObservations.Count<24)processObservations.Add(new{phase,pid,observationError=error.GetType().FullName});}
                }
            }
            void CaptureLifecycleEvidence()
            {
                PhysicalOwnedProfile.Verify(review,self.Id,selfStart,true);
                var sources=new List<object>();
                foreach(string name in new[]{"lifecycle.jsonl.previous","lifecycle.jsonl"})
                {
                    string path=Path.Combine(review.ProfileLocalDirectory,name);if(!File.Exists(path))continue;
                    PhysicalDesktopPolicy.RejectLinks(path);var rows=new List<object>();int omitted=0,invalid=0;
                    foreach(string line in File.ReadLines(path))
                    {
                        if(rows.Count>=256){omitted++;continue;}
                        try
                        {
                            using var document=JsonDocument.Parse(line);var value=document.RootElement;
                            string at=value.GetProperty("at").GetString(),eventPhase=value.GetProperty("phase").GetString(),detail=value.GetProperty("detail").GetString();
                            string safePhase=new[]{"startup","host startup","extensions","theme","windows","configuration rejected","startup failed","exit","shutdown","restart","healthy"}.Contains(eventPhase,StringComparer.Ordinal)?eventPhase:"other";
                            string safeDetail=new[]{"normal","recovery","begin","complete","ready","healthy"}.Contains(detail,StringComparer.Ordinal)?detail:null;
                            rows.Add(new{at,pid=value.GetProperty("process").GetInt32(),phase=safePhase,detail=safeDetail,
                                detailBytes=Encoding.UTF8.GetByteCount(detail??""),detailSha256=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(detail??"")))});
                        }
                        catch(JsonException){invalid++;}
                    }
                    sources.Add(new{name,bytes=new FileInfo(path).Length,sha256=Hash(path),rows,omitted,invalid});
                }
                report["lifecycleEvidence"]=sources;
            }
            JsonElement WaitProbe(int? differentPid=null,int seconds=140)
            {
                stage="watch-probe-"+phase;report["watchStage"]=stage;var end=DateTime.UtcNow.AddSeconds(seconds);string path=Path.Combine(output,"watch-probe-"+revision+".json");
                while(DateTime.UtcNow<end)
                {
                    ObserveOwnedProcesses();
                    if(watcher.HasExited)throw new InvalidOperationException("watcher exited while waiting for owned probe");
                    if(File.Exists(path))
                    {
                        PhysicalDesktopPolicy.RejectLinks(path);using var d=JsonDocument.Parse(File.ReadAllBytes(path));var value=d.RootElement;
                        int pid=value.GetProperty("pid").GetInt32();
                        if(value.GetProperty("status").GetString()!="passed")
                        {
                            if(differentPid!=null && pid==differentPid){Thread.Sleep(100);continue;}
                            observations.Add(value.Clone());throw new InvalidOperationException("watch probe failed");
                        }
                        if(differentPid==null || pid!=differentPid)
                        {
                            using var app=Process.GetProcessById(pid);
                            Require(IsOwnedApp(app,clone,review) && app.StartTime.ToUniversalTime().Ticks==value.GetProperty("startTicksUtc").GetInt64(),"watch-probe-process-identity-"+phase);
                            Require(value.GetProperty("previewSuppressed").GetBoolean() && value.GetProperty("desktopDisabled").GetBoolean() && value.GetProperty("nativeTrayOwnerAbsent").GetBoolean() && value.GetProperty("barCount").GetInt32()==2,"watch-probe-safe-surfaces-"+phase);
                            observations.Add(value.Clone());return value.Clone();
                        }
                    }
                    Thread.Sleep(150);
                }
                throw new TimeoutException("watch probe deadline");
            }
            void CollectBuildLog(string path)
            {
                if(!File.Exists(path))return;
                using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);using var reader=new StreamReader(stream);string text=reader.ReadToEnd();
                builds.Add(new{phase,at=DateTime.UtcNow.ToString("o"),bytes=Encoding.UTF8.GetByteCount(text),sha256=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))),
                    compilerFailureObserved=text.Contains("PLANB_OWNED_COMPILER_FAILURE",StringComparison.Ordinal),sourceFiles=originals.Keys.ToDictionary(path=>Path.GetRelativePath(clone,path),Hash)});
            }
            try
            {
                // Automatic startup must not encounter another profile or extension.
                string local=Path.GetDirectoryName(review.ProfileLocalDirectory),roaming=Path.GetDirectoryName(review.ProfileRoamingDirectory);
                foreach(string path in new[]{Path.Combine(local,"Cairo Desktop"),Path.Combine(local,"CairoShell.Dev"),Path.Combine(roaming,"CairoShell.Dev"),Path.Combine(roaming,"CairoAppConfig.xml"),Path.Combine(roaming,"CairoStacksConfig.xml")})
                {PhysicalDesktopPolicy.RejectLinks(path);Require(!Directory.Exists(path)&&!File.Exists(path),"watch-no-preexisting-auto-import-source");}
                Git("clone","--no-local",review.Workspace,clone);Require(Git("-C",clone,"rev-parse","HEAD")==review.Head,"watch-source-clone-exact-candidate");
                string appRoot=Path.Combine(clone,"Cairo Desktop","Cairo Desktop"),hook=Path.Combine(appRoot,"CairoApplication.xaml.cs"),xaml=Path.Combine(clone,"Cairo Desktop","CairoDesktop.MenuBar","MenuBar.xaml"),cs=Path.Combine(clone,"Cairo Desktop","CairoDesktop.MenuBar","MenuBar.xaml.cs");
                foreach(string path in new[]{hook,xaml,cs}){PhysicalDesktopPolicy.RejectLinks(path);originals[path]=File.ReadAllBytes(path);}
                string hookText=File.ReadAllText(hook),anchor="            _initializationService.SetupWindowServices();";
                Require(hookText.Split(anchor,StringSplitOptions.None).Length==2,"watch-probe-hook-anchor");
                File.WriteAllText(hook,hookText.Replace(anchor,anchor+"\n#if DEBUG\n            if (_watched) CairoDesktop.Testing.DesktopWatchProbe.Attach(this);\n#endif"));
                string helpers=Path.Combine(appRoot,"PhysicalWatchFixtures");Directory.CreateDirectory(helpers);
                foreach(string relative in new[]{"Cairo Desktop/Tests/PhysicalFixtures/DesktopWatchProbe.cs","Cairo Desktop/Tests/PhysicalFixtures/DesktopWatchCaptureSupport.cs","Cairo Desktop/Tests/CairoDesktop.ComponentHost/TaskSurfaceCapture.cs","Cairo Desktop/Tests/CairoDesktop.ComponentHost/SyntheticCaptureBackdrop.cs","scripts/HostedDesktop.Native.cs","scripts/PhysicalDesktop.Contract.cs"})
                {
                    string source=PhysicalDesktopPolicy.Within(review.Workspace,relative);File.Copy(source,Path.Combine(helpers,Path.GetFileName(source)),false);
                }
                PhysicalOwnedProfile.Create(review);profileOwned=true;
                string log=Path.Combine(privateRoot,"watch-output.txt"),runner=Path.Combine(privateRoot,"runner.ps1");
                string Quote(string value){Require(!value.Contains('\''),"watch-script-path-quote");return "'"+value+"'";}
                File.WriteAllText(runner,"$ErrorActionPreference='Stop'\n& "+Quote(Path.Combine(clone,"scripts","Watch-Desktop.ps1"))+" *> "+Quote(log)+"\n");
                string previous=Environment.GetEnvironmentVariable("PLANB_PHYSICAL_WATCH_CONTROL");
                try
                {
                    Environment.SetEnvironmentVariable("PLANB_PHYSICAL_WATCH_CONTROL",control);
                    var startup=new Startup{Size=Marshal.SizeOf<Startup>(),Flags=1,Show=0,Title="PlanB owned watch console"};
                    var command=new StringBuilder("\""+review.PwshPath+"\" -NoLogo -NoProfile -File \""+runner+"\"");
                    Require(CreateProcessW(review.PwshPath,command,IntPtr.Zero,IntPtr.Zero,false,0x10,IntPtr.Zero,clone,ref startup,out var process),"watch-private-console-created");
                    CloseHandle(process.Thread);
                    try
                    {
                        watcher=Process.GetProcessById(process.Pid);
                        // GetProcessById starts with PID-only state. Cache its
                        // handle while the creation handle still keeps the exact
                        // process alive, so exit status remains queryable after exit.
                        Require(watcher.Handle!=IntPtr.Zero,"watch-private-console-handle-retained");
                    }
                    finally{CloseHandle(process.Process);}
                }
                finally{Environment.SetEnvironmentVariable("PLANB_PHYSICAL_WATCH_CONTROL",previous);}
                SaveControl("initial",0);var initial=WaitProbe();baselineLayout=initial.GetProperty("layout").Clone();int initialPid=initial.GetProperty("pid").GetInt32();CollectBuildLog(log);
                // A visible XAML edit is built by the unmodified production watcher.
                string xamlText=File.ReadAllText(xaml),xamlAnchor="Name=\"CairoMenu\">";
                Require(xamlText.Split(xamlAnchor,StringSplitOptions.None).Length==2,"watch-xaml-margin-anchor");
                File.WriteAllText(xaml,xamlText.Replace(xamlAnchor,"Name=\"CairoMenu\" Margin=\"12,0,0,0\">"));SaveControl("xaml",12);var xamlProbe=WaitProbe(initialPid);int xamlPid=xamlProbe.GetProperty("pid").GetInt32();CollectBuildLog(log);
                string csText=File.ReadAllText(cs),csAnchor="            InitializeComponent();";Require(csText.Split(csAnchor,StringSplitOptions.None).Length==2,"watch-csharp-visible-edit-anchor");
                string validCs=csText.Replace(csAnchor,csAnchor+"\n            CairoMenu.Margin = new System.Windows.Thickness(24,0,0,0); // owned physical watch fixture\n");
                File.WriteAllText(cs,validCs);SaveControl("csharp",24);var csProbe=WaitProbe(xamlPid);int goodPid=csProbe.GetProperty("pid").GetInt32();CollectBuildLog(log);
                File.WriteAllText(cs,"#error PLANB_OWNED_COMPILER_FAILURE\n"+validCs);stage="watch-compiler-error-keeps-process";report["watchStage"]=stage;
                var errorDeadline=DateTime.UtcNow.AddSeconds(140);bool failedBuild=false;
                while(DateTime.UtcNow<errorDeadline)
                {
                    using var app=Process.GetProcessById(goodPid);Require(IsOwnedApp(app,clone,review),"watch-last-working-process-retained-during-error");
                    if(File.Exists(log)){using var stream=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);using var reader=new StreamReader(stream);if(reader.ReadToEnd().Contains("Build failed. Save another edit to retry.",StringComparison.Ordinal)){failedBuild=true;break;}}
                    Thread.Sleep(250);
                }
                Require(failedBuild,"watch-real-compiler-error-observed");CollectBuildLog(log);
                SaveControl("compiler-error",24);var duringError=WaitProbe();Require(duringError.GetProperty("pid").GetInt32()==goodPid,"watch-last-working-process-still-renders-during-error");
                File.WriteAllText(cs,validCs);SaveControl("repaired",24);var repaired=WaitProbe(goodPid);int repairedPid=repaired.GetProperty("pid").GetInt32();CollectBuildLog(log);
                string config=Path.Combine(review.ProfileRoamingDirectory,"config","desktop.toml");File.WriteAllText(config,"schema=1\nclock.format='HH:mm:ss'\n");SaveControl("config",24);var configProbe=WaitProbe();
                Require(configProbe.GetProperty("pid").GetInt32()==repairedPid && configProbe.GetProperty("clockFormat").GetString()=="HH:mm:ss","watch-config-only-retains-process-and-applies-format");
                Thread.Sleep(1200);Require(!watcher.HasExited,"watcher-remains-running-after-config-save");
                using(var app=Process.GetProcessById(repairedPid))Require(IsOwnedApp(app,clone,review),"watch-config-does-not-restart-after-source-poll");
                File.WriteAllText(config,"schema=1\n");
                report["ctrlC"]=SendScopedCtrlC(watcher,repairedPid,clone,review);
                Require(watcher.WaitForExit(20000),"watcher-exits-after-real-scoped-ctrl-c");
                var end=DateTime.UtcNow.AddSeconds(15);
                while(OwnedApps(clone,review).Any() && DateTime.UtcNow<end)Thread.Sleep(100);
                Require(!OwnedApps(clone,review).Any(),"watch-ctrl-c-exits-owned-preview");
                Require(PhysicalOwnedProfile.Verify(review,self.Id,selfStart,true),"watch-synthetic-profile-ownership-and-bytes");
                stage="watcher-retained-handle-exit-status";report["watchStage"]=stage;
                report["watcherExitCode"]=watcher.ExitCode;report["watcherExitStatusSource"]="retained process handle";
                CollectBuildLog(log);report["status"]="passed";
            }
            catch(Exception error){report["failure"]=new{stage,type=error.GetType().FullName,error.HResult,methods=(new StackTrace(error,false).GetFrames()??Array.Empty<StackFrame>()).Take(12).Select(f=>f.GetMethod()?.DeclaringType?.FullName+"."+f.GetMethod()?.Name).ToArray()};}
            finally
            {
                void Cleanup(string id,Action action){try{action();}catch(Exception error){cleanup.Add(id+":"+(error is PhysicalGuardException?error.Message:error.GetType().Name));}}
                // First request the exact owned watcher's private Ctrl+C. If startup
                // failed before a probe, only exact private-clone app paths qualify.
                if(watcher!=null && !watcher.HasExited)Cleanup("watch-private-console-stop",()=>{var apps=OwnedApps(clone,review).ToArray();if(apps.Length==1)SendScopedCtrlC(watcher,apps[0],clone,review);if(!watcher.WaitForExit(15000))throw new TimeoutException();});
                foreach(int pid in OwnedApps(clone,review))Cleanup("watch-owned-preview-fallback",()=>{using var process=Process.GetProcessById(pid);if(IsOwnedApp(process,clone,review)){process.Kill();if(!process.WaitForExit(5000))throw new TimeoutException();}});
                if(watcher!=null && !watcher.HasExited)Cleanup("watch-owned-watcher-fallback",()=>{if(PhysicalDesktopPolicy.SamePath(watcher.MainModule.FileName,review.PwshPath)){watcher.Kill();watcher.WaitForExit(5000);}});
                bool stopped=(watcher==null || watcher.HasExited) && !OwnedApps(clone,review).Any();
                report["ownedWritersStoppedBeforeCleanup"]=stopped;
                if(stopped)
                {
                    if(profileOwned)Cleanup("watch-owned-lifecycle-evidence",CaptureLifecycleEvidence);
                    Cleanup("watch-final-build-evidence",()=>CollectBuildLog(Path.Combine(privateRoot,"watch-output.txt")));
                    foreach(var original in originals)Cleanup("watch-source-restore",()=>File.WriteAllBytes(original.Key,original.Value));
                    string helpers=Path.Combine(clone,"Cairo Desktop","Cairo Desktop","PhysicalWatchFixtures");
                    Cleanup("watch-probe-source-cleanup",()=>{if(Directory.Exists(helpers)){foreach(string path in Directory.GetFiles(helpers)){PhysicalDesktopPolicy.RejectLinks(path);PhysicalDesktopPolicy.Require(new[]{"DesktopWatchProbe.cs","DesktopWatchCaptureSupport.cs","TaskSurfaceCapture.cs","SyntheticCaptureBackdrop.cs","HostedDesktop.Native.cs","PhysicalDesktop.Contract.cs"}.Contains(Path.GetFileName(path),StringComparer.Ordinal),"watch-unknown-probe-source");}foreach(string path in Directory.GetFiles(helpers))File.Delete(path);Directory.Delete(helpers,false);}});
                    if(profileOwned)Cleanup("watch-owned-profile-verify-and-remove",()=>PhysicalOwnedProfile.DeleteVerified(review,self.Id,selfStart,true));
                }
                else cleanup.Add("watch-owned-writers-still-running-profile-and-source-preserved");
                watcher?.Dispose();
                foreach(string temporary in Directory.GetFiles(output,"*.tmp"))Cleanup("watch-owned-temporary-cleanup",()=>{PhysicalDesktopPolicy.RejectLinks(temporary);PhysicalDesktopPolicy.Require(Path.GetFileName(temporary)=="watch-control.json.tmp" || System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(temporary),@"\Awatch-(probe-[0-9]+|progress-[0-9]+-[0-9]+)\.json\.tmp\z"),"watch-unknown-temporary");File.Delete(temporary);});
                report["checks"]=checks;report["observations"]=observations;report["processObservations"]=processObservations;report["buildLogs"]=builds;report["cleanupFailures"]=cleanup;
                report["sourceRoot"]=clone;report["sourceBase"]=review.Head;report["limits"]="Actual production Watch-Desktop script and Debug CairoDesktop.exe; test probe exists only in owned disposable source clone. No real user profile, installed recovery or guest isolation.";
                if(cleanup.Count!=0)report["status"]="failed";
                File.WriteAllText(Path.Combine(output,"DesktopWatch-after-cold-"+options["resolution"]+".json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
                string lastLog=Path.Combine(privateRoot,"watch-output.txt");if(File.Exists(lastLog))File.WriteAllText(Path.Combine(output,"watch-build-raw.json"),JsonSerializer.Serialize(new{source=lastLog,text=File.ReadAllText(lastLog)}));
            }
            return (string)report["status"]=="passed"?0:1;
        }
        private static bool IsOwnedApp(Process app,string clone,PhysicalReview review)
        {
            try{return !app.HasExited && app.SessionId==review.SessionId && app.MainModule.FileName.StartsWith(Path.Combine(clone,"artifacts","watch")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(app.MainModule.FileName)=="CairoDesktop.exe";}catch{return false;}
        }
        private static IEnumerable<int> OwnedApps(string clone,PhysicalReview review)
        {foreach(var process in Process.GetProcessesByName("CairoDesktop"))using(process)if(IsOwnedApp(process,clone,review))yield return process.Id;}
        private static object SendScopedCtrlC(Process watcher,int appPid,string clone,PhysicalReview review)
        {
            using var app=Process.GetProcessById(appPid);
            using var controller=Process.GetCurrentProcess();
            PhysicalOwnedProfile.Verify(review,controller.Id,controller.StartTime.ToUniversalTime().Ticks,true);
            PhysicalDesktopPolicy.Require(IsOwnedApp(app,clone,review) && !watcher.HasExited && watcher.SessionId==review.SessionId && PhysicalDesktopPolicy.SamePath(watcher.MainModule.FileName,review.PwshPath),"watch-ctrl-c-process-identity");
            FreeConsole();bool attached=false;
            try
            {
                PhysicalDesktopPolicy.Require(AttachConsole((uint)watcher.Id),"watch-private-console-attach");attached=true;
                uint[] members=new uint[16];uint count=GetConsoleProcessList(members,(uint)members.Length);
                PhysicalDesktopPolicy.Require(count>0 && count<=members.Length,"watch-private-console-member-count");
                int[] observed=members.Take((int)count).Select(v=>(int)v).ToArray();
                PhysicalDesktopPolicy.Require(observed.Count(pid=>pid==Environment.ProcessId)==1 && PhysicalDesktopPolicy.WatchConsoleMembers(watcher.Id,appPid,Environment.ProcessId,observed.Where(pid=>pid!=Environment.ProcessId).ToArray()),"watch-private-console-membership");
                PhysicalDesktopPolicy.Require(SetConsoleCtrlHandler(IntPtr.Zero,true),"watch-ctrl-c-observer-ignore");
                PhysicalDesktopPolicy.Require(GenerateConsoleCtrlEvent(0,0),"watch-private-console-ctrl-c");Thread.Sleep(100);
                return new{kind="CTRL_C_EVENT",scope="verified private console only",watcherPid=watcher.Id,appPid,members=members.Take((int)count).ToArray()};
            }
            finally{if(attached)FreeConsole();SetConsoleCtrlHandler(IntPtr.Zero,false);AttachConsole(uint.MaxValue);}
        }
    }
}
