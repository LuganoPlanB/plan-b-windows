// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Threading.Tasks;

namespace PlanBDesktop.Testing
{
    internal enum InstalledTooltipPhase { None,Exit,Prelaunch }
    internal sealed record InstalledTooltipBackground(bool SameProcess,bool SameNativeWindow,bool ExactClass,bool Pane,bool NotFocusable,bool NoPatterns,bool ContainsPoint)
    {
        internal bool Verified=>SameProcess && SameNativeWindow && ExactClass && Pane && NotFocusable && NoPatterns && ContainsPoint;
    }
    internal static class InstalledTooltipProtocol
    {
        internal static bool StoppedPhase(InstalledTooltipPhase phase)=>phase is InstalledTooltipPhase.Exit or InstalledTooltipPhase.Prelaunch;
        // No popup replan or full desktop read is performed while held. The
        // caller classifies a fresh desktop only after this method has returned.
        internal static Task<T> HoldAndReturn<T>(Func<Task> hold,Func<T> observe,Action<T> validate,Action restore)=>
            RestoreAfter(async()=>{await hold();var held=observe();validate(held);return held;},restore);
        internal static async Task<T> RestoreAfter<T>(Func<Task<T>> gesture,Action restore)
        {
            Exception primary=null;
            try{return await gesture();}
            catch(Exception error){primary=error;throw;}
            finally
            {
                try{restore();}catch(Exception error){if(primary!=null)throw new AggregateException("installed-tooltip-gesture-and-restore",primary,error);throw;}
            }
        }
    }
}
