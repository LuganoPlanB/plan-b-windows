// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Testing.Physical;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace PlanBDesktop.Testing
{
    // UIA never inventories the discovery list. Only exact synthetic row matches
    // and fixed product controls are queried, and only approved rectangles captured.
    internal sealed class InstalledRecoveryUi
    {
        [StructLayout(LayoutKind.Sequential)] private struct Point {public int X,Y;}
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window,uint flags);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        private readonly PhysicalReview review;
        private readonly Func<Process> current;
        private readonly Action guard;
        private readonly Func<Func<bool>,string,Task> wait;
        private readonly Action identityGuard;
        private readonly ICollection<string> checks;
        private readonly ICollection<object> observations;
        private readonly Action<string> stage;
        internal InstalledRecoveryUi(PhysicalReview review,Func<Process> current,Action guard,Func<Func<bool>,string,Task> wait,Action identityGuard,ICollection<string> checks,ICollection<object> observations,Action<string> stage)
        {this.review=review;this.current=current;this.guard=guard;this.wait=wait;this.identityGuard=identityGuard;this.checks=checks;this.observations=observations;this.stage=stage;}
        private static Condition Match(string id=null,string name=null,ControlType type=null)
        {
            var filters=new List<Condition>();if(id!=null)filters.Add(new PropertyCondition(AutomationElement.AutomationIdProperty,id));
            if(name!=null)filters.Add(new PropertyCondition(AutomationElement.NameProperty,name));if(type!=null)filters.Add(new PropertyCondition(AutomationElement.ControlTypeProperty,type));
            return filters.Count==1?filters[0]:new AndCondition(filters.ToArray());
        }
        internal AutomationElement[] Roots()
        {
            guard();int pid=current().Id;
            return AutomationElement.RootElement.FindAll(TreeScope.Children,new PropertyCondition(AutomationElement.ProcessIdProperty,pid)).Cast<AutomationElement>().ToArray();
        }
        private int queryDiagnostics;
        private object lastQueryDiagnostic;
        private readonly Dictionary<string,(string Id,string Name,ControlType Type)> knownQueries=new(StringComparer.Ordinal);
        internal AutomationElement Find(string id=null,string name=null,ControlType type=null,AutomationElement scope=null,bool allowOffscreen=false)
        {
            guard();var found=new List<AutomationElement>();
            foreach(var root in scope==null?Roots():new[]{scope})
            {
                // The provider filters by known identity; no unmatched Name is read or logged.
                found.AddRange(root.FindAll(TreeScope.Subtree,Match(id,name,type)).Cast<AutomationElement>());
            }
            var currentInfo=found.Select(x=>x.Current).ToArray();
            PhysicalDesktopPolicy.Require(currentInfo.All(x=>x.ProcessId==current().Id),"installed-uia-foreign-process");
            var candidates=found.Select((x,i)=>new InstalledUiaCandidate(x.GetRuntimeId(),!currentInfo[i].IsOffscreen && !currentInfo[i].BoundingRectangle.IsEmpty && currentInfo[i].BoundingRectangle.Width>0 && currentInfo[i].BoundingRectangle.Height>0)).ToArray();
            var identities=new Dictionary<string,int>(StringComparer.Ordinal);
            var details=candidates.Take(64).Select((x,i)=>
            {
                string key=string.Join(",",x.RuntimeId??Array.Empty<int>());if(!identities.ContainsKey(key))identities[key]=identities.Count+1;
                var c=currentInfo[i];var b=c.BoundingRectangle;
                double[] bounds=b.IsEmpty || !double.IsFinite(b.Left) || !double.IsFinite(b.Top) || !double.IsFinite(b.Right) || !double.IsFinite(b.Bottom)?null:new[]{b.Left,b.Top,b.Right,b.Bottom};
                return new{identity=identities[key],owned=true,role=c.ControlType.ProgrammaticName,c.IsEnabled,c.IsOffscreen,bounds};
            }).ToArray();
            object Diagnostic()=>new{phase="installed-known-uia-query",requestedId=id,requestedName=name,requestedRole=type?.ProgrammaticName,allowOffscreen,matches=found.Count,distinctIdentities=identities.Count,candidates=details};
            lastQueryDiagnostic=Diagnostic();
            try
            {
                int selected=InstalledUiaSelection.Pick(candidates,allowOffscreen);
                if(queryDiagnostics++<64)observations.Add(Diagnostic());
                if(selected<0)return null;
                string key=string.Join(",",candidates[selected].RuntimeId);
                PhysicalDesktopPolicy.Require(knownQueries.ContainsKey(key)||knownQueries.Count<256,"installed-uia-identity-history-limit");
                knownQueries[key]=(id,name,type);return found[selected];
            }
            catch{observations.Add(Diagnostic());throw;}
        }
        internal async Task<AutomationElement> Ready(string id=null,string name=null,ControlType type=null,AutomationElement scope=null,bool allowOffscreen=false)
        {
            AutomationElement result=null;lastQueryDiagnostic=null;
            try{await wait(()=>{result=Find(id,name,type,scope,allowOffscreen);return result!=null;},"installed-known-control");return result;}
            catch{if(lastQueryDiagnostic!=null)observations.Add(lastQueryDiagnostic);throw;}
        }
        private static double[] SafeBounds(System.Windows.Rect rect)=>InstalledCaptureScope.SafeBounds(rect.IsEmpty,rect.Left,rect.Top,rect.Right,rect.Bottom);

        private static bool ValidBounds(System.Windows.Rect rect)=>!rect.IsEmpty && rect.Width>0 && rect.Height>0 && double.IsFinite(rect.Left+rect.Top+rect.Right+rect.Bottom);
        private static IntPtr CenterHit(System.Windows.Rect rect)=>ValidBounds(rect)?GetAncestor(WindowFromPoint(new Point{X=(int)(rect.Left+rect.Width/2),Y=(int)(rect.Top+rect.Height/2)}),2):IntPtr.Zero;
        private InstalledUiaOwnerProof OwnerProof(IntPtr window,System.Windows.Rect rect,bool chainOwned=true)
        {
            var actor=current();bool owned=window!=IntPtr.Zero && HostedDesktopNative.WindowProcessId(window)==actor.Id;
            var bounds=owned?HostedDesktopNative.WindowBounds(window):null;bool valid=ValidBounds(rect);
            return new(!actor.HasExited,actor.SessionId==review.SessionId,chainOwned,owned,owned && HostedDesktopNative.IsWindowVisible(window),valid,
                bounds!=null && valid && rect.Left>=bounds[0] && rect.Top>=bounds[1] && rect.Right<=bounds[2] && rect.Bottom<=bounds[3]);
        }
        private int ownerDiagnostics;
        private void OwnerDiagnostic(AutomationElement element,string purpose,IntPtr logical,IntPtr hit,bool failed=false)
        {
            if(!failed && ownerDiagnostics++>=96)return;
            var rect=element.Current.BoundingRectangle;knownQueries.TryGetValue(string.Join(",",element.GetRuntimeId()),out var query);
            object Describe(IntPtr window)
            {
                var proof=OwnerProof(window,rect);var bounds=proof.NativeOwned?HostedDesktopNative.WindowBounds(window):null;
                return new{owned=proof.NativeOwned,visible=proof.NativeVisible,proof.PinnedProcessLive,proof.SameSession,bounds,
                    width=bounds==null?(int?)null:bounds[2]-bounds[0],height=bounds==null?(int?)null:bounds[3]-bounds[1],containsElement=proof.InsideWindow};
            }
            observations.Add(new{phase="installed-known-uia-owner",purpose,failed,requestedId=query.Id,requestedName=query.Name,requestedRole=query.Type?.ProgrammaticName,
                elementBounds=ValidBounds(rect)?new[]{rect.Left,rect.Top,rect.Right,rect.Bottom}:null,
                logical=Describe(logical),centerHit=Describe(hit),hitEqualsLogical=hit!=IntPtr.Zero && hit==logical,pid=current().Id});
        }
        internal IntPtr FocusOwner(AutomationElement element)
        {
            guard();int pid=current().Id;
            for(var node=element;node!=null;node=TreeWalker.ControlViewWalker.GetParent(node))
            {
                var c=node.Current;
                if(c.ProcessId!=pid){OwnerDiagnostic(element,"focus-owner-chain",IntPtr.Zero,IntPtr.Zero,true);throw new PhysicalGuardException("installed-uia-owner-chain");}
                if(c.NativeWindowHandle==0)continue;
                var window=new IntPtr(c.NativeWindowHandle);bool valid=InstalledUiaSelection.CanFocusOwner(OwnerProof(window,element.Current.BoundingRectangle));
                OwnerDiagnostic(element,"focus",window,CenterHit(element.Current.BoundingRectangle),!valid);
                PhysicalDesktopPolicy.Require(valid,"installed-uia-focus-owner");return window;
            }
            OwnerDiagnostic(element,"focus-missing-owner",IntPtr.Zero,IntPtr.Zero,true);throw new PhysicalGuardException("installed-uia-focus-owner");
        }

        internal IntPtr Window(AutomationElement element)
        {
            // Capture keeps physical containment and runtime association. Focus
            // uses the logical owner separately, including merged popup peers.
            IntPtr logical=FocusOwner(element);var rect=element.Current.BoundingRectangle;int pid=current().Id;
            IntPtr hit=CenterHit(rect);var logicalProof=OwnerProof(logical,rect);
            bool insideLogical=InstalledUiaSelection.CanCaptureSurface(logicalProof);
            var physicalProof=OwnerProof(hit,rect);bool physicalOwned=InstalledUiaSelection.CanCaptureSurface(physicalProof);
            OwnerDiagnostic(element,"capture",logical,hit,!insideLogical && !physicalOwned);
            PhysicalDesktopPolicy.Require(logicalProof.BoundsValid,"installed-uia-window-bounds");
            if(insideLogical)return logical;
            PhysicalDesktopPolicy.Require(physicalOwned,"installed-uia-popup-physical-owner");
            int[] runtime=element.GetRuntimeId();string key=string.Join(",",runtime);
            PhysicalDesktopPolicy.Require(knownQueries.TryGetValue(key,out var query),"installed-uia-popup-known-query");
            var physical=AutomationElement.FromHandle(hit);
            bool same=physical.FindAll(TreeScope.Subtree,Match(query.Id,query.Name,query.Type)).Cast<AutomationElement>()
                .Any(x=>x.Current.ProcessId==pid && x.GetRuntimeId().SequenceEqual(runtime));
            if(!same)OwnerDiagnostic(element,"capture-runtime-scope",logical,hit,true);
            PhysicalDesktopPolicy.Require(same,"installed-uia-popup-runtime-scope");return hit;
        }
        private async Task ActionGuard(AutomationElement element)
        {
            guard();PhysicalDesktopPolicy.Require(element.Current.ProcessId==current().Id && element.Current.IsEnabled,"installed-control-not-owned-enabled");
            for(int key=1;key<256;key++)PhysicalDesktopPolicy.Require(GetAsyncKeyState(key)>=0,"installed-input-busy");
            IntPtr window=FocusOwner(element);if(HostedDesktopNative.WindowProcessId(GetForegroundWindow())!=current().Id)await PhysicalInputFixture.AcquireExternal(window,current().Id,identityGuard,checks,observations);guard();element.SetFocus();
            PhysicalDesktopPolicy.Require(HostedDesktopNative.WindowProcessId(GetForegroundWindow())==current().Id,"installed-owned-foreground-required");
        }
        internal async Task Invoke(AutomationElement element)
        {await ActionGuard(element);PhysicalDesktopPolicy.Require(!element.Current.IsOffscreen,"installed-control-offscreen");((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();}
        internal async Task Select(AutomationElement element){await ActionGuard(element);((SelectionItemPattern)element.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();}
        internal async Task Expand(AutomationElement element,bool expand)
        {await ActionGuard(element);var pattern=(ExpandCollapsePattern)element.GetCurrentPattern(ExpandCollapsePattern.Pattern);if(expand)pattern.Expand();else pattern.Collapse();await wait(()=>pattern.Current.ExpandCollapseState==(expand?ExpandCollapseState.Expanded:ExpandCollapseState.Collapsed),expand?"installed-menu-expanded":"installed-menu-collapsed");}
        internal async Task OpenPrograms()=>await Expand(await Ready(id:"ProgramsMenu",type:ControlType.MenuItem),true);
        internal async Task OpenPlanB()=>await Expand(await Ready(id:"PlanBMenu",type:ControlType.MenuItem),true);
        internal async Task OpenSettings()
        {await OpenPlanB();await Invoke(await Ready(name:"Plan B Windows Settings",type:ControlType.MenuItem));await Ready(name:"Plan B Windows Settings",type:ControlType.Window);}
        internal async Task CloseSettings()
        {var settings=await Ready(name:"Plan B Windows Settings",type:ControlType.Window);await ActionGuard(settings);((WindowPattern)settings.GetCurrentPattern(WindowPattern.Pattern)).Close();await wait(()=>Find(name:"Plan B Windows Settings",type:ControlType.Window)==null,"installed-settings-closed");}
        private async Task MoveOwnedScroll(AutomationElement viewport,ScrollPattern scroll,Action move,Func<double,bool> reached,string id)
        {
            guard();PhysicalDesktopPolicy.Require(viewport.Current.ProcessId==current().Id && viewport.Current.IsEnabled &&
                HostedDesktopNative.WindowProcessId(GetForegroundWindow())==current().Id,"installed-owned-scroll-admission");
            FocusOwner(viewport);for(int key=1;key<256;key++)PhysicalDesktopPolicy.Require(GetAsyncKeyState(key)>=0,"installed-input-busy");
            double before=scroll.Current.VerticalScrollPercent,last=double.NaN;int stable=0;var rect=viewport.Current.BoundingRectangle;
            PhysicalDesktopPolicy.Require(double.IsFinite(before) && before>=0 && before<=100,"installed-owned-scroll-position");
            observations.Add(new{phase="installed-owned-scroll-start",id,before,viewportBounds=ValidBounds(rect)?new[]{rect.Left,rect.Top,rect.Right,rect.Bottom}:null,pid=current().Id});
            move();
            await wait(()=>
            {
                guard();PhysicalDesktopPolicy.Require(viewport.Current.ProcessId==current().Id,"installed-owned-scroll-process");
                double now=scroll.Current.VerticalScrollPercent;PhysicalDesktopPolicy.Require(double.IsFinite(now) && now>=0 && now<=100,"installed-owned-scroll-position");
                stable=now==last?stable+1:0;last=now;return reached(now) && stable>=2;
            },id);
            observations.Add(new{phase="installed-owned-scroll",id,before,after=last,stableSamples=stable+1,pid=current().Id});
        }
        private static bool Inside(System.Windows.Rect element,System.Windows.Rect viewport)=>ValidBounds(element) && ValidBounds(viewport) &&
            element.Left>=viewport.Left && element.Top>=viewport.Top && element.Right<=viewport.Right && element.Bottom<=viewport.Bottom;
        private List<(AutomationElement Element,ScrollPattern Scroll)> ScrollAncestors(AutomationElement element)
        {
            var result=new List<(AutomationElement,ScrollPattern)>();int depth=0,pid=current().Id;
            for(var node=TreeWalker.ControlViewWalker.GetParent(element);node!=null;node=TreeWalker.ControlViewWalker.GetParent(node))
            {
                PhysicalDesktopPolicy.Require(++depth<=64 && node.Current.ProcessId==pid,"installed-scroll-ancestor-owner");
                if(node.TryGetCurrentPattern(ScrollPattern.Pattern,out var value) && ((ScrollPattern)value).Current.VerticallyScrollable)result.Add((node,(ScrollPattern)value));
                if(node.Current.NativeWindowHandle!=0)break;
            }
            return result;
        }
        private async Task RevealKnownControl(AutomationElement element,string id)
        {
            guard();var ancestors=ScrollAncestors(element);
            foreach(var ancestor in ancestors)
            {
                int moves=0;
                while(!Inside(element.Current.BoundingRectangle,ancestor.Element.Current.BoundingRectangle))
                {
                    var rect=element.Current.BoundingRectangle;var viewport=ancestor.Element.Current.BoundingRectangle;
                    bool up=rect.Top<viewport.Top;double before=ancestor.Scroll.Current.VerticalScrollPercent;
                    bool canMove=ValidBounds(rect) && rect.Width<=viewport.Width && rect.Height<=viewport.Height && ++moves<=32 && (up?before>0:before<100);
                    if(!canMove)observations.Add(new{phase="installed-known-control-clipped",id,moves,elementBounds=ValidBounds(rect)?new[]{rect.Left,rect.Top,rect.Right,rect.Bottom}:null,
                        viewportBounds=ValidBounds(viewport)?new[]{viewport.Left,viewport.Top,viewport.Right,viewport.Bottom}:null,pid=current().Id});
                    PhysicalDesktopPolicy.Require(canMove,"installed-known-control-cannot-reveal");
                    await MoveOwnedScroll(ancestor.Element,ancestor.Scroll,()=>ancestor.Scroll.Scroll(ScrollAmount.NoAmount,up?ScrollAmount.SmallDecrement:ScrollAmount.SmallIncrement),
                        now=>up?now<before:now>before,id);
                }
            }
            await wait(()=>!element.Current.IsOffscreen && ValidBounds(element.Current.BoundingRectangle) &&
                OwnerProof(FocusOwner(element),element.Current.BoundingRectangle).InsideWindow &&
                ancestors.All(x=>Inside(element.Current.BoundingRectangle,x.Element.Current.BoundingRectangle)),id+"-fully-visible");
        }
        private async Task<AutomationElement> SyntheticAliasRow(string label,AutomationElement list)
        {
            guard();PhysicalDesktopPolicy.Require(list.Current.ProcessId==current().Id,"installed-alias-list-owner");int attempts=0;bool scrollAvailable=false;InstalledAliasScroll? lastStep=null;
            try
            {
                var row=await InstalledUiaSelection.FindSyntheticAlias(label,
                    ()=>Find(name:label,type:ControlType.ListItem,scope:list,allowOffscreen:true),
                    async step=>
                    {
                        guard();lastStep=step;attempts++;
                        if(!list.TryGetCurrentPattern(ScrollPattern.Pattern,out var value) || !((ScrollPattern)value).Current.VerticallyScrollable)return false;
                        scrollAvailable=true;var scroll=(ScrollPattern)value;double before=scroll.Current.VerticalScrollPercent;
                        if(step==InstalledAliasScroll.Next && before>=100)return false;
                        await MoveOwnedScroll(list,scroll,()=>
                        {
                            if(step==InstalledAliasScroll.Next)scroll.Scroll(ScrollAmount.NoAmount,ScrollAmount.LargeIncrement);
                            else scroll.SetScrollPercent(ScrollPattern.NoScroll,step==InstalledAliasScroll.Bottom?100:0);
                        },now=>step==InstalledAliasScroll.Bottom?now==100:step==InstalledAliasScroll.Top?now==0:now>before,"installed-synthetic-alias-scroll-"+step);
                        return true;
                    });
                // This peer came only from the exact synthetic caption query.
                guard();PhysicalDesktopPolicy.Require(row.Current.ProcessId==current().Id,"installed-synthetic-row-owner");
                if(row.TryGetCurrentPattern(VirtualizedItemPattern.Pattern,out var virtualized))((VirtualizedItemPattern)virtualized).Realize();
                if(row.TryGetCurrentPattern(ScrollItemPattern.Pattern,out var item))((ScrollItemPattern)item).ScrollIntoView();
                await RevealKnownControl(row,"installed-synthetic-alias-row");
                observations.Add(new{phase="installed-synthetic-alias-found",label,attempts,scrollAvailable,lastStep=lastStep?.ToString(),pid=current().Id});return row;
            }
            catch{observations.Add(new{phase="installed-synthetic-alias-search-failed",label,attempts,scrollAvailable,lastStep=lastStep?.ToString(),pid=current().Id});if(lastQueryDiagnostic!=null)observations.Add(lastQueryDiagnostic);throw;}
        }
        internal int VerifySyntheticRowCrop(AutomationElement row,Rectangle crop)
        {
            identityGuard();var rect=new System.Windows.Rect(crop.Left,crop.Top,crop.Width,crop.Height);int[] identity=row.GetRuntimeId();int probes=0;
            PhysicalDesktopPolicy.Require(ScrollAncestors(row).All(x=>Inside(rect,x.Element.Current.BoundingRectangle)),"installed-synthetic-row-inside-visible-viewports");
            for(int y=crop.Top+1;y<crop.Bottom;y+=8)for(int x=crop.Left+1;x<crop.Right;x+=8)
            {
                probes++;var hit=AutomationElement.FromPoint(new System.Windows.Point(x,y));bool inside=false;int depth=0;
                for(var node=hit;node!=null;node=TreeWalker.ControlViewWalker.GetParent(node))
                {
                    PhysicalDesktopPolicy.Require(++depth<=64 && node.Current.ProcessId==current().Id,"installed-synthetic-row-hit-owner");
                    if(node.GetRuntimeId().SequenceEqual(identity)){inside=true;break;}
                    if(node.Current.NativeWindowHandle!=0)break;
                }
                PhysicalDesktopPolicy.Require(inside,"installed-synthetic-row-crop-hit-scope");
            }
            return probes;
        }

        internal async Task<AutomationElement> EditAlias(string label,Func<bool> saved)
        {
            PhysicalDesktopPolicy.Require(label==PhysicalInstalledPolicy.EditedAlias && saved!=null,"installed-synthetic-alias-edit-identity");
            await OpenSettings();var tab=await Ready(id:"TabApplications",type:ControlType.TabItem);await Select(tab);
            await Invoke(await Ready(id:"DiscoverAliases",type:ControlType.Button));
            // No names, row counts, screenshots or UIA dumps from other results.
            var list=await Ready(id:"AliasEditorRows");await wait(()=>list.Current.IsEnabled,"installed-alias-discovery-settled");
            var row=await SyntheticAliasRow(PhysicalInstalledPolicy.InitialAlias,list);
            PhysicalDesktopPolicy.Require(row.Current.HelpText=="User alias","installed-synthetic-row-origin");
            var editor=await Ready(type:ControlType.Edit,scope:row);await ActionGuard(editor);
            ((ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern)).SetValue(label);
            var selected=await Ready(type:ControlType.CheckBox,scope:row);await ActionGuard(selected);var toggle=(TogglePattern)selected.GetCurrentPattern(TogglePattern.Pattern);if(toggle.Current.ToggleState!=ToggleState.On)toggle.Toggle();
            foreach(var outer in ScrollAncestors(list))await MoveOwnedScroll(outer.Element,outer.Scroll,()=>outer.Scroll.SetScrollPercent(ScrollPattern.NoScroll,100),now=>now==100,"installed-alias-footer");
            var confirm=await Ready(id:"ConfirmAliasChanges",type:ControlType.CheckBox);await RevealKnownControl(confirm,"installed-alias-confirm");await ActionGuard(confirm);toggle=(TogglePattern)confirm.GetCurrentPattern(TogglePattern.Pattern);if(toggle.Current.ToggleState!=ToggleState.On)toggle.Toggle();
            var shared=Find(id:"ConfirmSharedAliases");PhysicalDesktopPolicy.Require(shared==null || shared.Current.IsOffscreen,"installed-synthetic-alias-not-shared");
            var apply=await Ready(id:"ApplyAliases",type:ControlType.Button);await RevealKnownControl(apply,"installed-alias-apply");await wait(()=>apply.Current.IsEnabled,"installed-alias-apply-enabled");await Invoke(apply);
            await wait(saved,"installed-alias-editor-persisted");await wait(()=>list.Current.IsEnabled,"installed-alias-save-settled");
            var edited=await SyntheticAliasRow(label,list);PhysicalDesktopPolicy.Require(edited.Current.HelpText=="User alias","installed-edited-synthetic-row-origin");return edited;
        }
        internal async Task ExitNormal()
        {
            await OpenPlanB();await Invoke(await Ready(name:"Exit Plan B Windows...",type:ControlType.MenuItem));
            // Real confirmation; never pass a serialized confirmation or hold Shift.
            await Invoke(await Ready(name:"Exit Plan B Windows",type:ControlType.Button));
        }
        internal object Capture(AutomationElement element,string name,Action<Rectangle> scopeCheck=null,Rectangle? approvedCrop=null)
        {
            string captureStep=null,failureStep=null;
            void Stage(string step){captureStep=step;stage("installed-capture-"+name+"-"+step);}
            Stage("preflight");guard();IntPtr previous=HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));PhysicalDesktopPolicy.Require(previous!=IntPtr.Zero,"installed-capture-awareness");
            Bitmap bitmap=null;
            try
            {
                var actor=current();IntPtr surface=Window(element);var rect=element.Current.BoundingRectangle;
                var crop=Rectangle.FromLTRB((int)Math.Ceiling(rect.Left),(int)Math.Ceiling(rect.Top),(int)Math.Floor(rect.Right),(int)Math.Floor(rect.Bottom));
                if(approvedCrop.HasValue){PhysicalDesktopPolicy.Require(crop.Contains(approvedCrop.Value),"installed-capture-content-inside-owner");crop=approvedCrop.Value;}
                scopeCheck?.Invoke(crop);var target=PhysicalDesktopPolicy.Target(review.Scale);
                PhysicalDesktopPolicy.Require(crop.Width>0 && crop.Height>0 && crop.Left>=0 && crop.Top>=0 && crop.Right<=target.Width && crop.Bottom<=target.Height &&
                    HostedDesktopNative.GetDpiForWindow(surface)==target.Dpi,"installed-capture-bounds-and-dpi");
                bool Owned(){identityGuard();return !actor.HasExited && HostedDesktopNative.WindowProcessId(surface)==actor.Id;}
                object Verify(SyntheticCaptureBackdrop backdrop,string step)
                {
                    Stage(step);identityGuard();var first=backdrop.Verify();scopeCheck?.Invoke(crop);
                    PhysicalDesktopPolicy.Require(HostedDesktopNative.WindowProcessId(surface)==actor.Id && HostedDesktopNative.IsWindowVisible(surface) &&
                        HostedDesktopNative.TaskbarUnoccluded() && HostedDesktopNative.GetDpiForWindow(surface)==target.Dpi,"installed-capture-owned-surface");
                    int probes=0;for(int y=crop.Top+1;y<crop.Bottom;y+=8)for(int x=crop.Left+1;x<crop.Right;x+=8)
                    {probes++;PhysicalDesktopPolicy.Require(GetAncestor(WindowFromPoint(new Point{X=x,Y=y}),2)==surface,"installed-capture-unoccluded-crop");}
                    var now=element.Current.BoundingRectangle;PhysicalDesktopPolicy.Require(now==rect,"installed-capture-stable-layout");
                    return new{bounds=new[]{crop.Left,crop.Top,crop.Right,crop.Bottom},dpi=target.Dpi,probes,missedProbes=0,
                        backgroundBefore=SyntheticCaptureBackdrop.PublicObservation(first,actor.Id),background=SyntheticCaptureBackdrop.PublicObservation(backdrop.Verify(),actor.Id)};
                }
                var proof=InstalledCaptureScope.Run(guard,()=>SyntheticCaptureBackdrop.ForOwnedInstalledProcess(surface,crop,actor.Id,Owned),backdrop=>
                {
                    var before=Verify(backdrop,"verify-before");Stage("copy-owned-pixels");bitmap=new Bitmap(crop.Width,crop.Height);
                    using(var graphics=Graphics.FromImage(bitmap))graphics.CopyFromScreen(crop.Location,System.Drawing.Point.Empty,crop.Size,CopyPixelOperation.SourceCopy);
                    var after=Verify(backdrop,"verify-after");return (Before:before,After:after);
                },Stage,(step,error)=>{failureStep??=captureStep;observations.Add(new{phase="installed-capture-failure",capture=name,step,atStep=captureStep,
                    guard=error is PhysicalGuardException?error.Message:null,detail=ComponentFailure.Describe(error)});});
                Stage("write-owned-image");
                string path=Path.Combine(review.OutputDirectory,"component",name+".png");PhysicalDesktopPolicy.RejectLinks(path);PhysicalDesktopPolicy.Require(!File.Exists(path),"installed-capture-fresh-file");bitmap.Save(path,ImageFormat.Png);
                Stage("record-uia");var uia=Observe(element);
                return new{path=name+".png",sha256=PhysicalInstalledPolicy.HashFile(path),before=proof.Before,after=proof.After,uia};
            }
            catch{if(failureStep!=null)Stage("failed-at-"+failureStep);throw;}
            finally{try{bitmap?.Dispose();}finally{HostedDesktopNative.SetThreadDpiAwarenessContext(previous);}}
        }
        internal object Observe(AutomationElement element,string[] allowedNames=null)
        {
            guard();var c=element.Current;PhysicalDesktopPolicy.Require(c.ProcessId==current().Id,"installed-uia-record-owner");
            if(allowedNames!=null)PhysicalDesktopPolicy.Require(allowedNames.Contains(c.Name,StringComparer.Ordinal),"installed-uia-known-safe-name");
            var bounds=SafeBounds(c.BoundingRectangle);PhysicalDesktopPolicy.Require(c.IsOffscreen || bounds!=null,"installed-uia-visible-bounds");
            return new{automationId=c.AutomationId,role=c.ControlType.ProgrammaticName,name=allowedNames==null?null:c.Name,
                enabled=c.IsEnabled,offscreen=c.IsOffscreen,focused=c.HasKeyboardFocus,bounds,pid=c.ProcessId};
        }
        internal object SyntheticUia(AutomationElement root)
        {
            stage("installed-synthetic-row-uia");guard();
            PhysicalDesktopPolicy.Require(root.Current.ProcessId==current().Id && root.Current.Name==PhysicalInstalledPolicy.EditedAlias && root.Current.HelpText=="User alias","installed-edited-synthetic-uia-root");
            var values=root.FindAll(TreeScope.Subtree,Condition.TrueCondition).Cast<AutomationElement>().Select(x=>x.Current).ToArray();
            PhysicalDesktopPolicy.Require(values.Length<=32 && values.All(x=>x.ProcessId==current().Id),"installed-synthetic-uia-scope");
            var allowed=new[]{"",PhysicalInstalledPolicy.InitialAlias,PhysicalInstalledPolicy.EditedAlias,"User alias"};
            PhysicalDesktopPolicy.Require(values.Where(x=>!x.IsOffscreen).All(x=>allowed.Contains(x.Name,StringComparer.Ordinal) &&
                (x.HelpText=="" || x.HelpText=="User alias" || x.HelpText=="Proposed name")),"installed-synthetic-uia-text");
            return values.Select(c=>
            {
                var bounds=SafeBounds(c.BoundingRectangle);PhysicalDesktopPolicy.Require(c.IsOffscreen || bounds!=null,"installed-uia-visible-bounds");
                return new{automationId=c.AutomationId,name=c.IsOffscreen?null:c.Name,help=c.IsOffscreen?null:c.HelpText,role=c.ControlType.ProgrammaticName,
                    offscreen=c.IsOffscreen,enabled=c.IsEnabled,focused=c.HasKeyboardFocus,bounds,pid=c.ProcessId};
            }).ToArray();
        }
    }
}
