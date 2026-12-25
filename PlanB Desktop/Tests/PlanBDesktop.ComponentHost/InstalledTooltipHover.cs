// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Testing.Physical;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace PlanBDesktop.Testing
{
    internal sealed record InstalledTooltipResult(bool CandidateMatched,bool Attempted,bool Cleared,string Status);
    internal static class InstalledTooltipHover
    {
        private static InstalledTooltipBackground Background(PhysicalDesktopNative.TaskbarTooltipHover plan)
        {
            var point=new Point(plan.Point.X,plan.Point.Y);var element=AutomationElement.FromPoint(point);var current=element.Current;
            // Same reviewed empty native taskbar pane proof; no Name/ID/text read.
            return new(current.ProcessId==plan.ExplorerProcess,current.NativeWindowHandle==plan.Taskbar.ToInt64(),current.ClassName=="Shell_TrayWnd",
                current.ControlType==ControlType.Pane,!current.IsKeyboardFocusable,element.GetSupportedPatterns().Length==0,current.BoundingRectangle.Contains(point));
        }
        internal static async Task<InstalledTooltipResult> Recover(PhysicalReview review,InstalledTooltipPhase phase,Action verifyOwnedStoppedProfile,
            DateTime deadline,ICollection<object> observations)
        {
            bool stopped=InstalledTooltipProtocol.StoppedPhase(phase);
            PhysicalDesktopPolicy.Require(stopped && review.AllowPerUserInstallation && review.AllowTaskbarTooltipHoverRecovery,"installed-tooltip-not-authorized");
            IntPtr previous=HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));PhysicalDesktopPolicy.Require(previous!=IntPtr.Zero,"installed-tooltip-awareness");
            int attempts=0;bool restoreAttempted=false,cursorRestored=false;
            ConsoleState lastReturned=null;
            ConsoleState ReturnedDesktop()
            {
                verifyOwnedStoppedProfile();var fresh=PhysicalDesktopNative.ReadContext();PhysicalInstalledPolicy.ValidateLiveIdentity(review,fresh);
                PhysicalDesktopPolicy.Require(!fresh.ProfileAbsent,"installed-tooltip-returned-profile");fresh.OwnedSyntheticProfile=true;
                lastReturned=fresh;bool clean=InstalledDesktopQuiet.IsClean(fresh,false);
                bool candidate=!clean && InstalledDesktopQuiet.CanObserveExplorerTransient(fresh,false,true);
                bool transient=candidate && PhysicalDesktopNative.ConfirmInstalledExplorerTransient(review,fresh);
                if(candidate && !transient)
                {
                    // The popup may disappear between native observations. Only
                    // a fresh complete clean sample can replace that failed proof.
                    verifyOwnedStoppedProfile();fresh=PhysicalDesktopNative.ReadContext();PhysicalInstalledPolicy.ValidateLiveIdentity(review,fresh);
                    PhysicalDesktopPolicy.Require(!fresh.ProfileAbsent,"installed-tooltip-returned-profile");fresh.OwnedSyntheticProfile=true;
                    lastReturned=fresh;clean=InstalledDesktopQuiet.IsClean(fresh,false);
                }
                PhysicalDesktopPolicy.Require(clean || transient,"installed-tooltip-returned-unexpected-desktop");return fresh;
            }
            try
            {
                PhysicalDesktopNative.TaskbarTooltipHover Plan()=>PhysicalDesktopNative.PlanInstalledTaskbarTooltipHover(review,stopped,verifyOwnedStoppedProfile);
                var plan=Plan();if(plan==null)return new(false,false,false,"not-matched");
                var settle=DateTime.UtcNow.AddSeconds(5);if(deadline<settle)settle=deadline;int stable=1;
                while(stable<2 && DateTime.UtcNow<settle)
                {
                    await Task.Delay(150);var next=Plan();
                    if(next==null)return new(true,false,!PhysicalDesktopNative.TooltipStillVisible(plan),"changed-before-gesture");
                    if(!PhysicalDesktopNative.SameTooltipIdentity(plan,next))return new(true,false,false,"identity-changed");
                    stable=PhysicalDesktopNative.SameTaskbarTooltip(plan,next)?stable+1:1;plan=next;
                }
                if(stable<2)return new(true,false,false,"not-stable");
                var cursor=PhysicalDesktopNative.Cursor();PhysicalDesktopPolicy.Require(PhysicalDesktopNative.CursorOutsideTaskbar(plan,cursor),"installed-tooltip-prior-cursor-outside");
                for(int attempt=0;attempt<3 && (deadline-DateTime.UtcNow).TotalSeconds>=3;attempt++)
                {
                    if(!PhysicalDesktopNative.TooltipStillVisible(plan))break;
                    var current=Plan();PhysicalDesktopPolicy.Require(PhysicalDesktopNative.SameTaskbarTooltip(plan,current),"installed-tooltip-repeat-changed");
                    var background=Background(current);PhysicalDesktopPolicy.Require(background.Verified,"installed-tooltip-empty-background");
                    var prior=PhysicalDesktopNative.Cursor();PhysicalDesktopPolicy.Require(prior.X==cursor.X && prior.Y==cursor.Y,"installed-tooltip-prior-cursor-changed");
                    bool reached=false,stayed=false;restoreAttempted=false;cursorRestored=false;attempts++;
                    bool heldIdentity=false;InstalledTooltipBackground heldBackground=null;
                    var holdClock=System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        await InstalledTooltipProtocol.HoldAndReturn(async()=>
                        {
                            PhysicalDesktopNative.HoverInstalledTaskbarTooltip(review,current,stopped,verifyOwnedStoppedProfile,deadline);
                            reached=PhysicalDesktopNative.CursorAtTooltipTarget(current);PhysicalDesktopPolicy.Require(reached,"installed-tooltip-target-not-reached");
                            holdClock.Restart();await Task.Delay(750);
                        },()=>
                        {
                            // Fast target-only proof, then immediate return. No
                            // popup replan, profile content reads, full enumeration or extra dwell.
                            stayed=PhysicalDesktopNative.CursorAtTooltipTarget(current);PhysicalDesktopPolicy.Require(stayed,"installed-tooltip-target-not-stable");
                            heldIdentity=PhysicalDesktopNative.ConfirmInstalledTooltipHeldTarget(review,current);
                            PhysicalDesktopPolicy.Require(heldIdentity,"installed-tooltip-held-target-identity");
                            heldBackground=Background(current);return heldBackground;
                        },proof=>PhysicalDesktopPolicy.Require(proof.Verified,"installed-tooltip-held-background"),()=>
                        {
                            restoreAttempted=true;PhysicalDesktopNative.RestoreCursor(review,cursor);var returned=PhysicalDesktopNative.Cursor();
                            PhysicalDesktopPolicy.Require(returned.X==cursor.X && returned.Y==cursor.Y,"installed-tooltip-cursor-not-restored");cursorRestored=true;
                        });
                    }
                    finally
                    {
                        // Emitted after the finally return attempt, even if a
                        // held proof failed. No evidence work prolongs the hover.
                        observations.Add(new{phase="installed-tooltip-held",stage=phase.ToString(),attempt=attempt+1,reached,stayed,heldIdentity,
                            heldBackground,restoreAttempted,cursorRestored,heldAndReturnMs=holdClock.ElapsedMilliseconds});
                    }
                    var returned=PhysicalDesktopNative.Cursor();PhysicalDesktopPolicy.Require(PhysicalDesktopNative.CursorOutsideTaskbar(current,returned) &&
                        !PhysicalDesktopNative.CursorAtTooltipTarget(current),"installed-tooltip-target-not-left");
                    var returnedState=ReturnedDesktop();
                    observations.Add(new{phase="installed-tooltip-returned",stage=phase.ToString(),attempt=attempt+1,
                        clean=InstalledDesktopQuiet.IsClean(returnedState,false),state=PhysicalDesktopNative.PublicObservation(returnedState)});
                    var hide=DateTime.UtcNow.AddSeconds(2);if(deadline<hide)hide=deadline;
                    while(DateTime.UtcNow<hide && PhysicalDesktopNative.TooltipStillVisible(plan))
                    {await Task.Delay(50);ReturnedDesktop();}
                    bool cleared=!PhysicalDesktopNative.TooltipStillVisible(plan);
                    observations.Add(new{phase="installed-tooltip-attempt",stage=phase.ToString(),attempt=attempt+1,reached,stayed,leftTarget=true,cursorRestored=true,cleared,background});
                    if(cleared)break;
                }
                ReturnedDesktop();bool gone=!PhysicalDesktopNative.TooltipStillVisible(plan);
                return new(true,attempts>0,gone,"bounded-hover-return-completed");
            }
            catch(Exception error){observations.Add(new{phase="installed-tooltip-failed",stage=phase.ToString(),attempts,restoreAttempted,cursorRestored,returnedState=lastReturned==null?null:PhysicalDesktopNative.PublicObservation(lastReturned),guard=error is PhysicalGuardException?error.Message:null,detail=ComponentFailure.Describe(error)});throw;}
            finally{HostedDesktopNative.SetThreadDpiAwarenessContext(previous);}
        }
    }
}
