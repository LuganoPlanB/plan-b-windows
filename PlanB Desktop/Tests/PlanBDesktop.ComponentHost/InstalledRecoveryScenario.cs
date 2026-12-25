// SPDX-License-Identifier: GPL-3.0-or-later
using PlanBDesktop.Testing.Physical;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;

namespace PlanBDesktop.Testing
{
    // Automation controller only. Every tested product HWND belongs to the exact
    // installed shipping apphost; no app binary or production service is replaced.
    internal static class InstalledRecoveryScenario
    {
        internal static int Run(Dictionary<string,string> options)
        {
            var review=PhysicalDesktopPolicy.ReadReview(options["physical-review"],options["physical-review-sha256"]);
            PhysicalDesktopPolicy.Require(review.Scenario=="InstalledRecovery" && review.AllowPerUserInstallation,"physical-installation-not-authorized");
            string output=options["output-directory"];PhysicalDesktopPolicy.Require(!Directory.Exists(output)&&!File.Exists(output),"installed-output-fresh");Directory.CreateDirectory(output);
            var report=new Dictionary<string,object>{{"status","failed"},{"component","InstalledRecovery"},{"head",review.Head},{"tree",review.Tree},{"reviewDigest",review.Digest},{"scope","Exact shipping installed PlanBDesktop.exe UI; external controller only. Synthetic row only; internal OS package discovery is not exported."}};
            var checks=new List<string>();var observations=new List<object>();var cleanup=new List<object>();report["checks"]=checks;report["observations"]=observations;report["cleanupFailures"]=cleanup;
            Process actor=null;InstalledRecoveryOwnership owner=null;InstalledPackage package=null;string stage="package-preflight",phase="package-preflight";bool cleaning=false,installerAttempted=false;JsonElement lastCli=default;using var self=Process.GetCurrentProcess();long controllerStart=self.StartTime.ToUniversalTime().Ticks;
            DateTime deadline=DateTime.UtcNow.AddSeconds(Math.Max(60,review.TimeoutSeconds-180));
            var dpiScope=InstalledControllerDpiScope.Enter();report["controllerDpiEntry"]=dpiScope.Entry;
            var controller=new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
            void Phase(string id){phase=id;report["installedPhase"]=id;observations.Add(new{phase=id,at=DateTime.UtcNow});}
            void Check(bool good,string id){stage=id;report["installedStage"]=id;PhysicalDesktopPolicy.Require(good,id);checks.Add(id);}
            void Identity()
            {
                PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow);var identity=PhysicalDesktopNative.ReadIdentityAndDisplay();
                report["lastIdentityObservation"]=new{phase,identity.Display,activeConsole=identity.Active&&identity.SessionId==identity.ConsoleSessionId,identity.DefaultInputDesktop};
                PhysicalInstalledPolicy.ValidateLiveIdentity(review,identity);
                if(owner!=null && owner.ProfileCreated)owner.VerifyMarker();
                if(actor!=null && !actor.HasExited)
                    PhysicalDesktopPolicy.Require(actor.SessionId==review.SessionId && PhysicalDesktopPolicy.SamePath(actor.MainModule.FileName,owner.App) &&
                        string.Equals(PhysicalInstalledPolicy.HashFile(owner.App),package.Payload["PlanBDesktop.exe"],StringComparison.OrdinalIgnoreCase),"installed-owned-live-image");
                if(!cleaning)
                {
                    PhysicalDesktopPolicy.Require(DateTime.UtcNow<deadline,"installed-run-deadline");
                    string abort=Path.Combine(review.OutputDirectory,"installed-recovery-abort.json");if(File.Exists(abort))
                    {PhysicalDesktopPolicy.RejectLinks(abort);using var d=JsonDocument.Parse(File.ReadAllBytes(abort));PhysicalDesktopPolicy.Require(d.RootElement.GetProperty("reviewDigest").GetString()==review.Digest && d.RootElement.GetProperty("pid").GetInt32()==Environment.ProcessId && d.RootElement.GetProperty("startTicksUtc").GetInt64()==controllerStart,"installed-abort-owner");throw new OperationCanceledException("installed owned abort");}
                }
            }
            int failedLiveDiagnostics=0;
            void Live()
            {
                Identity();PhysicalDesktopPolicy.Require(actor!=null&&!actor.HasExited,"installed-app-live");owner.VerifyProfile(false);
                var state=PhysicalDesktopNative.ReadInstalledObservation(review,actor.Id,actor.StartTime.ToUniversalTime().Ticks,package.Payload["PlanBDesktop.exe"]);
                report["lastLiveObservation"]=PhysicalDesktopNative.PublicObservation(state);
                bool admitted=state.Explorer && state.TaskbarVisible && state.TaskbarUnoccluded && !state.OtherApplication && !state.UnrelatedWindows &&
                    (state.DesktopUnoccluded || state.DesktopClearExceptOwnedEdgeBars);
                if(!admitted && failedLiveDiagnostics++<12)observations.Add(new{phase="installed-live-failed",workflow=phase,stage,state.Explorer,state.TaskbarVisible,state.TaskbarUnoccluded,
                    state.OtherApplication,state.UnrelatedWindows,state.DesktopUnoccluded,state.DesktopClearExceptOwnedEdgeBars,observedSession=state.SessionId,reviewedSession=review.SessionId,pid=actor.Id});
                PhysicalDesktopPolicy.Require(admitted,"installed-owned-live-desktop");
                PhysicalDesktopPolicy.Require(owner.RegistrationsUnchanged(),"installed-no-shell-startup-mutation");
            }
            async Task Wait(Func<bool> ready,string id)
            {
                stage=id;report["installedStage"]=id;var until=DateTime.UtcNow.AddSeconds(25);
                while(!ready()){Identity();PhysicalDesktopPolicy.Require(DateTime.UtcNow<until,"installed-readiness-timeout");await Task.Delay(100);}
                checks.Add(id);
            }
            var ui=new InstalledRecoveryUi(review,()=>actor,Live,Wait,Identity,checks,observations,id=>{stage=id;report["installedStage"]=id;observations.Add(new{phase="installed-ui-stage",workflow=phase,id,at=DateTime.UtcNow});});
            async Task<int> Execute(string path,IEnumerable<string> args,int seconds,bool captureOutput=false,Action markAttempt=null)
            {
                var start=new ProcessStartInfo(path){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(path),RedirectStandardOutput=captureOutput,RedirectStandardError=captureOutput};
                foreach(string arg in args)start.ArgumentList.Add(arg);
                using var process=InstalledControllerDispatcher.StartProcess(()=>{Identity();PhysicalDesktopPolicy.RejectLinks(path);},markAttempt,()=>Process.Start(start));var stdout=captureOutput?process.StandardOutput.ReadToEndAsync():Task.FromResult("");var stderr=captureOutput?process.StandardError.ReadToEndAsync():Task.FromResult("");
                try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(seconds));await Task.WhenAll(stdout,stderr).WaitAsync(TimeSpan.FromSeconds(5));}
                catch{if(!process.HasExited){process.Kill();await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}throw;}
                // Only known CLI status JSON is inspected; never echo a diagnostic's arbitrary text.
                if(captureOutput)
                {
                    string text=process.ExitCode==0?stdout.Result:stderr.Result;PhysicalDesktopPolicy.Require(text.Length is >0 and <=1048576,"installed-cli-bounded-json");
                    using var document=JsonDocument.Parse(text);lastCli=document.RootElement.Clone();
                }
                if(captureOutput)observations.Add(new{phase=stage,kind="installed-cli",exit=process.ExitCode,stdoutBytes=System.Text.Encoding.UTF8.GetByteCount(stdout.Result),stderrBytes=System.Text.Encoding.UTF8.GetByteCount(stderr.Result)});
                return process.ExitCode;
            }
            bool OfflineRejected(string code)
            {
                bool good=lastCli.ValueKind==JsonValueKind.Object && lastCli.TryGetProperty("code",out var status) && status.GetString()=="invalid-configuration" &&
                    lastCli.TryGetProperty("diagnostic",out var d) && d.ValueKind==JsonValueKind.Object && d.GetProperty("File").GetString()=="desktop.toml" && d.GetProperty("Code").GetString()==code;
                if(good)observations.Add(new{phase=stage,kind="installed-cli-rejection",transport="offline",file="desktop.toml",code});return good;
            }
            bool ReloadRejected(string code)
            {
                bool good=lastCli.ValueKind==JsonValueKind.Object && lastCli.TryGetProperty("Status",out var status) && status.GetInt32()==3 &&
                    lastCli.TryGetProperty("Code",out var diagnostic) && diagnostic.GetString()==code;
                if(good)observations.Add(new{phase=stage,kind="installed-cli-rejection",transport="live endpoint",code});return good;
            }
            async Task QuietDesktop(string id,bool liveActor,InstalledTooltipPhase hoverPhase=InstalledTooltipPhase.None)
            {
                stage=id;report["installedStage"]=id;
                var clock=Stopwatch.StartNew();var quiet=new InstalledDesktopQuiet(liveActor?45000:30000);ConsoleState last=null;
                string previous=null;int transitions=0,samples=0;bool hoverHandled=false;
                void ProveOwnedStoppedProfile()
                {
                    Identity();PhysicalDesktopPolicy.Require(!liveActor && actor==null && InstalledTooltipProtocol.StoppedPhase(hoverPhase) &&
                        owner.ProfileCreated && owner.InstallVerified && !owner.UninstallVerified,"installed-tooltip-owned-stopped-stage");
                    owner.VerifyProfile(true);PhysicalDesktopPolicy.Require(owner.RegistrationsUnchanged(),"installed-tooltip-registrations-unchanged");
                }
                ConsoleState ReadState()
                {
                    Identity();bool profileOwned=owner.ProfileCreated;if(profileOwned)owner.VerifyProfile(!liveActor);
                    if(liveActor)
                    {
                        PhysicalDesktopPolicy.Require(actor!=null&&!actor.HasExited,"installed-quiet-startup-process-exited");
                        last=PhysicalDesktopNative.ReadInstalledObservation(review,actor.Id,actor.StartTime.ToUniversalTime().Ticks,package.Payload["PlanBDesktop.exe"]);
                    }
                    else
                    {
                        PhysicalDesktopPolicy.Require(actor==null,"installed-quiet-requires-stopped-actor");
                        last=PhysicalDesktopNative.ReadContext();
                    }
                    PhysicalInstalledPolicy.ValidateLiveIdentity(review,last);
                    PhysicalDesktopPolicy.Require(profileOwned?!last.ProfileAbsent:last.ProfileAbsent,"installed-quiet-profile-presence");
                    last.OwnedSyntheticProfile=profileOwned;samples++;return last;
                }
                try
                {
                    while(true)
                    {
                        last=ReadState();bool clean=InstalledDesktopQuiet.IsClean(last,liveActor);
                        if(!clean)
                        {
                            bool candidate=InstalledDesktopQuiet.CanObserveExplorerTransient(last,liveActor,true);
                            bool expected=candidate && PhysicalDesktopNative.ConfirmInstalledExplorerTransient(review,last);
                            if(candidate && !expected)
                            {
                                // A popup can disappear between the context sample and
                                // native confirmation. Reset first; only a fresh fully
                                // clean snapshot may begin a new four-second streak.
                                quiet.Sample(clock.ElapsedMilliseconds,false,false);
                                observations.Add(new{phase="installed-quiet-racing-sample",id,at=DateTime.UtcNow,elapsedMs=clock.ElapsedMilliseconds,
                                    state=PhysicalDesktopNative.PublicObservation(last)});
                                last=ReadState();clean=InstalledDesktopQuiet.IsClean(last,liveActor);
                            }
                            PhysicalDesktopPolicy.Require(expected || clean,"installed-quiet-unexpected-desktop");
                            if(expected && !liveActor && !hoverHandled && owner.ProfileCreated && InstalledTooltipProtocol.StoppedPhase(hoverPhase) &&
                                review.AllowPerUserInstallation && review.AllowTaskbarTooltipHoverRecovery)
                            {
                                hoverHandled=true;quiet.Sample(clock.ElapsedMilliseconds,false,false);
                                var hoverDeadline=DateTime.UtcNow.AddMilliseconds(Math.Max(0,25000-clock.ElapsedMilliseconds));if(deadline<hoverDeadline)hoverDeadline=deadline;
                                var result=await InstalledTooltipHover.Recover(review,hoverPhase,ProveOwnedStoppedProfile,hoverDeadline,observations);
                                observations.Add(new{phase="installed-tooltip-result",id,stage=hoverPhase.ToString(),at=DateTime.UtcNow,result});
                                last=ReadState();clean=InstalledDesktopQuiet.IsClean(last,false);
                                if(!clean)
                                {
                                    bool returnedCandidate=InstalledDesktopQuiet.CanObserveExplorerTransient(last,false,true);
                                    bool returnedTransient=returnedCandidate && PhysicalDesktopNative.ConfirmInstalledExplorerTransient(review,last);
                                    if(returnedCandidate && !returnedTransient){last=ReadState();clean=InstalledDesktopQuiet.IsClean(last,false);}
                                    PhysicalDesktopPolicy.Require(clean || returnedTransient,"installed-tooltip-post-return-desktop");
                                }
                                // Never count hover time toward admission; require a fresh
                                // complete four-second clean streak after cursor return.
                                quiet.Sample(clock.ElapsedMilliseconds,false,false);
                            }
                        }
                        bool ownedReady=!liveActor || last.OwnedChildWindows>0;
                        string current=clean?(ownedReady?"clean":"waiting-owned-window"):"verified-explorer-transient";
                        if(current!=previous)
                        {
                            if(transitions++<24)observations.Add(new{phase="installed-quiet-observation",id,from=previous,to=current,at=DateTime.UtcNow,elapsedMs=clock.ElapsedMilliseconds,
                                liveActor,pid=liveActor?actor.Id:0,state=PhysicalDesktopNative.PublicObservation(last)});
                            previous=current;
                        }
                        if(quiet.Sample(clock.ElapsedMilliseconds,clean,ownedReady))
                        {
                            observations.Add(new{phase="installed-quiet-admitted",id,at=DateTime.UtcNow,elapsedMs=clock.ElapsedMilliseconds,cleanMs=quiet.CleanMilliseconds(clock.ElapsedMilliseconds),
                                samples,transitions,omittedTransitions=Math.Max(0,transitions-24),liveActor,pid=liveActor?actor.Id:0});
                            checks.Add(id);return;
                        }
                        await Task.Delay(250);
                    }
                }
                catch(Exception error)
                {
                    observations.Add(new{phase="installed-quiet-failed",id,at=DateTime.UtcNow,elapsedMs=clock.ElapsedMilliseconds,previous,samples,transitions,
                        liveActor,guard=error is PhysicalGuardException?error.Message:null,detail=ComponentFailure.Describe(error),
                        state=last==null?null:PhysicalDesktopNative.PublicObservation(last)});throw;
                }
            }
            async Task DesktopAvailable(string id,InstalledTooltipPhase hoverPhase=InstalledTooltipPhase.None)
            {
                await QuietDesktop(id,false,hoverPhase);
                Check(owner.RegistrationsUnchanged(),id+"-registrations-unchanged");
            }
            async Task Launch(bool recovery)
            {
                Phase(recovery?"recovery-launch":"normal-launch");
                Identity();owner.VerifyInstalled();owner.VerifyProfile(true);await QuietDesktop("installed-quiet-before-launch",false,InstalledTooltipPhase.Prelaunch);
                var start=new ProcessStartInfo(owner.App){UseShellExecute=false,WorkingDirectory=owner.Install};if(recovery)start.ArgumentList.Add("/recovery=true");
                actor=Process.Start(start);_=actor.Handle;owner.AppPids.Add(actor.Id);
                observations.Add(new{phase=recovery?"recovery-launch":"normal-launch",at=DateTime.UtcNow,pid=actor.Id,startTicksUtc=actor.StartTime.ToUniversalTime().Ticks,packageExeSha256=package.Payload["PlanBDesktop.exe"],arguments=start.ArgumentList.ToArray(),debugHooks=false});
                await QuietDesktop("installed-quiet-startup",true);
                if(recovery)await ui.Ready(id:"RecoveryWindow",type:ControlType.Window);else await ui.Ready(id:"ProgramsMenu",type:ControlType.MenuItem);
                Check(!actor.HasExited,"installed-live-shipping-process");owner.VerifyProfile(false);
            }
            async Task Exit(bool recovery)
            {
                Phase(recovery?"recovery-exit":"normal-exit");
                if(recovery)await ui.Invoke(await ui.Ready(id:"RecoveryExit",type:ControlType.Button));else await ui.ExitNormal();
                await Wait(()=>actor.HasExited,"installed-product-exit");observations.Add(new{phase="product-exited",at=DateTime.UtcNow,pid=actor.Id,exit=actor.ExitCode,recovery});Check(actor.ExitCode==0,"installed-product-clean-exit-code");actor.Dispose();actor=null;
                owner.VerifyProfile(true);await DesktopAvailable("installed-explorer-restored-after-exit",InstalledTooltipPhase.Exit);
            }
            async Task Menu(string label,string name)
            {
                Phase(name);
                await ui.OpenPrograms();
                var categories=await ui.Ready(id:"categorizedProgramsList",type:ControlType.Tab);
                var category=await ui.Ready(name:"Installed fixture",type:ControlType.TabItem,scope:categories);await ui.Select(category);
                await Wait(()=>((SelectionItemPattern)category.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected,"installed-synthetic-category-selected");
                // Quick Launch contains the same synthetic application. Resolve
                // only the selected Programs category control, never the bar.
                var entry=await ui.Ready(name:label,type:ControlType.MenuItem,scope:categories);Check(!entry.Current.IsOffscreen,"installed-synthetic-menu-label-visible");
                report[name+"-entry"]=ui.Capture(entry,name+"-entry-"+review.Scale);
                File.WriteAllText(Path.Combine(output,name+"-"+review.Scale+".uia.json"),JsonSerializer.Serialize(new[]{ui.Observe(categories),ui.Observe(category,new[]{"Installed fixture"}),ui.Observe(entry,new[]{label})}));
                await ui.Expand(await ui.Ready(id:"ProgramsMenu",type:ControlType.MenuItem),false);
                var bar=AutomationElement.FromHandle(ui.FocusOwner(await ui.Ready(id:"ProgramsMenu",type:ControlType.MenuItem)));
                report[name]=ui.Capture(bar,name+"-"+review.Scale);
            }
            async Task Uninstall()
            {
                Phase("uninstall-and-profile-retention");
                Identity();PhysicalDesktopPolicy.Require(actor==null||actor.HasExited,"installed-writers-still-running");owner.VerifyProfile(true);owner.VerifyInstalled();
                var before=owner.ProfileSnapshot();var proof=new InstalledCleanupState{OwnedReceipt=owner.ProfileCreated&&owner.InstallVerified,PayloadMatches=true,RegistryOwned=true,ShortcutOwned=true,WritersStopped=true,RegistrationsUnchanged=owner.RegistrationsUnchanged(),KnownContents=true};
                Check(PhysicalInstalledPolicy.CanUninstall(review,proof),"installed-owned-uninstall-admission");
                Check(await Execute(Path.Combine(owner.Install,"RemovePlanBWindows.exe"),new[]{"/S"},90)==0,"installed-uninstaller-exits");
                await Wait(owner.Removed,"installed-owned-files-registry-shortcut-removed");owner.UninstallVerified=true;
                var after=owner.ProfileSnapshot();Check(PhysicalInstalledPolicy.SameInventory(before,after),"installed-uninstall-retains-all-profile-bytes");owner.RetentionVerified=true;
                report["retainedProfile"]=before.Select(x=>new{area=x.Key.StartsWith(review.ProfileLocalDirectory,StringComparison.OrdinalIgnoreCase)?"local":"roaming",name=Path.GetFileName(x.Key),sha256=x.Value}).ToArray();
                Check(owner.RegistrationsUnchanged(),"installed-uninstall-no-shell-startup-changes");
            }
            async Task Workflow()
            {
                try
                {
                    package=InstalledPackage.Verify(review);owner=new(review,package);
                    report["shippingPackage"]=new{review.Installer,review.InstallerSha256,review.PackageManifest,review.PackageManifestSha256,review.ReleaseManifest,review.ReleaseManifestSha256,review.Sbom,review.SbomSha256,review.PackageChecksums,review.PackageChecksumsSha256,package.Version,payloadFiles=package.Payload.Count,package.ManagedImagesChecked,publish=review.Binaries};
                    Check(PhysicalInstalledPolicy.CanInstall(review,PhysicalDesktopNative.ReadContext(),owner.InitialState()),"installed-reviewed-fresh-state-and-consent");
                    Phase("preseed-existing-synthetic-profile");owner.CreateProfile();var preseed=owner.ProfileSnapshot();
                    Phase("install-exact-shipping-package");Check(await Execute(PhysicalDesktopPolicy.Within(review.Workspace,review.Installer),new[]{"/S"},90,markAttempt:()=>installerAttempted=true)==0,"installed-silent-per-user-no-opt-ins");owner.VerifyInstalled(true);
                    Check(PhysicalInstalledPolicy.SameInventory(preseed,owner.ProfileSnapshot()),"installed-existing-synthetic-profile-preserved-by-installer");
                    Phase("installed-cli-inclusion");Check(await Execute(owner.Cli,new[]{"commands","list","--json"},20,true)==0,"installed-shipping-cli-included-and-runs");
                    Check(await Execute(owner.Cli,new[]{"widgets","list","--json"},20,true)==0,"installed-shipping-widget-catalog");
                    await Launch(false);await Menu(PhysicalInstalledPolicy.InitialAlias,"installed-menu-before-alias");
                    Phase("real-alias-edit");var row=await ui.EditAlias(PhysicalInstalledPolicy.EditedAlias,()=>owner.AliasLabel()==PhysicalInstalledPolicy.EditedAlias);await Wait(()=>owner.AliasLabel()==PhysicalInstalledPolicy.EditedAlias,"installed-real-editor-save-applied");
                    var list=await ui.Ready(id:"AliasEditorRows");
                    report["installed-alias-row"]=ui.Capture(row,"installed-alias-row-"+review.Scale,crop=>{report["installed-alias-row-scope"]=new{uiaProbes=ui.VerifySyntheticRowCrop(row,crop),missedProbes=0,allScrollViewportsContainCrop=true};var viewport=list.Current.BoundingRectangle;PhysicalDesktopPolicy.Require(crop.Left>=viewport.Left&&crop.Top>=viewport.Top&&crop.Right<=viewport.Right&&crop.Bottom<=viewport.Bottom,"installed-synthetic-row-inside-viewport");});
                    File.WriteAllText(Path.Combine(output,"installed-alias-row-"+review.Scale+".uia.json"),JsonSerializer.Serialize(ui.SyntheticUia(row)));
                    await ui.CloseSettings();await Menu(PhysicalInstalledPolicy.EditedAlias,"installed-menu");
                    Phase("damaged-config-offline-and-live-rejection");owner.WriteConfig(InstalledRecoveryOwnership.Broken);
                    Check(await Execute(owner.Cli,new[]{"config","validate","--config",Path.Combine(review.ProfileRoamingDirectory,"config"),"--json"},20,true)==3 && OfflineRejected("invalid-toml"),"installed-damaged-config-rejected-offline");
                    Check(await Execute(owner.Cli,new[]{"config","reload","--json"},20,true)==3 && ReloadRejected("invalid-toml"),"installed-damaged-live-reload-rejected");await Menu(PhysicalInstalledPolicy.EditedAlias,"installed-menu-damaged");await Exit(false);
                    await Launch(false);await Menu("planb.installed.synthetic","installed-menu-damaged-startup");
                    Phase("missing-widget-offline-and-live-rejection");owner.WriteConfig(InstalledRecoveryOwnership.MissingWidget);
                    Check(await Execute(owner.Cli,new[]{"config","validate","--config",Path.Combine(review.ProfileRoamingDirectory,"config"),"--json"},20,true)==3 && OfflineRejected("unknown-widget-or-replacement"),"installed-absent-optional-widget-rejected");
                    Check(await Execute(owner.Cli,new[]{"config","reload","--json"},20,true)==3 && ReloadRejected("unknown-widget-or-replacement"),"installed-missing-widget-live-reload-rejected");await Menu("planb.installed.synthetic","installed-menu-missing-widget");await Exit(false);
                    await Launch(true);var recovery=await ui.Ready(id:"RecoveryWindow",type:ControlType.Window);var diagnostics=await ui.Ready(id:"RecoveryDiagnostics",type:ControlType.Button,scope:recovery);var restore=await ui.Ready(id:"RecoveryExit",type:ControlType.Button,scope:recovery);
                    Check(diagnostics.Current.IsEnabled&&!diagnostics.Current.IsOffscreen&&restore.Current.IsEnabled&&!restore.Current.IsOffscreen,"installed-real-recovery-controls-visible");
                    const string heading="Plan-B Windows recovery",message="Optional extensions and custom themes are bypassed on recovery startup. Your settings and files are retained. Explorer remains in control of Windows. Open diagnostics or close Plan-B Windows.";
                    var title=await ui.Ready(name:heading,type:ControlType.Text,scope:recovery);var explanation=await ui.Ready(name:message,type:ControlType.Text,scope:recovery);
                    var content=new[]{title,explanation,diagnostics,restore};Check(content.All(x=>!x.Current.IsOffscreen&&x.Current.BoundingRectangle.Height>0),"installed-complete-recovery-message-visible");
                    // Union includes every recovery message/button and excludes rounded window chrome.
                    var rects=content.Select(x=>x.Current.BoundingRectangle).ToArray();var crop=System.Drawing.Rectangle.FromLTRB((int)Math.Floor(rects.Min(x=>x.Left)),(int)Math.Floor(rects.Min(x=>x.Top)),(int)Math.Ceiling(rects.Max(x=>x.Right)),(int)Math.Ceiling(rects.Max(x=>x.Bottom)));
                    report["installed-recovery"]=ui.Capture(recovery,"installed-recovery-"+review.Scale,approvedCrop:crop);
                    File.WriteAllText(Path.Combine(output,"installed-recovery-"+review.Scale+".uia.json"),JsonSerializer.Serialize(new[]{ui.Observe(recovery,new[]{heading}),ui.Observe(title,new[]{heading}),ui.Observe(explanation,new[]{message}),ui.Observe(diagnostics,new[]{"Open diagnostics"}),ui.Observe(restore,new[]{"Close Plan-B Windows"})}));
                    await Exit(true);Phase("repair-owned-configuration");owner.RepairConfiguration();await Launch(false);await Menu(PhysicalInstalledPolicy.EditedAlias,"installed-menu-repaired");await Exit(false);
                    await Uninstall();owner.DeleteProfileVerified(true);await DesktopAvailable("installed-original-desktop-and-owned-data-cleanup");report["status"]="passed";
                }
                catch(Exception error){report["failure"]=new{phase,stage,guard=error is PhysicalGuardException?error.Message:null,detail=ComponentFailure.Describe(error)};}
                finally
                {
                    cleaning=true;
                    async Task Cleanup(string id,Func<Task> action){try{await action();}catch(Exception error){cleanup.Add(new{id,phase,stage,guard=error is PhysicalGuardException?error.Message:null,detail=ComponentFailure.Describe(error)});}}
                    await Cleanup("installed-owned-process-stop",async()=>
                    {
                        if(actor!=null&&!actor.HasExited){Identity();PhysicalDesktopPolicy.Require(PhysicalDesktopPolicy.SamePath(actor.MainModule.FileName,owner.App)&&owner.AppPids.Contains(actor.Id),"installed-stop-owner");actor.Kill();await actor.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));observations.Add(new{phase="owned-app-forced-stop",pid=actor.Id});}
                        actor?.Dispose();actor=null;
                    });
                    if(owner?.InstallVerified==true&&!owner.UninstallVerified)await Cleanup("installed-owned-uninstall",Uninstall);
                    if(owner?.ProfileCreated==true)
                    {
                        if(!installerAttempted)await Cleanup("installed-prelaunch-owned-profile-remove",()=>{owner.DeleteBeforeInstallerLaunchVerified(installerAttempted);report["prelaunchProfileRemoved"]=true;return Task.CompletedTask;});
                        else await Cleanup("installed-owned-profile-retention-and-removal",()=>{PhysicalDesktopPolicy.Require(owner.UninstallVerified&&owner.RetentionVerified,"installed-retention-not-established");owner.DeleteProfileVerified(true);return Task.CompletedTask;});
                    }
                    if(owner!=null)await Cleanup("installed-final-registration-integrity",()=>{PhysicalDesktopPolicy.Require(owner.RegistrationsUnchanged(),"installed-registration-drift");return Task.CompletedTask;});
                    if(cleanup.Count>0)report["status"]="failed";report["installedStage"]=stage;report["processOwnership"]="All tested widgets belong to exact installed app PID/start/image; controller input/backdrop HWNDs are separate and never evidence substitutes.";
                    report["limits"]="Explicit /recovery=true tested; no injected render/MEF faults, sign-in or default-shell changes. OS package discovery stays internal; only synthetic alias row queried/edited/captured. Hard-kill or unverified partial install leaves state for separately reviewed recovery, never arbitrary deletion.";

                }
            }
            int controllerThread=Environment.CurrentManagedThreadId;
            try
            {
                InstalledControllerDispatcher.Run(controller.Dispatcher,Workflow,()=>
                {
                    report["shutdownOnOwnerThread"]=controller.Dispatcher.CheckAccess()&&Environment.CurrentManagedThreadId==controllerThread;
                    PhysicalDesktopPolicy.Require((bool)report["shutdownOnOwnerThread"],"installed-controller-shutdown-thread");controller.Shutdown();
                });
            }
            catch(Exception error){cleanup.Add(new{id="installed-controller-dispatcher",guard=error is PhysicalGuardException?error.Message:null,detail=ComponentFailure.Describe(error)});report["status"]="failed";}
            finally
            {
                report["installerAttempted"]=installerAttempted;
                report["controllerDispatcher"]=new{ownerThread=Environment.CurrentManagedThreadId==controllerThread,controller.Dispatcher.HasShutdownStarted,controller.Dispatcher.HasShutdownFinished};
                report["awarenessBeforeRestore"]=DesktopTransitionsScenario.DpiAwareness();
                try{dpiScope.Restore();report["controllerDpiRestored"]=true;}
                catch(Exception error){cleanup.Add(new{id="installed-controller-dpi-restore",guard=error is PhysicalGuardException?error.Message:null,detail=ComponentFailure.Describe(error)});report["controllerDpiRestored"]=false;}
                report["controllerDpiRestoration"]=dpiScope.Restoration;
                if(cleanup.Count>0)report["status"]="failed";
                report["limits"]="Explicit /recovery=true is a planned stage; consult completed checks for executed coverage. No injected render/MEF faults, sign-in or default-shell changes. OS package discovery stays internal; only synthetic alias row queried/edited/captured. Unverified partial installation is retained, never arbitrarily removed.";
                File.WriteAllText(Path.Combine(output,"InstalledRecovery-after-cold-"+options["resolution"]+".json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
            }
            return (string)report["status"]=="passed"?0:1;
        }
    }
}
